using System;
using System.Linq;
using System.Threading;
using System.Windows;
using KeyBridge.Services;
using KeyBridge.Views;

namespace KeyBridge
{
    public partial class App : Application
    {
        private const string MutexName = "Local\\KeyBridge_SingleInstance_Mutex_v1";
        private const string ActivateEventName = "Local\\KeyBridge_ActivateWindow_Event_v1";

        private Mutex _instanceMutex;
        private EventWaitHandle _activateEvent;
        private Thread _activationListener;
        private volatile bool _isExiting;

        private ConfigService _configService;
        private KeyboardHookEngine _hookEngine;
        private TrayService _trayService;
        private MainWindow _mainWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool createdNew;
            _instanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                // Signal existing instance to bring its window to front
                try
                {
                    using (var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName))
                    {
                        existingEvent.Set();
                    }
                }
                catch { }
                Shutdown();
                return;
            }

            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            _activationListener = new Thread(ListenForActivation)
            {
                IsBackground = true,
                Name = "KeyBridge-SingleInstanceListener"
            };
            _activationListener.Start();

            bool startMinimized = e.Args != null && e.Args.Any(a =>
                string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "-m", StringComparison.OrdinalIgnoreCase));

            _configService = new ConfigService();
            var settings = _configService.Load();

            // Sync auto-start flag with actual registry state
            settings.StartWithWindows = StartupService.IsAutoStartEnabled();

            ThemeService.ApplyTheme(settings.ThemeMode);

            _hookEngine = new KeyboardHookEngine();
            _hookEngine.Start(settings);

            _trayService = new TrayService();
            _trayService.Initialize(settings.GlobalEnabled, _hookEngine.IsHookInstalled);

            _mainWindow = new MainWindow(settings, _configService, _hookEngine, _trayService);
            MainWindow = _mainWindow;

            _trayService.ShowRequested += () => Dispatcher.BeginInvoke(new Action(ShowMainWindow));
            _trayService.ToggleGlobalRequested += () => Dispatcher.BeginInvoke(new Action(() => _mainWindow.ToggleGlobalFromExternal()));
            _trayService.CheckUpdateRequested += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                ShowMainWindow();
                _mainWindow.OpenUpdatesTabAndCheck();
            }));
            _trayService.ExitRequested += () => Dispatcher.BeginInvoke(new Action(ExitApplication));

            if (!startMinimized) _mainWindow.Show();
            _mainWindow.CheckForUpdatesOnStartup();

            if (!_hookEngine.IsHookInstalled)
            {
                _trayService.ShowNotification("KeyBridge 键盘监听失败", "请点击主界面映射开关或通过托盘菜单重试。");
            }
            else if (startMinimized && _configService.LoadWarning == null)
            {
                _trayService.ShowNotification("KeyBridge 已在后台启动", settings.GlobalEnabled
                    ? "全局按键映射已就绪，双击托盘图标可打开设置界面。"
                    : "全局映射已暂停，双击托盘图标可打开设置界面。");
            }

            if (_configService.LoadWarning != null)
            {
                if (startMinimized) _trayService.ShowNotification("KeyBridge 配置提示", _configService.LoadWarning);
                else MessageBox.Show(_mainWindow, _configService.LoadWarning, "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ListenForActivation()
        {
            while (!_isExiting)
            {
                try
                {
                    if (_activateEvent.WaitOne())
                    {
                        if (_isExiting) break;
                        Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        public void ShowMainWindow()
        {
            if (_mainWindow == null) return;
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }
            _mainWindow.Activate();
            _mainWindow.Topmost = true;
            _mainWindow.Topmost = false;
            _mainWindow.Focus();
        }

        public void ExitApplication()
        {
            if (_isExiting) return;
            _isExiting = true;

            try { _activateEvent?.Set(); } catch { }
            try { _hookEngine?.Dispose(); } catch { }
            try { _trayService?.Dispose(); } catch { }
            try { _mainWindow?.ForceClose(); } catch { }
            try { _instanceMutex?.ReleaseMutex(); } catch { }
            try { _instanceMutex?.Dispose(); } catch { }
            try { _activateEvent?.Dispose(); } catch { }

            Shutdown();
        }
    }
}
