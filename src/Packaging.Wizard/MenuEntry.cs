using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Packaging.Wizard
{
    /// <summary>One item of a menu. The same entry can be on the menu bar, on a button and on the right-click menu.</summary>
    internal sealed class MenuEntry
    {
        private RoutedCommand command;

        private MenuEntry(string label)
        {
            Label = label;
        }

        /// <summary>The text, with _ before the letter that chooses it by keyboard.</summary>
        public string Label { get; }
        /// <summary>The name for tests and screen readers. Empty for a line.</summary>
        public string Id { get; private set; } = "";
        public KeyGesture Keys { get; private set; }
        public Action Work { get; private set; }
        public Func<bool> CanWork { get; private set; } = () => true;
        /// <summary>True when the item is the one that is chosen now. Null for an item that is never chosen.</summary>
        public Func<bool> IsChosen { get; set; }
        /// <summary>The items of a submenu, asked again each time it opens. Null for a normal item.</summary>
        public Func<IReadOnlyList<MenuEntry>> Children { get; private set; }
        /// <summary>One of Windows' own commands, such as Copy. It works on the field with the cursor.</summary>
        public RoutedUICommand Standard { get; private set; }

        /// <summary>False for an item that this person doesn't need, such as one for a system that they don't use.</summary>
        public Func<bool> IsShown { get; private set; } = () => true;

        public bool IsLine => Label.Length == 0;

        public static MenuEntry Line() => new MenuEntry("");

        public static MenuEntry Do(string id, string label, Action work, Func<bool> canWork = null,
            Key key = Key.None, ModifierKeys modifiers = ModifierKeys.Control)
        {
            var entry = new MenuEntry(label) { Id = id, Work = work };
            if (canWork != null) { entry.CanWork = canWork; }
            // A function key works alone.
            bool isFunction = key >= Key.F1 && key <= Key.F12;
            if (key != Key.None) { entry.Keys = new KeyGesture(key, isFunction ? ModifierKeys.None : modifiers); }
            return entry;
        }

        /// <summary>Leaves the item out of its menu while this is false.</summary>
        public MenuEntry ShowWhen(Func<bool> isShown)
        {
            IsShown = isShown;
            return this;
        }

        public static MenuEntry Windows(string label, RoutedUICommand standard)
        {
            return new MenuEntry(label) { Id = standard.Name, Standard = standard };
        }

        public static MenuEntry Menu(string id, string label, Func<IReadOnlyList<MenuEntry>> children)
        {
            return new MenuEntry(label) { Id = id, Children = children };
        }

        public static MenuEntry Menu(string id, string label, params MenuEntry[] children)
        {
            return Menu(id, label, () => children);
        }

        /// <summary>Makes the entry's command known to the window, with its keys.</summary>
        public void Register(Window window)
        {
            if (Work == null) { return; }
            command = new RoutedCommand(Id, typeof(MenuEntry));
            window.CommandBindings.Add(new CommandBinding(command, (sender, e) => Work(),
                (sender, e) => e.CanExecute = IsShown() && CanWork()));
            if (Keys != null) { window.InputBindings.Add(new InputBinding(command, Keys)); }
        }

        /// <summary>Lets a button do the same. It is unavailable whenever the menu item is.</summary>
        public void Attach(Button button) => button.Command = command;

        /// <summary>Makes the control. An entry can have several, one for each menu that shows it.</summary>
        public Control CreateControl(Window window)
        {
            if (IsLine) { return new Separator(); }
            var item = new MenuItem { Header = Label };
            AutomationProperties.SetAutomationId(item, Id + "Item");
            if (Standard != null) { item.Command = Standard; }
            else if (Children != null) { FillWhenOpened(item, window); }
            else
            {
                // The right-click menu is a window of its own, so the command has to be told where it belongs.
                item.CommandTarget = window;
                item.Command = command;
                if (Keys != null)
                {
                    item.InputGestureText = Keys.GetDisplayStringForCulture(
                        System.Globalization.CultureInfo.CurrentCulture);
                }
                item.IsChecked = IsChosen != null && IsChosen();
            }
            return item;
        }

        private void FillWhenOpened(MenuItem menu, Window window)
        {
            void Fill()
            {
                menu.Items.Clear();
                foreach (MenuEntry child in Children().Where(child => child.IsShown()))
                {
                    // These come and go, so their command is made when they are shown.
                    if (child.command == null) { child.Register(window); }
                    menu.Items.Add(child.CreateControl(window));
                }
                menu.IsEnabled = menu.Items.Count > 0;
            }
            Fill();
            menu.SubmenuOpened += (sender, e) =>
            {
                // A submenu inside this one tells its parents too.
                if (e.OriginalSource == menu) { Fill(); }
            };
        }
    }
}
