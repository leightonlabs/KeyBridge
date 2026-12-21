using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using KeyBridge.Models;
using KeyBridge.Native;

namespace KeyBridge.Services
{
    public class KeyboardHookEngine : IDisposable
    {
        private readonly object _sync = new object();
        private IntPtr _hookId = IntPtr.Zero;
        private Win32Interop.LowLevelKeyboardProc _hookProc;

        private readonly BlockingCollection<Action> _sendQueue = new BlockingCollection<Action>(64);
        private Thread _workerThread;
        private volatile bool _disposed;

        // Swallowed physical key states (encoded as (vk << 1) | (isExtended ? 1 : 0))
        private readonly HashSet<uint> _swallowedKeys = new HashSet<uint>();
        private readonly HashSet<uint> _heldMappedNonRepeatKeys = new HashSet<uint>();

        // Snapshot of settings for fast, lock-minimal hook callback
        private volatile bool _globalEnabled = true;
        private volatile string _numpadMode = NumpadModes.Always;
        private KeyCombo _toggleHotkey;
        private List<MappingRule> _activeRules = new List<MappingRule>();

        // Recording mode state
        private volatile bool _isRecording;
        private Action<KeyCombo> _recordCallback;

        public event Action<bool> GlobalEnabledToggledByHotkey;
        public event Action<MappingRule> RuleTriggered;

        public bool IsHookInstalled => _hookId != IntPtr.Zero;

        public void Start(AppSettings settings)
        {
            UpdateSettings(settings);

            if (_workerThread == null)
            {
                _workerThread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = "KeyBridge-SendInputWorker",
                    Priority = ThreadPriority.AboveNormal
                };
                _workerThread.Start();
            }

            if (_hookId == IntPtr.Zero)
            {
                _hookProc = HookCallback;
                using (var curProcess = Process.GetCurrentProcess())
                using (var curModule = curProcess.MainModule)
                {
                    IntPtr hMod = Win32Interop.GetModuleHandle(curModule?.ModuleName);
                    _hookId = Win32Interop.SetWindowsHookEx(Win32Interop.WH_KEYBOARD_LL, _hookProc, hMod, 0);
                }
            }
        }

        public void UpdateSettings(AppSettings settings)
        {
            if (settings == null) return;

            var enabledRules = (settings.Rules ?? new List<MappingRule>())
                .Where(r => r != null && r.Enabled && r.Trigger != null && r.Trigger.IsValid && r.Target != null && r.Target.IsValid)
                // More specific (more modifiers) rules match first
                .OrderByDescending(r => r.Trigger.ModifierCount)
                .Select(r => r.Clone())
                .ToList();

            lock (_sync)
            {
                _globalEnabled = settings.GlobalEnabled;
                _numpadMode = string.IsNullOrWhiteSpace(settings.NumpadMode) ? NumpadModes.Always : settings.NumpadMode;
                _toggleHotkey = settings.ToggleHotkey?.Clone();
                _activeRules = enabledRules;
            }
        }

        public void StartRecording(Action<KeyCombo> onCaptured)
        {
            lock (_sync)
            {
                _recordCallback = onCaptured;
                _isRecording = true;
            }
        }

