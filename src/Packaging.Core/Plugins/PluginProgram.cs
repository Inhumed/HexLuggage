using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Packaging.Plugins
{
    /// <summary>For a plugin that is a C# program: reads one question and writes its answers, each on one line.</summary>
    public static class PluginProgram
    {
        private const int LongestProgress = 200;

        /// <summary>The whole work of the program.</summary>
        /// <param name="answer">Gets the question and a way to show progress, and returns the last answer.</param>
        /// <returns>The exit code: 0 after an answer, also after one about an error, and 2 without any.</returns>
        public static int Run(Func<JObject, Action<string>, JObject> answer)
        {
            const int couldNotAnswer = 2;
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            void Write(JObject line) => output.WriteLine(line.ToString(Formatting.None));

            JObject question;
            try { question = JObject.Parse(Console.In.ReadToEnd()); }
            catch (JsonException error)
            {
                Console.Error.WriteLine("Error: The question could not be read. " + error.Message);
                return couldNotAnswer;
            }
            Write(answer(question, text => Write(new JObject
            {
                ["type"] = "progress",
                ["text"] = text.Length <= LongestProgress ? text : text.Substring(0, LongestProgress - 3) + "..."
            })));
            return 0;
        }
    }
}
