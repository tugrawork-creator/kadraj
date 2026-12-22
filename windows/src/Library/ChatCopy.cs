using System;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Claude;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Models;

namespace Kadraj.Library
{
    /// <summary>The video of a recording that is small enough for a chat, and what is known about it.</summary>
    sealed class ChatVideo : Model
    {
        /// <summary>Its name in Exporter.ShareFolder</summary>
        public string File = "";
        public long Bytes;
        public int Width, Height, Fps;
        /// <summary>Of what it was made, see ChatCopy.PrintOf</summary>
        public string Print = "";
    }

    /// <summary>
    /// Makes a recording small enough for a chat like Discord and puts the file on the clipboard, so that it only has to be
    /// pasted there. The clipboard holds one thing, so the last wish counts. Goes on when the window of the library is
    /// closed. The thread of the interface.
    ///
    /// The video lies in the folder of the recording: whoever pastes it needs a file that stays where it is, it goes when
    /// the recording goes, and as long as nothing was changed it is there at once the next time.
    /// </summary>
    sealed class ChatCopy
    {
        static ChatCopy shared;

        /// <summary>Made when somebody asks for it and not a moment earlier, because it opens the library.</summary>
        public static ChatCopy Shared
        {
            get { return shared ?? (shared = new ChatCopy()); }
        }

        /// <summary>Megabytes to choose from</summary>
        public static readonly int[] Limits = { 10, 20, 50, 100 };

        const string NoteName = "chat.json";

        Job<ChatVideo> job;
        /// <summary>Something has begun, gone on or ended.</summary>
        public event Action Changed;

        /// <summary>The recording that it is about, or was the last time</summary>
        public Guid Id { get; private set; }
        public string Name { get; private set; }
        /// <summary>Megabytes</summary>
        public int Limit { get; private set; }
        public bool IsRunning { get { return job != null; } }
        /// <summary>0 ... 1</summary>
        public double Progress { get { return job != null ? job.Progress : 0; } }
        /// <summary>It is finished; null = there is none, or the user knows about it.</summary>
        public ChatVideo Ready { get; private set; }
        /// <summary>Where that is</summary>
        public string Path { get; private set; }
        /// <summary>Otherwise another program held the clipboard.</summary>
        public bool IsCopied { get; private set; }
        /// <summary>Why there is none; null = nothing went wrong, or the user knows about it.</summary>
        public string Problem { get; private set; }

        ChatCopy()
        {
            // The folder of a recording can only go when nothing in it is open.
            ProjectStore.Shared.Deleted += delegate(Project p)
            {
                if (p.Id != Id) return;
                Job running = job;
                Cancel();
                Forget();
                if (running != null) running.Wait(10000);
            };
        }

        /// <param name="limit">Megabytes</param>
        public void Start(Project p, int limit)
        {
            if (job != null && p.Id == Id && limit == Limit) return;
            Cancel();
            Ready = null;
            Problem = Path = null;
            Id = p.Id;
            Name = p.Name;
            Limit = limit;
            string folder = ProjectStore.Shared.FolderOf(p);
            Project small = Json.Copy(p);
            // What a camera or another program has recorded may have fewer pictures, and its project knows. The last export of
            // something else is no reason to show a game with 30.
            small.Export = new ExportSettings { Fps = p.Screen.IsAlone ? p.Export.Fps : 60, SizeLimit = limit };
            job = new Job<ChatVideo>("Chat", (cancel, progress) => Make(small, folder, cancel, done => progress(1, done)), delegate(ChatVideo made, Exception e) { Finish(made, folder, e); });
            job.Changed += Tell;
            Tell();
        }

        public void Cancel()
        {
            if (job == null) return;
            job.Cancel();
            job = null;
            Tell();
        }

        /// <summary>The user knows how it ended.</summary>
        public void Forget()
        {
            Ready = null;
            Problem = null;
            Tell();
        }

        void Finish(ChatVideo made, string folder, Exception e)
        {
            job = null;
            if (made != null)
            {
                Ready = made;
                Path = System.IO.Path.Combine(folder, Exporter.ShareFolder, made.File);
                IsCopied = Ui.CopyFile(Path);
            }
            else
            {
                if (!(e is UserException)) CrashLog.Write(e);
                Problem = UserException.Describe(e, Text.Get("Video hazırlanamadı."));
            }
            Tell();
        }

        /// <summary>Another try, when the clipboard was held by another program.</summary>
        public void CopyAgain()
        {
            if (Ready == null) return;
            IsCopied = Ui.CopyFile(Path);
            Tell();
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }

        // ------------------------------------------------------------------ The video, on the thread of the work

        static ChatVideo Make(Project p, string folder, CancellationToken cancel, Action<double> progress)
        {
            string place = System.IO.Path.Combine(folder, Exporter.ShareFolder), note = System.IO.Path.Combine(place, NoteName), name = FileName(p), print = PrintOf(p, folder);
            ChatVideo made = Load(note);
            if (made != null)
            {
                // The note only says what a file is like, not which one: it may come from somewhere else.
                string old = System.IO.Path.Combine(place, System.IO.Path.GetFileName(made.File));
                if (made.Print == print && made.File == name && File.Exists(old)) return made;
                Remove(old);
                Remove(note);
            }
            Directory.CreateDirectory(place);
            made = new ChatVideo { Print = print };
            string path = Exporter.Run(p, RecordingEvents.Of(p, folder), folder, System.IO.Path.Combine(place, name), progress, cancel, false, delegate(int width, int height, int fps)
            {
                made.Width = width;
                made.Height = height;
                made.Fps = fps;
            });
            made.File = System.IO.Path.GetFileName(path);
            made.Bytes = new FileInfo(path).Length;
            try
            {
                Files.WriteSafely(note, Json.Write(Json.From(made)));
            }
            catch (IOException) { }                     // then it is made anew the next time
            catch (UnauthorizedAccessException) { }
            return made;
        }

        static ChatVideo Load(string note)
        {
            try
            {
                if (File.Exists(note)) return Json.To<ChatVideo>(Json.Parse(File.ReadAllText(note)));
            }
            catch (FormatException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        static void Remove(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException) { }                     // it is just being sent; the new one gets another name
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Another version of Kadraj may draw something differently.</summary>
        static string PrintOf(Project p, string folder)
        {
            string words = System.IO.Path.Combine(folder, Project.TranscriptFileName);
            return Versions.PrintOf(p) + " " + (File.Exists(words) ? File.GetLastWriteTimeUtc(words).Ticks : 0) + " " + UpdateChecker.CurrentVersion;
        }

        /// <summary>Whoever gets the file sees its name. One that Kadraj has made up says so; one of the user stays as it is.</summary>
        static string FileName(Project p)
        {
            DateTime time = p.CreatedAt.Local;
            string minute = time.ToString("d MMM yyyy HH.mm", Text.Culture), second = time.ToString("d MMM yyyy HH.mm.ss", Text.Culture);
            bool isOurs = p.Name == Text.Format("Kayıt %@", minute) || p.Name == Text.Format("Klip %@", second) || p.Name == Text.Format("Tepki %@", second);
            return ExportPanel.FileName(isOurs ? "Kadraj " + p.Name : p.Name) + ".mp4";
        }
    }
}
