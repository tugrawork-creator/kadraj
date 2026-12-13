using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace Kadraj.App
{
    /// <summary>
    /// A piece of work that takes a while, on a thread of its own, and can be cancelled. All members belong to the thread
    /// of the interface.
    /// </summary>
    abstract class Job
    {
        static readonly List<Thread> running = new List<Thread>();

        protected readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly Thread thread;
        int lastStage = -1;
        long lastTime;

        /// <summary>What the work is doing: its own number for it, and how much of that is done (0 ... 1).</summary>
        public int Stage { get; private set; }
        public double Progress { get; private set; }
        /// <summary>It is over, or nobody wants to know any more how it ends.</summary>
        public bool IsOver { get; protected set; }

        /// <summary>Another stage, or some progress</summary>
        public event Action Changed;

        protected Job(string name)
        {
            thread = new Thread((ThreadStart)delegate
            {
                Action report = Work();
                lock (running) running.Remove(thread);
                dispatcher.BeginInvoke(DispatcherPriority.Normal, report);
            });
            thread.Name = name;
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.SetApartmentState(ApartmentState.MTA);
        }

        /// <summary>On the thread of the work; gives back what is to be done with the result on that of the interface.</summary>
        protected abstract Action Work();

        protected void Begin()
        {
            lock (running) running.Add(thread);
            thread.Start();
        }

        /// <summary>
        /// From the thread of a job: something that has to be done although nobody waits for its result. If it takes longer
        /// than this it goes on by itself.
        /// </summary>
        public static void Finish(Action work, int milliseconds)
        {
            Thread helper = null;
            helper = new Thread((ThreadStart)delegate
            {
                try
                {
                    work();
                }
                catch (Exception e)
                {
                    CrashLog.Write(e);
                }
                lock (running) running.Remove(helper);
            });
            helper.Name = "Finish";
            helper.IsBackground = true;
            lock (running) running.Add(helper);
            helper.Start();
            helper.Join(milliseconds);
        }

        /// <summary>From the thread of the work: not more often than anybody could see.</summary>
        protected void Tell(int stage, double progress)
        {
            long now = Stopwatch.GetTimestamp();
            if (stage == lastStage && now - lastTime < Stopwatch.Frequency / 10) return;
            lastTime = now;
            lastStage = stage;
            dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                if (IsOver) return;
                Stage = stage;
                Progress = progress;
                if (Changed != null) Changed();
            });
        }

        /// <summary>It ends by itself soon, but nothing more is heard of it.</summary>
        public void Cancel()
        {
            IsOver = true;
            cancel.Cancel();
        }

        /// <summary>Returns when it has ended, or after this time.</summary>
        public void Wait(int milliseconds)
        {
            if (thread.IsAlive) thread.Join(milliseconds);
        }

        /// <summary>Before the program ends: what was cancelled may still have something to put away.</summary>
        public static void WaitForAll(int milliseconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                // One after the other: a job may leave something to a thread of its own.
                Thread next;
                lock (running) next = running.Count > 0 ? running[0] : null;
                if (next == null || !next.Join((int)Math.Max(0, milliseconds - clock.ElapsedMilliseconds))) return;
                lock (running) running.Remove(next);
            }
        }
    }

    sealed class Job<T> : Job where T : class
    {
        readonly Func<CancellationToken, Action<int, double>, T> work;
        readonly Action<T, Exception> done;
        readonly Action<T> late;

        /// <param name="work">On an MTA thread; tells the stage and how much of it is done</param>
        /// <param name="done">The result, or what went wrong. Not called after Cancel.</param>
        /// <param name="late">The result, if there is one although the job was cancelled; null = nobody wants it</param>
        public Job(string name, Func<CancellationToken, Action<int, double>, T> work, Action<T, Exception> done, Action<T> late = null) : base(name)
        {
            this.work = work;
            this.done = done;
            this.late = late;
            Begin();
        }

        protected override Action Work()
        {
            T result = null;
            Exception problem = null;
            try
            {
                result = work(cancel.Token, Tell);
            }
            catch (Exception e)
            {
                problem = e;
            }
            return delegate
            {
                if (IsOver)
                {
                    if (late != null && result != null) late(result);
                    return;
                }
                IsOver = true;
                done(result, problem);
            };
        }
    }
}
