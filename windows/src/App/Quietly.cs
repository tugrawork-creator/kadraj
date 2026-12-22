using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kadraj.App
{
    /// <summary>
    /// Work on all processors at once that lets everything else go first: a game may be running, or a recording. For
    /// calculations that take a part of a second and that nobody has to wait for.
    /// </summary>
    static class Quietly
    {
        /// <summary>Several things side by side. Returns when all of them are done.</summary>
        public static void Together(params Action[] all)
        {
            For(all.Length, 1, i => all[i]());
        }

        /// <param name="atOnce">So many in a row on the same thread: more if each of them is short</param>
        public static void For(int count, int atOnce, Action<int> work)
        {
            Parallel.For(0, (count + atOnce - 1) / atOnce, n =>
            {
                // The threads belong to everybody, so they become again what they were.
                Thread thread = Thread.CurrentThread;
                ThreadPriority before = thread.Priority;
                if (before != ThreadPriority.Lowest) thread.Priority = ThreadPriority.Lowest;
                try
                {
                    for (int i = n * atOnce, end = Math.Min(count, i + atOnce); i < end; i++) work(i);
                }
                finally
                {
                    if (before != ThreadPriority.Lowest) thread.Priority = before;
                }
            });
        }
    }
}
