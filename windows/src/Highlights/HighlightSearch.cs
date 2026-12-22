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
        Job<HighlightReport> job;
        /// <summary>What listening has found, from the thread of the work</summary>
        volatile HighlightReport heard;

        /// <summary>It has begun, gone on or ended.</summary>
        public event Action Changed;

        /// <summary>Null: nobody knows anything yet.</summary>
        public HighlightReport Found { get; private set; }
        /// <summary>There will be no better list.</summary>
        public bool IsComplete { get; private set; }
        public bool IsRunning { get { return job != null; } }
        /// <summary>How far it has got with what it is doing now: listening, or reading once there is a list (0 ... 1)</summary>
        public double Progress { get { return job != null ? job.Progress : 0; } }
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
            heard = null;
            job = new Job<HighlightReport>("Highlights", Look, Finish);
            job.Changed += delegate
            {
                if (heard != null && Found == null) Found = heard;
                Tell();
            };
            Tell();
        }

        /// <summary>The next start begins anew.</summary>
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
        HighlightReport Look(CancellationToken cancel, Action<int, double> tell)
        {
            string film = Path.Combine(folder, project.Screen.File);
            if (!File.Exists(film)) throw new UserException(Text.Format("Ekran kaydı dosyası (%@) bulunamadı. Proje klasörü taşınmış ya da silinmiş olabilir.", project.Screen.File));
            RecordingPulse pulse = RecordingPulse.Of(project, RecordingEvents.Of(project, folder), folder, done => tell(Listening, done), cancel);
            heard = HighlightFinder.Report(pulse);
            tell(Reading, 0);
            pulse.ReadScreen(film, done => tell(Reading, done), cancel);
            HighlightReport found = HighlightFinder.Report(pulse);
            HighlightNotes.Save(folder, project, found);
            return found;
        }
    }
}
