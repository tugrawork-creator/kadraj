using System;
using System.Collections.Generic;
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
    sealed class ChatVideo
    {
        /// <summary>Its name in Exporter.ShareFolder</summary>
        public string File = "";
        public long Bytes;
        public int Width, Height, Fps;
        /// <summary>Of what it was made, see ChatCopy.PrintOf</summary>
        public string Print = "";
        /// <summary>When, so that one notices if somebody has put something else in its place</summary>
        public DateTime Written;
    }

    /// <summary>
    /// Makes a recording small enough for a chat like Discord and puts the file on the clipboard, so that it only has to be
    /// pasted there. The clipboard holds one thing, so the last wish counts. Goes on when the window of the library is
    /// closed. The thread of the interface.
    ///
    /// The video lies in the folder of the recording: whoever pastes it needs a file that stays where it is, it goes when
    /// the recording goes, and as long as nothing was changed it is there at once the next time. That folder may come from
    /// somebody else, so nothing in it is believed: what was made is only remembered here, as long as Kadraj runs.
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

        /// <summary>By the folder of the recording</summary>
        readonly Dictionary<string, ChatVideo> known = new Dictionary<string, ChatVideo>(StringComparer.OrdinalIgnoreCase);

        Job<ChatVideo> job;
        /// <summary>Something has begun, gone on or ended.</summary>
        public event Action Changed;
        /// <summary>One has ended, well or not, and whoever listens to Changed knows it by now.</summary>
        public static event Action Ended;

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
        /// <summary>Otherwise "Obstacle" says why.</summary>
        public bool IsCopied { get; private set; }
        /// <summary>
        /// What was on the clipboard stays there: the user has copied it while a clip was being made that nobody has asked for by
        /// hand, or the video is an old one, see IsOld.
        /// </summary>
        public bool WasLeft { get; private set; }
        /// <summary>
        /// The recording was changed while this video of it was being made. It may show what the user has just cut out or covered,
        /// so it does not go to the clipboard.
        /// </summary>
        public bool IsOld { get; private set; }
        public string Obstacle
        {
            get
            {
                return Text.Get(IsOld ? "Bu arada kaydı değiştirdin, eski hâli panoya konmadı. Yenisi için yeniden kopyala."
                    : WasLeft ? "Bu arada başka bir şey kopyaladın, o yüzden panoya dokunulmadı." : "Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene.");
            }
        }
        /// <summary>See Ui.ClipboardNumber: when it began, if it goes to the clipboard by itself. 0: the user wants it there.</summary>
        uint before;
        /// <summary>Of what the one is made that was begun last, see PrintOf</summary>
        string print;
        /// <summary>Why there is none; null = nothing went wrong, or the user knows about it.</summary>
        public string Problem { get; private set; }
        /// <summary>The number of the last wish</summary>
        public int Wish { get; private set; }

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

        /// <summary>
        /// For whoever has to make something before it can start: gives the number of this wish. If there is another one when it
        /// is made, the user wants something else by now.
        /// </summary>
        public int Ask()
        {
            return ++Wish;
        }

        /// <param name="limit">Megabytes</param>
        /// <param name="yields">
        /// Nobody has asked for it by hand, and somebody is playing meanwhile: the game comes first, even if it takes longer, and
        /// so does what the user copies until it is there.
        /// </param>
        public void Start(Project p, int limit, bool yields = false)
        {
            Ask();
            before = yields ? Ui.ClipboardNumber : 0;
            string folder = ProjectStore.Shared.FolderOf(p);
            Project small = Small(p, limit);
            string wanted = PrintOf(small, folder);
            // It is on its way already. The print does not know the name, but whoever gets the file sees it.
            if (job != null && p.Id == Id && limit == Limit && p.Name == Name && wanted == print) return;
            Cancel();
            Ready = null;
            Problem = Path = null;
            Id = p.Id;
            Name = p.Name;
            Limit = limit;
            print = wanted;
            ChatVideo last;
            known.TryGetValue(folder, out last);
            job = new Job<ChatVideo>("Chat", (cancel, progress) => Make(small, folder, wanted, last, yields, cancel, done => progress(1, done)), delegate(ChatVideo made, Exception e) { Finish(made, folder, e); });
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

        /// <summary>How it ended, in words</summary>
        /// <param name="longest">So many letters may the title have. The name is shortened if it is longer.</param>
        public void Describe(out string title, out string text, int longest = int.MaxValue)
        {
            Func<string, string> about = n => Text.Format(Problem != null ? "“%@” hazırlanamadı" : IsCopied ? "“%@” panoda" : "“%@” hazır", n);
            string name = Name;
            int room = longest - about("").Length;
            // An emoji is two letters, half of one is nothing.
            if (name.Length > room) name = name.Substring(0, room - (char.IsHighSurrogate(name[room - 2]) ? 2 : 1)).TrimEnd() + "…";
            title = about(name);
            text = Problem ?? (IsCopied ? Text.Get("Discord'da sohbeti aç, Ctrl+V ile yapıştır.") : Obstacle);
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
                Ready = known[folder] = made;
                Path = System.IO.Path.Combine(folder, Exporter.ShareFolder, made.File);
                IsOld = Newer() != null;
                WasLeft = IsOld || before != 0 && Ui.ClipboardNumber != before;
                IsCopied = !WasLeft && Ui.CopyFile(Path);
            }
            else
            {
                if (!(e is UserException)) CrashLog.Write(e);
                Problem = UserException.Describe(e, Text.Get("Video hazırlanamadı."));
            }
            Tell();
            if (Ended != null) Ended();
        }

        /// <summary>The recording as it is by now, if it was changed since the finished video was begun; otherwise null</summary>
        Project Newer()
        {
            Project now = ProjectStore.Shared.Projects.Find(p => p.Id == Id);
            return now != null && PrintOf(Small(now, Limit), ProjectStore.Shared.FolderOf(now)) != Ready.Print ? now : null;
        }

        /// <summary>
        /// Another try, when the clipboard was held by another program or had something else on it. What was changed since is made
        /// anew.
        /// </summary>
        public void CopyAgain()
        {
            if (Ready == null) return;
            Project now = Newer();
            if (now != null)
            {
                Start(now, Limit);
                return;
            }
            WasLeft = IsOld = false;
            IsCopied = Ui.CopyFile(Path);
            Tell();
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }

        // ------------------------------------------------------------------ The video, on the thread of the work

        /// <param name="print">See PrintOf</param>
        /// <param name="last">The one that was made last; null = none since Kadraj is running</param>
        static ChatVideo Make(Project p, string folder, string print, ChatVideo last, bool yields, CancellationToken cancel, Action<double> progress)
        {
            string place = System.IO.Path.Combine(folder, Exporter.ShareFolder), name = FileName(p);
            if (last != null && last.Print == print && last.File == name && IsAsMade(last, place)) return last;
            Files.CreateFolder(place);
            // One is enough. There may also be one from before Kadraj was started, or half of one from when the power went.
            foreach (string old in Directory.GetFiles(place))
                if (old.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || old.EndsWith(Exporter.Unfinished, StringComparison.OrdinalIgnoreCase)) Remove(old);
            ChatVideo made = new ChatVideo { Print = print };
            string path = Exporter.Run(p, RecordingEvents.Of(p, folder), folder, System.IO.Path.Combine(place, name), progress, cancel, false, delegate(int width, int height, int fps)
            {
                made.Width = width;
                made.Height = height;
                made.Fps = fps;
            }, yields);
            FileInfo file = new FileInfo(path);
            made.File = file.Name;
            made.Bytes = file.Length;
            made.Written = file.LastWriteTimeUtc;
            return made;
        }

        static bool IsAsMade(ChatVideo v, string place)
        {
            FileInfo file = new FileInfo(System.IO.Path.Combine(place, v.File));
            return !Files.IsLink(place) && file.Exists && file.Length == v.Bytes && file.LastWriteTimeUtc == v.Written;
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

        /// <summary>The recording as it is exported for a chat</summary>
        /// <param name="limit">Megabytes</param>
        static Project Small(Project p, int limit)
        {
            Project small = Json.Copy(p);
            // What a camera or another program has recorded may have fewer pictures, and its project knows. The last export of
            // something else is no reason to show a game with 30.
            small.Export = new ExportSettings { Fps = p.Screen.IsAlone ? p.Export.Fps : 60, SizeLimit = limit };
            return small;
        }

        /// <summary>
        /// Tells whether two videos would look the same; their names do not count. What is said counts only if it can be read.
        /// Another version of Kadraj may draw something differently.
        /// </summary>
        /// <param name="p">From Small: how the user exports the recording otherwise does not matter here.</param>
        static string PrintOf(Project p, string folder)
        {
            string words = System.IO.Path.Combine(folder, Project.TranscriptFileName);
            return Versions.PrintOf(p) + " " + (p.Subtitles.Visible && File.Exists(words) ? File.GetLastWriteTimeUtc(words).Ticks : 0) + " " + UpdateChecker.CurrentVersion;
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
