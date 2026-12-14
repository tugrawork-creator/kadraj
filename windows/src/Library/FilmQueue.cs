using System;
using System.Collections.Generic;
using System.IO;
using Kadraj.App;
using Kadraj.Models;

namespace Kadraj.Library
{
    /// <summary>
    /// Films on their way into the library, one after the other. Goes on when the window of the library is closed. The
    /// thread of the interface.
    /// </summary>
    sealed class FilmQueue
    {
        public static readonly FilmQueue Shared = new FilmQueue();

        /// <summary>So many files of a kind are named in the news; the others are counted.</summary>
        const int MostNamed = 3;

        readonly Queue<string> waiting = new Queue<string>();
        readonly List<string> refused = new List<string>(), remarks = new List<string>();
        Job<ImportedFilm> job;
        Project last;
        int added;

        /// <summary>Something has begun, gone on or ended.</summary>
        public event Action Changed;
        /// <summary>The only film that was asked for is in the library.</summary>
        public event Action<Project> Opened;

        /// <summary>The name of the file that it is about at the moment; null = nothing is done.</summary>
        public string Current { get; private set; }
        /// <summary>Which of how many it is</summary>
        public int Number { get; private set; }
        public int Count { get; private set; }
        /// <summary>How much of the file is copied (0 ... 1); null = nothing is copied (yet)</summary>
        public double? Copied { get { return job != null && job.Stage > 0 ? job.Progress : (double?)null; } }
        /// <summary>What there is to tell about the films of the last time; null = nothing</summary>
        public string NewsTitle { get; private set; }
        public string News { get; private set; }

        public void Add(IEnumerable<string> files)
        {
            if (Current == null)
            {
                Forget();
                Number = Count = added = 0;
                last = null;
            }
            foreach (string file in files)
            {
                waiting.Enqueue(file);
                Count++;
            }
            if (Current == null) Next();
            else Tell();
        }

        /// <summary>The user has read the news.</summary>
        public void Forget()
        {
            NewsTitle = News = null;
            refused.Clear();
            remarks.Clear();
            Tell();
        }

        /// <summary>What is in the library already stays there.</summary>
        public void Cancel()
        {
            if (Current == null) return;
            waiting.Clear();
            job.Cancel();
            job = null;
            Current = null;
            Summarize();
        }

        void Next()
        {
            if (waiting.Count == 0)
            {
                Current = null;
                Summarize();
                if (Count == 1 && added == 1 && Opened != null) Opened(last);
                return;
            }
            string path = waiting.Dequeue(), library = ProjectStore.Shared.Root;
            Number++;
            Current = Path.GetFileName(path);
            job = new Job<ImportedFilm>("Film", (cancel, progress) => FilmImport.Run(path, library, cancel, done => progress(1, done)), Finish,
                // It was finished before it heard of it. The file it came from is still there.
                film => ProjectStore.Remove(ProjectStore.Shared.FolderOf(film.Project), true));
            job.Changed += Tell;
            Tell();
        }

        void Finish(ImportedFilm film, Exception e)
        {
            job = null;
            if (film == null)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                refused.Add("“" + Current + "”: " + UserException.Describe(e, Text.Get("Video kütüphaneye alınamadı.")));
            }
            else
            {
                added++;
                last = film.Project;
                if (film.Note != null) remarks.Add("“" + Current + "”: " + film.Note);
                ProjectStore.Shared.Reload();
            }
            Next();
        }

        void Summarize()
        {
            List<string> lines = new List<string>();
            foreach (List<string> all in new[] { refused, remarks })
            {
                int named = Math.Min(all.Count, MostNamed);
                lines.AddRange(all.GetRange(0, named));
                if (all.Count > named) lines.Add(Text.Format("ve %lld video daha", all.Count - named));
            }
            News = lines.Count == 0 ? null : string.Join("\n", lines);
            NewsTitle = lines.Count == 0 ? null : refused.Count > 1 ? Text.Format("%lld video açılamadı", refused.Count) : refused.Count == 1 ? Text.Get("Video açılamadı") : Text.Get("Video kütüphanede");
            Tell();
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }
    }
}
