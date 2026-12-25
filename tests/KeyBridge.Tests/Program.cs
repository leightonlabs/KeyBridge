using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using KeyBridge.Models;
using KeyBridge.Native;
using KeyBridge.Services;
using static KeyBridge.Native.KeyCodeHelper;
using static KeyBridge.Native.Win32Interop;

namespace KeyBridge.Tests
{
    internal sealed class FakeKeyboard : IKeyboardPlatform
    {
        internal bool Installed = true, NumLock;
        internal int Queries;
        internal readonly HashSet<int> Held = new HashSet<int>();
        internal readonly List<INPUT[]> Batches = new List<INPUT[]>();
        internal readonly Queue<uint> Results = new Queue<uint>();
        internal LowLevelKeyboardProc Callback;
        internal Action DuringSend;
        public IntPtr ForegroundWindow { get; set; } = (IntPtr)1;
        public bool NumLockOn { get { Queries++; return NumLock; } }
        public bool IsDown(int vk) => Held.Contains(vk);
        public IntPtr Install(LowLevelKeyboardProc callback)
        {
            Callback = callback;
            return Installed ? (IntPtr)1 : IntPtr.Zero;
        }
        public void Uninstall(IntPtr hook) => Callback = null;
        public IntPtr Next(IntPtr hook, int code, IntPtr message, IntPtr data) => IntPtr.Zero;
        public uint Send(INPUT[] inputs)
        {
            Batches.Add(inputs);
            DuringSend?.Invoke();
            return Results.Count == 0 ? (uint)inputs.Length : Results.Dequeue();
        }
    }

    internal static partial class Program
    {
        private static int _count;
        private static bool _verbose;
        private static string _dir;
        internal static void Check(bool condition, string description)
        {
            if (!condition) throw new Exception("FAIL: " + description);
            _count++;
            if (_verbose) Console.WriteLine("  " + description);
        }

        private static void Group(string name, Action test)
        {
            int before = _count;
            test();
            Console.WriteLine($"PASS  {name}  ({_count - before})");
        }

        [STAThread]
        private static int Main(string[] args)
        {
            _dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixtures-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            try
            {
                if (args.Length == 2 && args[0] == "--check-profile")
                {
                    var settings = new ConfigService(Path.Combine(_dir, "probe.json")).ImportFromFile(args[1]);
                    var cfg = new ConfigService(Path.Combine(_dir, "roundtrip.json"));
                    cfg.Save(settings);
                    var loaded = cfg.Load();
                    Check(loaded.Rules.Count == settings.Rules.Count && cfg.LoadWarning == null, "profile round trip");
                    Check(loaded.ToggleHotkey.EqualsCombo(settings.ToggleHotkey) &&
                        loaded.GlobalEnabled == settings.GlobalEnabled && loaded.ThemeMode == settings.ThemeMode &&
                        loaded.NumpadMode == settings.NumpadMode && loaded.AutoCheckUpdate == settings.AutoCheckUpdate &&
                        loaded.MinimizeToTrayOnClose == settings.MinimizeToTrayOnClose &&
                        loaded.StartWithWindows == settings.StartWithWindows, "profile options");
                    for (int i = 0; i < loaded.Rules.Count; i++)
                    {
                        var a = loaded.Rules[i];
                        var b = settings.Rules[i];
                        Check(a.Id == b.Id && a.Name == b.Name && a.Enabled == b.Enabled &&
                            a.Target.EqualsCombo(b.Target) && a.Trigger.EqualsCombo(b.Trigger) &&
                            a.Trigger.IsExtended == b.Trigger.IsExtended && a.Target.IsExtended == b.Target.IsExtended,
                            "preserve original rule");
                    }
                    Console.WriteLine($"PASS  existing profile read-only round trip ({loaded.Rules.Count} rules)");
                    return 0;
                }
                if (args.Length == 1 && args[0] == "--desktop")
                {
                    _verbose = true;
                    Group("Private desktop WPF and Win32", PrivateDesktop);
                }
                else
                {
                    Group("NumLock / dedicated navigation / Enter", CheckNumpad);
                    Group("Paired events / hotkey / recording / full queue", CheckEvents);
                    Group("SendInput / failure cleanup / worker", CheckSending);
                    Group("Configuration / recovery / templates", CheckConfig);
                    Group("WPF state / startup / version", CheckViews);
                }
                Console.WriteLine($"PASS  {_count} assertions, KeyBridge {UpdateService.GetCurrentVersionString()}");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                Directory.Delete(_dir, true);
            }
        }

