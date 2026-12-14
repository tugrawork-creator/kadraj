using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.Claude
{
    /// <summary>
    /// Beside the project of a version that Claude has made: which recording it comes from, and how Claude has left it.
    /// </summary>
    sealed class VersionNote : Model
    {
        public const string FileName = "claude.json";

        /// <summary>The recording of the user</summary>
        [Required] public Guid Original;
        /// <summary>The project as Claude has written it last, see Versions.PrintOf</summary>
        public string Print = "";
        /// <summary>The areas that Claude has covered</summary>
        public List<Guid> Masks = new List<Guid>();

        /// <summary>Null: this recording was not made by Claude.</summary>
        public static VersionNote Load(string folder)
        {
            try
            {
                string file = Path.Combine(folder, FileName);
                if (File.Exists(file)) return Json.To<VersionNote>(Json.Parse(File.ReadAllText(file)));
            }
            catch (FormatException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        public void Save(string folder)
        {
            Files.WriteSafely(Path.Combine(folder, FileName), Json.Write(Json.From(this)));
        }
    }

    /// <summary>
    /// What Claude edits is never the recording of the user but a version of it: a recording of its own in the library,
    /// which shares the films with the original. It needs no room on the disk, and both can be deleted without the other.
    /// </summary>
    static class Versions
    {
        /// <summary>What a version takes over besides the films.</summary>
        static readonly string[] Copied = { Project.EventsFileName, Project.TranscriptFileName, Project.ThumbnailFileName };
        /// <summary>So much stays free on the disk if the films have to be copied (bytes).</summary>
        const long Reserve = 2L << 30;
        /// <summary>The library does not see folders that end like this.</summary>
        const string Unfinished = ".part";

        /// <summary>Tells whether anything in a project was changed since, except its name.</summary>
        public static string PrintOf(Project p)
        {
            Project unnamed = Json.Copy(p);
            unnamed.Name = "";
            using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(unnamed.ToText())));
        }

        /// <summary>Open in an editor. That one would write its own state over any change from outside.</summary>
        public static bool IsOpen(Project p)
        {
            bool isOpen = false;
            Desktop.EnumWindows(delegate(IntPtr window, IntPtr data)
            {
                if (!Desktop.IsWindowVisible(window) || Desktop.WindowText(window) != p.Name) return true;
                try
                {
                    using (Process owner = Process.GetProcessById((int)Desktop.ProcessOf(window)))
                        isOpen |= owner.ProcessName.StartsWith("Kadraj", StringComparison.OrdinalIgnoreCase);
                }
                catch (ArgumentException) { }               // it has just ended
                catch (InvalidOperationException) { }
                return !isOpen;
            }, IntPtr.Zero);
            return isOpen;
        }

        /// <summary>A name that no other recording has: "Name", "Name 2", "Name 3" ...</summary>
        public static string FreeName(ProjectStore store, string name)
        {
            // What comes after "Name 2" is "Name 3", if there is a "Name".
            Match counted = Regex.Match(name, "^(.+) [0-9]+$");
            if (counted.Success && IsTaken(store, name) && IsTaken(store, counted.Groups[1].Value)) name = counted.Groups[1].Value;
            string free = name;
            for (int i = 2; IsTaken(store, free); i++) free = name + " " + i;
            return free;
        }

        static bool IsTaken(ProjectStore store, string name)
        {
            return store.Projects.Exists(delegate(Project p) { return string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase); });
        }

        /// <summary>Puts an edited copy of a recording into the library, as one of its own. It appears there all at once.</summary>
        /// <param name="edited">With a new id</param>
        public static string Make(ProjectStore store, string folder, Project edited, VersionNote note)
        {
            string place = store.FolderOf(edited.Id), unfinished = Path.ChangeExtension(place, Unfinished);
            RemoveUnfinished(store.Root);
            try
            {
                Directory.CreateDirectory(unfinished);
                Share(folder, unfinished, edited.Screen.File);
                if (edited.Camera != null) Share(folder, unfinished, edited.Camera.File);
                foreach (string name in Copied)
                {
                    string file = Path.Combine(folder, name);
                    if (File.Exists(file)) File.Copy(file, Path.Combine(unfinished, name));
                }
                Write(unfinished, edited, note);
                Directory.Move(unfinished, place);
                return place;
            }
            catch (Exception e)
            {
                RecordingFolder.RemoveFolder(unfinished);
                if (e is IOException || e is UnauthorizedAccessException) throw new UserException("The new version could not be written into the library: " + e.Message);
                throw;
            }
        }

        /// <summary>What is left of versions whose program was ended before they were finished.</summary>
        static void RemoveUnfinished(string root)
        {
            try
            {
                Guid id;
                foreach (string folder in Directory.GetDirectories(root, "*" + Unfinished))
                    if (Guid.TryParse(Path.GetFileNameWithoutExtension(folder), out id) && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) > TimeSpan.FromDays(1)) RecordingFolder.RemoveFolder(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Writes a version again that Claude has made before.</summary>
        public static void Change(string folder, Project edited, VersionNote note)
        {
            try
            {
                Write(folder, edited, note);
            }
            catch (IOException e)
            {
                throw new UserException("The version could not be written: " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new UserException("The version could not be written: " + e.Message);
            }
        }

        static void Write(string folder, Project edited, VersionNote note)
        {
            // As it will be read again: numbers may lose their last digit on the way.
            edited = Project.FromText(edited.ToText());
            note.Print = PrintOf(edited);
            note.Save(folder);
            Exception problem = ProjectStore.Write(edited, folder);
            if (problem != null) throw problem;
        }

        /// <summary>The library shows what was made of the recording, not the recording.</summary>
        public static void DrawThumbnail(Project p, RecordingEvents events, string folder)
        {
            try
            {
                using (Painter painter = new Painter(p, events, folder, 640))
                    Pictures.Save(painter.At(p.TimeMap.SourceTime(p.OutputDuration * 0.3)), Path.Combine(folder, Project.ThumbnailFileName));
            }
            catch (Exception e)
            {
                CrashLog.Write(e);          // then it keeps the one of the original
            }
        }

        // ------------------------------------------------------------------ The films

        /// <summary>The same file under a second name. Only where the disk cannot do that it is copied.</summary>
        static void Share(string from, string to, string name)
        {
            string file = Path.Combine(from, name), second = Path.Combine(to, name);
            if (CreateHardLink(second, file, IntPtr.Zero)) return;
            string reason = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            long size = new FileInfo(file).Length, free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(to))).AvailableFreeSpace;
            if (free < size + Reserve) throw new UserException("There is not enough room on the disk to copy the film of this recording, and it cannot be shared here (" + reason + ").");
            File.Copy(file, second);
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateHardLink(string name, string existing, IntPtr security);
    }
}
