using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Packaging.TestPlugin
{
    /// <summary>What it does is in the action. It has no library, so that a test only has to copy one file.</summary>
    internal static class Program
    {
        private const string Done = "{\"type\":\"done\",\"heading\":\"Finished\"}";

        private static int Main(string[] arguments)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (arguments.Length > 0)
            {
                // Started by the action tree. The test checks that it is ended too.
                Thread.Sleep(Timeout.Infinite);
            }
            string question = Console.In.ReadToEnd();
            string action = Find(question, "action");
            switch (action)
            {
                case "echo": return Say("{\"type\":\"done\",\"heading\":\"Echo\",\"text\":\""
                    + Convert.ToBase64String(Encoding.UTF8.GetBytes(question)) + "\"}");
                case "form": return ShowForm(question);
                case "save": return Save(question, Find(question, "id"));
                case "supply": return Supply(question, "\"installed\":0,\"failed\":null", Find(question, "name"));
                case "supplyMore": return Supply(question, "\"installed\":7", Find(question, "name"));
                case "supplyPc": return Supply(question, "\"computer\":\"PC-1\"", Find(question, "name"));
                case "supplyOther": return Supply(question, "\"installed\":1", "Sample.Other");
                case "table": return Say("{\"type\":\"page\",\"title\":\"Shown\",\"table\":{\"columns\":[{\"key\":"
                    + "\"app\",\"title\":\"App\"}],\"rows\":[{\"cells\":{\"app\":\"Only this\"}}]}}");
                case "choose": return Say("{\"type\":\"done\",\"heading\":\"Chosen\",\"choices\":{\"app/one\":\"ignore\","
                    + "\"app/two\":\"" + Find(question, "app/one") + "\",\"old\":\"\"}}");
                case "saveOther": return Save(question, "9.9.9-b9");
                case "noise":
                    Console.WriteLine("Some program says hello");
                    Console.Error.WriteLine("A warning");
                    Console.Error.WriteLine("Warning: nobody asked");
                    Console.Error.WriteLine("error: it broke");
                    Console.Error.WriteLine("Sent with --token SAMPLE");
                    Console.WriteLine("{\"type\":\"progress\",\"text\":\"Halfway \u00e9\"}");
                    return Say(Done);
                case "look": return Say("{\"type\":\"done\",\"result\":\"warning\",\"heading\":\"Almost\"}");
                case "fail": return Say("{\"type\":\"done\",\"result\":\"error\",\"heading\":\"Failed\"}");
                case "partly": return Say("{\"type\":\"done\",\"result\":\"warning\",\"heading\":\"Almost\","
                    + "\"partly\":true}");
                case "crash": throw new InvalidOperationException("Broken on purpose");
                case "silent": return 3;
                case "wrong": return Say("{\"type\":\"done\",\"heading\":\"x\",\"unknown\":1}");
                case "flood":
                    while (true) { Console.WriteLine(new string('x', 1000)); }
                case "complain":
                    // More than a pipe holds. Whoever starts it has to keep reading.
                    for (int number = 0; number < 1000; number++) { Console.Error.WriteLine(new string('e', 1000)); }
                    return Say(Done);
                case "linger":
                    Say(Done);
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                case "finish":
                case "neverFinish":
                    // The same as PluginStop, by hand, as a plugin in another language would do it.
                    using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset,
                        @"Local\Packager.Stop." + Process.GetCurrentProcess().Id))
                    {
                        Say("{\"type\":\"progress\",\"text\":\"Waiting\"}");
                        stop.WaitOne();
                        Console.Error.WriteLine("Closing the window");
                        if (action == "neverFinish") { Thread.Sleep(Timeout.Infinite); }
                        Thread.Sleep(1000);
                        Console.Error.WriteLine("Closed the window");
                    }
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                case "tree":
                    using (Process child = Process.Start(new ProcessStartInfo
                    {
                        FileName = Assembly.GetExecutingAssembly().Location, Arguments = "wait", UseShellExecute = false
                    }))
                    {
                        Say("{\"type\":\"progress\",\"text\":\"" + child.Id + "\"}");
                    }
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                default: return 4;
            }
        }

        private static int ShowForm(string question)
        {
            string name = Find(question, "owner");
            if (Find(question, "step", @"(\d+)") == "1")
            {
                return Say("{\"type\":\"page\",\"title\":\"Who owns it\",\"button\":\"_Go on\",\"state\":{\"seen\":"
                    + "\"2020-01-01T00:00:00Z\"},\"fields\":[{\"key\":\"owner\",\"title\":\"Owner\",\"required\":true},"
                    + "{\"key\":\"when\",\"title\":\"When\",\"kind\":\"choice\",\"choices\":[\"Now\",\"Later\"]}],"
                    + "\"rows\":[{\"name\":\"Setting\",\"value\":\"" + Find(question, "mode") + "\"}]}");
            }
            return name == "nobody"
                ? Say("{\"type\":\"problems\",\"problems\":{\"owner\":\"That is nobody.\"}}")
                : Say("{\"type\":\"done\",\"result\":\"info\",\"heading\":\"" + name + " " + Find(question, "when")
                    + "\",\"text\":\"" + Find(question, "seen") + "\"}");
        }

        private static int Save(string question, string id)
        {
            string old = Find(question, "ticket");
            return Say("{\"type\":\"done\",\"heading\":\"Had " + old + "\",\"save\":[{\"type\":\""
                + Find(question, "type") + "\",\"name\":\"" + Find(question, "name") + "\",\"id\":\"" + id
                + "\",\"values\":{\"ticket\":\"T-1\"}}]}");
        }

        private static int Supply(string question, string numbers, string name)
        {
            return Say("{\"type\":\"done\",\"heading\":\"Supplied\",\"data\":{\"format\":\"deployment\",\"place\":"
                + "\"Intune\",\"rows\":[{\"package\":\"Applications/" + name + "\",\"externalId\":\"1\","
                + "\"externalName\":\"Sample\"," + numbers + "}]}}");
        }

        /// <summary>The first text with this name, wherever it is.</summary>
        private static string Find(string question, string name, string value = "\"([^\"]*)\"")
        {
            return Regex.Match(question, "\"" + name + "\":" + value).Groups[1].Value;
        }

        private static int Say(string line)
        {
            Console.WriteLine(line);
            Console.Out.Flush();
            return 0;
        }
    }
}
