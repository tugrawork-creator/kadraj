using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Library
{
    /// <summary>
    /// The recordings on the disk: Videos\Kadraj\&lt;id&gt;.kadraj\{project.json, events.json, screen.mov, camera.mov,
    /// thumbnail.jpg}, the same layout as on the Mac. One thread at a time.
    /// </summary>
    sealed class ProjectStore
    {
        public const string Extension = ".kadraj";
        /// <summary>What is still being put together ends like this: the library does not see such folders.</summary>
        public const string Unfinished = ".part";

        static ProjectStore shared;

        public static ProjectStore Shared
        {
            get { return shared ?? (shared = new ProjectStore(DefaultRoot())); }
        }

        /// <summary>For the tests: they have to choose another library before anybody asks for that of the user.</summary>
        public static bool IsOpen { get { return shared != null; } }

        public readonly string Root;
        /// <summary>Newest first.</summary>
        public readonly List<Project> Projects = new List<Project>();
        /// <summary>Folders of recordings whose project.json is there but cannot be read.</summary>
        public readonly List<string> Unreadable = new List<string>();

        /// <summary>Where each project was found: its folder may have been given another name in the Explorer.</summary>
        readonly Dictionary<Guid, string> folders = new Dictionary<Guid, string>();

        public event Action Changed;
        /// <summary>For the open editors: their next save would otherwise bring the old name back.</summary>
        public event Action<Project> Renamed;
        public event Action<Project> Deleted;

        public ProjectStore(string root)
        {
            Root = root;
            try
            {
                Directory.CreateDirectory(Root);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Reload();
        }

        static string DefaultRoot()
        {
            string root = Environment.GetEnvironmentVariable("KADRAJ_LIBRARY");
            if (!string.IsNullOrEmpty(root)) return Path.GetFullPath(root);
            string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (videos.Length == 0) videos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
            return Path.Combine(videos, "Kadraj");
        }

        static string NameOf(Guid id)
        {
            return id.ToString().ToUpperInvariant() + Extension;
        }

        public string FolderOf(Guid id)
        {
            string folder;
            return folders.TryGetValue(id, out folder) ? folder : Path.Combine(Root, NameOf(id));
        }

        public string FolderOf(Project p)
        {
            return FolderOf(p.Id);
        }

        /// <summary>The folder for a new recording.</summary>
        public string MakeFolder(Guid id)
        {
            string folder = FolderOf(id);
            Directory.CreateDirectory(folder);
            return folder;
        }

        public void Reload()
        {
            Projects.Clear();
            Unreadable.Clear();
            folders.Clear();
            foreach (string folder in Folders())
            {
                string file = Path.Combine(folder, Project.FileName);
                if (!File.Exists(file)) continue;
                Project p = Read(file);
                if (p == null)
                {
                    Unreadable.Add(folder);
                    continue;
                }
                if (folders.ContainsKey(p.Id))
                {
                    // The same id twice: a copy made in the Explorer. The folder with the name given by Kadraj is the real one.
                    if (!Path.GetFileName(folder).Equals(NameOf(p.Id), StringComparison.OrdinalIgnoreCase)) continue;
                    Projects.RemoveAll(delegate(Project other) { return other.Id == p.Id; });
                }
                Projects.Add(p);
                folders[p.Id] = folder;
            }
            Sort();
            Notify();
        }

        /// <summary>All folders of recordings, finished or not, by name.</summary>
        public List<string> Folders()
        {
            List<string> result = new List<string>();
            try
            {
                foreach (string folder in Directory.GetDirectories(Root))
                    if (Path.GetExtension(folder).Equals(Extension, StringComparison.OrdinalIgnoreCase)) result.Add(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>Removes what is left of recordings whose program was ended while it put them together.</summary>
        public static void RemoveUnfinished(string root)
        {
            try
            {
                Guid id;
                foreach (string folder in Directory.GetDirectories(root, "*" + Unfinished))
                    if (Guid.TryParse(Path.GetFileNameWithoutExtension(folder), out id) && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) > TimeSpan.FromDays(1))
                        Recorder.RecordingFolder.RemoveFolder(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void Sort()
        {
            Projects.Sort(delegate(Project a, Project b) { return b.CreatedAt.Seconds.CompareTo(a.CreatedAt.Seconds); });
        }

        void Notify()
        {
            Action changed = Changed;
            if (changed != null) changed();
        }

        /// <summary>
        /// Null: it is gone, or cannot be read. Somebody else may be writing it at this very moment, an editor or Claude's
        /// Kadraj: that takes no longer than a blink, and the recording must not be missing because of it.
        /// </summary>
        static Project Read(string file)
        {
            for (int tries = 5; ; tries--)
            {
                bool isBusy = false;
                try
                {
                    Project p = Project.FromText(File.ReadAllText(file));
                    if (p != null) return p;
                    // Damaged, or not all of it is there yet?
                    isBusy = DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromSeconds(2);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (IOException)
                {
                    isBusy = true;
                }
                catch (UnauthorizedAccessException)
                {
                    isBusy = true;
                }
                if (!isBusy || tries <= 0) return null;
                System.Threading.Thread.Sleep(30);
            }
        }

        /// <summary>As it is on the disk now. Claude may have changed its version since the list was made.</summary>
        public Project Latest(Project p)
        {
            return Read(Path.Combine(FolderOf(p), Project.FileName)) ?? p;
        }

        public RecordingEvents EventsOf(Project p)
        {
            return RecordingEvents.Of(p, FolderOf(p));
        }

        /// <summary>Writes project.json and updates the list. Null, or why it could not be written.</summary>
        public Exception Save(Project p)
        {
            return Save(p, FolderOf(p));
        }

        /// <summary>For editors, which stay with the folder they have opened: if that is deleted, a copy must not be overwritten.</summary>
        public Exception Save(Project p, string folder)
        {
            Exception problem = Write(p, folder);
            int i = Projects.FindIndex(delegate(Project other) { return other.Id == p.Id; });
            if (i >= 0) Projects[i] = p;
            else
            {
                Projects.Add(p);
                Sort();
            }
            Notify();
            return problem;
        }

        /// <summary>Writes project.json. Null, or why that did not work. Any thread.</summary>
        public static Exception Write(Project p, string folder)
        {
            // Creating the folder again would bring a deleted recording back, without its video.
            if (!Directory.Exists(folder)) return new UserException(Text.Get("Kaydın klasörü bulunamadı. Silinmiş ya da taşınmış olabilir."));
            try
            {
                // A recording is complete by itself.
                OwnCharacters.Give(p.Character, folder);
                string file = Path.Combine(folder, Project.FileName), text = p.ToText();
                Files.InTurn(file, () => Files.WriteSafely(file, text));
                return null;
            }
            catch (IOException e)
            {
                return e;
            }
            catch (UnauthorizedAccessException e)
            {
                return e;
            }
        }

        public Exception Rename(Project p, string name)
        {
            Project renamed = Json.Copy(Latest(p));
            renamed.Name = name;
            Exception problem = Save(renamed);
            if (problem != null)
            {
                Reload();   // the list keeps showing the old name
                return problem;
            }
            Action<Project> told = Renamed;
            if (told != null) told(renamed);
            return null;
        }

        /// <summary>False if the recording is still there.</summary>
        /// <param name="isForGood">Not into the recycle bin, see RecycleBin.Takes</param>
        public bool Delete(Project p, bool isForGood = false)
        {
            string folder = FolderOf(p);
            // The open editor lets go of the files first.
            Action<Project> told = Deleted;
            if (told != null) told(p);
            if (!Remove(folder, isForGood)) return false;
            Projects.RemoveAll(delegate(Project other) { return other.Id == p.Id; });
            folders.Remove(p.Id);
            Notify();
            return true;
        }

        /// <summary>The folder of a recording. False if it is still there.</summary>
        public static bool Remove(string folder, bool isForGood)
        {
            if (isForGood) Recorder.RecordingFolder.RemoveFolder(folder);
            else if (Directory.Exists(folder)) RecycleBin.Move(folder);
            return !Directory.Exists(folder);
        }

        public static void Reveal(string path)
        {
            Explore("/select,\"" + path + "\"");
        }

        /// <summary>With the whole path, because Windows would look for the program in the current folder first.</summary>
        static void Explore(string arguments)
        {
            Outside.Open(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arguments));
        }

        public void OpenFolder()
        {
            OpenFolder(Root);
        }

        public static void OpenFolder(string folder)
        {
            Explore("\"" + folder + "\"");
        }
    }
}
