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
using Kadraj.Characters;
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
        /// <summary>The areas that Claude has covered, as Claude has left them</summary>
        public List<Mask> Areas = new List<Mask>();

        /// <summary>The areas in a project that are still like that. One that the user has changed is theirs.</summary>
        public List<Guid> AreasIn(Project p)
        {
            return p.Masks.FindAll(delegate(Mask m) { return Areas.Exists(delegate(Mask a) { return Json.Same(a, m); }); }).ConvertAll(delegate(Mask m) { return m.Id; });
        }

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
    /// Clips of the best moments are made the same way, without a note.
    /// </summary>
    static class Versions
    {
        /// <summary>What a version takes over besides the films.</summary>
        static readonly string[] Copied = { Project.EventsFileName, Project.TranscriptFileName, Project.ThumbnailFileName };
        /// <summary>So much stays free on the disk if the films have to be copied (bytes).</summary>
        const long Reserve = 2L << 30;

        /// <summary>
        /// Tells whether anything in a project was changed since, except its name. The prints that Kadraj 2.6 left beside its
        /// versions have to stay true. So a setting that it did not know yet only counts once somebody has used it: every new one
        /// belongs in here ("--ui-claude" sees when one is missing).
        /// </summary>
        public static string PrintOf(Project p)
        {
            Project unnamed = Json.Copy(p);
            unnamed.Name = "";
            Dictionary<string, object> all = (Dictionary<string, object>)Json.From(unnamed);
            Dictionary<string, object> screen = (Dictionary<string, object>)all["screen"], export = (Dictionary<string, object>)all["export"];
            // What a recording is, nobody changes.
            screen.Remove("clip");
            screen.Remove("live");
            if (p.Export.SizeLimit == 0) export.Remove("sizeLimit");
            if (p.Sounds.Count == 0) all.Remove("sounds");
            object layouts;
            if (all.TryGetValue("layouts", out layouts))
                foreach (object part in (System.Collections.IEnumerable)layouts)
                {
                    Dictionary<string, object> of = (Dictionary<string, object>)part;
                    if (Equals(of["isAuto"], false)) of.Remove("isAuto");
                }
            using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Json.Write(all))));
        }

        /// <summary>Open in an editor. That one would write its own state over any change from outside.</summary>
        public static bool IsOpen(Project p)
        {
            bool isOpen = false;
            Desktop.EnumWindows(delegate(IntPtr window, IntPtr data)
            {
                // While something is recorded, the editors are hidden.
                if (Desktop.WindowText(window) != p.Name) return true;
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
            return FreeName(store.Projects.ConvertAll(p => p.Name), name);
        }

        /// <param name="taken">The names that there are</param>
        public static string FreeName(List<string> taken, string name)
        {
            // What comes after "Name 2" is "Name 3", if there is a "Name".
            Match counted = Regex.Match(name, "^(.+) [0-9]+$");
            if (counted.Success && IsTaken(taken, name) && IsTaken(taken, counted.Groups[1].Value)) name = counted.Groups[1].Value;
            string free = name;
            for (int i = 2; IsTaken(taken, free); i++) free = name + " " + i;
            return free;
        }

        static bool IsTaken(List<string> taken, string name)
        {
            return taken.Exists(delegate(string n) { return string.Equals(n, name, StringComparison.OrdinalIgnoreCase); });
        }

        /// <summary>Puts an edited copy of a recording into the library, as one of its own. It appears there all at once.</summary>
        /// <param name="edited">With a new id</param>
        public static string Make(ProjectStore store, string folder, Project edited, VersionNote note)
        {
            return Make(store.Root, store.FolderOf(edited.Id), folder, edited, note);
        }

        /// <summary>The same away from the thread of the library.</summary>
        /// <param name="root">The folder of the library</param>
        /// <param name="place">The folder of the copy in it</param>
        /// <param name="note">Null: the user has made it, and hears in their language what goes wrong.</param>
        public static string Make(string root, string place, string folder, Project edited, VersionNote note)
        {
            string unfinished = Path.ChangeExtension(place, ProjectStore.Unfinished);
            ProjectStore.RemoveUnfinished(root);
            try
            {
                Directory.CreateDirectory(unfinished);
                Share(folder, unfinished, edited.Screen.File, note != null);
                // Picture and sound of a video from elsewhere are in one file.
                if (edited.Camera != null && edited.Camera.File != edited.Screen.File) Share(folder, unfinished, edited.Camera.File, note != null);
                foreach (ProgramSound s in edited.Sounds) if (File.Exists(Path.Combine(folder, s.File))) Share(folder, unfinished, s.File, note != null);
                foreach (string name in Copied)
                {
                    string file = Path.Combine(folder, name);
                    if (File.Exists(file)) File.Copy(file, Path.Combine(unfinished, name));
                }
                OwnCharacters.Give(edited.Character, unfinished, folder);
                Write(unfinished, edited, note);
                Directory.Move(unfinished, place);
                return place;
            }
            catch (Exception e)
            {
                RecordingFolder.RemoveFolder(unfinished);
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                throw new UserException(note != null ? "The new version could not be written into the library: " + e.Message : UserException.Describe(e, Text.Get("Klip kütüphaneye yazılamadı.")));
            }
        }

        /// <summary>Writes a version again that Claude has made before. False if its project.json is no longer the old
        /// text, because somebody has changed it since: then nothing is written.</summary>
        public static bool Change(string folder, Project edited, VersionNote note, string old)
        {
            try
            {
                edited = Prepared(edited, note);
                OwnCharacters.Give(edited.Character, folder);
                // The note only after it: if somebody comes in between, nothing has been written.
                if (!Files.WriteIfStill(Path.Combine(folder, Project.FileName), edited.ToText(), old)) return false;
                note.Save(folder);
                return true;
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
            if (note != null)
            {
                edited = Prepared(edited, note);
                note.Save(folder);
            }
            Exception problem = ProjectStore.Write(edited, folder);
            if (problem != null) throw problem;
        }

        /// <summary>As it will be read again: numbers may lose their last digit on the way. The note is made to say what it
        /// is.</summary>
        static Project Prepared(Project edited, VersionNote note)
        {
            List<Guid> own = note.Areas.ConvertAll(delegate(Mask m) { return m.Id; });
            edited = Project.FromText(edited.ToText());
            note.Print = PrintOf(edited);
            note.Areas = edited.Masks.FindAll(delegate(Mask m) { return own.Contains(m.Id); });
            return edited;
        }

        /// <summary>The library shows what was made of the recording, not the recording.</summary>
        /// <param name="source">The moment of the recording that it shows; null = one from the first half</param>
        public static void DrawThumbnail(Project p, RecordingEvents events, string folder, double? source = null)
        {
            try
            {
                using (Painter painter = new Painter(p, events, folder, 1280))
                    Pictures.Save(painter.At(source ?? p.TimeMap.SourceTime(p.OutputDuration * 0.3)), Path.Combine(folder, Project.ThumbnailFileName));
            }
            catch (Exception e)
            {
                CrashLog.Write(e);          // then it keeps the one of the original
            }
        }

        // ------------------------------------------------------------------ The films

        /// <summary>The same file under a second name. Only where the disk cannot do that it is copied.</summary>
        static void Share(string from, string to, string name, bool isForClaude)
        {
            string file = Path.Combine(from, name), second = Path.Combine(to, name);
            if (Files.Link(file, second)) return;
            string reason = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            long size = new FileInfo(file).Length, free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(to))).AvailableFreeSpace;
            if (free < size + Reserve)
                throw new UserException(isForClaude ? "There is not enough room on the disk to copy the film of this recording, and it cannot be shared here (" + reason + ")."
                    : Text.Format("Diskte yeterli yer yok: %@ boş yer gerekiyor, şu anda %@ var.", Format.Bytes(size + Reserve), Format.Bytes(free)));
            File.Copy(file, second);
        }
    }
}
