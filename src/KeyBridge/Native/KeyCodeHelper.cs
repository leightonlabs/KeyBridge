using System.Collections.Generic;

namespace KeyBridge.Native
{
    public static class KeyCodeHelper
    {
        public const int VK_BACK = 0x08;
        public const int VK_TAB = 0x09;
        public const int VK_CLEAR = 0x0C;
        public const int VK_RETURN = 0x0D;
        public const int VK_SHIFT = 0x10;
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12;
        public const int VK_PAUSE = 0x13;
        public const int VK_CAPITAL = 0x14;
        public const int VK_ESCAPE = 0x1B;
        public const int VK_SPACE = 0x20;
        public const int VK_PRIOR = 0x21;
        public const int VK_NEXT = 0x22;
        public const int VK_END = 0x23;
        public const int VK_HOME = 0x24;
        public const int VK_LEFT = 0x25;
        public const int VK_UP = 0x26;
        public const int VK_RIGHT = 0x27;
        public const int VK_DOWN = 0x28;
        public const int VK_SNAPSHOT = 0x2C;
        public const int VK_INSERT = 0x2D;
        public const int VK_DELETE = 0x2E;

        public const int VK_A = 0x41;
        public const int VK_C = 0x43;
        public const int VK_D = 0x44;
        public const int VK_F = 0x46;
        public const int VK_P = 0x50;
        public const int VK_S = 0x53;
        public const int VK_V = 0x56;
        public const int VK_W = 0x57;
        public const int VK_X = 0x58;
        public const int VK_Y = 0x59;
        public const int VK_Z = 0x5A;

        public const int VK_LWIN = 0x5B;
        public const int VK_RWIN = 0x5C;
        public const int VK_APPS = 0x5D;

        public const int VK_NUMPAD0 = 0x60;
        public const int VK_NUMPAD1 = 0x61;
        public const int VK_NUMPAD2 = 0x62;
        public const int VK_NUMPAD3 = 0x63;
        public const int VK_NUMPAD4 = 0x64;
        public const int VK_NUMPAD5 = 0x65;
        public const int VK_NUMPAD6 = 0x66;
        public const int VK_NUMPAD7 = 0x67;
        public const int VK_NUMPAD8 = 0x68;
        public const int VK_NUMPAD9 = 0x69;
        public const int VK_MULTIPLY = 0x6A;
        public const int VK_ADD = 0x6B;
        public const int VK_SUBTRACT = 0x6D;
        public const int VK_DECIMAL = 0x6E;
        public const int VK_DIVIDE = 0x6F;

        public const int VK_NUMLOCK = 0x90;
        public const int VK_SCROLL = 0x91;

        public const int VK_LSHIFT = 0xA0;
        public const int VK_RSHIFT = 0xA1;
        public const int VK_LCONTROL = 0xA2;
        public const int VK_RCONTROL = 0xA3;
        public const int VK_LMENU = 0xA4;
        public const int VK_RMENU = 0xA5;

        // Unused virtual key used to mask Alt/Win release so menus / Start don't steal focus
        public const int VK_MENU_MASK = 0xE8;

        private static readonly Dictionary<int, int> NumLockOffToNumpad = new Dictionary<int, int>
        {
            { VK_INSERT, VK_NUMPAD0 },
            { VK_END,    VK_NUMPAD1 },
            { VK_DOWN,   VK_NUMPAD2 },
            { VK_NEXT,   VK_NUMPAD3 },
            { VK_LEFT,   VK_NUMPAD4 },
            { VK_CLEAR,  VK_NUMPAD5 },
            { VK_RIGHT,  VK_NUMPAD6 },
            { VK_HOME,   VK_NUMPAD7 },
            { VK_UP,     VK_NUMPAD8 },
            { VK_PRIOR,  VK_NUMPAD9 },
            { VK_DELETE, VK_DECIMAL }
        };

        private static readonly HashSet<int> NaturallyExtendedKeys = new HashSet<int>
        {
            VK_RCONTROL, VK_RMENU, VK_LWIN, VK_RWIN, VK_APPS,
            VK_DIVIDE, VK_NUMLOCK, VK_SNAPSHOT
        };

        public static bool IsModifierKey(int vk)
        {
            return vk == VK_SHIFT || vk == VK_LSHIFT || vk == VK_RSHIFT
                || vk == VK_CONTROL || vk == VK_LCONTROL || vk == VK_RCONTROL
                || vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU
                || vk == VK_LWIN || vk == VK_RWIN;
        }

        public static bool IsNumpadKey(int vk, bool isExtended)
        {
            if (vk >= VK_NUMPAD0 && vk <= VK_DIVIDE) return true;
            if (vk == VK_RETURN && isExtended) return true;
            return false;
        }

        /// <summary>
        /// When NumLock is OFF, physical numpad digits send navigation VKs WITHOUT the LLKHF_EXTENDED flag.
        /// Dedicated arrow/Home/End/Ins/Del keys ALWAYS carry LLKHF_EXTENDED = true.
        /// </summary>
        public static bool TryMapNumLockOffToNumpad(int vk, bool isExtended, out int numpadVk)
        {
            if (!isExtended && NumLockOffToNumpad.TryGetValue(vk, out numpadVk))
            {
                return true;
            }
            numpadVk = 0;
            return false;
        }

        public static bool IsNaturallyExtendedKey(int vk)
        {
            return NaturallyExtendedKeys.Contains(vk);
        }

        public static string GetFriendlyKeyName(int vk, bool isExtended = false)
        {
            if (vk == VK_RETURN) return isExtended ? "Num Enter" : "Enter";

            // A - Z
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();

            // Top row 0 - 9
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();

            // Numpad 0 - 9
            if (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9) return "Num " + (vk - VK_NUMPAD0);

            // F1 - F24
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);

            switch (vk)
            {
                case VK_MULTIPLY: return "Num *";
                case VK_ADD: return "Num +";
                case VK_SUBTRACT: return "Num -";
                case VK_DECIMAL: return "Num .";
                case VK_DIVIDE: return "Num /";

                case VK_BACK: return "Backspace";
                case VK_TAB: return "Tab";
                case VK_CLEAR: return "Num 5";
                case VK_PAUSE: return "Pause";
                case VK_CAPITAL: return "CapsLock";
                case VK_ESCAPE: return "Esc";
                case VK_SPACE: return "Space";
                case VK_PRIOR: return "PgUp";
                case VK_NEXT: return "PgDn";
                case VK_END: return "End";
                case VK_HOME: return "Home";
                case VK_LEFT: return "←";
                case VK_UP: return "↑";
                case VK_RIGHT: return "→";
                case VK_DOWN: return "↓";
                case VK_SNAPSHOT: return "PrtSc";
                case VK_INSERT: return "Insert";
                case VK_DELETE: return "Delete";
                case VK_APPS: return "Menu";
                case VK_NUMLOCK: return "NumLock";
                case VK_SCROLL: return "ScrollLock";

                // OEM keys (US layout standard names)
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return "`";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";

                // Media keys
                case 0xAD: return "Mute";
                case 0xAE: return "Vol -";
                case 0xAF: return "Vol +";
                case 0xB0: return "Next";
                case 0xB1: return "Prev";
                case 0xB2: return "Stop";
                case 0xB3: return "Play";

                default: return $"Key 0x{vk:X2}";
            }
        }
    }
}