        private static MappingRule Rule(int from, int to = VK_C, bool extended = false, bool combo = true)
            => new MappingRule { Name = "fixture", Trigger = new KeyCombo(from, isExtended: extended),
                Target = new KeyCombo(to, ctrl: combo) };

        private static bool Key(KeyboardHookEngine kb, int vk, bool ext = false, bool up = false,
            uint flags = 0, bool own = false, bool sys = false)
        {
            int code = sys ? (up ? WM_SYSKEYUP : WM_SYSKEYDOWN) : (up ? WM_KEYUP : WM_KEYDOWN);
            return kb.ProcessKey(code, new KBDLLHOOKSTRUCT
            {
                vkCode = (uint)vk,
                flags = flags | (ext ? LLKHF_EXTENDED : 0) | (up ? LLKHF_UP : 0) | (own ? LLKHF_INJECTED : 0),
                dwExtraInfo = own ? KEYBRIDGE_INJECTED_TAG : IntPtr.Zero
            });
        }

        private static void CheckNumpad()
        {
            int[] nav = { VK_INSERT, VK_END, VK_DOWN, VK_NEXT, VK_LEFT, VK_CLEAR, VK_RIGHT,
                          VK_HOME, VK_UP, VK_PRIOR, VK_DELETE };
            var fake = new FakeKeyboard();
            using (var kb = new KeyboardHookEngine(fake, 512))
            {
                foreach (string mode in new[] { NumpadModes.Always, NumpadModes.NumLockOn, NumpadModes.NumLockOff })
                foreach (bool on in new[] { true, false })
                for (int i = 0; i < nav.Length; i++)
                {
                    fake.NumLock = on;
                    int digit = i == 10 ? VK_DECIMAL : VK_NUMPAD0 + i;
                    int vk = on ? digit : nav[i];
                    var settings = new AppSettings { NumpadMode = mode, Rules = { Rule(digit) } };
                    kb.UpdateSettings(settings);
                    bool expected = mode == NumpadModes.Always || (on ? mode == NumpadModes.NumLockOn : mode == NumpadModes.NumLockOff);
                    string label = $"{mode} lock={on} num={i}";
                    Check(Key(kb, vk) == expected, label + " down");
                    Check(Key(kb, vk, up: true) == expected, label + " up");
                    if (i == 5) continue;
                    Check(!Key(kb, nav[i], true) && !Key(kb, nav[i], true, true), label + " navigation unaffected");
                    settings.Rules[0] = Rule(nav[i], extended: true);
                    kb.UpdateSettings(settings);
                    Check(!Key(kb, vk) && !Key(kb, vk, up: true), label + " no reverse alias");
                    Check(Key(kb, nav[i], true) && Key(kb, nav[i], true, true), label + " navigation still works");
                }
                foreach (bool extended in new[] { true, false })
                {
                    kb.UpdateSettings(new AppSettings { Rules = { Rule(VK_RETURN, extended: extended) } });
                    Check(!Key(kb, VK_RETURN, !extended) && !Key(kb, VK_RETURN, !extended, true), "other Enter");
                    Check(Key(kb, VK_RETURN, extended) && Key(kb, VK_RETURN, extended, true), "requested Enter");
                }
                kb.UpdateSettings(AppSettings.CreateDefault());
                fake.Queries = 0;
                Check(!Key(kb, VK_A) && !Key(kb, VK_A, up: true) && fake.Queries == 0, "no lookup for A");
                Check(Key(kb, VK_END) && Key(kb, VK_NUMPAD1, up: true) && fake.Queries == 0, "toggle NumLock mid-press");
            }
            foreach (bool reversed in new[] { true, false })
            {
                var settings = new AppSettings { Rules = { Rule(VK_END, VK_V, true), Rule(VK_NUMPAD1) } };
                if (reversed) settings.Rules.Reverse();
                using (var kb = new KeyboardHookEngine(new FakeKeyboard()))
                using (var done = new AutoResetEvent(false))
                {
                    int hit = 0;
                    kb.RuleTriggered += r => { hit = r.Target.KeyCode; done.Set(); };
                    kb.Start(settings);
                    Check(Key(kb, VK_END) && Key(kb, VK_END, up: true) && done.WaitOne(2000) && hit == VK_C, "Num1 copies in either order");
                    Check(Key(kb, VK_END, true) && Key(kb, VK_END, true, true) && done.WaitOne(2000) && hit == VK_V, "End pastes in either order");
                }
            }
        }

