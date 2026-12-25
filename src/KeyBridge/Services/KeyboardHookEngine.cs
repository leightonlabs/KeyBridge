using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using KeyBridge.Models;
using KeyBridge.Native;

namespace KeyBridge.Services
{
    public class KeyboardHookEngine : IDisposable
    {
        // The installing WPF thread owns the hook, settings and press lifetimes.
        // Only the sender and error notifications cross the thread boundary.
        private readonly IKeyboardPlatform _platform;
        private readonly KeyboardSender _sender;
        private readonly BlockingCollection<MappingRule> _sendQueue;
        private Thread _workerThread;
        private volatile bool _disposed;
        private IntPtr _hookId;
        private readonly Win32Interop.LowLevelKeyboardProc _hookProc;
        private long _lastFailure;
        private bool _globalEnabled;
        private string _numpadMode;
        private KeyCombo _toggleHotkey;
        private Dictionary<int, MappingRule> _activeRules = new Dictionary<int, MappingRule>();
        private Action<KeyCombo> _recordCallback;
        private IntPtr _recordOwner;

        // Keep only keys currently down. Null means swallow repeats without dispatching.
        private readonly Dictionary<int, MappingRule> _swallowed = new Dictionary<int, MappingRule>();
        private readonly HashSet<int> _passed = new HashSet<int>();

        public event Action<bool> GlobalEnabledToggledByHotkey;
        public event Action<MappingRule> RuleTriggered;
        public event Action<string> DispatchFailed;

        public bool IsHookInstalled => _hookId != IntPtr.Zero;
        internal bool GlobalEnabled => _globalEnabled;
        internal bool IsRecording => _recordCallback != null;
        internal KeyCombo ToggleHotkey => _toggleHotkey?.Clone();
        internal int PendingCount => _sendQueue.Count;

        public KeyboardHookEngine() : this(new KeyboardPlatform()) { }

        internal KeyboardHookEngine(IKeyboardPlatform platform, int capacity = 64)
        {
            _platform = platform;
            _hookProc = HookCallback;
            _sender = new KeyboardSender(platform);
            _sendQueue = new BlockingCollection<MappingRule>(capacity);
        }

