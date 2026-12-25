using System.Collections.Generic;
using System.Runtime.Serialization;
using KeyBridge.Native;

namespace KeyBridge.Models
{
    public static class NumpadModes
    {
        public const string Always = "Always";
        public const string NumLockOn = "NumLockOn";
        public const string NumLockOff = "NumLockOff";
    }

    public static class ThemeModes
    {
        public const string System = "System";
        public const string Light = "Light";
        public const string Dark = "Dark";
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember(Order = 1)]
        public bool GlobalEnabled { get; set; } = true;

        [DataMember(Order = 2)]
        public bool StartWithWindows { get; set; } = false;

        [DataMember(Order = 3)]
        public bool MinimizeToTrayOnClose { get; set; } = true;

        [DataMember(Order = 4)]
        public bool AutoCheckUpdate { get; set; } = true;

        [DataMember(Order = 5)]
        public string ThemeMode { get; set; } = ThemeModes.System;

        [DataMember(Order = 6)]
        public string NumpadMode { get; set; } = NumpadModes.Always;

        [DataMember(Order = 7)]
        public KeyCombo ToggleHotkey { get; set; } = new KeyCombo(KeyCodeHelper.VK_P, ctrl: true, alt: true);

        [DataMember(Order = 8, IsRequired = true)]
        public List<MappingRule> Rules { get; set; } = new List<MappingRule>();

        // DataContractJsonSerializer bypasses property initializers for missing fields.
        [OnDeserializing]
        private void SetLegacyDefaults(StreamingContext context)
        {
            GlobalEnabled = true;
            MinimizeToTrayOnClose = true;
            AutoCheckUpdate = true;
            ToggleHotkey = new KeyCombo(KeyCodeHelper.VK_P, ctrl: true, alt: true);
        }

        internal AppSettings WithMappings(AppSettings source)
        {
            var copy = (AppSettings)MemberwiseClone();
            copy.GlobalEnabled = source.GlobalEnabled;
            copy.NumpadMode = source.NumpadMode;
            copy.ToggleHotkey = source.ToggleHotkey.Clone();
            copy.Rules = source.Rules.ConvertAll(rule => rule.Clone());
            return copy;
        }

        public static AppSettings CreateDefault()
        {
            return new AppSettings
            {
                GlobalEnabled = true,
                StartWithWindows = false,
                MinimizeToTrayOnClose = true,
                AutoCheckUpdate = true,
                ThemeMode = ThemeModes.System,
                NumpadMode = NumpadModes.Always,
                ToggleHotkey = new KeyCombo(KeyCodeHelper.VK_P, ctrl: true, alt: true),
                Rules = new List<MappingRule>
                {
                    new MappingRule
                    {
                        Name = "一键复制",
                        Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD1),
                        Target = new KeyCombo(KeyCodeHelper.VK_C, ctrl: true),
                        Enabled = true
                    },
                    new MappingRule
                    {
                        Name = "一键粘贴",
                        Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD2),
                        Target = new KeyCombo(KeyCodeHelper.VK_V, ctrl: true),
                        Enabled = true
                    },
                    new MappingRule
                    {
                        Name = "一键剪切",
                        Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD3),
                        Target = new KeyCombo(KeyCodeHelper.VK_X, ctrl: true),
                        Enabled = true
                    },
                    new MappingRule
                    {
                        Name = "一键撤销",
                        Trigger = new KeyCombo(KeyCodeHelper.VK_NUMPAD4),
                        Target = new KeyCombo(KeyCodeHelper.VK_Z, ctrl: true),
                        Enabled = false
                    }
                }
            };
        }

        public void EnsureDefaults()
        {
            if (string.IsNullOrWhiteSpace(ThemeMode)) ThemeMode = ThemeModes.System;
            if (string.IsNullOrWhiteSpace(NumpadMode)) NumpadMode = NumpadModes.Always;
            if (ToggleHotkey == null || !ToggleHotkey.IsValid)
            {
                ToggleHotkey = new KeyCombo(KeyCodeHelper.VK_P, ctrl: true, alt: true);
            }
            if (Rules == null) Rules = new List<MappingRule>();
        }
    }
}