        private static void CheckEvents()
        {
            var f = new FakeKeyboard();
            using (var kb = new KeyboardHookEngine(f))
            {
                kb.UpdateSettings(AppSettings.CreateDefault());
                Check(!Key(kb, VK_NUMPAD1, own: true) && !Key(kb, VK_NUMPAD1, up: true, own: true), "ignore own injection");
                int toggles = 0;
                kb.GlobalEnabledToggledByHotkey += _ => toggles++;
                f.Held.UnionWith(new[] { VK_LCONTROL, VK_LMENU });
                Check(Key(kb, VK_P, sys: true) && !kb.GlobalEnabled, "pause");
                f.Held.Clear();
                Check(Key(kb, VK_P) && Key(kb, VK_P, up: true) && toggles == 1, "repeat does not leak after modifier release");
                Check(!Key(kb, VK_NUMPAD1), "paused original");
                f.Held.UnionWith(new[] { VK_RCONTROL, VK_RMENU });
                Check(Key(kb, VK_P, sys: true) && Key(kb, VK_P, up: true) && kb.GlobalEnabled, "resume with right modifiers");
                f.Held.Clear();
                Check(!Key(kb, VK_NUMPAD1) && !Key(kb, VK_NUMPAD1, up: true), "pass through until up");
                Check(Key(kb, VK_NUMPAD2) && Key(kb, VK_NUMPAD2) && Key(kb, VK_NUMPAD2, up: true)
                    && kb.PendingCount == 1, "paste once per press");
                kb.UpdateSettings(new AppSettings { Rules = { Rule(VK_NUMPAD2, VK_V, combo: false) } });
                Check(Key(kb, VK_NUMPAD2) && Key(kb, VK_NUMPAD2) && Key(kb, VK_NUMPAD2, up: true)
                    && kb.PendingCount == 3, "single key may repeat");
                KeyCombo capture = null;
                kb.StartRecording((IntPtr)1, k => capture = k);
                Check(!Key(kb, VK_LCONTROL) && kb.IsRecording, "skip lone modifiers");
                f.Held.Add(VK_LCONTROL);
                Check(Key(kb, VK_END) && capture.Ctrl && capture.KeyCode == VK_NUMPAD1 && !kb.IsRecording, "canonical recording");
                f.Held.Clear();
                Check(Key(kb, VK_END) && Key(kb, VK_END, up: true), "swallow repeats after capture");
                kb.StartRecording((IntPtr)2, k => capture = k);
                Check(!Key(kb, VK_A) && !Key(kb, VK_A, up: true) && capture == null && !kb.IsRecording, "foreground changed before deactivation");
                kb.StartRecording((IntPtr)1, k => capture = k);
                kb.StopRecording();
                Check(!Key(kb, VK_A) && !Key(kb, VK_A, up: true) && capture == null, "cancel recording");
                kb.StartRecording((IntPtr)1, k => capture = k);
                Check(Key(kb, VK_RETURN, true) && capture.IsExtended && Key(kb, VK_RETURN, true, true), "record keypad Enter");
            }
            using (var kb = new KeyboardHookEngine(f))
            {
                kb.UpdateSettings(AppSettings.CreateDefault());
                int warnings = 0;
                kb.DispatchFailed += _ => warnings++;
                for (int i = 0; i < 64; i++)
                    Check(Key(kb, VK_NUMPAD1) && Key(kb, VK_NUMPAD1, up: true), "queue slot " + i);
                Check(!Key(kb, VK_NUMPAD1) && !Key(kb, VK_NUMPAD1) && !Key(kb, VK_NUMPAD1, up: true), "full queue passes original");
                Check(kb.PendingCount == 64 && warnings == 1, "full queue signaled");
            }
        }

