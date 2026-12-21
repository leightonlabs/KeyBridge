using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyBridge.Models;
using KeyBridge.Native;
using KeyBridge.Services;
using Microsoft.Win32;

namespace KeyBridge.Views
{
    public partial class MainWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly ConfigService _configService;
        private readonly KeyboardHookEngine _hookEngine;
        private readonly TrayService _trayService;
        private readonly UpdateService _updateService = new UpdateService();

        private readonly ObservableCollection<MappingRule> _rules = new ObservableCollection<MappingRule>();
        private ReleaseCheckResult _latestReleaseResult;
        private int _sessionTriggerCount;
        private bool _forceClosing;
        private bool _isRecordingToggleHotkey;
        private bool _uiInitialized;

        public MainWindow(
            AppSettings settings,
            ConfigService configService,
            KeyboardHookEngine hookEngine,
            TrayService trayService)
        {
            InitializeComponent();

            _settings = settings;
            _configService = configService;
            _hookEngine = hookEngine;
            _trayService = trayService;

            SourceInitialized += (s, e) => ThemeService.ApplyWindowChromeAttributes(this, ThemeService.IsCurrentlyDark);
            Closing += MainWindow_Closing;
            Loaded += MainWindow_Loaded;

            _hookEngine.GlobalEnabledToggledByHotkey += enabled =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _settings.GlobalEnabled = enabled;
                    SaveSettings();
                    RefreshEngineStatusUI();
                    _trayService.UpdateState(enabled);
                    _trayService.ShowNotification(
                        enabled ? "KeyBridge 映射已恢复" : "KeyBridge 映射已暂停",
                        enabled ? "全局快捷键映射现已重新生效。" : "全局映射已暂停，所有按键恢复原生输入。");
                }));
            };

            _hookEngine.RuleTriggered += rule =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _sessionTriggerCount++;
                    UpdateActiveStats();
                    LastTriggeredText.Text = $"最近触发：{rule.Name} ({rule.TargetDisplay})";
                }));
            };

            LoadRulesToCollection();
            InitializeUIState();
            _uiInitialized = true;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_settings.AutoCheckUpdate)
            {
                _ = CheckForUpdatesInternalAsync(userInitiated: false);
            }
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_forceClosing && _settings.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            if (!_forceClosing)
            {
                ((App)Application.Current).ExitApplication();
            }
        }

        public void ForceClose()
        {
            _forceClosing = true;
            Close();
        }

        private void LoadRulesToCollection()
        {
            _rules.Clear();
            foreach (var r in _settings.Rules)
            {
                _rules.Add(r);
            }
            RulesItemsControl.ItemsSource = _rules;
            UpdateEmptyStateAndStats();
        }

        private void InitializeUIState()
        {
            string ver = "v" + UpdateService.GetCurrentVersionString();
            SidebarVersionText.Text = ver;
            AboutVersionBadge.Text = ver;
            RepoUrlDisplayText.Text = "GitHub 仓库：" + UpdateService.RepoUrl;

            MasterToggleSwitch.IsChecked = _settings.GlobalEnabled;
            AutoStartToggle.IsChecked = _settings.StartWithWindows;
            MinimizeToTrayToggle.IsChecked = _settings.MinimizeToTrayOnClose;
            AutoUpdateToggle.IsChecked = _settings.AutoCheckUpdate;

            ToggleHotkeyKeycaps.Tokens = _settings.ToggleHotkey?.GetDisplayTokens();

            // Numpad mode radios
            switch (_settings.NumpadMode)
            {
                case NumpadModes.NumLockOn:
                    NumpadOnRadio.IsChecked = true;
                    break;
                case NumpadModes.NumLockOff:
                    NumpadOffRadio.IsChecked = true;
                    break;
                default:
                    NumpadAlwaysRadio.IsChecked = true;
                    break;
            }
            UpdateNumpadModeDescription();

            // Theme mode radios
            switch (_settings.ThemeMode)
            {
                case ThemeModes.Light:
                    ThemeLightRadio.IsChecked = true;
                    break;
                case ThemeModes.Dark:
                    ThemeDarkRadio.IsChecked = true;
                    break;
                default:
                    ThemeSystemRadio.IsChecked = true;
                    break;
            }

            // Privilege indicator
            bool isAdmin = StartupService.IsRunningAsAdministrator();
            PrivilegeBadgeText.Text = isAdmin ? "管理员权限" : "普通用户权限";
            PrivilegeBadge.SetResourceReference(Border.BackgroundProperty, isAdmin ? "SuccessSoftBrush" : "SubtleSurfaceBrush");
            PrivilegeBadgeText.SetResourceReference(TextBlock.ForegroundProperty, isAdmin ? "SuccessTextBrush" : "TextSecondaryBrush");
            RestartAdminButton.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

            // Config path display
            string modeTag = _configService.IsPortableMode ? "便携模式（程序同目录）" : "用户目录模式";
            ConfigPathText.Text = $"{modeTag}：{_configService.ConfigFilePath}";

            RefreshEngineStatusUI();
            UpdateThemeIcon();
        }

        private void RefreshEngineStatusUI()
        {
            bool enabled = _settings.GlobalEnabled;
            MasterToggleSwitch.IsChecked = enabled;
            EngineStatusTitle.Text = enabled ? "全局运行中" : "映射已暂停";
            EngineStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, enabled ? "SuccessBrush" : "WarningBrush");

            string toggleText = _settings.ToggleHotkey?.DisplayText ?? "Ctrl + Alt + P";
            SidebarHotkeyHint.Text = $"快捷开关：{toggleText}";
            FooterTipText.Text = $"原有 Ctrl+C / Ctrl+V 保持可用 · 按 {toggleText} 可随时一键暂停/恢复映射";
        }

        private void UpdateEmptyStateAndStats()
        {
            bool hasRules = _rules.Count > 0;
            EmptyStateCard.Visibility = hasRules ? Visibility.Collapsed : Visibility.Visible;
            RulesScrollViewer.Visibility = hasRules ? Visibility.Visible : Visibility.Collapsed;
            UpdateActiveStats();
        }

        private void UpdateActiveStats()
        {
            int activeCount = _rules.Count(r => r.Enabled);
            ActiveStatsText.Text = $"已启用 {activeCount} / {_rules.Count} 条 · 本次触发 {_sessionTriggerCount} 次";
        }

        private void SyncAndSave()
        {
            _settings.Rules = _rules.ToList();
            _hookEngine.UpdateSettings(_settings);
            SaveSettings();
            UpdateEmptyStateAndStats();
            RefreshEngineStatusUI();
            _trayService.UpdateState(_settings.GlobalEnabled);
        }

        private void SaveSettings()
        {
            try
            {
                _configService.Save(_settings);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存配置失败：" + ex.Message, "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public void ToggleGlobalFromExternal()
        {
            _settings.GlobalEnabled = !_settings.GlobalEnabled;
            SyncAndSave();
        }

        public void OpenUpdatesTabAndCheck()
        {
            NavUpdates.IsChecked = true;
            _ = CheckForUpdatesInternalAsync(userInitiated: true);
        }

        // ==================== NAVIGATION & WINDOW CONTROLS ====================

        private void NavRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (!_uiInitialized) return;
            StopToggleHotkeyRecording();

            MappingsView.Visibility = NavMappings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            UpdatesView.Visibility = NavUpdates.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void QuickThemeButton_Click(object sender, RoutedEventArgs e)
        {
            string nextMode = ThemeService.IsCurrentlyDark ? ThemeModes.Light : ThemeModes.Dark;
            _settings.ThemeMode = nextMode;
            ThemeService.ApplyTheme(nextMode);
            ThemeLightRadio.IsChecked = nextMode == ThemeModes.Light;
            ThemeDarkRadio.IsChecked = nextMode == ThemeModes.Dark;
            ThemeSystemRadio.IsChecked = false;
            UpdateThemeIcon();
            SaveSettings();
        }

        private void UpdateThemeIcon()
        {
            // Moon icon in light mode (click to go dark), Sun icon in dark mode (click to go light)
            ThemeIconPath.Data = ThemeService.IsCurrentlyDark
                ? Geometry.Parse("M 7,1 L 7,2.5 M 7,11.5 L 7,13 M 1,7 L 2.5,7 M 11.5,7 L 13,7 M 2.8,2.8 L 3.9,3.9 M 10.1,10.1 L 11.2,11.2 M 11.2,2.8 L 10.1,3.9 M 3.9,10.1 L 2.8,11.2 M 9.5,7 A 2.5,2.5 0 1 1 4.5,7 A 2.5,2.5 0 1 1 9.5,7 Z")
                : Geometry.Parse("M 11.5,8.5 A 5.5,5.5 0 1 1 6.5,2.5 A 4.4,4.4 0 0 0 11.5,8.5 Z");
        }

        // ==================== MAPPINGS ACTIONS ====================

        private void MasterToggleSwitch_Click(object sender, RoutedEventArgs e)
        {
            _settings.GlobalEnabled = MasterToggleSwitch.IsChecked == true;
            SyncAndSave();
        }

        private void AddRuleButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new RuleEditorDialog(_hookEngine, _rules.ToList()) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.ResultRule != null)
            {
                _rules.Add(dialog.ResultRule);
                SyncAndSave();
            }
        }

        private void EditRuleButton_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Button)?.Tag is MappingRule rule)) return;

            var dialog = new RuleEditorDialog(_hookEngine, _rules.ToList(), rule) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.ResultRule != null)
            {
                rule.Name = dialog.ResultRule.Name;
                rule.Trigger = dialog.ResultRule.Trigger;
                rule.Target = dialog.ResultRule.Target;
                rule.RefreshDisplay();
                SyncAndSave();
            }
        }

        private void DeleteRuleButton_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Button)?.Tag is MappingRule rule)) return;
            _rules.Remove(rule);
            SyncAndSave();
        }

        private void RuleToggle_Click(object sender, RoutedEventArgs e)
        {
            SyncAndSave();
        }

        private void ApplyPreset_Click(object sender, RoutedEventArgs e)
        {
            string tag = (sender as Button)?.Tag as string;
            var presets = new List<MappingRule>();

            switch (tag)
            {
                case "OFFICE_PACK":
                    presets.Add(new MappingRule { Name = "一键复制", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD1), Target = new KeyCombo(KeyCodeHelper.VK_C, ctrl: true), Enabled = true });
                    presets.Add(new MappingRule { Name = "一键粘贴", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD2), Target = new KeyCombo(KeyCodeHelper.VK_V, ctrl: true), Enabled = true });
                    presets.Add(new MappingRule { Name = "一键剪切", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD3), Target = new KeyCombo(KeyCodeHelper.VK_X, ctrl: true), Enabled = true });
                    break;
                case "UNDO":
                    presets.Add(new MappingRule { Name = "一键撤销", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD4), Target = new KeyCombo(KeyCodeHelper.VK_Z, ctrl: true), Enabled = true });
                    break;
                case "SELECTALL":
                    presets.Add(new MappingRule { Name = "一键全选", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD5), Target = new KeyCombo(KeyCodeHelper.VK_A, ctrl: true), Enabled = true });
                    break;
                case "SAVE":
                    presets.Add(new MappingRule { Name = "一键保存", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD6), Target = new KeyCombo(KeyCodeHelper.VK_S, ctrl: true), Enabled = true });
                    break;
                case "WINV":
                    presets.Add(new MappingRule { Name = "剪贴板历史", Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD0), Target = new KeyCombo(KeyCodeHelper.VK_V, win: true), Enabled = true });
                    break;
            }

            bool changed = false;
            foreach (var preset in presets)
            {
                var existing = _rules.FirstOrDefault(r => r.Trigger != null && r.Trigger.EqualsCombo(preset.Trigger));
                if (existing != null)
                {
                    existing.Enabled = true;
                    existing.Target = preset.Target;
                    existing.Name = preset.Name;
                    existing.RefreshDisplay();
                }
                else
                {
                    _rules.Add(preset);
                }
                changed = true;
            }

            if (changed)
            {
                SyncAndSave();
            }
        }

        // ==================== SETTINGS ACTIONS ====================

        private void AutoStartToggle_Click(object sender, RoutedEventArgs e)
        {
            bool desired = AutoStartToggle.IsChecked == true;
            bool ok = StartupService.SetAutoStart(desired);
            if (!ok)
            {
                AutoStartToggle.IsChecked = !desired;
                MessageBox.Show(this, "设置开机自启失败，请检查系统安全软件是否拦截了启动项修改。", "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _settings.StartWithWindows = desired;
            SaveSettings();
        }

        private void MinimizeToTrayToggle_Click(object sender, RoutedEventArgs e)
        {
            _settings.MinimizeToTrayOnClose = MinimizeToTrayToggle.IsChecked == true;
            SaveSettings();
        }

        private void RestartAdminButton_Click(object sender, RoutedEventArgs e)
        {
            if (StartupService.RestartAsAdministrator())
            {
                ((App)Application.Current).ExitApplication();
            }
        }

        private void NumpadModeRadio_Click(object sender, RoutedEventArgs e)
        {
            if (NumpadOnRadio.IsChecked == true) _settings.NumpadMode = NumpadModes.NumLockOn;
            else if (NumpadOffRadio.IsChecked == true) _settings.NumpadMode = NumpadModes.NumLockOff;
            else _settings.NumpadMode = NumpadModes.Always;

            UpdateNumpadModeDescription();
            SyncAndSave();
        }

        private void UpdateNumpadModeDescription()
        {
            switch (_settings.NumpadMode)
            {
                case NumpadModes.NumLockOn:
                    NumpadModeDescText.Text = "仅在 NumLock 灯亮时触发小键盘映射；关闭 NumLock 时恢复方向导航功能。";
                    break;
                case NumpadModes.NumLockOff:
                    NumpadModeDescText.Text = "宏键盘模式：NumLock 开启时正常输入数字 0-9，关闭 NumLock 时小键盘瞬间变为快捷映射区。";
                    break;
                default:
                    NumpadModeDescText.Text = "无论 NumLock 开关如何，物理小键盘始终触发映射，且完全不影响独立方向键与 Home/End 键。";
                    break;
            }
        }

        private void RecordToggleHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRecordingToggleHotkey)
            {
                StopToggleHotkeyRecording();
                return;
            }

            _isRecordingToggleHotkey = true;
            RecordToggleHotkeyButton.Content = "请按下新组合键...";

            _hookEngine.StartRecording(captured =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _isRecordingToggleHotkey = false;
                    RecordToggleHotkeyButton.Content = "修改快捷键";

                    if (captured != null && captured.IsValid)
                    {
                        _settings.ToggleHotkey = captured;
                        ToggleHotkeyKeycaps.Tokens = captured.GetDisplayTokens();
                        SyncAndSave();
                    }
                }));
            });
        }

        private void StopToggleHotkeyRecording()
        {
            if (!_isRecordingToggleHotkey) return;
            _isRecordingToggleHotkey = false;
            _hookEngine.StopRecording();
            RecordToggleHotkeyButton.Content = "修改快捷键";
        }

        private void ThemeRadio_Click(object sender, RoutedEventArgs e)
        {
            if (ThemeLightRadio.IsChecked == true) _settings.ThemeMode = ThemeModes.Light;
            else if (ThemeDarkRadio.IsChecked == true) _settings.ThemeMode = ThemeModes.Dark;
            else _settings.ThemeMode = ThemeModes.System;

            ThemeService.ApplyTheme(_settings.ThemeMode);
            UpdateThemeIcon();
            SaveSettings();
        }

        private void ExportConfigButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "导出 KeyBridge 配置文件",
                Filter = "JSON 配置文件 (*.json)|*.json",
                FileName = "KeyBridge-backup.json"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    _settings.Rules = _rules.ToList();
                    _configService.ExportToFile(dlg.FileName, _settings);
                    MessageBox.Show(this, "配置已成功导出，可复制到其他电脑直接导入使用。", "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导出失败：" + ex.Message, "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ImportConfigButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "导入 KeyBridge 配置文件",
                Filter = "JSON 配置文件 (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    var imported = _configService.ImportFromFile(dlg.FileName);
                    _settings.GlobalEnabled = imported.GlobalEnabled;
                    _settings.NumpadMode = imported.NumpadMode;
                    _settings.ToggleHotkey = imported.ToggleHotkey;
                    _settings.Rules = imported.Rules;

                    LoadRulesToCollection();
                    InitializeUIState();
                    SyncAndSave();
                    MessageBox.Show(this, $"成功导入 {_rules.Count} 条映射规则。", "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导入失败：" + ex.Message, "KeyBridge", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ResetDefaultsButton_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                this,
                "确定要将映射规则恢复为默认配置（小键盘 1/2/3/4 对应复制/粘贴/剪切/撤销）吗？",
                "恢复默认规则",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                var def = AppSettings.CreateDefault();
                _settings.Rules = def.Rules;
                LoadRulesToCollection();
                SyncAndSave();
            }
        }

        // ==================== REMOTE UPDATE SERVICE ====================

        private void AutoUpdateToggle_Click(object sender, RoutedEventArgs e)
        {
            _settings.AutoCheckUpdate = AutoUpdateToggle.IsChecked == true;
            SaveSettings();
        }

        private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            await CheckForUpdatesInternalAsync(userInitiated: true);
        }

        private void OpenReleasesButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateService.OpenReleasesPage(_latestReleaseResult?.ReleaseUrl ?? UpdateService.ReleasesPageUrl);
        }

        private void OpenRepoLink_Click(object sender, MouseButtonEventArgs e)
        {
            UpdateService.OpenReleasesPage(UpdateService.RepoUrl);
        }

        private void UpdateBannerAction_Click(object sender, RoutedEventArgs e)
        {
            if (_latestReleaseResult != null)
            {
                var dlg = new UpdateDialog(_latestReleaseResult) { Owner = this };
                dlg.ShowDialog();
            }
            else
            {
                UpdateService.OpenReleasesPage();
            }
        }

        private async Task CheckForUpdatesInternalAsync(bool userInitiated)
        {
            CheckUpdateButton.IsEnabled = false;
            CheckUpdateButton.Content = "正在检查更新...";
            UpdateStatusHeadline.Text = "正在连接 GitHub Releases 检查新版本...";
            UpdateStatusDetail.Text = UpdateService.LatestReleaseApiUrl;
            UpdateStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentBrush");

            var result = await _updateService.CheckForUpdatesAsync();
            _latestReleaseResult = result;

            CheckUpdateButton.IsEnabled = true;
            CheckUpdateButton.Content = "立即检查更新";

            if (!result.Success)
            {
                UpdateStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WarningBrush");
                UpdateStatusHeadline.Text = "暂时无法获取远程版本信息";
                UpdateStatusDetail.Text = result.ErrorMessage + "\n你仍可直接点击右侧按钮前往 GitHub Release 页面手动查看。";
                return;
            }

            if (result.HasUpdate)
            {
                UpdateStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentBrush");
                UpdateStatusHeadline.Text = $"发现新版本 v{result.LatestVersion}（当前 v{result.CurrentVersion}）";
                UpdateStatusDetail.Text = $"发布时间：{result.PublishedAt}\n\n{result.ReleaseNotes}";

                UpdateBannerText.Text = $"发现新版本 v{result.LatestVersion} 可升级（当前 v{result.CurrentVersion}）";
                UpdateBanner.Visibility = Visibility.Visible;
                UpdateNavDot.Visibility = Visibility.Visible;

                if (userInitiated)
                {
                    var dlg = new UpdateDialog(result) { Owner = this };
                    dlg.ShowDialog();
                }
            }
            else
            {
                UpdateStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SuccessBrush");
                UpdateStatusHeadline.Text = result.NoReleaseYet
                    ? $"当前版本 v{result.CurrentVersion}（仓库暂未发布 Release）"
                    : $"当前已是最新版本 v{result.CurrentVersion}";
                UpdateStatusDetail.Text = string.IsNullOrWhiteSpace(result.PublishedAt)
                    ? $"远程升级仓库：{UpdateService.ReleasesPageUrl}"
                    : $"最新 Release：v{result.LatestVersion}（发布于 {result.PublishedAt}）\n{result.ReleaseNotes}";

                UpdateBanner.Visibility = Visibility.Collapsed;
                UpdateNavDot.Visibility = Visibility.Collapsed;
            }
        }
    }
}
