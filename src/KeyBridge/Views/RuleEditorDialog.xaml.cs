using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyBridge.Models;
using KeyBridge.Native;
using KeyBridge.Services;

namespace KeyBridge.Views
{
    public partial class RuleEditorDialog : Window
    {
        private readonly KeyboardHookEngine _hookEngine;
        private readonly List<MappingRule> _existingRules;
        private readonly string _editingRuleId;

        private KeyCombo _trigger;
        private KeyCombo _target;
        private string _activeCaptureField; // "Trigger", "Target", or null

        public MappingRule ResultRule { get; private set; }

        public RuleEditorDialog(KeyboardHookEngine hookEngine, List<MappingRule> existingRules, MappingRule editingRule = null)
        {
            InitializeComponent();
            _hookEngine = hookEngine;
            _existingRules = existingRules ?? new List<MappingRule>();
            _editingRuleId = editingRule?.Id;

            if (editingRule != null)
            {
                DialogTitleText.Text = "编辑按键映射";
                RuleNameTextBox.Text = editingRule.Name;
                _trigger = editingRule.Trigger?.Clone() ?? new KeyCombo();
                _target = editingRule.Target?.Clone() ?? new KeyCombo();
            }
            else
            {
                DialogTitleText.Text = "添加按键映射";
                _trigger = new KeyCombo();
                _target = new KeyCombo();
            }

            RefreshKeycapDisplays();
            Closed += (s, e) => StopActiveRecording();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void TriggerCaptureBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            StartCapture("Trigger");
        }

        private void TargetCaptureBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            StartCapture("Target");
        }

