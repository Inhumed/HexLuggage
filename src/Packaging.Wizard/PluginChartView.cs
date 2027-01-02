using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>Draws the charts of a plugin's page. Each bar has its name and number in words.</summary>
    internal sealed class PluginChartView
    {
        private const double Thickness = 14;
        private const double Longest = 300;
        private const double Highest = 96;
        private const double NameWidth = 260;
        private const double DayWidth = 24;
        // For the name of a month, or for Not known in two lines.
        private const double WideDay = 44;

        private readonly Panel area;
        private readonly Action<string, string> choose;

        /// <param name="area">Where they go.</param>
        /// <param name="choose">Shows only the rows with a tag. Gets the tag and what to call it.</param>
        public PluginChartView(Panel area, Action<string, string> choose)
        {
            this.area = area;
            this.choose = choose;
        }

        public void Show(IReadOnlyList<PluginChart> charts)
        {
            area.Children.Clear();
            area.Visibility = charts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (PluginChart chart in charts)
            {
                var title = new TextBlock
                {
                    Text = chart.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 0)
                };
                area.Children.Add(title);
                if (chart.Text.Length > 0) { DeliveryForm.AddText(area, "Hint", chart.Text); }
                area.Children.Add(chart.Kind == PluginChart.Days ? DrawDays(chart) : DrawBars(chart));
            }
        }

        private Panel DrawBars(PluginChart chart)
        {
            var bars = new StackPanel { Margin = new Thickness(0, 4, 0, 12) };
            foreach (PluginBar bar in chart.All)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(new TextBlock
                {
                    Text = bar.Title, Width = NameWidth, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
                });
                if (bar.Value is int known) { line.Children.Add(DrawBar(Longest * known / chart.Highest, Thickness)); }
                line.Children.Add(new TextBlock
                {
                    Text = bar.Text, Margin = new Thickness(bar.Value == null ? 0 : 8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                bars.Children.Add(Wrap(line, bar, new Thickness(0, 2, 0, 2)));
            }
            return bars;
        }

        private Panel DrawDays(PluginChart chart)
        {
            // It goes on in a second line when the window is narrow or the text large.
            var days = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            // All are as wide as the widest, so that equal steps in time look equal.
            double width = chart.All.Any(bar => bar.Value == null || bar.Title.Length > 2) ? WideDay : DayWidth;
            foreach (PluginBar bar in chart.All)
            {
                var column = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, MinWidth = width };
                // Between days, many zeros would only be noise. A month says 0, because the next one can be Not known.
                column.Children.Add(Center(bar.Value == 0 && width < WideDay ? "" : bar.Text, width));
                if (bar.Value is int known) { column.Children.Add(DrawBar(Thickness, Highest * known / chart.Highest)); }
                column.Children.Add(Center(bar.Title, width));
                days.Children.Add(Wrap(column, bar, new Thickness(2, 0, 2, 0)));
            }
            return days;
        }

        private static TextBlock Center(string text, double width)
        {
            return new TextBlock
            {
                Text = text, FontSize = 12, MaxWidth = Math.Max(width, WideDay), TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        private static Border DrawBar(double width, double height)
        {
            // A line stays for 0, so that the bar is seen to be empty and not missing.
            var bar = new Border { Width = Math.Max(1, width), Height = Math.Max(1, height) };
            bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            return bar;
        }

        private FrameworkElement Wrap(FrameworkElement content, PluginBar bar, Thickness padding)
        {
            string name = bar.Title + ": " + bar.Text;
            if (bar.Tag.Length == 0)
            {
                var frame = new ContentControl { Content = content, Padding = padding, Focusable = false };
                AutomationProperties.SetName(frame, name);
                return frame;
            }
            var button = new Button
            {
                Content = content, Padding = padding, Margin = new Thickness(0, 0, 0, 2), ToolTip = "Show only these",
                BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, MinHeight = 24, MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetName(button, name);
            button.Click += delegate { choose(bar.Tag, bar.Title); };
            return button;
        }
    }
}
