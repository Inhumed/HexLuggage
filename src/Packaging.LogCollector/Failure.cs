using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.LogCollector
{
    /// <summary>
    /// The same thing that went wrong, in one or many runs: same package, version, action, code and step. Also used for
    /// runs that only have to be tried again later.
    /// </summary>
    internal sealed class Failure
    {
        public const string Worse = "Worse";
        public const string Better = "Better";
        public const string Same = "About the same";
        public const string TooFew = "Too few to tell";

        // For what counts as often enough, see "What the page shows" in the design.
        private const int Window = 7;
        private const int FewestRuns = 20;
        private const int ManyTimes = 3;
        // A share of failures that changes by less is no trend: 5 of 100.
        private const double Step = 0.05;

        private Failure() { }

        public IReadOnlyList<RunResult> Runs { get; private set; }
        public RunResult Newest => Runs[Runs.Count - 1];
        public RunResult First => Runs[0];
        public IReadOnlyList<string> Pcs { get; private set; }
        /// <summary>PCs with this at least three times, or on two days.</summary>
        public int Repeating { get; private set; }
        /// <summary>PCs where the last run of this package and action did not work either.</summary>
        public int Still { get; private set; }
        public string Trend { get; private set; }
        /// <summary>Earlier versions did not have it.</summary>
        public bool CameWithVersion { get; private set; }
        /// <summary>For a PC that has to try again: how many days the longest one has done so.</summary>
        public int WaitingDays { get; private set; }

        /// <summary>Every failure, the ones on most PCs first. Then what only waits.</summary>
        public static IReadOnlyList<Failure> Find(IReadOnlyList<RunResult> results, DateTime now)
        {
            return results.Where(result => !result.IsGood).GroupBy(result => result.Key)
                .Select(group => Create(group.OrderBy(run => run.Time).ToList(), results, now))
                .OrderBy(failure => failure.First.IsWaiting).ThenByDescending(failure => failure.Pcs.Count)
                .ThenByDescending(failure => failure.Runs.Count).ThenBy(failure => failure.First.Key).ToList();
        }

        private static Failure Create(IReadOnlyList<RunResult> runs, IReadOnlyList<RunResult> all, DateTime now)
        {
            RunResult first = runs[0];
            List<RunResult> sameWork = all.Where(result => result.Package == first.Package
                && result.Action == first.Action).ToList();
            List<string> still = runs.Select(run => run.Pc).Distinct().Where(pc => !sameWork.Last(result =>
                result.Pc == pc).IsGood).ToList();
            List<RunResult> earlier = sameWork.Where(result => result.Time < first.Time
                && result.Version != first.Version).ToList();
            return new Failure
            {
                Runs = runs, Pcs = runs.Select(run => run.Pc).Distinct().OrderBy(pc => pc).ToList(),
                Repeating = runs.GroupBy(run => run.Pc).Count(pc => pc.Count() >= ManyTimes
                    || pc.Select(run => run.Time.ToLocalTime().Date).Distinct().Count() > 1),
                Still = still.Count, Trend = GetTrend(runs, sameWork, now),
                // Packages that were built earlier sent no version. Alone, such runs don't show that the app was older.
                CameWithVersion = first.Version.Length > 0 && earlier.Any(result => result.Version.Length > 0)
                    && !earlier.Any(result => result.ExitCode == first.ExitCode),
                WaitingDays = !first.IsWaiting || still.Count == 0 ? 0 : still.Max(pc =>
                    (now - GetWaitStart(sameWork.Where(result => result.Pc == pc).ToList())).Days)
            };
        }

        /// <summary>The first run that had to wait, after the last one that worked.</summary>
        private static DateTime GetWaitStart(IReadOnlyList<RunResult> runs)
        {
            return runs.Reverse().TakeWhile(run => !run.IsGood).Last().Time;
        }

        private static string GetTrend(IEnumerable<RunResult> runs, IReadOnlyList<RunResult> sameWork, DateTime now)
        {
            int Count(IEnumerable<RunResult> list, int fromDays) => list.Count(run => run.Time <= now.AddDays(-fromDays)
                && run.Time > now.AddDays(-fromDays - Window));
            List<RunResult> counted = sameWork.Where(run => !run.IsWaiting).ToList();
            double newRuns = Count(counted, 0);
            double oldRuns = Count(counted, Window);
            if (newRuns == 0 || oldRuns == 0 || newRuns + oldRuns < FewestRuns) { return TooFew; }
            List<RunResult> own = runs.ToList();
            double change = Count(own, 0) / newRuns - Count(own, Window) / oldRuns;
            return change >= Step ? Worse : change <= -Step ? Better : Same;
        }
    }
}
