using System;
using System.Runtime.InteropServices;

namespace Kadraj.Interop
{
    /// <summary>How long a thread has worked. Unlike a clock this stands still while other programs have their turn.</summary>
    static class ThreadTime
    {
        /// <summary>The thread that asks, since it began. Windows counts in steps of about 16 ms.</summary>
        public static TimeSpan Own
        {
            get
            {
                long created, ended, kernel, user;
                return GetThreadTimes(GetCurrentThread(), out created, out ended, out kernel, out user) ? TimeSpan.FromTicks(kernel + user) : TimeSpan.Zero;
            }
        }

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")]
        static extern bool GetThreadTimes(IntPtr thread, out long created, out long ended, out long kernel, out long user);
    }
}
