using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Packaging.Wizard
{
    /// <summary>
    /// Lets Tab go from left to right. A panel needs the buttons at its right side before what fills the rest, and Tab
    /// would follow that order: first the button, then the field that it belongs to.
    /// </summary>
    internal static class ReadingOrder
    {
        /// <summary>Does it for every row in a part of the window.</summary>
        public static void SetAll(DependencyObject part)
        {
            if (part is DockPanel row) { Set(row); }
            foreach (DependencyObject child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>())
            {
                SetAll(child);
            }
        }

        /// <summary>Does it for one row.</summary>
        public static void Set(DockPanel row)
        {
            UIElement[] parts = row.Children.Cast<UIElement>().ToArray();
            UIElement[] atRight = parts.Where(part => DockPanel.GetDock(part) == Dock.Right).ToArray();
            if (atRight.Length == 0) { return; }
            // The numbers count only inside this row.
            KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Local);
            int place = 0;
            // The first one at the right side is the last one on the screen.
            foreach (UIElement part in parts.Except(atRight).Concat(atRight.Reverse()))
            {
                KeyboardNavigation.SetTabIndex(part, place++);
            }
        }
    }
}
