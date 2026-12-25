using System;
using System.Collections.Generic;
using System.Threading;
using KeyBridge.Models;
using KeyBridge.Native;
using static KeyBridge.Native.KeyCodeHelper;

namespace KeyBridge.Services
{
    internal sealed class KeyboardSender
    {
        private static readonly ushort[] Modifiers = {
            VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU, VK_LSHIFT, VK_RSHIFT, VK_LWIN, VK_RWIN
        };
        private readonly IKeyboardPlatform _platform;
        private readonly object _sync = new object();
        private readonly bool[] _held = new bool[256];
        private volatile bool _sending;
        internal bool IsSending => _sending;

        internal KeyboardSender(IKeyboardPlatform platform) => _platform = platform;

        // GetAsyncKeyState also reflects our injected modifier events. During a send,
        // keep the physical state from the hook instead. Never lock across SendInput.
        internal void ObserveModifier(int vk, bool down)
        {
            lock (_sync) if (_sending) _held[vk] = down;
        }

        internal bool IsDown(int vk)
        {
            lock (_sync) return _sending ? _held[vk] : _platform.IsDown(vk);
        }

        internal bool Send(KeyCombo target)
        {
            if (target?.IsValid != true) return false;
            var down = new List<Win32Interop.INPUT>();
            bool hasMask;
            lock (_sync)
            {
                foreach (int vk in Modifiers) _held[vk] = _platform.IsDown(vk);
                hasMask = (!target.Alt && (_held[VK_LMENU] || _held[VK_RMENU])) ||
                    (!target.Win && (_held[VK_LWIN] || _held[VK_RWIN]));
                if (hasMask)
                {
                    down.Add(Win32Interop.CreateKeyboardInput(VK_MENU_MASK, false, false));
                    down.Add(Win32Interop.CreateKeyboardInput(VK_MENU_MASK, true, false));
                }

                var needed = new[] { target.Ctrl, target.Alt, target.Shift, target.Win };
                for (int i = 0; i < Modifiers.Length; i++)
                {
                    ushort vk = Modifiers[i];
                    if (!needed[i / 2] && _held[vk]) down.Add(Win32Interop.CreateKeyboardInput(vk, true, false));
                }
                for (int i = 0; i < Modifiers.Length; i += 2)
                {
                    if (needed[i / 2] && !_held[Modifiers[i]] && !_held[Modifiers[i + 1]])
                        down.Add(Win32Interop.CreateKeyboardInput(Modifiers[i], false, false));
                }
                down.Add(Win32Interop.CreateKeyboardInput((ushort)target.KeyCode, false, target.IsExtended));
                _sending = true;
            }

            try
            {
                int accepted = (int)_platform.Send(down.ToArray());
                if (accepted == 0) return false;
                bool complete = accepted == down.Count;
                bool released;
                try
                {
                    // Preserve the existing dwell for Office, RDP and Electron.
                    if (complete) Thread.Sleep(12);
                }
                finally
                {
                    released = ReleaseAccepted(down, accepted, hasMask);
                }
                return complete && released;
            }
            finally
            {
                lock (_sync) _sending = false;
            }
        }

        private bool ReleaseAccepted(List<Win32Interop.INPUT> down, int accepted, bool hasMask)
        {
            var cleanup = new List<Win32Interop.INPUT>();
            for (int i = accepted - 1; i >= 0; i--)
            {
                var input = down[i];
                var key = input.U.ki;
                bool wasRelease = (key.dwFlags & Win32Interop.KEYEVENTF_KEYUP) != 0;
                // The mask is a down/up pair. Undo it only if just the first event landed.
                if (hasMask && i < 2)
                {
                    if (accepted > 1) continue;
                }
                else if (IsModifierKey(key.wVk) && IsDown(key.wVk) != wasRelease)
                {
                    // The user changed this key during the dwell.
                    continue;
                }
                input.U.ki.dwFlags ^= Win32Interop.KEYEVENTF_KEYUP;
                cleanup.Add(input);
            }
            if (cleanup.Count == 0) return true;
            var inputs = cleanup.ToArray();
            int count = (int)_platform.Send(inputs);
            if (count == inputs.Length) return true;

            // A short key-up batch can leave Ctrl/Alt/etc. held. Retry the unsent tail
            // once, never the shortcut itself, and surface the partial send.
            _platform.Send(cleanup.GetRange(count, cleanup.Count - count).ToArray());
            return false;
        }
    }
}
