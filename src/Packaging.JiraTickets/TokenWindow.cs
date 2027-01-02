using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using Packaging.Wizard;

namespace Packaging.JiraTickets
{
    /// <summary>Asks for the token, because a page of the tool has no field that hides what is entered.</summary>
    internal sealed class TokenWindow : Window
    {
        private const string TokenPage = "https://id.atlassian.com/manage-profile/security/api-tokens";

        private readonly PasswordBox box = new PasswordBox { MaxLength = 2000 };
        private readonly TextBlock problem;
        private string token;

        public TokenWindow(string email, string host, string theme)
        {
            Resources = LoadStyles();
            foreach (KeyValuePair<string, Brush> brush in ThemeColors.GetBrushes(theme))
            {
                Resources[brush.Key + "Brush"] = brush.Value;
            }
            SetResourceReference(BackgroundProperty, "WindowBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            Title = "Jira token";
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // The wizard is another program, and would hide it.
            Topmost = true;
            problem = MakeText("", "FieldError");
            AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
            Content = MakeContent(email, host);
            SourceInitialized += delegate { ThemeColors.SetTitleBar(this, theme); };
            Loaded += delegate
            {
                Activate();
                box.Focus();
            };
        }

        /// <summary>Returns what was entered, or null after Cancel.</summary>
        public string Ask() => ShowDialog() == true ? token : null;

        private static ResourceDictionary LoadStyles()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Wizard.xaml"))
            {
                return ((Window)XamlReader.Load(xaml)).Resources;
            }
        }

        private UIElement MakeContent(string email, string host)
        {
            var panel = new StackPanel { Margin = new Thickness(24) };
            panel.Children.Add(MakeText("Enter your Jira token", "PageTitle"));
            panel.Children.Add(MakeText("For " + email + " at " + host + ". It is used once and kept nowhere.", ""));
            var label = new Label { Content = "_Token", Target = box };
            label.SetResourceReference(StyleProperty, "FieldLabel");
            label.Margin = new Thickness(0, 16, 0, 4);
            panel.Children.Add(label);
            panel.Children.Add(box);
            panel.Children.Add(problem);
            TextBlock hint = MakeText("", "Hint");
            var link = new Hyperlink(new Run("Make a token at Atlassian")) { NavigateUri = new Uri(TokenPage) };
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
            link.RequestNavigate += delegate
            {
                try { Process.Start(TokenPage); }
                catch (Exception error) { ShowProblem("The page didn't open. " + error.Message + " " + TokenPage); }
            };
            hint.Inlines.Add(link);
            hint.Inlines.Add(new Run(". Your password doesn't work here."));
            panel.Children.Add(hint);
            panel.Children.Add(MakeButtons());
            return panel;
        }

        private UIElement MakeButtons()
        {
            var confirm = new Button { Content = "_Use it once", IsDefault = true };
            confirm.SetResourceReference(StyleProperty, "PrimaryButton");
            confirm.Click += delegate { Confirm(); };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 24, 0, 0)
            };
            buttons.Children.Add(confirm);
            buttons.Children.Add(new Button
            {
                Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0)
            });
            return buttons;
        }

        private void Confirm()
        {
            string entered = box.Password.Trim();
            string wrong = GetProblem(entered);
            if (wrong.Length > 0)
            {
                ShowProblem(wrong);
                box.Focus();
                return;
            }
            token = entered;
            DialogResult = true;
        }

        /// <summary>What is wrong with the entry, without repeating any of it. Empty when nothing is.</summary>
        internal static string GetProblem(string entered)
        {
            return entered.Length == 0 ? "Paste your token here."
                : entered.Length < 20 || entered.Any(sign => sign <= ' ' || sign > '~')
                    ? "This is no token. Copy it again, without anything around it." : "";
        }

        private void ShowProblem(string text)
        {
            problem.Text = text;
            problem.Visibility = Visibility.Visible;
        }

        private static TextBlock MakeText(string text, string style)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            if (style.Length > 0) { block.SetResourceReference(StyleProperty, style); }
            return block;
        }
    }
}
