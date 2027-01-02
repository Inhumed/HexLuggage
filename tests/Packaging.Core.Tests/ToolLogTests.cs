using System;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace Packaging.Tests
{
    public class ToolLogTests : TemporaryFolder
    {
        [Fact]
        public void Gives_each_run_in_the_same_second_a_log_of_its_own()
        {
            const int runs = 24;
            var logs = new ToolLog[runs];
            var errors = new Exception[runs];
            using (var start = new Barrier(runs))
            {
                var threads = new Thread[runs];
                for (int index = 0; index < runs; index++)
                {
                    int number = index;
                    threads[number] = new Thread(() =>
                    {
                        start.SignalAndWait();
                        // An exception on this thread would end the test program.
                        errors[number] = Record.Exception(() => logs[number] = new ToolLog(Root, "test", "test"));
                        logs[number]?.Write("Info", "run " + number);
                    });
                    threads[number].Start();
                }
                foreach (Thread thread in threads) { thread.Join(); }
            }
            Assert.All(errors, Assert.Null);
            foreach (ToolLog log in logs) { log.Dispose(); }
            Assert.Equal(runs, logs.Select(log => log.FilePath).Distinct().Count());
            Assert.All(Enumerable.Range(0, runs), number =>
                Assert.EndsWith("run " + number, File.ReadAllLines(logs[number].FilePath).Single()));
        }

        [Fact]
        public void Never_writes_over_a_finished_log()
        {
            for (int run = 0; run < 5; run++) { new ToolLog(Root, "test", "test").Dispose(); }
            Assert.Equal(5, Directory.GetFiles(Root, "Packager-test-*.log").Length);
        }

        [Fact]
        public void Takes_the_next_number_when_the_name_is_taken()
        {
            using (var first = new ToolLog(Root, "test", "test"))
            using (var second = new ToolLog(Root, "test", "test"))
            {
                Assert.NotEqual(first.FilePath, second.FilePath);
                Assert.Equal(2, Directory.GetFiles(Root, "Packager-test-*.log").Length);
            }
        }
    }
}
