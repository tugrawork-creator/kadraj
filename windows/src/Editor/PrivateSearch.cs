using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.Editor
{
    enum PrivateSearchState { None, Searching, Finished, Failed }

    /// <summary>
    /// Looks for what is private in the recording that is open, while somebody goes on working in the editor. All public members
    /// belong to the thread of the interface.
    /// </summary>
    sealed class PrivateSearch : IDisposable
    {
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        /// <summary>One for each search: the end of one that was stopped says nothing about the next.</summary>
        sealed class Run
        {
            public volatile bool IsStopped;
            public double Share;
            public int IsTold;
        }

        Run run;
        Thread thread;

        /// <summary>The state or the share is another one.</summary>
        public event Action Changed;
        /// <summary>It is over: these places. Before Changed</summary>
        public event Action<List<HiddenPlace>> Found;

        public PrivateSearchState State { get; private set; }
        /// <summary>How far it is, 0 ... 1</summary>
        public double Share { get { return run == null ? 0 : run.Share; } }
        /// <summary>How many places the last search has covered.</summary>
        public int Count { get; set; }
        /// <summary>Why it has failed, in words for the user</summary>
        public string Problem { get; private set; }

        public bool IsSearching { get { return State == PrivateSearchState.Searching; } }

        public void Start(string folder, Project p, RecordingEvents events)
        {
            if (IsSearching) return;
            Run mine = run = new Run();
            string path = Path.Combine(folder, p.Screen.File);
            double duration = p.Duration;
            // On a display that is set to 150 % every letter has half as many points again. What a film shows nobody knows.
            double letters = p.Screen.IsFilm || !(events.CaptureWidth > 0) ? 1 : Maths.Sane(p.Screen.PixelWidth / events.CaptureWidth, 0.5, 8, 1);
            State = PrivateSearchState.Searching;
            Problem = null;
            Count = 0;
            thread = new Thread((ThreadStart)delegate
            {
                List<HiddenPlace> found = null;
                string problem = null;
                try
                {
                    found = FilmSearch.Find(path, duration, letters, NeverShown.Words, delegate(double share)
                    {
                        mine.Share = share;
                        // Thirty times a second and part of the film would only keep the window busy.
                        if (Interlocked.Exchange(ref mine.IsTold, 1) != 0) return;
                        dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
                        {
                            Interlocked.Exchange(ref mine.IsTold, 0);
                            if (mine == run && IsSearching) Tell();
                        });
                    }, () => mine.IsStopped);
                }
                catch (Exception e)
                {
                    if (!(e is UserException)) CrashLog.Write(e);
                    problem = e is UserException ? e.Message : Text.Get("Video baştan sona okunamadı.");
                }
                dispatcher.BeginInvoke((Action)delegate
                {
                    if (mine != run || mine.IsStopped) return;
                    Problem = problem;
                    State = problem != null ? PrivateSearchState.Failed : PrivateSearchState.Finished;
                    if (found != null && Found != null) Found(found);
                    Tell();
                });
            }) { IsBackground = true, Name = "Private search" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            Tell();
        }

        /// <summary>What was found so far is forgotten.</summary>
        public void Stop()
        {
            if (!IsSearching) return;
            run.IsStopped = true;
            State = PrivateSearchState.None;
            Tell();
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }

        /// <summary>Stops, and waits until nobody has the film open any more: it may be about to be deleted.</summary>
        public void Dispose()
        {
            Changed = null;
            Found = null;
            if (run != null) run.IsStopped = true;
            if (thread != null) thread.Join(5000);
        }
    }
}
