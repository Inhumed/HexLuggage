using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    public class HelpTests
    {
        private static string ReadCode(string folder, string pattern)
        {
            return string.Join("\n", Directory.GetFiles(Path.Combine(SourceFolder.Path, folder), pattern,
                SearchOption.AllDirectories).Where(file => !Regex.IsMatch(file, @"\\(bin|obj)\\"))
                .Select(File.ReadAllText));
        }

        /// <summary>Joins texts that the code breaks over lines, and takes the escapes out.</summary>
        private static string JoinTexts(string code)
        {
            return Regex.Replace(code, "\"\\s*\\+\\s*\"", "").Replace("\\\"", "\"");
        }

        [Fact]
        public void Explains_every_exit_code_of_the_wrapper_and_no_other()
        {
            string[] used = Regex.Matches(ReadCode("Package", "*.ps*1"), @"\b70\d{3}\b").Cast<Match>()
                .Select(match => match.Value).Distinct().OrderBy(code => code).ToArray();
            string[] explained = HelpLibrary.Search("", HelpLibrary.ExitCodes)
                .Select(topic => topic.Title.Split(':')[0]).Where(code => code.StartsWith("70")).ToArray();
            Assert.Equal(used, explained);
        }

        [Fact]
        public void Explains_only_messages_that_the_tool_has()
        {
            string code = JoinTexts(ReadCode("Packaging.Core", "*.cs") + ReadCode("Packaging.Wizard", "*.cs"));
            string[] unknown = HelpLibrary.Search("", HelpLibrary.Messages).Where(topic => topic.Title.Split('\u2026')
                .Any(part => code.IndexOf(part.Trim(), StringComparison.Ordinal) < 0))
                .Select(topic => topic.Title).ToArray();
            Assert.Empty(unknown);
        }

        [Fact]
        public void Explains_every_warning_and_error_of_the_window()
        {
            string code = JoinTexts(ReadCode("Packaging.Wizard", "*.cs"));
            var headings = Regex.Matches(code, @"(ShowError|ShowPageMessage|WizardResult)\("
                + @"(?:ResultState\.(?:Error|Warning),\s*)?(?:[A-Za-z.]+ \+ )?""([^""]+)""").Cast<Match>()
                .Select(match => match.Groups[2].Value.Trim()).Distinct().ToArray();
            Assert.True(headings.Length > 30, "The code is written in another way now");
            string help = string.Join("\n", HelpLibrary.Search("", HelpLibrary.Messages).Select(topic => topic.Title));
            Assert.All(headings, heading => Assert.Contains(heading, help));
        }

        [Fact]
        public void Finds_pages_by_their_words_with_titles_first()
        {
            Assert.StartsWith("70010", HelpLibrary.Search("70010", "")[0].Title);
            Assert.Equal("Dry run", HelpLibrary.Search("run DRY", HelpLibrary.Glossary)[0].Title);
            Assert.Empty(HelpLibrary.Search("zebra", ""));
        }

        [Fact]
        public void Finds_the_page_for_a_message_on_the_screen()
        {
            Assert.Equal("\u2026 can't be prepared for BMC",
                HelpLibrary.FindMessage("Error: Sample.App can't be prepared for BMC").Title);
            Assert.Null(HelpLibrary.FindMessage("Success: Sample.App was built"));
        }

        [Fact]
        public void Explains_the_problems_under_a_field()
        {
            string[] problems =
            {
                EntryChecks.GetInstallProblem("", false),
                EntryChecks.GetNameProblem("App"), EntryChecks.GetNameProblem(""),
                EntryChecks.GetPropertiesProblem("ALLUSERS"), EntryChecks.GetPatternProblem("", true),
                EntryChecks.GetPatternProblem(".*", true), EntryChecks.GetPatternProblem("(", true),
                EntryChecks.GetVersionProblem("beta"), EntryChecks.GetTimeoutProblem("0"),
                PackageOptions.GetProgramsProblem(@"C:\Sample\app.exe")
            };
            Assert.All(problems, problem => Assert.True(HelpLibrary.FindMessage("Error: " + problem) != null, problem));
        }

        [Theory]
        [InlineData("The list")]
        [InlineData("The checklist")]
        [InlineData("Steps")]
        [InlineData("Settings")]
        [InlineData("Intune")]
        [InlineData("BMC")]
        [InlineData("Publish, and go back")]
        [InlineData("Notes, export and import")]
        [InlineData("Use a newer installer")]
        [InlineData("Add to Intake")]
        [InlineData("Hidden values")]
        [InlineData("Plugins")]
        [InlineData("Test it")]
        public void Has_the_pages_that_F1_opens(string title)
        {
            HelpTopic topic = HelpLibrary.FindPage(title);
            Assert.NotEmpty(topic.Lines);
            Assert.DoesNotContain(topic.Lines, line => line.Contains("]("));
        }
    }
}
