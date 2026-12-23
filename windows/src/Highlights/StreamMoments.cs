using System;
using Kadraj.App;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.Highlights
{
    /// <summary>
    /// Looks for the best moments of a stream as soon as it is over, so that its clips are only a click away. It only listens
    /// and looks at the marks and the chat, which is quick. The screen is read when somebody opens the window: that takes
    /// minutes, and whoever has streamed may still be playing. Thread of the interface.
    /// </summary>
    sealed class StreamMoments
    {
        readonly Action<Guid, int> found;
        Project waiting;
        Job<HighlightReport> job;

        /// <param name="found">Which recording, and how many moments there are; 0 = none, or it did not work out</param>
        public StreamMoments(Action<Guid, int> found)
        {
            this.found = found;
        }

        public bool IsRunning { get { return job != null; } }

        public void Look(Project p)
        {
            Stop();
            waiting = p;
            Begin();
        }

        void Begin()
        {
            if (waiting == null || job != null) return;
            Project p = waiting;
            string folder = ProjectStore.Shared.FolderOf(p);
            job = new Job<HighlightReport>("Stream moments", delegate(System.Threading.CancellationToken cancel, Action<int, double> tell)
            {
                return HighlightFinder.Report(RecordingPulse.Of(p, RecordingEvents.Of(p, folder), folder, done => tell(0, done), cancel));
            }, delegate(HighlightReport report, Exception problem)
            {
                job = null;
                waiting = null;
                if (problem != null) CrashLog.Write(problem);
                found(p.Id, report == null ? 0 : report.Moments.Count);
            });
        }

        /// <summary>A recording needs the computer for itself. Afterwards it begins anew.</summary>
        public void Rest(bool on)
        {
            if (!on) Begin();
            else if (job != null)
            {
                job.Cancel();
                job = null;
            }
        }

        /// <summary>Somebody looks at it themself by now, or it is being deleted: its files are closed when this returns.</summary>
        public void Forget(Guid id)
        {
            if (waiting != null && waiting.Id == id) Stop();
        }

        public void Stop()
        {
            waiting = null;
            if (job == null) return;
            job.Cancel();
            job.Wait(5000);
            job = null;
        }
    }
}
