using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using KeyBridge.Native;

namespace KeyBridge.Services
{
    // Keep the OS boundary replaceable so tests never have to hook a user's keyboard.
    internal interface IKeyboardPlatform
    {
        IntPtr Install(Win32Interop.LowLevelKeyboardProc callback);
        void Uninstall(IntPtr hook);
        IntPtr Next(IntPtr hook, int code, IntPtr message, IntPtr data);
        bool IsDown(int key);
        bool NumLockOn { get; }
        IntPtr ForegroundWindow { get; }
        uint Send(Win32Interop.INPUT[] inputs);
    }

    internal sealed class KeyboardPlatform : IKeyboardPlatform
    {
        private static readonly int InputSize = Marshal.SizeOf(typeof(Win32Interop.INPUT));

        public IntPtr Install(Win32Interop.LowLevelKeyboardProc callback)
        {
            using (var process = Process.GetCurrentProcess())
            using (var module = process.MainModule)
            {
                return Win32Interop.SetWindowsHookEx(Win32Interop.WH_KEYBOARD_LL, callback,
                    Win32Interop.GetModuleHandle(module?.ModuleName), 0);
            }
        }

        public void Uninstall(IntPtr hook) => Win32Interop.UnhookWindowsHookEx(hook);

        public IntPtr Next(IntPtr hook, int code, IntPtr message, IntPtr data) =>
            Win32Interop.CallNextHookEx(hook, code, message, data);

        public bool IsDown(int key) => Win32Interop.IsKeyDownAsync(key);
        public bool NumLockOn => Win32Interop.IsNumLockOn();
        public IntPtr ForegroundWindow => Win32Interop.GetForegroundWindow();

        public uint Send(Win32Interop.INPUT[] inputs) =>
            Win32Interop.SendInput((uint)inputs.Length, inputs, InputSize);
    }
}
