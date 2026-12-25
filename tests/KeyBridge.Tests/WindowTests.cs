using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using KeyBridge.Models;
using KeyBridge.Native;
using KeyBridge.Services;
using KeyBridge.Views;
using static KeyBridge.Native.KeyCodeHelper;

namespace KeyBridge.Tests
{
    internal static partial class Program
    {
        private static void LoadResources()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (var name in new[] { "LightTheme", "Controls" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/KeyBridge;component/Themes/" + name + ".xaml", UriKind.Relative)
                });
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static void CheckViews()
        {
            LoadResources();
            var f = new FakeKeyboard { Installed = false };
            var config = new ConfigService(Path.Combine(_dir, "view.json"));
            var settings = config.Load();
            using (var kb = new KeyboardHookEngine(f))
            using (var tray = new TrayService())
            {
                kb.Start(settings);
                var w = new MainWindow(settings, config, kb, tray);
                Check(!w.IsVisible && w.EngineStatusTitle.Text.Contains("失败") && w.MasterToggleSwitch.IsChecked == false,
                    "failed hook reliably reported");
                f.Installed = true;
                w.ToggleGlobalFromExternal();
                Check(w.EngineStatusTitle.Text == "全局运行中" && kb.IsHookInstalled, "tray retry");
                int calls = 0;
                var tcs = new TaskCompletionSource<ReleaseCheckResult>();
                w.RequestUpdate = () => { calls++; return tcs.Task; };
                settings.AutoCheckUpdate = false;
                w.CheckForUpdatesOnStartup();
                Check(calls == 0, "opt out respected");
                settings.AutoCheckUpdate = true;
                w.CheckForUpdatesOnStartup();
                Check(calls == 1 && !w.IsVisible && !w.CheckUpdateButton.IsEnabled, "minimized check");
                w.OpenUpdatesTabAndCheck();
                Check(calls == 1, "coalesce update checks");
                tcs.SetResult(new ReleaseCheckResult { Success = true, CurrentVersion = "1.0.2" });
                Pump();
                Check(w.CheckUpdateButton.IsEnabled && !w.IsVisible, "checks finish without showing window");
                var dialog = new RuleEditorDialog(kb, settings.Rules,
                    new MappingRule { Trigger = settings.ToggleHotkey.Clone(), Target = new KeyCombo(VK_A) });
                var validate = typeof(RuleEditorDialog).GetMethod("ValidateInline", BindingFlags.Instance | BindingFlags.NonPublic);
                Check(!(bool)validate.Invoke(dialog, null) && dialog.ValidationText.Text.Contains("暂停"), "editor rejects reserved hotkey");
                dialog.Close();
                var updated = new AppSettings { Rules = { Rule(VK_A) }, ThemeMode = ThemeModes.Dark, StartWithWindows = true };
                using (File.Open(config.ConfigFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    try { w.CommitMappings(updated); throw new Exception("expected write failure"); }
                    catch (IOException) { Check(settings.Rules.Count == 4 && !Key(kb, VK_A) && !Key(kb, VK_A, up:true),
                        "failed import rolls back UI and engine"); }
                }
                w.CommitMappings(updated);
                Check(settings.Rules.Count == 1 && config.Load().Rules.Count == 1 && Key(kb, VK_A) && Key(kb, VK_A, up:true),
                    "successful import applies to file and engine");
                Check(settings.ThemeMode == ThemeModes.System && !settings.StartWithWindows, "local preferences remain local");
                var version = typeof(MainWindow).Assembly.GetName().Version;
                var file = FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location);
                Check(UpdateService.GetCurrentVersionString() == version.ToString(3) &&
                    file.FileVersion == version.ToString() && file.ProductVersion == version.ToString(3) &&
                    w.SidebarVersionText.Text == "v" + file.ProductVersion, "version coherence");
                w.ForceClose();
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseDesktop(IntPtr desktop);

        // Opt-in only. Run on an unselected, private desktop, never on the input desktop.
        private static void PrivateDesktop()
        {
            IntPtr desktop = CreateDesktop("KeyBridgeTest_" + Guid.NewGuid().ToString("N"),
                IntPtr.Zero, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
            if (desktop == IntPtr.Zero) throw new Win32Exception();
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (!SetThreadDesktop(desktop)) throw new Win32Exception();
                    DesktopCases();
                }
                catch (Exception ex) { failure = ex; }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(30000)) throw new TimeoutException("Desktop checks");
            CloseDesktop(desktop);
            if (failure != null) throw new Exception("Private desktop test failed", failure);
        }

        private static void DesktopCases()
        {
            LoadResources();
            var config = new ConfigService(Path.Combine(_dir, "desktop.json"));
            var settings = config.Load();
            settings.AutoCheckUpdate = false;
            using (var real = new KeyboardHookEngine())
            {
                real.Start(new AppSettings { GlobalEnabled = false });
                Check(real.IsHookInstalled, "native hook installation on private desktop");
                real.Dispose();
                Check(!real.IsHookInstalled, "unhook");
            }

            var fake = new FakeKeyboard();
            using (var kb = new KeyboardHookEngine(fake))
            using (var tray = new TrayService())
            {
                kb.Start(settings);
                var w = new MainWindow(settings, config, kb, tray);
                w.Show();
                Pump();
                fake.ForegroundWindow = new WindowInteropHelper(w).Handle;
                Check(w.IsVisible && w.IsActive && w.ActualWidth > 0, "main window rendered");
                w.NavSettings.IsChecked = true;
                Click(w.RecordToggleHotkeyButton);
                Check(kb.IsRecording, "record starts");
                var wait = Stopwatch.StartNew();
                while (kb.IsRecording && wait.Elapsed < TimeSpan.FromSeconds(18))
                {
                    Pump();
                    Thread.Sleep(25);
                }
                Check(!kb.IsRecording && wait.Elapsed.TotalSeconds >= 14 &&
                    w.RecordToggleHotkeyButton.Content.ToString() == "修改快捷键", "recording times out");
                Click(w.RecordToggleHotkeyButton);
                Check(kb.IsRecording, "capture resumes");
                w.NavMappings.IsChecked = true;
                Check(!kb.IsRecording, "navigation cancels capture");
                w.NavSettings.IsChecked = true;
                Click(w.RecordToggleHotkeyButton);
                Check(kb.IsRecording, "capture started before close");
                w.Close();
                Pump();
                Check(!w.IsVisible && !kb.IsRecording && !Key(kb, VK_A) && !Key(kb, VK_A, up:true), "hide cancels, A passes");
                Check(config.Load().ToggleHotkey.KeyCode == VK_P, "no background save");
                w.Show();
                w.Activate();
                Pump();
                Click(w.RecordToggleHotkeyButton);
                Check(kb.IsRecording && Key(kb, VK_A) && Key(kb, VK_A, up:true), "queued capture");
                w.Hide();
                Pump();
                Check(settings.ToggleHotkey.KeyCode == VK_P && !kb.IsRecording, "hide rejects stale callback");
                w.Show();
                w.Activate();
                Pump();
                Click(w.RecordToggleHotkeyButton);
                Check(kb.IsRecording, "new recording");
                w.WindowState = WindowState.Minimized;
                Pump();
                Check(!kb.IsRecording, "minimize cancels");
                w.WindowState = WindowState.Normal;
                w.Activate();
                Pump();
                Click(w.RecordToggleHotkeyButton);
                var editor = new RuleEditorDialog(kb, settings.Rules) { Owner = w };
                editor.Show();
                editor.Activate();
                Pump();
                Check(!kb.IsRecording && editor.IsActive, "deactivate main window cancels");
                var begin = typeof(RuleEditorDialog).GetMethod("StartCapture", BindingFlags.Instance | BindingFlags.NonPublic);
                begin.Invoke(editor, new object[] { "Trigger" });
                Check(kb.IsRecording, "rule editor starts");
                fake.ForegroundWindow = new WindowInteropHelper(editor).Handle;
                Check(Key(kb, VK_END) && Key(kb, VK_END, up: true), "record keypad in editor");
                begin.Invoke(editor, new object[] { "Target" });
                Pump();
                Check(kb.IsRecording, "old capture cannot complete the next recording");
                Check(Key(kb, VK_RETURN, true) && Key(kb, VK_RETURN, true, true), "record keypad Enter");
                Pump();
                Check(editor.TargetKeycaps.Tokens.Single() == "Num Enter" && !kb.IsRecording, "correct field receives capture");
                begin.Invoke(editor, new object[] { "Trigger" });
                editor.Close();
                Pump();
                Check(!kb.IsRecording, "rule editor closes");
                fake.ForegroundWindow = new WindowInteropHelper(w).Handle;
                w.Activate();
                Pump();
                Click(w.RecordToggleHotkeyButton);
                fake.Held.Add(VK_LCONTROL);
                Check(Key(kb, VK_Y) && Key(kb, VK_Y, up:true), "real window accepts simulated combo");
                Pump();
                Check(config.Load().ToggleHotkey.EqualsCombo(new KeyCombo(VK_Y, ctrl: true)), "new valid hotkey persists");
                ThemeService.ApplyTheme(ThemeModes.Dark);
                Check(ThemeService.IsCurrentlyDark, "dark theme loads");
                ThemeService.ApplyTheme(ThemeModes.Light);
                Check(!ThemeService.IsCurrentlyDark, "light theme loads");
                w.ForceClose();
            }
        }
    }
}