        public void StopRecording()
        {
            lock (_sync)
            {
                _isRecording = false;
                _recordCallback = null;
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0)
            {
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            var hookStruct = Marshal.PtrToStructure<Win32Interop.KBDLLHOOKSTRUCT>(lParam);

            // Never intercept our own injected SendInput events
            if ((hookStruct.flags & Win32Interop.LLKHF_INJECTED) != 0 &&
                hookStruct.dwExtraInfo == Win32Interop.KEYBRIDGE_INJECTED_TAG)
            {
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            int msg = wParam.ToInt32();
            bool isKeyDown = msg == Win32Interop.WM_KEYDOWN || msg == Win32Interop.WM_SYSKEYDOWN;
            bool isKeyUp = msg == Win32Interop.WM_KEYUP || msg == Win32Interop.WM_SYSKEYUP;

            if (!isKeyDown && !isKeyUp)
            {
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            int vk = (int)hookStruct.vkCode;
            bool isExtended = (hookStruct.flags & Win32Interop.LLKHF_EXTENDED) != 0;
            uint physicalKeyToken = ((uint)vk << 1) | (isExtended ? 1u : 0u);

            // Handle key-up for previously swallowed keys
            if (isKeyUp)
            {
                bool wasSwallowed;
                lock (_sync)
                {
                    wasSwallowed = _swallowedKeys.Remove(physicalKeyToken);
                    _heldMappedNonRepeatKeys.Remove(physicalKeyToken);
                }
                if (wasSwallowed)
                {
                    return (IntPtr)1;
                }
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            // Recording mode: capture any key or combo without passing to active app
            if (_isRecording)
            {
                if (KeyCodeHelper.IsModifierKey(vk))
                {
                    return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                // Normalize physical numpad keys even when NumLock is OFF so users always get Num 0-9 cleanly
                int recordedVk = vk;
                bool recordedExt = isExtended;
                if (KeyCodeHelper.TryMapNumLockOffToNumpad(vk, isExtended, out int numpadVk))
                {
                    recordedVk = numpadVk;
                    recordedExt = false;
                }

                var captured = new KeyCombo
                {
                    Ctrl = IsCtrlDown(),
                    Alt = IsAltDown(hookStruct.flags),
                    Shift = IsShiftDown(),
                    Win = IsWinDown(),
                    KeyCode = recordedVk,
                    IsExtended = recordedExt
                };

                Action<KeyCombo> cb;
                lock (_sync)
                {
                    _swallowedKeys.Add(physicalKeyToken);
                    cb = _recordCallback;
                    _isRecording = false;
                    _recordCallback = null;
                }

                if (cb != null)
                {
                    ThreadPool.QueueUserWorkItem(_ => cb(captured));
                }

                return (IntPtr)1;
            }

            // Skip modifier-only keydowns
            if (KeyCodeHelper.IsModifierKey(vk))
            {
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            bool ctrlDown = IsCtrlDown();
            bool altDown = IsAltDown(hookStruct.flags);
            bool shiftDown = IsShiftDown();
            bool winDown = IsWinDown();

            // Check Global Toggle Hotkey first (works even when paused)
            KeyCombo toggleKey;
            lock (_sync)
            {
                toggleKey = _toggleHotkey;
            }

            if (toggleKey != null && toggleKey.IsValid &&
                MatchesCombo(toggleKey, vk, isExtended, ctrlDown, altDown, shiftDown, winDown, NumpadModes.Always))
            {
                bool alreadyHeld;
                bool newState;
                lock (_sync)
                {
                    alreadyHeld = !_heldMappedNonRepeatKeys.Add(physicalKeyToken);
                    _swallowedKeys.Add(physicalKeyToken);
                    if (!alreadyHeld)
                    {
                        _globalEnabled = !_globalEnabled;
                    }
                    newState = _globalEnabled;
                }

                if (!alreadyHeld)
                {
                    ThreadPool.QueueUserWorkItem(_ => GlobalEnabledToggledByHotkey?.Invoke(newState));
                }
                return (IntPtr)1;
            }

            if (!_globalEnabled)
            {
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            // Match active mapping rules
            MappingRule matchedRule = null;
            string currentNumpadMode;
            List<MappingRule> rulesSnapshot;
            lock (_sync)
            {
                currentNumpadMode = _numpadMode;
                rulesSnapshot = _activeRules;
            }

            for (int i = 0; i < rulesSnapshot.Count; i++)
            {
                var rule = rulesSnapshot[i];
                if (MatchesCombo(rule.Trigger, vk, isExtended, ctrlDown, altDown, shiftDown, winDown, currentNumpadMode))
                {
                    matchedRule = rule;
                    break;
                }
            }

            if (matchedRule == null)
            {
                return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            // Prevent unwanted OS auto-repeat flood for shortcut combinations (e.g. holding Num 1 / Num 2 shouldn't paste 10 times)
            bool isComboTarget = matchedRule.Target.HasModifiers;
            lock (_sync)
            {
                _swallowedKeys.Add(physicalKeyToken);
                if (isComboTarget && !_heldMappedNonRepeatKeys.Add(physicalKeyToken))
                {
                    return (IntPtr)1;
                }
            }

            var targetClone = matchedRule.Target.Clone();
            var ruleForEvent = matchedRule;
            EnqueueDispatch(() =>
            {
                SendMappedCombo(targetClone);
                RuleTriggered?.Invoke(ruleForEvent);
            });

            return (IntPtr)1;
        }

        private static bool MatchesCombo(
            KeyCombo trigger,
            int incomingVk,
            bool incomingExtended,
            bool ctrlDown,
            bool altDown,
            bool shiftDown,
            bool winDown,
            string numpadMode)
        {
            if (trigger.Ctrl != ctrlDown ||
                trigger.Alt != altDown ||
                trigger.Shift != shiftDown ||
                trigger.Win != winDown)
            {
                return false;
            }

            // Special handling for Numpad digits / decimal triggers
            bool triggerIsNumpadDigit = (trigger.KeyCode >= KeyCodeHelper.VK_NUMPAD0 && trigger.KeyCode <= KeyCodeHelper.VK_NUMPAD9)
                                        || trigger.KeyCode == KeyCodeHelper.VK_DECIMAL;

            if (triggerIsNumpadDigit)
            {
                bool numLockOn = Win32Interop.IsNumLockOn();

                if (numpadMode == NumpadModes.NumLockOn)
                {
                    return numLockOn && incomingVk == trigger.KeyCode;
                }

                if (numpadMode == NumpadModes.NumLockOff)
                {
                    if (numLockOn) return false;
                    return KeyCodeHelper.TryMapNumLockOffToNumpad(incomingVk, incomingExtended, out int mappedVk)
                           && mappedVk == trigger.KeyCode;
                }

                // Always mode: works whether NumLock is ON or OFF without affecting dedicated nav keys
                if (incomingVk == trigger.KeyCode) return true;
                if (KeyCodeHelper.TryMapNumLockOffToNumpad(incomingVk, incomingExtended, out int canonicalVk)
                    && canonicalVk == trigger.KeyCode)
                {
                    return true;
                }
                return false;
            }

            // Distinguish Numpad Enter (extended) vs Main Enter (non-extended)
            if (trigger.KeyCode == KeyCodeHelper.VK_RETURN)
            {
                return incomingVk == KeyCodeHelper.VK_RETURN && incomingExtended == trigger.IsExtended;
            }

            return incomingVk == trigger.KeyCode;
        }

        private void EnqueueDispatch(Action action)
        {
            if (_disposed) return;
            try
            {
                _sendQueue.TryAdd(action);
            }
            catch (InvalidOperationException)
            {
                // Queue completed during shutdown
            }
        }

        private void WorkerLoop()
        {
            try
            {
                foreach (var action in _sendQueue.GetConsumingEnumerable())
                {
                    if (_disposed) break;
                    try
                    {
                        action();
                    }
                    catch
                    {
                        // Keep worker alive on unexpected SendInput error
                    }
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static void SendMappedCombo(KeyCombo target)
        {
            if (target == null || !target.IsValid) return;

            // Detect physically held modifier keys right now
            bool lCtrlHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LCONTROL);
            bool rCtrlHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RCONTROL);
            bool lAltHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LMENU);
            bool rAltHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RMENU);
            bool lShiftHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LSHIFT);
            bool rShiftHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RSHIFT);
            bool lWinHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LWIN);
            bool rWinHeld = Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RWIN);

            var releasedMods = new List<(ushort vk, bool ext)>();
            var pressedTargetMods = new List<(ushort vk, bool ext)>();
            var downInputs = new List<Win32Interop.INPUT>();

            bool needsAltOrWinMask = (!target.Alt && (lAltHeld || rAltHeld)) || (!target.Win && (lWinHeld || rWinHeld));
            if (needsAltOrWinMask)
            {
                // Mask key prevents releasing Alt/Win from focusing menu bars or popping up Start menu
                downInputs.Add(Win32Interop.CreateKeyboardInput((ushort)KeyCodeHelper.VK_MENU_MASK, false, false));
                downInputs.Add(Win32Interop.CreateKeyboardInput((ushort)KeyCodeHelper.VK_MENU_MASK, true, false));
            }

            // Temporarily release conflicting held modifiers
            if (!target.Ctrl)
            {
                if (lCtrlHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LCONTROL, true, false)); releasedMods.Add((KeyCodeHelper.VK_LCONTROL, false)); }
                if (rCtrlHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_RCONTROL, true, true)); releasedMods.Add((KeyCodeHelper.VK_RCONTROL, true)); }
            }
            if (!target.Alt)
            {
                if (lAltHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LMENU, true, false)); releasedMods.Add((KeyCodeHelper.VK_LMENU, false)); }
                if (rAltHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_RMENU, true, true)); releasedMods.Add((KeyCodeHelper.VK_RMENU, true)); }
            }
            if (!target.Shift)
            {
                if (lShiftHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LSHIFT, true, false)); releasedMods.Add((KeyCodeHelper.VK_LSHIFT, false)); }
                if (rShiftHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_RSHIFT, true, true)); releasedMods.Add((KeyCodeHelper.VK_RSHIFT, true)); }
            }
            if (!target.Win)
            {
                if (lWinHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LWIN, true, true)); releasedMods.Add((KeyCodeHelper.VK_LWIN, true)); }
                if (rWinHeld) { downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_RWIN, true, true)); releasedMods.Add((KeyCodeHelper.VK_RWIN, true)); }
            }

            // Press needed target modifiers
            if (target.Ctrl && !lCtrlHeld && !rCtrlHeld)
            {
                downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LCONTROL, false, false));
                pressedTargetMods.Add((KeyCodeHelper.VK_LCONTROL, false));
            }
            if (target.Alt && !lAltHeld && !rAltHeld)
            {
                downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LMENU, false, false));
                pressedTargetMods.Add((KeyCodeHelper.VK_LMENU, false));
            }
            if (target.Shift && !lShiftHeld && !rShiftHeld)
            {
                downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LSHIFT, false, false));
                pressedTargetMods.Add((KeyCodeHelper.VK_LSHIFT, false));
            }
            if (target.Win && !lWinHeld && !rWinHeld)
            {
                downInputs.Add(Win32Interop.CreateKeyboardInput(KeyCodeHelper.VK_LWIN, false, true));
                pressedTargetMods.Add((KeyCodeHelper.VK_LWIN, true));
            }

            // Press main target key
            downInputs.Add(Win32Interop.CreateKeyboardInput((ushort)target.KeyCode, false, target.IsExtended));

            int inputSize = Marshal.SizeOf(typeof(Win32Interop.INPUT));
            Win32Interop.SendInput((uint)downInputs.Count, downInputs.ToArray(), inputSize);

            // Tiny dwell so Electron, Office, Chrome, Terminal and RDP reliably register the chord
            Thread.Sleep(12);

            var upInputs = new List<Win32Interop.INPUT>
            {
                Win32Interop.CreateKeyboardInput((ushort)target.KeyCode, true, target.IsExtended)
            };

            // Release target modifiers in reverse order
            for (int i = pressedTargetMods.Count - 1; i >= 0; i--)
            {
                var m = pressedTargetMods[i];
                upInputs.Add(Win32Interop.CreateKeyboardInput(m.vk, true, m.ext));
            }

            // Restore any trigger modifiers that the user is STILL physically holding
            foreach (var m in releasedMods)
            {
                if (Win32Interop.IsKeyDownAsync(m.vk))
                {
                    upInputs.Add(Win32Interop.CreateKeyboardInput(m.vk, false, m.ext));
                }
            }

            Win32Interop.SendInput((uint)upInputs.Count, upInputs.ToArray(), inputSize);
        }

        private static bool IsCtrlDown() =>
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LCONTROL) ||
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RCONTROL);

        private static bool IsAltDown(uint hookFlags) =>
            (hookFlags & Win32Interop.LLKHF_ALTDOWN) != 0 ||
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LMENU) ||
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RMENU);

        private static bool IsShiftDown() =>
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LSHIFT) ||
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RSHIFT);

        private static bool IsWinDown() =>
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_LWIN) ||
            Win32Interop.IsKeyDownAsync(KeyCodeHelper.VK_RWIN);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_hookId != IntPtr.Zero)
            {
                Win32Interop.UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }

            _sendQueue.CompleteAdding();
            try { _workerThread?.Join(300); } catch { }
            _sendQueue.Dispose();
        }
    }
}
