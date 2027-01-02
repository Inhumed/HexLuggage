using System.IO;
using System.Linq;
using Packaging.Files;
using Xunit;

namespace Packaging.Tests
{
    public class SecretTextTests : TemporaryFolder
    {
        [Theory]
        [InlineData("GET https://example.com/a?sig=SAMPLE&x=1 failed", "GET https://example.com/a?(hidden) failed")]
        [InlineData("https://example.com/back#access_token=SAMPLE", "https://example.com/back#(hidden)")]
        [InlineData("https://sample:SAMPLE@example.com/a", "https://(hidden)@example.com/a")]
        [InlineData("Authorization: Bearer SAMPLESAMPLE", "Authorization: Bearer (hidden)")]
        [InlineData("{\"client_secret\": \"SAM PLE\", \"a\": 1}", "{\"client_secret\": (hidden), \"a\": 1}")]
        [InlineData("setup.exe PASSWORD=SAMPLE /quiet", "setup.exe PASSWORD=(hidden) /quiet")]
        [InlineData("tool --token SAMPLE --yes", "tool --token (hidden) --yes")]
        [InlineData("Got eyJhbGciOiJub25lIn0.SAMPLE.SAMPLE back", "Got (hidden) back")]
        public void Hides_secrets(string text, string expected) => Assert.Equal(expected, SecretText.Hide(text));

        [Theory]
        [InlineData(@"Access to C:\Users\sample\file.csv on TEST-PC is denied (code 0x80070005)")]
        [InlineData("See https://example.com/help for the token that is missing")]
        [InlineData("Basic setup, no password was asked for")]
        public void Leaves_the_rest_alone(string text) => Assert.Equal(text, SecretText.Hide(text));

        [Fact]
        public void Keeps_secrets_out_of_the_log()
        {
            using (var log = new ToolLog(Root, "test", "test"))
            {
                log.Write("Error", "https://example.com/a?sig=SAMPLE");
            }
            string text = FileStore.ReadText(Directory.GetFiles(Root, "*.log").Single());
            Assert.Contains("https://example.com/a?(hidden)", text);
        }
    }
}
