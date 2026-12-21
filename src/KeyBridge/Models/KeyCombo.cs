using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using KeyBridge.Native;

namespace KeyBridge.Models
{
    [DataContract]
    public class KeyCombo
    {
        [DataMember(Order = 1)]
        public bool Ctrl { get; set; }

        [DataMember(Order = 2)]
        public bool Alt { get; set; }

        [DataMember(Order = 3)]
        public bool Shift { get; set; }

        [DataMember(Order = 4)]
        public bool Win { get; set; }

        [DataMember(Order = 5)]
        public int KeyCode { get; set; }

        [DataMember(Order = 6)]
        public bool IsExtended { get; set; }

        public bool IsValid => KeyCode > 0 && !KeyCodeHelper.IsModifierKey(KeyCode);

        public bool HasModifiers => Ctrl || Alt || Shift || Win;

        public int ModifierCount =>
            (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0) + (Win ? 1 : 0);

        public KeyCombo() { }

        public KeyCombo(int keyCode, bool ctrl = false, bool alt = false, bool shift = false, bool win = false, bool isExtended = false)
        {
            KeyCode = keyCode;
            Ctrl = ctrl;
            Alt = alt;
            Shift = shift;
            Win = win;
            IsExtended = isExtended;
        }

        public List<string> GetDisplayTokens()
        {
            var tokens = new List<string>();
            if (Ctrl) tokens.Add("Ctrl");
            if (Alt) tokens.Add("Alt");
            if (Shift) tokens.Add("Shift");
            if (Win) tokens.Add("Win");
            if (KeyCode > 0 && !KeyCodeHelper.IsModifierKey(KeyCode))
            {
                tokens.Add(KeyCodeHelper.GetFriendlyKeyName(KeyCode, IsExtended));
            }
            return tokens;
        }

        public string DisplayText
        {
            get
            {
                var tokens = GetDisplayTokens();
                return tokens.Count == 0 ? "未设置" : string.Join(" + ", tokens);
            }
        }

        public KeyCombo Clone()
        {
            return new KeyCombo
            {
                Ctrl = Ctrl,
                Alt = Alt,
                Shift = Shift,
                Win = Win,
                KeyCode = KeyCode,
                IsExtended = IsExtended
            };
        }

        public bool EqualsCombo(KeyCombo other)
        {
            if (other == null) return false;
            return Ctrl == other.Ctrl
                && Alt == other.Alt
                && Shift == other.Shift
                && Win == other.Win
                && KeyCode == other.KeyCode
                && IsExtended == other.IsExtended;
        }

        public override string ToString() => DisplayText;
    }
}
