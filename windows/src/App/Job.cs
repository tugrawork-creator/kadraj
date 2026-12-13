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
        static readonly List<Job> running = new List<Job>();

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
                lock (running) running.Remove(this);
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
            lock (running) running.Add(this);
            thread.Start();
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
            Job[] jobs;
            lock (running) jobs = running.ToArray();
            Stopwatch clock = Stopwatch.StartNew();
            foreach (Job j in jobs) j.Wait((int)Math.Max(0, milliseconds - clock.ElapsedMilliseconds));
        }
    }

    sealed class Job<T> : Job where T : class
    {
        readonly Func<CancellationToken, Action<int, double>, T> work;
        readonly Action<T, Exception> done;

        /// <param name="work">On an MTA thread; tells the stage and how much of it is done</param>
        /// <param name="done">The result, or what went wrong. Not called after Cancel.</param>
        public Job(string name, Func<CancellationToken, Action<int, double>, T> work, Action<T, Exception> done) : base(name)
        {
            this.work = work;
            this.done = done;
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
                if (IsOver) return;
                IsOver = true;
                done(result, problem);
            };
        }
    }
}
