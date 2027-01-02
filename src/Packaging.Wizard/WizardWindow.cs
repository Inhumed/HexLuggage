using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>Everything that is the same in every wizard: pages, buttons, theme, messages and results.</summary>
    internal abstract class WizardWindow : Window
    {
        private const string Review = "Review";
        private const string Progress = "Progress";
        private const string Result = "Result";
        private const string Settings = "Settings";

        /// <summary>The page that the window goes back to. It is not a step.</summary>
        private string home;
        private readonly List<string> steps = new List<string>();
        private readonly Dictionary<string, string> titles = new Dictionary<string, string>
        {
            [Review] = "Review your choices", [Progress] = "Working", [Result] = "Result", [Settings] = "Settings"
        };
        private readonly Dictionary<string, string> firstControls = new Dictionary<string, string>
        {
            [Settings] = "PackagesBox"
        };
        // Pages beside the steps, with one button that does the work. Each page's name and the text of that button.
        private readonly Dictionary<string, string> actionLabels = new Dictionary<string, string>();
        private readonly Window layout;
        private readonly string[] themes = { "System", "Light", "Dark" };
        private string page = "";
        private string pageBefore = "";
        private string asidePage = "";
        private string pageBeforeAside = "";
        private bool hadMessage;
        // Where the person was on the page before, so that they go on from there.
        private IInputElement focusBefore;
        private IInputElement focusBeforeAside;
        private readonly Dictionary<string, string> fieldProblems = new Dictionary<string, string>();
        private string theme = "System";
        private bool canStop;
        private CancellationTokenSource running;
        private int exitCode;
        private ToolTip openTip;

        protected WizardWindow(ToolLog log, string home, string title, string firstControl)
        {
            Log = log;
            this.home = home;
            titles[home] = title;
            firstControls[home] = firstControl;
            layout = LoadLayout();
            ReadingOrder.SetAll(layout);
            TakeOverLayout();
            RegisterEvents();
        }

        protected ToolLog Log { get; }
        protected string ActionLabel { get; set; } = "_Start";
        protected bool IsBusy => running != null;
        protected string CurrentPage => page;
        protected bool IsHome => page == home;
        /// <summary>The page that the window goes back to now.</summary>
        protected string Home => home;
        protected bool IsStep => steps.Contains(page);
        /// <summary>True for a page beside the steps, with one button that does its work.</summary>
        private bool IsBesideSteps => page == Settings || actionLabels.ContainsKey(page);

        /// <summary>Called once, when the window is on screen. Shows the first page.</summary>
        protected internal abstract Task Start();

        /// <summary>Drops what was entered, just before the home page is shown.</summary>
        protected abstract void EnterHome();

        /// <summary>Checks a step when the person goes on. Returns true when the next page can be shown.</summary>
        protected abstract Task<bool> LeaveStep(string step);

        /// <summary>False for a step that the choices so far make unnecessary. It is skipped.</summary>
        protected virtual bool IsStepUsed(string step) => true;

        /// <summary>Fills a page just before it is shown.</summary>
        protected abstract void EnterStep(string step);

        /// <summary>For a message about the page that was just shown.</summary>
        protected abstract void AfterStepShown(string step);

        /// <summary>Lists every setting for the review page, defaults included.</summary>
        protected abstract IList<Row> GetReview();

        /// <summary>Does the work that was reviewed.</summary>
        protected abstract Task<WizardResult> DoWork();

        /// <summary>Does the work of a page beside the steps.</summary>
        /// <returns>What to show at the end, or null when another page is already on screen.</returns>
        protected abstract Task<WizardResult> DoAction(string name);

        /// <summary>Saves the settings page. Returns the message to show, or null when something is wrong.</summary>
        protected abstract Task<string> SaveSettings();

        protected abstract void SaveTheme(string choice);

        /// <summary>Shows the window, waits until it closes and returns the exit code.</summary>
        public int Run(string startTheme)
        {
            theme = themes.Contains(startTheme) ? startTheme : "System";
            Find<RadioButton>("Theme" + theme).IsChecked = true;
            ShowDialog();
            return exitCode;
        }

        /// <param name="name">The step.</param>
        /// <param name="title">The title at the top.</param>
        /// <param name="firstControl">The control that gets the focus. Of more than one, the first on screen.</param>
        protected void AddStep(string name, string title, string firstControl)
        {
            steps.Add(name);
            titles[name] = title;
            firstControls[name] = firstControl;
        }

        /// <summary>Adds another page that the window can go back to. UseHome chooses between them.</summary>
        protected void AddHome(string name, string title, string firstControl)
        {
            titles[name] = title;
            firstControls[name] = firstControl;
        }

        /// <summary>Goes to one of the pages that the window can go back to, and from now on back to it.</summary>
        protected void UseHome(string name)
        {
            home = name;
            ShowHome();
        }

        /// <summary>Finds a control by the name it has in the XAML.</summary>
        protected T Find<T>(string name) where T : class
        {
            return layout.FindName(name) as T
                ?? throw new InvalidOperationException("The window has no " + typeof(T).Name + " called " + name + ".");
        }

        /// <summary>The problem under a field that is on screen, with the one that has the focus first.</summary>
        protected string FieldProblem => fieldProblems.Where(pair => Find<TextBlock>(pair.Key + "Error").IsVisible)
            .OrderByDescending(pair => Find<Control>(pair.Key + "Box").IsKeyboardFocused)
            .Select(pair => pair.Value).FirstOrDefault() ?? "";

        /// <summary>For the tests, which look at the window without showing it.</summary>
        internal object FindPart(string name) => Find<object>(name);

        protected string GetText(string field) => Find<TextBox>(field + "Box").Text.Trim();

        protected void SetText(string field, string text) => Find<TextBox>(field + "Box").Text = text;

        protected bool IsChecked(string name)
        {
            return Find<System.Windows.Controls.Primitives.ToggleButton>(name).IsChecked == true;
        }

        protected void SetVisible(string name, bool isVisible)
        {
            Find<FrameworkElement>(name).Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        protected void SetHint(string field, string text) => SetOptionalText(field + "Hint", text);

        // ----- Messages -----

        /// <summary>Shows a problem under its field and moves the focus there, or clears it when empty.</summary>
        /// <returns>True when there is no problem.</returns>
        protected bool ShowFieldProblem(string field, string problem)
        {
            var box = Find<Control>(field + "Box");
            string text = problem.Length == 0 ? "" : "Error: " + LongPath.ShortenAll(problem);
            SetOptionalText(field + "Error", text);
            if (problem.Length == 0) { fieldProblems.Remove(field); }
            else { fieldProblems[field] = text; }
            box.SetResourceReference(Control.BorderBrushProperty,
                problem.Length == 0 ? "ControlBorderBrush" : "ErrorBrush");
            // The focus color would hide the red border, so the style checks this tag.
            box.Tag = problem.Length == 0 ? null : "Problem";
            // Screen readers read this along with the field's name.
            AutomationProperties.SetHelpText(box, text);
            if (problem.Length > 0)
            {
                box.Focus();
                // The focus only brings the field into view, and the text is under it.
                UpdateLayout();
                Find<TextBlock>(field + "Error").BringIntoView();
            }
            return problem.Length == 0;
        }

        /// <summary>Shows the bar at the top of the page, for something that isn't about one field.</summary>
        protected void ShowPageMessage(ResultState state, string heading, string text, string code = "")
        {
            text = LongPath.ShortenAll(text);
            DrawIcon("Message", state);
            var headingBlock = Find<TextBlock>("MessageHeading");
            headingBlock.Text = state + ": " + heading;
            headingBlock.SetResourceReference(TextBlock.ForegroundProperty, state + "Brush");
            SetOptionalText("MessageText", text);
            SetOptionalText("MessageCode", ErrorCodes.GetText(state, code));
            var bar = Find<Border>("MessageBar");
            bar.SetResourceReference(Border.BorderBrushProperty, state + "Brush");
            bar.Visibility = Visibility.Visible;
            Log.Write(state.ToString(), string.Join(" ", heading + ".", text, ErrorCodes.GetText(state, code)).Trim());
        }

        /// <summary>Shows an error of the work behind a page, on that page.</summary>
        protected void ShowError(string heading, Exception error)
        {
            Exception cause = error.GetBaseException();
            // Our own message is written for people. What Windows or a parser said below it goes in the log.
            bool isOurs = error is PackageException;
            ShowPageMessage(ResultState.Error, heading, isOurs ? error.Message : cause.Message, ErrorCodes.Get(error));
            if (isOurs && cause != error) { Log.Write("Info", "The cause: " + cause.Message); }
        }

        protected void ShowResult(WizardResult result)
        {
            exitCode = result.ExitCode;
            string text = LongPath.ShortenAll(result.Text);
            string codeText = ErrorCodes.GetText(result.State, result.Code);
            Log.Write(result.State.ToString(), (result.Heading + ". " + text + " " + codeText).Trim());

            DrawIcon("Result", result.State);
            var heading = Find<TextBlock>("ResultHeading");
            heading.Text = result.State + ": " + result.Heading;
            heading.SetResourceReference(TextBlock.ForegroundProperty, result.State + "Brush");
            Find<TextBlock>("ResultText").Text = text;
            SetOptionalText("ResultNextStep", result.NextStep.Length == 0 ? "" : "Next: " + result.NextStep);
            SetOptionalText("ResultCode", codeText);
            SetVisible("AgainButton", result.OffersAnother);
            string logProblem = Log.Problem.Length == 0 ? "" : " (incomplete: " + Log.Problem + ")";
            Find<TextBlock>("ResultLog").Text = "Log: " + Log.FilePath + logProblem;
            Find<Button>("CopyDetailsButton").Content = "Copy _details";
            ShowPage(Result);
        }

        protected void SetOptionalText(string name, string text)
        {
            var block = Find<TextBlock>(name);
            block.Text = text;
            block.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void DrawIcon(string place, ResultState state)
        {
            var shape = Find<System.Windows.Shapes.Path>(place + "Shape");
            var mark = Find<System.Windows.Shapes.Path>(place + "Mark");
            shape.Data = Geometry.Parse(WizardTheme.GetIconShape(state));
            mark.Data = Geometry.Parse(WizardTheme.GetIconMark(state));
            // A resource reference, not a fixed brush, so the icon follows a theme change.
            shape.SetResourceReference(Shape.FillProperty, state + "Brush");
            mark.SetResourceReference(Shape.StrokeProperty, "OnStatusBrush");
        }

        // ----- Pages -----

        protected void ShowHome()
        {
            EnterHome();
            ShowPage(home);
        }

        /// <summary>Called when another page is shown, to change what is around it.</summary>
        protected virtual void AfterPageShown() { }

        protected void ShowSettings() => ShowSettings(firstControls[Settings]);

        /// <param name="focusOn">The control that gets the focus.</param>
        protected void ShowSettings(string focusOn)
        {
            if (page == Settings) { return; }
            pageBefore = page.Length == 0 || page == Progress ? home : page;
            focusBefore = FocusManager.GetFocusedElement(this);
            EnterStep(Settings);
            ShowPage(Settings);
            Find<UIElement>(focusOn).Focus();
        }

        /// <summary>Shows a page that only tells something. Leaving it goes back to the page before.</summary>
        /// <param name="name">The page.</param>
        /// <param name="title">The title at the top.</param>
        /// <param name="firstControl">The control that gets the focus.</param>
        protected void ShowAside(string name, string title, string firstControl)
        {
            if (page != name)
            {
                pageBeforeAside = page;
                focusBeforeAside = FocusManager.GetFocusedElement(this);
                hadMessage = Find<Border>("MessageBar").Visibility == Visibility.Visible;
            }
            asidePage = name;
            firstControls[name] = firstControl;
            titles[name] = title;
            actionLabels[name] = "";
            ShowPage(name);
        }

        /// <summary>Shows a page beside the steps. The title and button say what it does.</summary>
        protected void ShowAction(string name, string title, string label)
        {
            pageBefore = home;
            titles[name] = title;
            actionLabels[name] = label;
            ShowPage(name);
        }

        /// <param name="name">The page.</param>
        /// <param name="focusOn">The control that gets the focus. Null for the first one of the page.</param>
        protected void ShowPage(string name, IInputElement focusOn = null)
        {
            // Without this it stays over the next page until the mouse moves.
            if (openTip != null) { openTip.IsOpen = false; }
            foreach (string other in titles.Keys)
            {
                SetVisible(other + "Page", other == name);
            }
            page = name;
            // It lies over the home page, and would catch the clicks.
            SetVisible("ContentScroller", !IsHome);
            SetVisible("MessageBar", false);
            Find<TextBlock>("PageTitleText").Text = titles[name];

            // The other pages aren't steps the person fills in, so they aren't counted.
            UpdateButtons(ShowStepNumber());

            UpdateLayout();
            var scroller = Find<ScrollViewer>("ContentScroller");
            scroller.ScrollToTop();
            // Only a page that is too long needs a stop for the arrow keys.
            scroller.Focusable = scroller.ScrollableHeight > 0;
            // Review and Progress put the focus on the title, so a second Enter can't start or stop the work.
            string focusName = name == Result ? "ResultHeading" : "PageTitleText";
            if (firstControls.ContainsKey(name)) { focusName = GetFirstControl(name); }
            // It may be gone, such as a line of a list that was read again.
            (CanFocus(focusOn) ? focusOn : Find<UIElement>(focusName)).Focus();
            AfterPageShown();
        }

        /// <summary>The first of the page's first controls that is on screen now.</summary>
        private string GetFirstControl(string name)
        {
            string[] choices = firstControls[name].Split(' ');
            return choices.FirstOrDefault(choice => CanFocus(Find<UIElement>(choice))) ?? choices[0];
        }

        private static bool CanFocus(IInputElement control)
        {
            return control is UIElement element && element.IsVisible && element.IsEnabled;
        }

        private List<string> UsedSteps => steps.Where(IsStepUsed).ToList();

        /// <summary>Shows which step this is. Call it again when a choice adds or skips steps.</summary>
        /// <returns>The number, or 0 for a page that is not a step.</returns>
        protected int ShowStepNumber()
        {
            int number = UsedSteps.IndexOf(page) + 1;
            SetOptionalText("StepText", number > 0 ? "Step " + number + " of " + UsedSteps.Count : "");
            return number;
        }

        private void UpdateButtons(int stepNumber)
        {
            var next = Find<Button>("NextButton");
            var cancel = Find<Button>("CancelButton");
            next.Content = page == Review ? ActionLabel : page == Settings ? "_Save"
                : actionLabels.TryGetValue(page, out string label) ? label : "_Next";
            // An action without a label only shows something.
            next.Visibility = stepNumber > 0 || (IsBesideSteps && !"".Equals(next.Content))
                ? Visibility.Visible : Visibility.Collapsed;
            SetVisible("BackButton", stepNumber > 1);
            SetVisible("ButtonBar", !IsHome);
            cancel.IsEnabled = true;
            cancel.Content = page == Progress ? "Stop"
                : page == asidePage ? "Back"
                : page == Result || next.Visibility != Visibility.Visible ? "Back to the _list" : "Cancel";
            Find<Button>("SettingsButton").IsEnabled = page != Progress && !IsBesideSteps;
        }

        private async Task GoForward()
        {
            SetVisible("MessageBar", false);
            if (page == Settings)
            {
                string saved = await SaveSettings();
                if (saved == null) { return; }
                ShowPage(pageBefore, focusBefore);
                ShowPageMessage(ResultState.Success, "Settings saved", saved);
                return;
            }
            if (actionLabels.ContainsKey(page))
            {
                WizardResult result = await DoAction(page);
                if (result != null) { ShowResult(result); }
                return;
            }
            if (page == Review)
            {
                Log.Write("Info", "Confirmed. Work started.");
                ShowResult(await DoWork());
                return;
            }
            string step = page;
            if (!await LeaveStep(step)) { return; }
            ShowStep(UsedSteps[UsedSteps.IndexOf(step) + 1]);
        }

        /// <summary>Fills a step and shows it.</summary>
        protected void ShowStep(string step)
        {
            if (step == Review) { Find<ItemsControl>("ReviewList").ItemsSource = GetReview(); }
            else { EnterStep(step); }
            ShowPage(step);
            AfterStepShown(step);
        }

        protected void AddReviewStep(string intro)
        {
            steps.Add(Review);
            Find<TextBlock>("ReviewIntro").Text = intro;
        }

        // ----- Work in the background -----

        /// <summary>
        /// Shows the progress page while the work runs in the background. The caller shows the next page. The work must
        /// not touch the window.
        /// </summary>
        /// <param name="title">The page's title.</param>
        /// <param name="text">What is being done now.</param>
        /// <param name="allowStop">False when stopping halfway would do harm.</param>
        /// <param name="work">The work itself.</param>
        protected async Task<T> RunInBackground<T>(string title, string text, bool allowStop,
            Func<CancellationToken, T> work)
        {
            running = new CancellationTokenSource();
            CancellationToken stop = running.Token;
            titles[Progress] = title;
            canStop = allowStop;
            ShowPage(Progress);
            Find<ProgressBar>("ProgressMeter").IsIndeterminate = true;
            Find<TextBlock>("ProgressText").Text = text;
            Find<Button>("CancelButton").IsEnabled = allowStop;
            try
            {
                return await Task.Run(() => work(stop));
            }
            finally
            {
                running.Dispose();
                running = null;
                Find<ProgressBar>("ProgressMeter").IsIndeterminate = false;
            }
        }

        /// <summary>Says what the work in the background does now.</summary>
        protected void ShowProgress(string text)
        {
            // Not after it ended, and not over the text that says that it is being stopped.
            if (running?.IsCancellationRequested == false) { Find<TextBlock>("ProgressText").Text = text; }
        }

        /// <summary>The same, for the work itself. That may not touch the window.</summary>
        protected void ShowProgressLater(string text) => Dispatcher.BeginInvoke(new Action(() => ShowProgress(text)));

        private void RequestStop()
        {
            if (!canStop || running == null) { return; }
            running.Cancel();
            Find<TextBlock>("ProgressText").Text = "Stopping after the current item";
            Find<Button>("CancelButton").IsEnabled = false;
        }

        private void CopyDetails()
        {
            string[] names = { "ResultHeading", "ResultText", "ResultNextStep", "ResultCode", "ResultLog" };
            IEnumerable<string> lines = names.Select(name => Find<TextBlock>(name).Text).Where(text => text.Length > 0);
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            Find<Button>("CopyDetailsButton").Content = "Copied";
        }

        // ----- Theme -----

        private void ApplyTheme(string choice)
        {
            theme = choice;
            foreach (KeyValuePair<string, Brush> brush in ThemeColors.GetBrushes(choice))
            {
                Resources[brush.Key + "Brush"] = brush.Value;
            }
            foreach (string name in themes)
            {
                Find<RadioButton>("Theme" + name).IsEnabled = !SystemParameters.HighContrast;
            }
            // There is no title bar until the window is on screen. OnSourceInitialized calls this again.
            ThemeColors.SetTitleBar(this, choice);
        }

        /// <summary>
        /// Windows tells it when somebody turns high contrast or its dark mode on or off. Waits until the rest of the
        /// window knows it too, because its colors come from there.
        /// </summary>
        internal void OnWindowsThemeChanged(object sender, UserPreferenceChangedEventArgs change)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => ApplyTheme(theme)));
        }

        // ----- Setup and events -----

        private static Window LoadLayout()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Wizard.xaml"))
            {
                return (Window)XamlReader.Load(xaml);
            }
        }

        /// <summary>Moves the content and settings of the XAML window into this one.</summary>
        private void TakeOverLayout()
        {
            object content = layout.Content;
            layout.Content = null;
            // Without the names, the letter of a label can't find its field.
            NameScope.SetNameScope(this, NameScope.GetNameScope(layout));
            Resources = layout.Resources;
            Title = layout.Title;
            Width = layout.Width;
            Height = layout.Height;
            MinWidth = layout.MinWidth;
            MinHeight = layout.MinHeight;
            FontFamily = layout.FontFamily;
            FontSize = layout.FontSize;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SetResourceReference(BackgroundProperty, "WindowBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            // At high display scaling the screen can be shorter than the window, which would hide the buttons.
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Content = content;
        }

        private void RegisterEvents()
        {
            // A tooltip lies in a window of its own, so its event never reaches this one.
            EventManager.RegisterClassHandler(typeof(ToolTip), System.Windows.Controls.ToolTip.OpenedEvent,
                new RoutedEventHandler((tip, opened) => openTip = (ToolTip)tip));
            Find<Button>("NextButton").Click += async delegate { await GoForward(); };
            Find<Button>("BackButton").Click += delegate { ShowPage(UsedSteps[UsedSteps.IndexOf(page) - 1]); };
            Find<Button>("CancelButton").Click += delegate { LeavePage(); };
            Find<Button>("SettingsButton").Click += delegate { ShowSettings(); };
            Find<Button>("CopyDetailsButton").Click += delegate { CopyDetails(); };
            Find<Button>("OpenLogButton").Click += delegate
            {
                Process.Start("notepad.exe", "\"" + Log.FilePath + "\"");
            };
            foreach (string name in themes)
            {
                Find<RadioButton>("Theme" + name).Checked += delegate
                {
                    ApplyTheme(name);
                    if (IsLoaded) { SaveTheme(name); }
                };
            }
            // Without this, an error in any handler would close the window without a word.
            Dispatcher.UnhandledException += (sender, failure) =>
            {
                failure.Handled = true;
                if (page == Progress) { ShowHome(); }
                ShowError("Something unexpected went wrong", failure.Exception);
                Log.Write("Error", failure.Exception.ToString());
            };
        }

        /// <summary>Cancel and Esc. They never close the window, because there is always the home page.</summary>
        private void LeavePage()
        {
            if (page == Progress) { RequestStop(); }
            else if (page == asidePage)
            {
                ShowPage(pageBeforeAside, focusBeforeAside);
                SetVisible("MessageBar", hadMessage);
            }
            else if (page == Settings && pageBefore != home) { ShowPage(pageBefore, focusBefore); }
            else if (!IsHome) { ShowHome(); }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyTheme(theme);
            SystemEvents.UserPreferenceChanged += OnWindowsThemeChanged;
        }

        protected override void OnClosed(EventArgs e)
        {
            // It belongs to the whole program, and would keep the closed window.
            SystemEvents.UserPreferenceChanged -= OnWindowsThemeChanged;
            base.OnClosed(e);
        }

        protected override async void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            await Start();
        }

        /// <summary>Picks up a Windows theme change made while the window was in the background.</summary>
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            ApplyTheme(theme);
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            // Stops a held-down Enter from running through the review page and starting the work.
            if (e.IsRepeat && e.Key == Key.Return) { e.Handled = true; }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // Only when nothing else used it: an open menu or list closes with Esc too.
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                LeavePage();
            }
            base.OnKeyDown(e);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (running != null)
            {
                e.Cancel = true;
                RequestStop();
            }
            base.OnClosing(e);
        }
    }
}
