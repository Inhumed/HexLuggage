using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class DetectionRuleTests
    {
        [Theory]
        [InlineData(@"%ProgramFiles%\Sample\part.dll", "{'file':'%ProgramFiles%\\\\Sample\\\\part.dll'}")]
        [InlineData(@"C:\Sample\part.dll >= 1.2", "{'file':'C:\\\\Sample\\\\part.dll','minimumVersion':'1.2'}")]
        [InlineData(@"HKLM\SOFTWARE\Sample", "{'registryKey':'HKLM\\\\SOFTWARE\\\\Sample'}")]
        [InlineData(@"HKLM\SOFTWARE\Sample | Version >= 1.2",
            "{'registryKey':'HKLM\\\\SOFTWARE\\\\Sample','valueName':'Version','minimumVersion':'1.2'}")]
        [InlineData(@"HKLM\SOFTWARE\Sample | Edition = Pro one",
            "{'registryKey':'HKLM\\\\SOFTWARE\\\\Sample','valueName':'Edition','equals':'Pro one'}")]
        public void Reads_a_line_and_writes_it_again(string line, string json)
        {
            JObject rule = DetectionRule.Parse(line);
            Assert.Equal(json.Replace('\'', '"'), rule.ToString(Formatting.None));
            Assert.Equal(line, DetectionRule.Write(rule));
        }

        [Theory]
        [InlineData(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Sample")]
        [InlineData(@"hklm\SOFTWARE\Sample\")]
        public void Takes_a_key_as_the_Registry_Editor_copies_it(string line)
        {
            Assert.Equal(@"HKLM\SOFTWARE\Sample", DetectionRule.Write(DetectionRule.Parse(line)));
        }

        [Theory]
        [InlineData(@"%LocalAppData%\Sample\part.dll >= 1.2", "")]
        [InlineData(@"%ProgramFiles%\Sample\part.dll", "")]
        [InlineData(@"HKEY_CURRENT_USER\Software\Sample | Version >= 1.2", "")]
        [InlineData(@"HKLM\SOFTWARE\Sample", "")]
        [InlineData(@"%TEMP%\part.dll", "different for every user")]
        [InlineData(@"C:\Sample\%APPDATA%\part.dll", "start of the path")]
        [InlineData(@"HKCU\", "HKCU")]
        [InlineData(@"HKCR\Sample", "HKCU")]
        public void Takes_the_places_of_the_signed_in_user_for_an_app_of_that_user(string line, string problem)
        {
            string found = DetectionRule.GetProblem(new[] { line }, true);
            if (problem.Length > 0) { Assert.Contains(problem, found); }
            else { Assert.Equal("", found); }
        }

        [Fact]
        public void Names_the_way_out_only_for_a_place_that_it_opens()
        {
            string GetProblem(string line) => DetectionRule.GetProblem(new[] { line });
            Assert.Contains("install as the signed-in user", GetProblem(@"%APPDATA%\Sample\part.dll"));
            Assert.Contains("install as the signed-in user", GetProblem(@"HKCU\Software\Sample"));
            Assert.DoesNotContain("install as the signed-in user", GetProblem(@"%TEMP%\part.dll"));
            Assert.DoesNotContain("install as the signed-in user", GetProblem(@"HKCR\Sample"));
        }

        [Theory]
        [InlineData("part.dll", "full path")]
        [InlineData(@"C:\Sample\a | b", "full path")]
        [InlineData(@"C:\Sample\part.dll >= new", "one to four numbers")]
        [InlineData(@"C:\Sample\part.dll >=", "one to four numbers")]
        [InlineData(@"%APPDATA%\Sample\part.dll", "different for every user")]
        [InlineData(@"HKCU\SOFTWARE\Sample", "belong to one user")]
        [InlineData(@"HKLM\", "belong to one user")]
        [InlineData(@"HKLM\SOFTWARE\Sample >= 1.2", "name of the value")]
        [InlineData(@"HKLM\SOFTWARE\Sample | >= 1.2", "name of the value")]
        [InlineData(@"HKLM\SOFTWARE\Sample | ", "name of the value")]
        public void Says_how_to_fix_a_line(string line, string problem)
        {
            Assert.Contains(problem, DetectionRule.GetProblem(new[] { @"C:\Sample\good.dll", line }));
            Assert.Throws<PackageException>(() => DetectionRule.Parse(line));
        }
    }
}
