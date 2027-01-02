using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Packaging.Wizard
{
    /// <summary>
    /// The colors that every window of ours uses, also a small one of a plugin. The contrast of each was checked.
    /// </summary>
    internal static class ThemeColors
    {
        private static readonly Dictionary<string, string> Light = new Dictionary<string, string>
        {
            { "Window", "#FFFFFF" }, { "Surface", "#F7F7F7" }, { "Text", "#191919" }, { "Muted", "#5C5C5C" },
            { "Divider", "#E0E0E0" }, { "ControlBorder", "#767676" }, { "Accent", "#1B66BD" },
            { "OnAccent", "#FFFFFF" }, { "Success", "#0A7A1C" }, { "Warning", "#8F5600" },
            { "Error", "#C42B2C" }, { "Info", "#1B66BD" }, { "OnStatus", "#FFFFFF" }
        };

        private static readonly Dictionary<string, string> Dark = new Dictionary<string, string>
        {
            { "Window", "#191919" }, { "Surface", "#262626" }, { "Text", "#EFEFEF" }, { "Muted", "#ABABAB" },
            { "Divider", "#3A3A3A" }, { "ControlBorder", "#8A8A8A" }, { "Accent", "#62AAF5" },
            { "OnAccent", "#191919" }, { "Success", "#4CC764" }, { "Warning", "#FBB315" },
            { "Error", "#FF8A8A" }, { "Info", "#62AAF5" }, { "OnStatus", "#191919" }
        };

        /// <summary>Turns the chosen theme into brushes, one for each color name.</summary>
        public static Dictionary<string, Brush> GetBrushes(string choice)
        {
            // Someone who turned on high contrast needs it, so it wins over the choice in the window.
            if (SystemParameters.HighContrast) { return GetHighContrastBrushes(); }
            var converter = new BrushConverter();
            return (IsDark(choice) ? Dark : Light).ToDictionary(
                color => color.Key, color => (Brush)converter.ConvertFromString(color.Value));
        }

        public static bool IsDark(string choice)
        {
            if (choice != "System") { return choice == "Dark"; }
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            // The value is missing on some Windows versions. Light is the Windows default.
            object setting = Registry.GetValue(key, "AppsUseLightTheme", 1);
            return setting is int && (int)setting == 0;
        }

        /// <summary>Makes the title bar fit. Does nothing before the window has one.</summary>
        public static void SetTitleBar(Window window, string choice)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) { return; }
            const int useDarkMode = 20;
            int value = !SystemParameters.HighContrast && IsDark(choice) ? 1 : 0;
            // The title bar is only decoration. Older Windows versions refuse and keep the light one.
            DwmSetWindowAttribute(handle, useDarkMode, ref value, sizeof(int));
        }

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static Dictionary<string, Brush> GetHighContrastBrushes()
        {
            Dictionary<string, Brush> brushes = Light.Keys.ToDictionary(
                name => name, name => (Brush)SystemColors.WindowTextBrush);
            brushes["Window"] = SystemColors.WindowBrush;
            brushes["Surface"] = SystemColors.WindowBrush;
            brushes["OnStatus"] = SystemColors.WindowBrush;
            brushes["Accent"] = SystemColors.HighlightBrush;
            brushes["OnAccent"] = SystemColors.HighlightTextBrush;
            return brushes;
        }
    }
}
