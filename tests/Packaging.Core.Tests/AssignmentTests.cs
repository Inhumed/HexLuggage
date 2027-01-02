using System;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Packaging.Delivery;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The groups that get an app in Intune, as they are written and as the wizard shows them.</summary>
    public class AssignmentTests
    {
        private const string Required = "assignRequired";
        private const string Available = "assignAvailable";

        [Theory]
        [InlineData(Required, "Testers")]
        [InlineData(Required, "Testers=exclude;Servers")]
        [InlineData(Required, "All users=only:Laptops")]
        [InlineData(Required, "Testers=start:2027-01-31 18:00,deadline:2027-01-31 18:01")]
        [InlineData(Required, "Testers=grace:20160,countdown:20160,snooze:0")]
        [InlineData(Available, "Testers=start:2027-01-31 18:00,update:yes")]
        [InlineData("assignUninstall", "Testers=deadline:2027-01-31 18:00,time:utc")]
        public void Takes_what_Intune_takes(string key, string value)
        {
            Assert.Equal("", DeliveryField.Find(key).GetProblem(value));
        }

        [Theory]
        [InlineData(Required, "Testers=other", "Use nothing, exclude, or settings")]
        [InlineData(Required, "Testers;All users=exclude", "can't be left out")]
        [InlineData(Required, "Testers;testers=exclude", "is there twice")]
        [InlineData(Required, "Testers=exclude,notify:none", "Use nothing, exclude, or settings")]
        [InlineData(Required, "Testers=only:Laptops,except:Kiosks", "one filter")]
        [InlineData(Required, "Testers=only:", "only takes the name of a filter")]
        [InlineData(Required, "Testers=notify:some", "notify takes all, restarts or none")]
        [InlineData(Required, "Testers=start:31.01.2027", "start takes a time")]
        [InlineData(Required, "Testers=start:2027-01-31 18:00,deadline:2027-01-31 18:00", "must be later")]
        [InlineData(Required, "Testers=grace:20161", "grace takes minutes from 1 to 20160")]
        [InlineData(Required, "Testers=grace:0", "grace takes minutes from 1 to 20160")]
        [InlineData(Required, "Testers=countdown:5", "need grace")]
        [InlineData(Required, "Testers=grace:60,snooze:61", "can't be longer")]
        [InlineData(Required, "Testers=grace:60,countdown:61", "can't be longer")]
        [InlineData(Required, "Testers=update:yes", "that the app is offered to")]
        [InlineData(Available, "Testers=deadline:2027-01-31 18:00", "has no deadline")]
        public void Says_what_Intune_does_not_take(string key, string value, string expected)
        {
            Assert.Contains(expected, DeliveryField.Find(key).GetProblem(value));
        }

        [Theory]
        [InlineData(Required, "")]
        [InlineData(Required, "Testers;Servers=exclude")]
        [InlineData(Required, "Testers=only:Laptops, big ones,notify:restarts,priority:foreground,"
            + "start:2027-01-30 18:00,deadline:2027-01-31 18:00,time:utc,grace:60,countdown:10,snooze:0")]
        [InlineData(Available, "All users=except:Kiosks,notify:none,start:2027-01-30 18:00,update:yes")]
        public void Shows_and_saves_the_same_settings(string key, string value)
        {
            OnScreen(() =>
            {
                var list = new AssignmentList(DeliveryField.Find(key), value, "Test");
                Assert.Equal(value, list.Read());
                Assert.Equal("", list.GetProblem());
            });
        }

        [Fact]
        public void Adds_and_removes_groups()
        {
            OnScreen(() =>
            {
                var list = new AssignmentList(DeliveryField.Find(Required), "First;Second=notify:none", "Test");
                Press(list.AddButton);
                // An empty row is nothing yet.
                Assert.Equal("First;Second=notify:none", list.Read());
                Find<TextBox>(list, "Test3NameBox").Text = "Third";
                Find<ComboBox>(list, "Test3PriorityCombo").SelectedIndex = 1;
                Press(Find<Button>(list, "Test1RemoveButton"));
                Assert.Equal("Second=notify:none;Third=priority:foreground", list.Read());
                Find<ComboBox>(list, "Test3ModeCombo").SelectedIndex = 1;
                Assert.Equal("Second=notify:none;Third=exclude", list.Read());
                Assert.False(Find<Button>(list, "Test3SettingsButton").IsEnabled);
            });
        }

        [Fact]
        public void Shows_only_the_settings_that_count()
        {
            OnScreen(() =>
            {
                var list = new AssignmentList(DeliveryField.Find(Required), "Testers", "Test");
                var settings = Find<StackPanel>(list, "Test1Settings");
                Assert.Equal(Visibility.Collapsed, settings.Visibility);
                Press(Find<Button>(list, "Test1SettingsButton"));
                Assert.Equal(Visibility.Visible, settings.Visibility);
                Assert.Null(Look<CheckBox>(list, "Test1UpdateCheck"));

                var part = (StackPanel)Find<TextBox>(list, "Test1GraceBox").Parent;
                Assert.Equal(Visibility.Collapsed, part.Visibility);
                Find<CheckBox>(list, "Test1GraceCheck").IsChecked = true;
                Assert.Equal(Visibility.Visible, part.Visibility);
                Assert.Equal("Testers=grace:1440,countdown:15,snooze:240", list.Read());

                var offered = new AssignmentList(DeliveryField.Find(Available), "Testers", "Test");
                Assert.Null(Look<TextBox>(offered, "Test1DeadlineBox"));
                Assert.NotNull(Look<CheckBox>(offered, "Test1UpdateCheck"));
            });
        }

        [Theory]
        [InlineData("60", "countdown:15,snooze:60")]
        [InlineData("10", "countdown:10,snooze:10")]
        [InlineData("", "countdown:15,snooze:240")]
        public void Keeps_the_usual_minutes_within_the_time_before_the_restart(string grace, string expected)
        {
            OnScreen(() =>
            {
                var list = new AssignmentList(DeliveryField.Find(Required), "Testers", "Test");
                Find<CheckBox>(list, "Test1GraceCheck").IsChecked = true;
                TextBox box = Find<TextBox>(list, "Test1GraceBox");
                // As it is typed, one character after the other.
                for (int length = 0; length <= grace.Length; length++) { box.Text = grace.Substring(0, length); }
                Assert.EndsWith(expected, list.Read());
                box.Text = "1440";
                Assert.EndsWith("grace:1440,countdown:15,snooze:240", list.Read());
            });
        }

        [Fact]
        public void Leaves_minutes_that_somebody_entered()
        {
            OnScreen(() =>
            {
                var list = new AssignmentList(DeliveryField.Find(Required), "Testers=grace:600,countdown:30,snooze:0",
                    "Test");
                Find<TextBox>(list, "Test1GraceBox").Text = "20";
                Assert.Equal("Testers=grace:20,countdown:30,snooze:0", list.Read());
                Assert.Contains("can't be longer", DeliveryField.Find(Required).GetProblem(list.Read()));
            });
        }

        [Fact]
        public void Does_not_save_a_row_that_is_not_finished()
        {
            OnScreen(() =>
            {
                var list = new AssignmentList(DeliveryField.Find(Required), "Testers", "Test");
                Find<ComboBox>(list, "Test1FilterCombo").SelectedIndex = 1;
                Assert.Contains("name of the filter for Testers", list.GetProblem());
                Find<TextBox>(list, "Test1FilterBox").Text = "Laptops;Kiosks";
                Assert.Contains("can't have ; or =", list.GetProblem());
                Find<TextBox>(list, "Test1FilterBox").Text = "Laptops";
                Assert.Equal("", list.GetProblem());
                Find<TextBox>(list, "Test1NameBox").Text = "A=B";
                Assert.Contains("can't have ; or =", list.GetProblem());
                Find<TextBox>(list, "Test1NameBox").Text = "";
                Assert.Contains("Enter the name of the group", list.GetProblem());

                // An empty number is a mistake, and not the usual one.
                Find<TextBox>(list, "Test1NameBox").Text = "Testers";
                Find<CheckBox>(list, "Test1GraceCheck").IsChecked = true;
                Find<TextBox>(list, "Test1SnoozeBox").Text = "";
                Assert.Contains("snooze takes minutes", DeliveryField.Find(Required).GetProblem(list.Read()));
            });
        }

        private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        private static T Find<T>(AssignmentList list, string name) where T : FrameworkElement
        {
            T found = Look<T>(list, name);
            Assert.True(found != null, "There is no " + name + ".");
            return found;
        }

        private static T Look<T>(AssignmentList list, string name) where T : FrameworkElement
        {
            return (T)Look(list.View, name);
        }

        internal static FrameworkElement Look(FrameworkElement parent, string name)
        {
            if (parent.Name == name) { return parent; }
            return LogicalTreeHelper.GetChildren(parent).OfType<FrameworkElement>()
                .Select(child => Look(child, name)).FirstOrDefault(found => found != null);
        }

        /// <summary>Controls only work on a thread of their own kind.</summary>
        internal static void OnScreen(Action work)
        {
            ExceptionDispatchInfo problem = null;
            var thread = new Thread(() =>
            {
                try { work(); }
                catch (Exception error) { problem = ExceptionDispatchInfo.Capture(error); }
                // Otherwise WPF tidies up when the program ends. This thread is gone by then, and the program fails.
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            problem?.Throw();
        }
    }
}
