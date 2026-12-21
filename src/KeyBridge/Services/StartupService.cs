using System;
using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using Microsoft.Win32;

namespace KeyBridge.Services
{
    public static class StartupService
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegistryName = "KeyBridge";

        public static string GetExecutablePath()
        {
            return Process.GetCurrentProcess().MainModule?.FileName
                   ?? Assembly.GetExecutingAssembly().Location;
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false))
                {
                    var value = key?.GetValue(AppRegistryName) as string;
                    return !string.IsNullOrWhiteSpace(value);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetAutoStart(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true)
                                 ?? Registry.CurrentUser.CreateSubKey(RunRegistryPath))
                {
                    if (key == null) return false;

                    if (enabled)
                    {
                        string exePath = GetExecutablePath();
                        key.SetValue(AppRegistryName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue(AppRegistryName, throwOnMissingValue: false);
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsRunningAsAdministrator()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool RestartAsAdministrator()
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = GetExecutablePath(),
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(startInfo);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
