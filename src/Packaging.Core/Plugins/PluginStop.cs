using System;
using System.Diagnostics;
using System.Threading;

namespace Packaging.Plugins
{
    /// <summary>
    /// Lets a plugin finish something before Stop ends it, such as closing a window that belongs to Windows. Ending the
    /// plugin alone would leave that window open. Use it only around that one thing: as long as it exists, Stop waits
    /// for it, at most 5 seconds.
    /// </summary>
    /// <remarks>It is an event of Windows with a name, so a plugin in another language can make it too.</remarks>
    public sealed class PluginStop : IDisposable
    {
        private readonly EventWaitHandle signal;
        private readonly RegisteredWaitHandle waiting;
        // Never disposed, because Stop can come at the same moment. It holds nothing that Windows has to free.
        private readonly CancellationTokenSource source = new CancellationTokenSource();

        public PluginStop()
        {
            signal = new EventWaitHandle(false, EventResetMode.ManualReset, GetName(Process.GetCurrentProcess().Id));
            waiting = ThreadPool.RegisterWaitForSingleObject(signal, delegate { Cancel(); }, null, Timeout.Infinite,
                executeOnlyOnce: true);
        }

        /// <summary>Is cancelled when the person pressed Stop, or the time limit is over.</summary>
        public CancellationToken Token => source.Token;

        /// <summary>Whether Stop was pressed. Look at it once more before you go on.</summary>
        public bool IsAsked => signal.WaitOne(0);

        public void Dispose()
        {
            waiting.Unregister(null);
            signal.Dispose();
        }

        private void Cancel()
        {
            try { source.Cancel(); }
            // From whatever was told to stop. The plugin ends now anyway, but it may not end before it closed the rest.
            catch (AggregateException error) { Console.Error.WriteLine("Warning: While stopping: " + error.Message); }
        }

        private static string GetName(int process) => @"Local\Packager.Stop." + process;

        /// <summary>Asks a plugin to stop. Returns false when it isn't doing anything that it has to finish.</summary>
        internal static bool Ask(int process) => Use(process, signal => signal.Set());

        /// <summary>Whether it is still finishing.</summary>
        internal static bool IsFinishing(int process) => Use(process, signal => { });

        private static bool Use(int process, Action<EventWaitHandle> use)
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(GetName(process), out EventWaitHandle signal)) { return false; }
                using (signal) { use(signal); }
                return true;
            }
            // Made by somebody else. Then there is nothing to wait for.
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