        private void StartCapture(string field)
        {
            _activeCaptureField = field;
            UpdateCaptureVisualState();

            _hookEngine.StartRecording(captured =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_activeCaptureField == "Trigger")
                    {
                        _trigger = captured;
                    }
                    else if (_activeCaptureField == "Target")
                    {
                        _target = captured;
                    }

                    _activeCaptureField = null;
                    RefreshKeycapDisplays();
                    UpdateCaptureVisualState();
                    ValidateInline();
                }));
            });
        }

        private void StopActiveRecording()
        {
            _activeCaptureField = null;
            _hookEngine?.StopRecording();
            UpdateCaptureVisualState();
        }

        private void StopRecordButton_Click(object sender, RoutedEventArgs e)
        {
            StopActiveRecording();
        }

        private void UpdateCaptureVisualState()
        {
            bool recTrigger = _activeCaptureField == "Trigger";
            bool recTarget = _activeCaptureField == "Target";

            TriggerCaptureBorder.SetResourceReference(Border.BorderBrushProperty, recTrigger ? "AccentBrush" : "BorderStrongBrush");
            TriggerCaptureBorder.SetResourceReference(Border.BackgroundProperty, recTrigger ? "AccentSoftBrush" : "SubtleSurfaceBrush");
            TriggerCaptureBorder.BorderThickness = recTrigger ? new Thickness(2) : new Thickness(1.5);
            TriggerStatusLabel.Text = recTrigger ? "● 正在录制，请按键..." : "点击录制";
            TriggerHintText.Text = recTrigger ? "按下任意单键或组合键即可完成录制" : "如 Num 1、Alt+Q、F2";

            TargetCaptureBorder.SetResourceReference(Border.BorderBrushProperty, recTarget ? "AccentBrush" : "BorderStrongBrush");
            TargetCaptureBorder.SetResourceReference(Border.BackgroundProperty, recTarget ? "AccentSoftBrush" : "SubtleSurfaceBrush");
            TargetCaptureBorder.BorderThickness = recTarget ? new Thickness(2) : new Thickness(1.5);
            TargetStatusLabel.Text = recTarget ? "● 正在录制，请按键..." : "点击录制";
            TargetHintText.Text = recTarget ? "按下目标快捷键（如 Ctrl+C）" : "如 Ctrl+C、Ctrl+V、Ctrl+Shift+V";

            StopRecordButton.Visibility = (recTrigger || recTarget) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshKeycapDisplays()
        {
            TriggerKeycaps.Tokens = _trigger?.GetDisplayTokens();
            TargetKeycaps.Tokens = _target?.GetDisplayTokens();
        }

        private void QuickTrigger_Click(object sender, RoutedEventArgs e)
        {
            StopActiveRecording();
            string tag = (sender as Button)?.Tag as string;
            switch (tag)
            {
                case "NUM1": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD1); break;
                case "NUM2": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD2); break;
                case "NUM3": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD3); break;
                case "NUM4": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD4); break;
                case "NUM5": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD5); break;
                case "NUM6": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD6); break;
                case "NUM0": _trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD0); break;
                case "NUMADD": _trigger = new KeyCombo(KeyCodeHelper.VK_ADD); break;
                case "NUMSUB": _trigger = new KeyCombo(KeyCodeHelper.VK_SUBTRACT); break;
            }
            RefreshKeycapDisplays();
            ValidateInline();
        }

        private void QuickTarget_Click(object sender, RoutedEventArgs e)
        {
            StopActiveRecording();
            string tag = (sender as Button)?.Tag as string;
            string suggestedName = null;
            switch (tag)
            {
                case "COPY": _target = new KeyCombo(KeyCodeHelper.VK_C, ctrl: true); suggestedName = "一键复制"; break;
                case "PASTE": _target = new KeyCombo(KeyCodeHelper.VK_V, ctrl: true); suggestedName = "一键粘贴"; break;
                case "CUT": _target = new KeyCombo(KeyCodeHelper.VK_X, ctrl: true); suggestedName = "一键剪切"; break;
                case "UNDO": _target = new KeyCombo(KeyCodeHelper.VK_Z, ctrl: true); suggestedName = "一键撤销"; break;
                case "SELECTALL": _target = new KeyCombo(KeyCodeHelper.VK_A, ctrl: true); suggestedName = "一键全选"; break;
                case "SAVE": _target = new KeyCombo(KeyCodeHelper.VK_S, ctrl: true); suggestedName = "一键保存"; break;
                case "PASTEPLAIN": _target = new KeyCombo(KeyCodeHelper.VK_V, ctrl: true, shift: true); suggestedName = "纯文本粘贴"; break;
                case "WINV": _target = new KeyCombo(KeyCodeHelper.VK_V, win: true); suggestedName = "剪贴板历史"; break;
            }

            if (string.IsNullOrWhiteSpace(RuleNameTextBox.Text) && !string.IsNullOrEmpty(suggestedName))
            {
                RuleNameTextBox.Text = suggestedName;
            }
            RefreshKeycapDisplays();
            ValidateInline();
        }

        private bool ValidateInline()
        {
            if (_trigger == null || !_trigger.IsValid)
            {
                ShowWarning("请先录制或选择一个触发按键。");
                return false;
            }
            if (_target == null || !_target.IsValid)
            {
                ShowWarning("请先录制或选择一个目标输出快捷键。");
                return false;
            }
            if (_trigger.EqualsCombo(_target))
            {
                ShowWarning("触发按键与目标输出不能完全相同。");
                return false;
            }

            var conflict = _existingRules.FirstOrDefault(r =>
                r.Id != _editingRuleId && r.Trigger != null && r.Trigger.EqualsCombo(_trigger));
            if (conflict != null)
            {
                ShowWarning($"触发按键「{_trigger.DisplayText}」已存在于规则「{conflict.Name}」中，请更换触发键或编辑原规则。");
                return false;
            }

            ValidationBanner.Visibility = Visibility.Collapsed;
            return true;
        }

        private void ShowWarning(string msg)
        {
            ValidationText.Text = msg;
            ValidationBanner.Visibility = Visibility.Visible;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            StopActiveRecording();
            if (!ValidateInline()) return;

            string name = RuleNameTextBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = $"{_trigger.DisplayText} → {_target.DisplayText}";
            }

            ResultRule = new MappingRule
            {
                Id = string.IsNullOrWhiteSpace(_editingRuleId) ? Guid.NewGuid().ToString("N") : _editingRuleId,
                Name = name,
                Trigger = _trigger.Clone(),
                Target = _target.Clone(),
                Enabled = true
            };

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            StopActiveRecording();
            DialogResult = false;
            Close();
        }
    }
}
