using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Packaging.Plugins
{
    /// <summary>
    /// Holds a program together with everything it starts, so that all of it ends at once. Windows also ends it when
    /// this tool closes or crashes.
    /// </summary>
    internal sealed class ProcessJob : IDisposable
    {
        private const int Accounting = 1;
        private const int ExtendedLimits = 9;
        private const uint EndWithTheJob = 0x2000;
        private const uint EndedByUs = 1;

        private readonly JobHandle handle;

        public ProcessJob()
        {
            handle = CreateJobObject(IntPtr.Zero, null);
            if (handle.IsInvalid) { throw new Win32Exception(); }
            var limits = new Limits { Flags = EndWithTheJob };
            if (!SetInformationJobObject(handle, ExtendedLimits, ref limits, Marshal.SizeOf(typeof(Limits))))
            {
                var error = new Win32Exception();
                handle.Dispose();
                throw error;
            }
        }

        public void Add(Process process)
        {
            if (!AssignProcessToJobObject(handle, process.Handle)) { throw new Win32Exception(); }
        }

        /// <summary>Ends everything in the job. Does nothing when it already ended.</summary>
        public void End()
        {
            if (!handle.IsClosed) { TerminateJobObject(handle, EndedByUs); }
        }

        /// <summary>
        /// Waits until nothing in the job runs any more. Windows only starts to end the programs in End, and until they
        /// are gone their files are still in use.
        /// </summary>
        /// <returns>False when something still runs after this time, or when Windows doesn't tell.</returns>
        public bool WaitUntilEmpty(int milliseconds)
        {
            Stopwatch waiting = Stopwatch.StartNew();
            while (QueryInformationJobObject(handle, Accounting, out Counts counts, Marshal.SizeOf(typeof(Counts)),
                IntPtr.Zero))
            {
                if (counts.Running == 0) { return true; }
                if (waiting.ElapsedMilliseconds >= milliseconds) { return false; }
                Thread.Sleep(20);
            }
            return false;
        }

        public void Dispose() => handle.Dispose();

        private sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private JobHandle() : base(ownsHandle: true) { }
            protected override bool ReleaseHandle() => CloseHandle(handle);
        }

        /// <summary>JOBOBJECT_BASIC_ACCOUNTING_INFORMATION. Only the number of running programs is used.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Counts
        {
            public long UserTime;
            public long KernelTime;
            public long PeriodUserTime;
            public long PeriodKernelTime;
            public uint PageFaults;
            public uint Total;
            public uint Running;
            public uint EndedByLimit;
        }

        /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION. Only the flags are used.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            public long ProcessTime;
            public long JobTime;
            public uint Flags;
            public UIntPtr SmallestWorkingSet;
            public UIntPtr LargestWorkingSet;
            public uint MostProcesses;
            public UIntPtr Affinity;
            public uint Priority;
            public uint Scheduling;
            public ulong ReadCount;
            public ulong WriteCount;
            public ulong OtherCount;
            public ulong ReadBytes;
            public ulong WriteBytes;
            public ulong OtherBytes;
            public UIntPtr ProcessMemory;
            public UIntPtr JobMemory;
            public UIntPtr PeakProcessMemory;
            public UIntPtr PeakJobMemory;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true,
            EntryPoint = "CreateJobObjectW")]
        private static extern JobHandle CreateJobObject(IntPtr security, string name);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(JobHandle job, int kind, ref Limits limits, int size);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryInformationJobObject(JobHandle job, int kind, out Counts counts, int size,
            IntPtr returnedSize);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(JobHandle job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObject(JobHandle job, uint exitCode);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