        public void Start(AppSettings settings)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(KeyboardHookEngine));
            UpdateSettings(settings);
            if (IsHookInstalled) return;
            try
            {
                _hookId = _platform.Install(_hookProc);
            }
            catch (Exception)
            {
                _hookId = IntPtr.Zero;
            }
            if (!IsHookInstalled || _workerThread != null) return;

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "KeyBridge-SendInputWorker",
                Priority = ThreadPriority.AboveNormal
            };
            _workerThread.Start();
        }

        public void UpdateSettings(AppSettings settings)
        {
            if (settings == null) return;
            var rules = new Dictionary<int, MappingRule>();
            foreach (var rule in settings.Rules ?? new List<MappingRule>())
            {
                if (rule?.Enabled != true || rule.Trigger?.IsValid != true || rule.Target?.IsValid != true) continue;
                if (!rules.ContainsKey(rule.Trigger.TriggerId)) rules.Add(rule.Trigger.TriggerId, rule.Clone());
            }
            _activeRules = rules;
            _globalEnabled = settings.GlobalEnabled;
            _numpadMode = settings.NumpadMode ?? NumpadModes.Always;
            _toggleHotkey = settings.ToggleHotkey?.Clone();
        }

        internal void StartRecording(IntPtr owner, Action<KeyCombo> onCaptured)
        {
            if (owner == IntPtr.Zero) throw new ArgumentException(nameof(owner));
            _recordOwner = owner;
            _recordCallback = onCaptured ?? throw new ArgumentNullException(nameof(onCaptured));
        }

        public void StopRecording()
        {
            _recordCallback = null;
            _recordOwner = IntPtr.Zero;
        }

        private IntPtr HookCallback(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && !_disposed)
            {
                var key = Marshal.PtrToStructure<Win32Interop.KBDLLHOOKSTRUCT>(data);
                if (ProcessKey(message.ToInt32(), key)) return (IntPtr)1;
            }
            return _platform.Next(_hookId, code, message, data);
        }

        internal bool ProcessKey(int message, Win32Interop.KBDLLHOOKSTRUCT key)
        {
            if (_disposed || ((key.flags & Win32Interop.LLKHF_INJECTED) != 0 &&
                key.dwExtraInfo == Win32Interop.KEYBRIDGE_INJECTED_TAG)) return false;

            bool up = message == Win32Interop.WM_KEYUP || message == Win32Interop.WM_SYSKEYUP;
            if (!up && message != Win32Interop.WM_KEYDOWN && message != Win32Interop.WM_SYSKEYDOWN) return false;

            int vk = (int)key.vkCode;
            if (KeyCodeHelper.IsModifierKey(vk))
            {
                _sender.ObserveModifier(vk, !up);
                return false;
            }

            // Non-extended navigation events are keypad digits/decimal. Normalize before
            // matching *either* side, and keep the same identity across NumLock changes.
            bool extended = (key.flags & Win32Interop.LLKHF_EXTENDED) != 0;
            if (KeyCodeHelper.TryMapNumLockOffToNumpad(vk, extended, out int digit)) vk = digit;
            int token = (vk << 1) | (extended ? 1 : 0);
            if (up)
            {
                _passed.Remove(token);
                return _swallowed.Remove(token);
            }

            if (_passed.Contains(token)) return false;
            if (_swallowed.TryGetValue(token, out var repeat))
            {
                if (repeat != null && _globalEnabled && !IsRecording &&
                    _activeRules.TryGetValue(repeat.Trigger.TriggerId, out var current) &&
                    ReferenceEquals(current, repeat) && MatchesMode(vk))
                {
                    TryQueue(repeat);
                }
                return true;
            }

            bool ctrl = _sender.IsDown(KeyCodeHelper.VK_LCONTROL) || _sender.IsDown(KeyCodeHelper.VK_RCONTROL);
            bool alt = _sender.IsDown(KeyCodeHelper.VK_LMENU) || _sender.IsDown(KeyCodeHelper.VK_RMENU)
                || (!_sender.IsSending && (key.flags & Win32Interop.LLKHF_ALTDOWN) != 0);
            bool shift = _sender.IsDown(KeyCodeHelper.VK_LSHIFT) || _sender.IsDown(KeyCodeHelper.VK_RSHIFT);
            bool win = _sender.IsDown(KeyCodeHelper.VK_LWIN) || _sender.IsDown(KeyCodeHelper.VK_RWIN);

            if (_recordCallback != null)
            {
                var callback = _recordCallback;
                bool focused = _recordOwner == _platform.ForegroundWindow;
                StopRecording();
                if (!focused)
                {
                    callback(null);
                    _passed.Add(token);
                    return false;
                }

                _swallowed[token] = null;
                callback(new KeyCombo(vk, ctrl, alt, shift, win, extended));
                return true;
            }

            int id = KeyCombo.GetTriggerId(vk, extended, ctrl, alt, shift, win);
            if (_toggleHotkey?.IsValid == true && _toggleHotkey.TriggerId == id)
            {
                _swallowed[token] = null;
                _globalEnabled = !_globalEnabled;
                GlobalEnabledToggledByHotkey?.Invoke(_globalEnabled);
                return true;
            }

            if (_globalEnabled && _activeRules.TryGetValue(id, out var rule) && MatchesMode(vk) && TryQueue(rule))
            {
                _swallowed[token] = rule.Target.HasModifiers ? null : rule;
                return true;
            }

            _passed.Add(token);
            return false;
        }

        private bool MatchesMode(int vk)
        {
            if (_numpadMode == NumpadModes.Always ||
                ((vk < KeyCodeHelper.VK_NUMPAD0 || vk > KeyCodeHelper.VK_NUMPAD9) && vk != KeyCodeHelper.VK_DECIMAL))
                return true;
            return _platform.NumLockOn == (_numpadMode == NumpadModes.NumLockOn);
        }

        private bool TryQueue(MappingRule rule)
        {
            if (_disposed) return false;
            try
            {
                if (_sendQueue.TryAdd(rule)) return true;
                ReportFailure("发送队列已满，请稍后重试。");
            }
            catch (InvalidOperationException) { /* Shutting down. */ }
            return false;
        }

        private void ReportFailure(string message)
        {
            long now = DateTime.UtcNow.Ticks;
            long previous = Interlocked.Read(ref _lastFailure);
            if (now - previous >= TimeSpan.TicksPerSecond * 5 &&
                Interlocked.CompareExchange(ref _lastFailure, now, previous) == previous)
                DispatchFailed?.Invoke(message);
        }

        private void WorkerLoop()
        {
            try
            {
                foreach (var rule in _sendQueue.GetConsumingEnumerable())
                {
                    if (_disposed) break;
                    try
                    {
                        if (_sender.Send(rule.Target))
                        {
                            RuleTriggered?.Invoke(rule);
                            continue;
                        }
                    }
                    catch (Exception) { /* Keep the worker alive and report this failure below. */ }
                    ReportFailure("按键发送失败，请检查目标窗口的权限或重试。");
                }
            }
            finally
            {
                _sendQueue.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopRecording();
            if (IsHookInstalled)
            {
                _platform.Uninstall(_hookId);
                _hookId = IntPtr.Zero;
            }
            _sendQueue.CompleteAdding();
            if (_workerThread == null) _sendQueue.Dispose();
            else _workerThread.Join(300);
        }
    }
}
