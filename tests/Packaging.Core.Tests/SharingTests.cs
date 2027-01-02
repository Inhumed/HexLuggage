using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Two people with one Packages folder, and choices that go to another one.</summary>
    public class SharingTests : TemporaryFolder
    {
        private const string Name = "Sample.App";
        private const string Type = "Applications";

        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;
        private readonly PackageBuilder builder;
        private readonly PackagePublisher publisher;

        public SharingTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            builder = new PackageBuilder(packages, Wrapper);
            publisher = new PackagePublisher(packages, new PackageChecker(Wrapper));
        }

        private Source Create(string version)
        {
            string file = Path.Combine(Root, "setup-" + version + ".exe");
            File.WriteAllText(file, "installer " + version);
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = Path.GetFileName(file),
                Name = Finding.From("Sample App", "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample", "test"), Architecture = Finding.From("x64", "test"),
                Signature = new Signature { State = SignatureState.Valid, Signer = "Sample" },
                Sha256 = FileStore.GetHash(file)
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        private SavedPackage Build(string version = "1.0", int minutes = 9)
        {
            Source source = Create(version);
            builder.Build(source, PackagePlan.Create(source, new PackageOptions { TimeoutMinutes = minutes }), true);
            return SavedPackage.List(packages).First();
        }

        private SavedPackage Export(SavedPackage saved)
        {
            string file = Path.Combine(Root, "choices.json");
            File.WriteAllText(file, saved.Export());
            return SavedPackage.Import(file);
        }

        [Fact]
        public void Reserves_a_package_for_one_person()
        {
            SavedPackage saved = Build();
            using (PackageLock mine = PackageLock.Edit(packages, Type, Name))
            {
                Assert.True(mine.IsFor(packages, Type, Name));
                Assert.False(mine.IsFor(packages, "Tools", Name));
                string problem = Assert.Throws<PackageException>(() => Build("1.1")).Message;
                Assert.Contains(Environment.UserName + " on " + Environment.MachineName + " is changing", problem);
                Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
                // Others can still look.
                Assert.Equal("1.0", SavedPackage.List(packages).Single().AppVersion);
                Assert.Empty(saved.FindChangedFiles());

                builder.Held = mine;
                Build("1.2");
                publisher.Held = mine;
                publisher.Publish(Type, Name, "");
            }
            builder.Held = null;
            Build("1.3");
            Assert.Empty(Directory.GetFiles(Path.Combine(packages.Path, "Generated"), "*.lock",
                SearchOption.AllDirectories));
        }

        [Fact]
        public void Sees_what_somebody_else_built_in_the_meantime()
        {
            SavedPackage old = Build("1.0", 5);
            Build("1.0", 6);
            Assert.Equal(5, old.ReadOptions().TimeoutMinutes);
            Assert.Equal(6, old.ReadAgain().ReadOptions().TimeoutMinutes);
            publisher.Publish(Type, Name, "");
            Assert.Throws<PackageException>(() => old.ReadAgain());
        }

        [Fact]
        public void Keeps_the_details_beside_the_package()
        {
            Build();
            PackageDetails details = PackageDetails.Read(packages, Type, Name);
            Assert.True(details.IsEmpty);
            details.Address = "https://example.com/download";
            details.LatestVersion = "1.1";
            details.Save(packages, Type, Name);
            // Not by building again, and not by publishing.
            Build("1.1");
            publisher.Publish(Type, Name, "");
            Build("1.2");
            Assert.All(SavedPackage.List(packages), saved => Assert.Equal("1.1", saved.Details.LatestVersion));
            Assert.Equal(2, SavedPackage.List(packages).Count);

            details.Note = "Saved again, but it moved";
            details.Save(packages, Type, Name);
            PackageDetails first = PackageDetails.Read(packages, Type, Name);
            PackageDetails second = PackageDetails.Read(packages, Type, Name);
            first.Save(packages, Type, Name);
            first.Note = "Mine";
            first.Save(packages, Type, Name);
            Assert.Throws<PackageException>(() => second.Save(packages, Type, Name));

            File.WriteAllText(Path.Combine(packages.GetBuilt(Type, Name), PackageDetails.FileName), "damaged");
            Assert.All(SavedPackage.List(packages), saved => Assert.NotEmpty(saved.Details.Problem));
            Assert.All(SavedPackage.List(packages), saved => Assert.Empty(saved.Problem));
        }

        [Fact]
        public void Changes_nothing_when_the_reservation_was_lost()
        {
            Build();
            PackageLock mine = PackageLock.Edit(packages, Type, Name);
            Assert.True(mine.IsHeld);
            // As after a cut connection, when Windows gives the lock to the next one who asks.
            mine.Dispose();
            Assert.False(mine.IsHeld);
            builder.Held = publisher.Held = mine;
            Assert.Contains("was cut off", Assert.Throws<PackageException>(() => Build("1.1")).Message);
            Assert.Contains("was cut off", Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""))
                .Message);
            Assert.Equal("1.0", SavedPackage.List(packages).Single().AppVersion);
        }

        [Theory]
        [InlineData(false, "MethodPage", "")]
        [InlineData(true, "FoundPage", "Error: The files of Sample.App are not there any more")]
        public void Says_when_a_colleague_published_what_is_open(bool isPublished, string page, string heading)
        {
            string program = typeof(PackageWindow).Assembly.Location;
            using (Source source = new SourceInspector(new Unpacker()).Inspect(program))
            {
                builder.Build(source, PackagePlan.Create(source, new PackageOptions
                {
                    Name = Name, InstallArguments = "/S", UninstallName = "^Sample App"
                }), true);
            }
            new UserSettings(Root).SetPackagesFolder(packages.Path);
            MenuTests.WithWindow(Root, window =>
            {
                T Get<T>(string name) => (T)window.FindName(name);
                void WaitFor(Func<bool> isDone) => MenuTests.Wait(async () =>
                {
                    for (int attempt = 0; attempt < 200 && !isDone(); attempt++)
                    {
                        await System.Threading.Tasks.Task.Delay(50);
                    }
                    Assert.True(isDone(), "It took too long. " + Get<TextBlock>("MessageHeading").Text);
                });
                bool Shows(string name) => Get<UIElement>(name).Visibility == Visibility.Visible;

                MenuTests.Wait(window.Start);
                var list = Get<ListView>("SavedList");
                WaitFor(() => list.Items.Count > 0);
                list.SelectedIndex = 0;
                MenuTests.ListAll(window.Menus).First(entry => entry.Id == "Open").Work();
                WaitFor(() => Shows("FoundPage"));
                // The reservation is lost with the connection, so the colleague could publish.
                if (isPublished) { Directory.Delete(packages.GetGenerated(Type, Name), true); }
                Get<Button>("NextButton").RaiseEvent(new RoutedEventArgs(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                WaitFor(() => Shows("MethodPage") || Shows("MessageBar"));
                Assert.True(Shows(page));
                Assert.Equal(heading, Shows("MessageBar") ? Get<TextBlock>("MessageHeading").Text : "");
            });
        }

        [Fact]
        public void Keeps_details_from_being_saved_while_they_move_to_Built()
        {
            Build();
            PackageDetails details = PackageDetails.Read(packages, Type, Name);
            details.Note = "First";
            details.Save(packages, Type, Name);
            publisher.BeforeStage = stage =>
            {
                if (stage != "archive") { return; }
                details.Note = "Second";
                Assert.Contains("Try again", Assert.Throws<PackageException>(() =>
                    details.Save(packages, Type, Name)).Message);
            };
            publisher.Publish(Type, Name, "");
            details.Save(packages, Type, Name);
            Assert.Equal("Second", PackageDetails.Read(packages, Type, Name).Note);
            Assert.False(Directory.Exists(packages.GetGenerated(Type, Name)));
        }

        /// <summary>Each of them starts at the same moment, as on several PCs. Returns what went wrong.</summary>
        private static string[] RunTogether(int count, Action<int> work)
        {
            var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
            using (var start = new System.Threading.Barrier(count))
            {
                System.Threading.Thread[] threads = Enumerable.Range(0, count).Select(number =>
                    new System.Threading.Thread(() =>
                    {
                        start.SignalAndWait();
                        try { work(number); }
                        catch (Exception error) { problems.Add(error.GetType().Name + ": " + error.Message); }
                    })).ToArray();
                foreach (System.Threading.Thread thread in threads) { thread.Start(); }
                foreach (System.Threading.Thread thread in threads) { thread.Join(); }
            }
            return problems.ToArray();
        }

        [Fact]
        public void Loses_no_choice_when_several_save_at_the_same_time()
        {
            var choices = new PluginChoices(packages, "Sample.Plugin");
            string[] problems = RunTogether(4, person =>
            {
                for (int number = 0; number < 15; number++)
                {
                    choices.Change(new Dictionary<string, string> { [person + "-" + number] = "yes" });
                }
            });
            Assert.Empty(problems);
            Assert.Equal(60, choices.Read().Count);
            Assert.Equal("Sample.Plugin.json", Path.GetFileName(Assert.Single(Directory.GetFiles(
                Path.Combine(packages.Path, PluginChoices.FolderName)))));
        }

        [Fact]
        public void Only_one_wins_when_several_save_the_same_details_or_answers()
        {
            Build();
            publisher.Publish(Type, Name, "");
            for (int round = 0; round < 10; round++)
            {
                PackageDetails[] notes = Enumerable.Range(0, 4)
                    .Select(person => PackageDetails.Read(packages, Type, Name)).ToArray();
                string[] problems = RunTogether(4, person =>
                {
                    notes[person].Note = round + "-" + person;
                    notes[person].Save(packages, Type, Name);
                });
                Assert.Equal(3, problems.Length);
                Assert.All(problems, problem => Assert.Contains("Somebody changed these details", problem));

                DeliveryChoices[] answers = Enumerable.Range(0, 4)
                    .Select(person => DeliveryChoices.Read(packages, Type, Name)).ToArray();
                problems = RunTogether(4, person =>
                {
                    answers[person].Set("owner", round + "-" + person);
                    answers[person].Save(packages, Type, Name);
                });
                Assert.Equal(3, problems.Length);
                Assert.All(problems, problem => Assert.Contains("Somebody changed these answers", problem));
            }
            Assert.Empty(Directory.GetFiles(packages.Path, "*.lock", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(packages.Path, "*.new", SearchOption.AllDirectories));
        }

        [Fact]
        public void Only_one_wins_when_several_save_the_same_template()
        {
            SavedPackage saved = Build();
            for (int round = 0; round < 5; round++)
            {
                string name = "Round " + round;
                string[] problems = RunTogether(4, person =>
                    PackageTemplate.From(packages, saved).Save(packages, name, replace: false));
                Assert.Equal(3, problems.Length);
                Assert.All(problems, problem => Assert.Contains("There is already a template", problem));
                Assert.Empty(RunTogether(4, person =>
                    PackageTemplate.From(packages, saved).Save(packages, name, replace: true)));
                Assert.Equal(name, PackageTemplate.Find(packages, name).Name);
            }
        }

        [Fact]
        public void Can_always_read_what_somebody_else_is_saving()
        {
            Build();
            string[] problems = RunTogether(3, person =>
            {
                for (int number = 0; number < 40; number++)
                {
                    if (person == 0)
                    {
                        PackageDetails details = PackageDetails.Read(packages, Type, Name);
                        details.Note = new string('x', 1000 + number);
                        details.Save(packages, Type, Name);
                    }
                    else { Assert.Equal("", SavedPackage.List(packages).Single().Details.Problem); }
                }
            });
            Assert.Empty(problems);
        }

        [Fact]
        public void Saves_after_a_build_where_the_installer_comes_from()
        {
            Build();
            var none = new PackageDetails();
            Assert.Empty(none.KeepSource(packages, Type, Name, "", ""));
            Assert.False(File.Exists(Path.Combine(packages.GetGenerated(Type, Name), PackageDetails.FileName)));
            Assert.Empty(none.KeepSource(packages, Type, Name, "https://example.com/download", "Take the x64 one"));
            PackageDetails saved = PackageDetails.Read(packages, Type, Name);
            Assert.Equal("https://example.com/download", saved.Address);
            Assert.Equal("Take the x64 one", saved.Instructions);

            // Emptied on purpose, while the rest stays.
            saved.Note = "Mine";
            saved.Save(packages, Type, Name);
            Assert.Empty(saved.KeepSource(packages, Type, Name, "", saved.Instructions));
            saved = PackageDetails.Read(packages, Type, Name);
            Assert.Equal(new[] { "", "Take the x64 one", "Mine" },
                new[] { saved.Address, saved.Instructions, saved.Note });
        }

        [Fact]
        public void Gives_a_second_package_all_the_details_of_the_first()
        {
            Build();
            var known = new PackageDetails { Address = "https://example.com/old", Note = "Mine" };
            Assert.Empty(known.KeepSource(packages, Type, Name, known.Address, ""));
            Assert.Equal("Mine", PackageDetails.Read(packages, Type, Name).Note);
            Assert.Equal("https://example.com/old", PackageDetails.Read(packages, Type, Name).Address);
        }

        [Fact]
        public void Keeps_what_somebody_else_saved_during_a_build()
        {
            Build();
            var shown = new PackageDetails();
            new PackageDetails { Address = "https://example.com/theirs" }.Save(packages, Type, Name);
            // Nothing was entered, so there is nothing to say.
            Assert.Empty(shown.KeepSource(packages, Type, Name, "", ""));
            string lost = shown.KeepSource(packages, Type, Name, "https://example.com/mine", "Take the x64 one");
            Assert.Contains("the download address,", lost);
            Assert.DoesNotContain("instructions", lost);
            PackageDetails saved = PackageDetails.Read(packages, Type, Name);
            Assert.Equal("https://example.com/theirs", saved.Address);
            Assert.Equal("Take the x64 one", saved.Instructions);

            string file = Path.Combine(packages.GetGenerated(Type, Name), PackageDetails.FileName);
            File.WriteAllText(file, "damaged");
            Assert.Empty(shown.KeepSource(packages, Type, Name, "", ""));
            Assert.Throws<PackageException>(() => shown.KeepSource(packages, Type, Name, "https://example.com", ""));
            Assert.Equal("damaged", File.ReadAllText(file));
        }

        [Theory]
        [InlineData("https://example.com/download", true, true)]
        [InlineData(@"\\server\share\Sample", false, true)]
        [InlineData("", false, false)]
        public void Shows_where_the_new_installer_comes_from(string address, bool canOpen, bool canCopy)
        {
            MenuTests.WithWindow(Root, window =>
            {
                Visibility See(string part) => ((UIElement)window.FindName(part)).Visibility;
                Visibility If(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;
                foreach (string page in new[] { "Source", "Update" })
                {
                    window.ShowWhereFrom(page, new PackageDetails { Address = address, Instructions = "Take x64" });
                    Assert.Equal(Visibility.Visible, See(page + "FromPanel"));
                    Assert.Equal(If(canOpen), See(page + "FromOpenButton"));
                    Assert.Equal(If(canCopy), See(page + "FromCopyButton"));
                    string text = ((TextBlock)window.FindName(page + "FromText")).Text;
                    Assert.Contains(address.Length > 0 ? address : "No download address", text);
                    Assert.Equal("Take x64", ((TextBlock)window.FindName(page + "FromHelp")).Text);
                    window.ShowWhereFrom(page, null);
                    Assert.Equal(Visibility.Collapsed, See(page + "FromPanel"));
                }
            });
        }

        [Fact]
        public void Takes_the_choices_to_another_packages_folder()
        {
            SavedPackage saved = Build("1.0", 7);
            saved.Details.Address = "https://example.com/download";
            SavedPackage imported = Export(saved);
            Assert.True(imported.IsImported);
            Assert.DoesNotContain(Root, saved.Export());
            Assert.DoesNotContain(Environment.UserName, saved.Export());

            // The same installer is no reason to stop.
            PackageUpdate same = PackageUpdate.Create(imported, Create("1.0"));
            Assert.Empty(same.Questions);
            Assert.Equal(7, same.Options.TimeoutMinutes);
            Assert.Contains("older", Assert.Single(PackageUpdate.Create(imported, Create("0.9")).Questions));

            imported.Details.CopyTo(packages, Type, "Other.App");
            Assert.Equal("https://example.com/download", PackageDetails.Read(packages, Type, "Other.App").Address);
            imported.Details.Address = "https://example.com/other";
            imported.Details.CopyTo(packages, Type, "Other.App");
            Assert.Equal("https://example.com/download", PackageDetails.Read(packages, Type, "Other.App").Address);
        }

        [Fact]
        public void Refuses_a_file_that_does_not_hold_choices()
        {
            JObject good = JObject.Parse(Build().Export());
            void Refuse(Action<JObject> damage)
            {
                var copy = (JObject)good.DeepClone();
                damage(copy);
                string file = Path.Combine(Root, "damaged.json");
                File.WriteAllText(file, copy.ToString());
                Assert.Throws<PackageException>(() => SavedPackage.Import(file));
            }
            Refuse(data => data["name"] = @"..\..\Other");
            Refuse(data => data["type"] = "Elsewhere");
            Refuse(data => data["settings"] = "text");
            Refuse(data => data["settings"]["detection"] = "text");
            Refuse(data => data["settings"]["steps"] = new JArray());
            Refuse(data => data["settings"]["steps"][0]["timeoutMinutes"] = "long");
            Refuse(data => data.RemoveAll());
            Assert.Throws<PackageException>(() => SavedPackage.Import(Path.Combine(Root, "missing.json")));

            string other = Path.Combine(Root, "other.txt");
            File.WriteAllText(other, "Only some text");
            string message = Assert.Throws<PackageException>(() => SavedPackage.Import(other)).Message;
            Assert.Equal("This file doesn't hold the choices of a package. Choose a file that was made with Export "
                + "choices.", message);
        }

        [Theory]
        [InlineData("https://example.com/download", true)]
        [InlineData("http://example.com", true)]
        [InlineData("calc.exe", false)]
        [InlineData("file:///C:/Windows/System32/calc.exe", false)]
        [InlineData("ms-settings:about", false)]
        [InlineData("", false)]
        public void Only_opens_web_pages(string address, bool expected)
        {
            Assert.Equal(expected, PackageDetails.IsWebAddress(address));
        }
    }
}
