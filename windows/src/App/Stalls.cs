using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Kadraj.App
{
    /// <summary>Temporary, never merge: writes down what the window waits for whenever it does not answer for a while.</summary>
    static class Stalls
    {
        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        public static void Start()
        {
            string folder = Environment.GetEnvironmentVariable("KADRAJ_STALLS");
            if (string.IsNullOrEmpty(folder)) return;
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            Thread main = Thread.CurrentThread;
            uint id = GetCurrentThreadId();
            string file = Path.Combine(folder, Process.GetCurrentProcess().Id + ".txt");
            Thread t = new Thread(delegate() { Watch(dispatcher, main, id, file); }) { IsBackground = true, Priority = ThreadPriority.Highest };
            t.Start();
        }

        static void Watch(Dispatcher d, Thread main, uint id, string file)
        {
            string command = string.Join(" ", Environment.GetCommandLineArgs().Skip(1));
            while (true)
            {
                int answered = 0;
                Stopwatch clock = Stopwatch.StartNew();
                d.BeginInvoke(DispatcherPriority.Send, (Action)delegate { Interlocked.Exchange(ref answered, 1); });
                while (Volatile.Read(ref answered) == 0 && clock.ElapsedMilliseconds < 900) Thread.Sleep(20);
                if (Volatile.Read(ref answered) == 1) { Thread.Sleep(60); continue; }
                List<string> lines = new List<string>();
                Dictionary<int, double> before = Times();
                long i0, k0, u0, i1, k1, u1;
                GetSystemTimes(out i0, out k0, out u0);
                double cpu = Cpu(id);
                while (Volatile.Read(ref answered) == 0 && lines.Count < 60)
                {
                    StackTrace s = null;
                    try { s = StackOf(main); } catch (Exception) { }
                    lines.Add("  -- " + clock.ElapsedMilliseconds + " ms, " + StateOf(id) + "\r\n" + (s == null ? "(yok)" : string.Join("\r\n", s.ToString().Split('\n').Take(45).Select(l => "    " + l.Trim()))));
                    for (int i = 0; i < 35 && Volatile.Read(ref answered) == 0; i++) Thread.Sleep(20);
                }
                while (Volatile.Read(ref answered) == 0 && clock.ElapsedMilliseconds < 60000) Thread.Sleep(20);
                GetSystemTimes(out i1, out k1, out u1);
                double all = k1 - k0 + u1 - u0;
                Dictionary<int, double> after = Times();
                string busy = string.Join(", ", after.Select(p => new { p.Key, T = p.Value - (before.ContainsKey(p.Key) ? before[p.Key] : 0) }).OrderByDescending(p => p.T).Take(4).Select(p => NameOf(p.Key) + " " + p.T.ToString("0.00")));
                File.AppendAllText(file, "=== " + DateTime.UtcNow.ToString("HH:mm:ss.f") + " " + command + ": " + clock.ElapsedMilliseconds + " ms cevap yok; pencerenin işi " + (Cpu(id) - cpu).ToString("0.00") + " sn, bilgisayar %" + (all <= 0 ? "?" : (100 * (1 - (i1 - i0) / all)).ToString("0")) + " dolu; " + busy + "\r\n" + string.Join("\r\n", lines) + "\r\n");
            }
        }

        static string NameOf(int id)
        {
            try { return Process.GetProcessById(id).ProcessName; } catch (Exception) { return id.ToString(); }
        }

        static Dictionary<int, double> Times()
        {
            Dictionary<int, double> all = new Dictionary<int, double>();
            foreach (Process p in Process.GetProcesses())
                try { all[p.Id] = p.TotalProcessorTime.TotalSeconds; } catch (Exception) { }
            return all;
        }

        static ProcessThread Find(uint id)
        {
            return Process.GetCurrentProcess().Threads.Cast<ProcessThread>().FirstOrDefault(t => t.Id == id);
        }

        static double Cpu(uint id)
        {
            try { return Find(id).TotalProcessorTime.TotalSeconds; } catch (Exception) { return 0; }
        }

        static string StateOf(uint id)
        {
            try
            {
                ProcessThread t = Find(id);
                return t.ThreadState + (t.ThreadState == System.Diagnostics.ThreadState.Wait ? " " + t.WaitReason : "");
            }
            catch (Exception e) { return e.GetType().Name; }
        }

#pragma warning disable 618
        static StackTrace StackOf(Thread thread)
        {
            thread.Suspend();
            try { return new StackTrace(thread, false); }
            finally { thread.Resume(); }
        }
#pragma warning restore 618
    }
}
