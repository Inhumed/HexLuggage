using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace UnsignedAppTest
{
    /// <summary>
    /// Opens one window that proves an unsigned program could start. It writes nothing, uses no network connection
    /// of its own, and shows no user, computer, domain, server or folder name, so a picture of it can be shared.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            new Application().Run(ResultWindow.Create(ProgramFacts.Read()));
        }
    }

    /// <summary>What helps to explain why Windows did or didn't stop the program.</summary>
    internal static class ProgramFacts
    {
        private const uint GenericRead = 0x80000000;
        private const uint OpenExisting = 3;

        public static IList<KeyValuePair<string, string>> Read()
        {
            string programPath = Assembly.GetExecutingAssembly().Location;
            return new List<KeyValuePair<string, string>>
            {
                Fact("Signature", () => GetSignature(programPath)),
                Fact("Started from", () => GetLocationKind(programPath)),
                Fact("Download mark", () => HasDownloadMark(programPath) ? "Yes" : "No"),
                Fact("Administrator rights", () => IsElevated() ? "Yes" : "No"),
                Fact("Windows build", GetWindowsBuild)
            };
        }

        // One fact that can't be read must not hide the others. The message may hold a path, so show only its type.
        private static KeyValuePair<string, string> Fact(string name, Func<string> read)
        {
            string value;
            try { value = read(); }
            catch (Exception exception) { value = "Could not be read (" + exception.GetType().Name + ")"; }
            return new KeyValuePair<string, string>(name, value);
        }

        private static string GetSignature(string path)
        {
            try
            {
                X509Certificate.CreateFromSignedFile(path);
                return "Signed. This is not the original test file";
            }
            catch (CryptographicException) { return "Not signed"; }
        }

        /// <summary>Says what kind of place the program is in, never which one.</summary>
        private static string GetLocationKind(string path)
        {
            if (new Uri(path).IsUnc) { return "Network share"; }
            switch (new DriveInfo(Path.GetPathRoot(path)).DriveType)
            {
                case DriveType.Network: return "Network share, through a drive letter";
                case DriveType.Removable: return "Removable drive";
                case DriveType.Fixed: break;
                default: return "Another kind of drive";
            }
            // Policies often treat these folders differently.
            if (IsInside(path, Environment.SpecialFolder.UserProfile)) { return "Local drive, in the user's own folder"; }
            if (IsInside(path, Environment.SpecialFolder.ProgramFiles)) { return "Local drive, in Program Files"; }
            return "Local drive, in another folder";
        }

        private static bool IsInside(string path, Environment.SpecialFolder folder)
        {
            string folderPath = Environment.GetFolderPath(folder);
            return folderPath != "" && path.StartsWith(folderPath + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Browsers mark a downloaded file with a hidden stream called Zone.Identifier.</summary>
        private static bool HasDownloadMark(string path)
        {
            const int fileNotFound = 2;
            // .NET Framework refuses a colon inside a path, so this asks Windows directly.
            using (SafeFileHandle handle = CreateFile(
                path + ":Zone.Identifier", GenericRead, FileShare.ReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
            {
                if (!handle.IsInvalid) { return true; }
                int error = Marshal.GetLastWin32Error();
                if (error == fileNotFound) { return false; }
                throw new System.ComponentModel.Win32Exception(error);
            }
        }

        private static bool IsElevated()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static string GetWindowsBuild()
        {
            const string key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            return Registry.GetValue(key, "CurrentBuild", "Unknown") + "." + Registry.GetValue(key, "UBR", "0");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string name, uint access, FileShare share, IntPtr security, uint creation, uint flags, IntPtr template);
    }

    /// <summary>The window. It uses the Windows system colors, so high contrast works too.</summary>
    internal static class ResultWindow
    {
        public static Window Create(IEnumerable<KeyValuePair<string, string>> facts)
        {
            var content = new StackPanel { Margin = new Thickness(24) };
            content.Children.Add(CreateText("\u2714 This unsigned app runs", 28, new Thickness(0, 0, 0, 8)));
            content.Children.Add(CreateText(
                "Windows let it start on this computer, from this place.", 14, new Thickness(0, 0, 0, 16)));
            foreach (KeyValuePair<string, string> fact in facts) { content.Children.Add(CreateRow(fact)); }
            content.Children.Add(CreateText(
                "This test changes nothing. The window shows no user, computer or folder names.",
                12, new Thickness(0, 16, 0, 16)));

            var closeButton = new Button
            {
                Content = "_Close",
                MinWidth = 96,
                MinHeight = 32,
                HorizontalAlignment = HorizontalAlignment.Right,
                IsDefault = true,
                IsCancel = true
            };
            var window = new Window
            {
                Title = "Unsigned app test",
                Width = 560,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.CanMinimize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                Background = SystemColors.WindowBrush,
                Foreground = SystemColors.WindowTextBrush
            };
            closeButton.Click += delegate { window.Close(); };
            content.Children.Add(closeButton);
            window.Content = content;
            window.Loaded += delegate { closeButton.Focus(); };
            return window;
        }

        private static Grid CreateRow(KeyValuePair<string, string> fact)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(CreateText(fact.Key, 14, new Thickness(0)));
            TextBlock value = CreateText(fact.Value, 14, new Thickness(0));
            value.FontWeight = FontWeights.SemiBold;
            AutomationProperties.SetAutomationId(value, fact.Key);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            return row;
        }

        private static TextBlock CreateText(string text, double size, Thickness margin)
        {
            return new TextBlock { Text = text, FontSize = size, Margin = margin, TextWrapping = TextWrapping.Wrap };
        }
    }
}