        private static void CheckSending()
        {
            var f = new FakeKeyboard();
            var sender = new KeyboardSender(f);
            var copy = new KeyCombo(VK_C, ctrl: true);
            Check(sender.Send(copy), "send copy");
            Check(f.Batches.Count == 2 && f.Batches[0].Select(a => (int)a.U.ki.wVk).SequenceEqual(new[] { VK_LCONTROL, VK_C }) &&
                f.Batches[1].Select(a => (int)a.U.ki.wVk).SequenceEqual(new[] { VK_C, VK_LCONTROL }), "key order");
            Check(f.Batches.SelectMany(x => x).All(x => x.U.ki.dwExtraInfo == KEYBRIDGE_INJECTED_TAG), "tag all injected keys");
            f.Batches.Clear();
            f.Results.Enqueue(0);
            Check(!sender.Send(copy) && f.Batches.Count == 1, "no phantom key-ups");
            f.Batches.Clear();
            f.Results.Enqueue(1);
            Check(!sender.Send(copy) && f.Batches.Count == 2 && f.Batches[1].Length == 1 &&
                f.Batches[1][0].U.ki.wVk == VK_LCONTROL && (f.Batches[1][0].U.ki.dwFlags & KEYEVENTF_KEYUP) != 0, "partial press unwinds Ctrl");
            f.Batches.Clear();
            f.Results.Enqueue(2);
            f.Results.Enqueue(1);
            Check(!sender.Send(copy) && f.Batches.Count == 3 && f.Batches[2].Single().U.ki.wVk == VK_LCONTROL, "retry only missing key-up");
            f.Batches.Clear();
            f.Held.Add(VK_RMENU);
            Check(sender.Send(copy) && f.Batches[0][0].U.ki.wVk == VK_MENU_MASK &&
                f.Batches[1].Last().U.ki.wVk == VK_RMENU && f.Batches[1].Last().U.ki.dwFlags == KEYEVENTF_EXTENDEDKEY, "mask and restore right Alt");
            f.Batches.Clear();
            f.DuringSend = () => sender.ObserveModifier(VK_RMENU, false);
            Check(sender.Send(copy) && !f.Batches[1].Any(x => x.U.ki.wVk == VK_RMENU), "do not restore physically released modifier");
            f.DuringSend = null;
            f.Held.Clear();
            f.Batches.Clear();
            f.Held.Add(VK_LWIN);
            f.Results.Enqueue(1);
            Check(!sender.Send(copy) && f.Batches[1].Single().U.ki.wVk == VK_MENU_MASK &&
                f.Batches[1][0].U.ki.dwFlags == KEYEVENTF_KEYUP, "undo interrupted menu mask");
            f.Held.Clear();
            f.Batches.Clear();
            f.DuringSend = () => sender.ObserveModifier(VK_LCONTROL, true);
            Check(sender.Send(copy) && f.Batches[1].Single().U.ki.wVk == VK_C, "keep physical Ctrl held");
            f.DuringSend = null;
            f.Batches.Clear();
            Check(sender.Send(new KeyCombo(VK_RETURN, isExtended: true)) &&
                f.Batches[0].Single().U.ki.dwFlags == KEYEVENTF_EXTENDEDKEY &&
                f.Batches[1].Single().U.ki.dwFlags == (KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP), "keypad Enter output");
            f.Installed = false;
            using (var kb = new KeyboardHookEngine(f))
            using (var done = new AutoResetEvent(false))
            {
                kb.Start(AppSettings.CreateDefault());
                Check(!kb.IsHookInstalled, "failed install");
                f.Installed = true;
                kb.Start(AppSettings.CreateDefault());
                Check(kb.IsHookInstalled, "retry install");
                int errors = 0, successes = 0;
                kb.RuleTriggered += _ => { successes++; done.Set(); };
                kb.DispatchFailed += _ => { errors++; done.Set(); };
                f.Results.Enqueue(0);
                Key(kb, VK_NUMPAD1);
                Key(kb, VK_NUMPAD1, up: true);
                Check(done.WaitOne(2000) && errors == 1 && successes == 0, "failure does not increment successes");
                Key(kb, VK_NUMPAD1);
                Key(kb, VK_NUMPAD1, up: true);
                Check(done.WaitOne(2000) && successes == 1, "worker recovers");
            }
            Check(f.Callback == null, "unhook on exit");
        }
    }
}
