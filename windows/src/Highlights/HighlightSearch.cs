using System;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Highlights
{
    /// <summary>
    /// Looks for the best moments of a recording. First it listens, which takes seconds; then there is a list already. After that
    /// it reads the screen, which takes minutes for a long game, and the list gets better. What was found lies beside the
    /// recording: the next time it is there at once. The thread of the interface.
    /// </summary>
    sealed class HighlightSearch
    {
        const int Listening = 0, Reading = 1;

        readonly Project project;
        readonly string folder;
        Job<HighlightReport> job, last;
        /// <summary>What listening has found, from the thread of the work. It stays true if the search is stopped.</summary>
        volatile HighlightReport heard;
        /// <summary>What the last thread of the work has left when it was stopped while it was reading; null = nothing</summary>
        RecordingPulse unread;
        /// <summary>So much of the screen has been read (0 ... 1).</summary>
        double read;

        /// <summary>It has begun, gone on or ended.</summary>
        public event Action Changed;

        /// <summary>Null: nobody knows anything yet.</summary>
        public HighlightReport Found { get; private set; }
        /// <summary>There will be no better list.</summary>
        public bool IsComplete { get; private set; }
        public bool IsRunning { get { return job != null; } }
        /// <summary>It has listened, and reads the screen now.</summary>
        public bool IsReading { get { return job != null && (job.Stage == Reading || read > 0); } }
        /// <summary>How far it has got with what it is doing now: listening, or reading once there is a list (0 ... 1)</summary>
        public double Progress { get { return IsReading ? read : job != null ? job.Progress : 0; } }
        /// <summary>Why nothing was found out; null = nothing went wrong.</summary>
        public string Problem { get; private set; }

        public HighlightSearch(Project project, string folder)
        {
            this.project = project;
            this.folder = folder;
            Found = HighlightNotes.Load(folder, project);
            IsComplete = Found != null;
        }

        public void Start()
        {
            if (job != null || IsComplete) return;
            Problem = null;
            Job<HighlightReport> former = last, now = null;
            // It may have been stopped when it was as good as ready.
            now = new Job<HighlightReport>("Highlights", (cancel, tell) => Look(former, cancel, tell), Finish, delegate(HighlightReport found) { if (job == null) Finish(found, null); });
            now.Changed += delegate
            {
                if (heard != null && Found == null) Found = heard;
                if (now.Stage == Reading) read = now.Progress;
                Tell();
            };
            job = last = now;
            Tell();
        }

        /// <summary>The next start goes on with reading. Listening begins anew.</summary>
        /// <param name="isClosing">It returns only when the files are closed: then the folder may go.</param>
        public void Stop(bool isClosing = false)
        {
            if (job == null) return;
            job.Cancel();
            if (isClosing) job.Wait(10000);
            job = null;
            Tell();
        }

        void Finish(HighlightReport found, Exception problem)
        {
            job = null;
            read = 0;
            if (found != null)
            {
                Found = found;
                IsComplete = true;
            }
            else
            {
                // What was heard is still worth something.
                if (Found == null) Found = heard;
                if (!(problem is UserException)) CrashLog.Write(problem);
                Problem = UserException.Describe(problem, Text.Get("Beklenmedik bir sorun oluştu"));
            }
            Tell();
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }

        /// <summary>On the thread of the work</summary>
        /// <param name="former">It was stopped, but may still be putting away what it has got; null = this is the first one.</param>
        HighlightReport Look(Job former, CancellationToken cancel, Action<int, double> tell)
        {
            if (former != null)
            {
                former.Wait(10000);
                HighlightReport ready = HighlightNotes.Load(folder, project);
                if (ready != null) return ready;
            }
            string film = Path.Combine(folder, project.Screen.File);
            if (!File.Exists(film)) throw new UserException(Text.Format("Ekran kaydı dosyası (%@) bulunamadı. Proje klasörü taşınmış ya da silinmiş olabilir.", project.Screen.File));
            RecordingPulse pulse = Interlocked.Exchange(ref unread, null);
            if (pulse == null)
            {
                pulse = RecordingPulse.Of(project, RecordingEvents.Of(project, folder), folder, done => tell(Listening, done), cancel);
                heard = HighlightFinder.Report(pulse);
                tell(Reading, 0);
            }
            try
            {
                pulse.ReadScreen(film, done => tell(Reading, done), cancel);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Exchange(ref unread, pulse);
                throw;
            }
            HighlightReport found = HighlightFinder.Report(pulse);
            HighlightNotes.Save(folder, project, found);
            return found;
        }
    }
}
