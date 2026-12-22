using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Kadraj.Interop
{
    /// <summary>
    /// Runs this program once more, with the same arguments, on a desktop of its own. What opens there nobody sees, and it cannot
    /// take the keyboard away from the program that somebody is working with.
    /// </summary>
    static class Apart
    {
        const uint everything = 0x10000000, endless = 0xFFFFFFFF, suspended = 4, endsWithTheJob = 0x2000;
        const int usesHandles = 0x100, extendedLimits = 9;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StartupInfo
        {
            public int Size;
            public string Reserved, Desktop, Title;
            public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
            public short Show, ReservedSize;
            public IntPtr ReservedData, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInformation
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JobLimits
        {
            public long TimeOfProcess, TimeOfJob;
            public uint Flags;
            public UIntPtr LeastMemory, MostMemory;
            public uint Processes;
            public UIntPtr Processors;
            public uint Priority, Scheduling;
            public ulong Reads, Writes, Others, BytesRead, BytesWritten, OtherBytes;
            public UIntPtr MemoryOfProcess, MemoryOfJob, PeakOfProcess, PeakOfJob;
        }

        [DllImport("user32.dll", EntryPoint = "CreateDesktopW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcess(string program, StringBuilder line, IntPtr process, IntPtr thread, bool inherits, uint flags, IntPtr environment, string folder, ref StartupInfo start,
            out ProcessInformation created);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern IntPtr GetStdHandle(int which);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool GetExitCodeProcess(IntPtr process, out int code);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern uint ResumeThread(IntPtr thread);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr security, string name);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool SetInformationJobObject(IntPtr job, int what, ref JobLimits limits, int size);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        /// <summary>Waits until the other one has ended.</summary>
        /// <returns>What it came to; null if this Windows gives no other desktop.</returns>
        public static int? Run()
        {
            string name = "Kadraj" + Process.GetCurrentProcess().Id;
            IntPtr desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, everything, IntPtr.Zero);
            if (desktop == IntPtr.Zero) return null;
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            try
            {
                StartupInfo start = new StartupInfo { Desktop = "winsta0\\" + name, Flags = usesHandles, Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
                start.Size = Marshal.SizeOf(typeof(StartupInfo));
                ProcessInformation other;
                if (!CreateProcess(Process.GetCurrentProcess().MainModule.FileName, new StringBuilder(Environment.CommandLine), IntPtr.Zero, IntPtr.Zero, true, suspended, IntPtr.Zero, null, ref start, out other)) return null;
                // Whoever stops this one stops the other one, too.
                Hold(job, endsWithTheJob);
                AssignProcessToJobObject(job, other.Process);
                ResumeThread(other.Thread);
                WaitForSingleObject(other.Process, endless);
                // What it has started itself may go on: Kadraj tidies up behind itself after it has been removed.
                Hold(job, 0);
                int code;
                bool isKnown = GetExitCodeProcess(other.Process, out code);
                CloseHandle(other.Thread);
                CloseHandle(other.Process);
                return isKnown ? code : 1;
            }
            finally
            {
                CloseHandle(job);
                CloseDesktop(desktop);
            }
        }

        static void Hold(IntPtr job, uint flags)
        {
            JobLimits limits = new JobLimits { Flags = flags };
            SetInformationJobObject(job, extendedLimits, ref limits, Marshal.SizeOf(typeof(JobLimits)));
        }
    }
}
