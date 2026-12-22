using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace Kadraj.App
{
    /// <summary>
    /// A test that stands still says nothing, and the machines of GitHub stop it only when the time of all tests is over. This
    /// says where it stands and ends it, so that the others still run.
    /// </summary>
    sealed class Watchdog : TextWriter
    {
        readonly TextWriter output;
        readonly Thread watched;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly int patience;
        readonly Queue<string> work = new Queue<string>();
        int last = Environment.TickCount, done;

        /// <summary>Watches the thread that calls this. Whatever is written shows that it goes on.</summary>
        /// <param name="patience">Milliseconds without a word</param>
        public Watchdog(TextWriter output, int patience)
        {
            this.output = output;
            this.patience = patience;
            watched = Thread.CurrentThread;
            // What the window does instead: if it always has something to do, nothing less urgent gets its turn.
            dispatcher.Hooks.OperationCompleted += delegate(object sender, DispatcherHookEventArgs e)
            {
                PropertyInfo name = typeof(DispatcherOperation).GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic);
                lock (work)
                {
                    done++;
                    work.Enqueue(e.Operation.Priority + " " + (name == null ? "" : name.GetValue(e.Operation, null)));
                    if (work.Count > 400) work.Dequeue();
                }
            };
            Thread watcher = new Thread(Watch) { IsBackground = true, Name = "Watchdog", Priority = ThreadPriority.AboveNormal };
            watcher.Start();
        }

        public override Encoding Encoding { get { return output.Encoding; } }

        public override void Write(char value)
        {
            last = Environment.TickCount;
            output.Write(value);
        }

        public override void Write(string value)
        {
            last = Environment.TickCount;
            output.Write(value);
        }

        public override void WriteLine(string value)
        {
            last = Environment.TickCount;
            output.WriteLine(value);
        }

        public override void Flush()
        {
            output.Flush();
        }

        void Watch()
        {
            while (unchecked(Environment.TickCount - last) < patience) Thread.Sleep(500);
            output.WriteLine("  HATA   " + patience / 1000 + " saniyedir ses yok, burada duruyor:");
            int before = done;
            Thread.Sleep(1000);
            lock (work)
                output.WriteLine("  son saniyede " + (done - before) + " iş; son işler: " + string.Join(", ", work.GroupBy(w => w).OrderByDescending(g => g.Count()).Take(12).Select(g => g.Key + " ×" + g.Count())));
            output.WriteLine("  bekleyen: " + StateOf(dispatcher));
            before = done;
            dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)delegate { });
            Thread.Sleep(1000);
            output.WriteLine("  dürtünce " + (done - before) + " iş: " + StateOf(dispatcher));
            // Nothing else may happen while the thread is held: it could have the lock that is needed for it.
            StackTrace[] seen = new StackTrace[3];
            for (int i = 0; i < seen.Length; i++, Thread.Sleep(300)) seen[i] = StackOf(watched);
            foreach (StackTrace s in seen) output.WriteLine(s == null ? "  (yeri okunamadı)" : s.ToString());
            output.Flush();
            Process.GetCurrentProcess().Kill();
        }

        /// <summary>What the thread waits for. Times in milliseconds from now, negative ones are over.</summary>
        static string StateOf(Dispatcher d)
        {
            Func<object, string, object> of = delegate(object at, string name)
            {
                FieldInfo field = at == null ? null : at.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                return field == null ? null : field.GetValue(at);
            };
            try
            {
                int now = Environment.TickCount;
                List<string> words = new List<string>();
                foreach (string name in new[] { "_postedProcessingType", "_isWin32TimerSet", "_dueTimeFound", "_disableProcessingCount", "_frameDepth", "_isTSFMessagePumpEnabled", "_hasRequestProcessingFailed" }) words.Add(name + "=" + of(d, name));
                words.Add("_dueTimeInTicks=" + unchecked(Convert.ToInt32(of(d, "_dueTimeInTicks") ?? 0) - now));
                object queue = of(d, "_queue"), timers = of(d, "_timers");
                words.Add("queue=" + (queue == null ? null : queue.GetType().GetProperty("MaxPriority").GetValue(queue, null)));
                if (timers != null)
                    foreach (object timer in ((System.Collections.IEnumerable)timers).Cast<object>().ToArray())
                    {
                        Delegate tick = of(timer, "Tick") as Delegate;
                        words.Add("timer " + unchecked(Convert.ToInt32(of(timer, "_dueTimeInTicks") ?? 0) - now) + " " + of(timer, "_priority") + " " + (tick == null ? "?" : tick.Method.DeclaringType.Name + "." + tick.Method.Name));
                    }
                return string.Join(", ", words);
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

#pragma warning disable 618
        static StackTrace StackOf(Thread thread)
        {
            thread.Suspend();
            try
            {
                return new StackTrace(thread, false);
            }
            catch (ThreadStateException) { return null; }
            finally
            {
                thread.Resume();
            }
        }
#pragma warning restore 618
    }
}
