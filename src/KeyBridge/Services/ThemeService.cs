using System;
using System.Windows;
using System.Windows.Interop;
using KeyBridge.Models;
using KeyBridge.Native;
using Microsoft.Win32;

namespace KeyBridge.Services
{
    public static class ThemeService
    {
        public static bool IsCurrentlyDark { get; private set; }

        public static bool IsWindowsDarkMode()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var val = key?.GetValue("AppsUseLightTheme");
                    if (val is int intVal)
                    {
                        return intVal == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void ApplyTheme(string themeMode)
        {
            bool useDark = themeMode == ThemeModes.Dark ||
                           (themeMode != ThemeModes.Light && IsWindowsDarkMode());

            IsCurrentlyDark = useDark;

            var appResources = Application.Current?.Resources;
            if (appResources == null) return;

            var dictUri = new Uri(
                useDark ? "/KeyBridge;component/Themes/DarkTheme.xaml" : "/KeyBridge;component/Themes/LightTheme.xaml",
                UriKind.Relative);

            var newDict = new ResourceDictionary { Source = dictUri };

            // Replace first theme dictionary (index 0)
            var merged = appResources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString ?? string.Empty;
                if (src.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    merged.RemoveAt(i);
                }
            }
            merged.Insert(0, newDict);

            foreach (Window win in Application.Current.Windows)
            {
                ApplyWindowChromeAttributes(win, useDark);
            }
        }

        public static void ApplyWindowChromeAttributes(Window window, bool isDark)
        {
            if (window == null) return;
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;

                int darkFlag = isDark ? 1 : 0;
                Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkFlag, sizeof(int));

                int cornerPref = Win32Interop.DWMWCP_ROUND;
                Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
            }
            catch
            {
                // Safely ignored on older Windows 10 builds
            }
        }
    }
}
