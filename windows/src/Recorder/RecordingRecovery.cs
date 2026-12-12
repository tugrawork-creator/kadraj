using System;
using System.Collections.Generic;
using System.IO;
using Kadraj.App;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>One unfinished recording: a .kadraj folder that holds a screen.mov but no project.json.</summary>
    sealed class UnfinishedRecording
    {
        public string Folder;
        /// <summary>When the recording was started (the folder's date when that is unknown).</summary>
        public Timestamp Date;
        /// <summary>Size of everything in the folder.</summary>
        public long Bytes;
    }

    /// <summary>
    /// Finds recordings that were cut short (crash, power cut, full disk) and turns them back into normal projects.
    /// </summary>
    static class RecordingRecovery
    {
        /// <summary>Newest first. Never lists the recording that is running right now. Any thread.</summary>
        /// <param name="undecided">Some folder is in use. Worth another look after a while.</param>
        public static List<UnfinishedRecording> Find(List<string> folders, out bool undecided)
        {
            undecided = false;
            List<UnfinishedRecording> found = new List<UnfinishedRecording>();
            foreach (string folder in folders)
            {
                if (File.Exists(Path.Combine(folder, Project.FileName))) continue;
                if (RecordingFolder.SizeOf(Path.Combine(folder, RecordingFolder.ScreenFile)) == 0) continue;
                if (RecordingFolder.IsInUse(folder))
                {
                    undecided = true;
                    continue;
                }
                UnfinishedRecording r = new UnfinishedRecording { Folder = folder };
                RecordingMarker m = RecordingMarker.Load(folder);
                r.Date = m != null ? m.CreatedAt : Timestamp.From(Directory.GetCreationTimeUtc(folder));
                foreach (string file in Directory.GetFiles(folder)) r.Bytes += RecordingFolder.SizeOf(file);
                found.Add(r);
            }
            found.Sort(delegate(UnfinishedRecording a, UnfinishedRecording b) { return b.Date.Seconds.CompareTo(a.Date.Seconds); });
            return found;
        }

        /// <summary>
        /// Writes project.json (plus mouse and thumbnail). Throws UserException when the video cannot be saved. MTA
        /// threads; the library has to be read again afterwards.
        /// </summary>
        public static Project Recover(UnfinishedRecording r, string root)
        {
            Guid id;
            string name = Path.GetFileNameWithoutExtension(r.Folder);
            bool known = Guid.TryParse(name, out id);
            if (!known) id = Guid.NewGuid();
            Project p = RecordingRebuilder.Rebuild(r.Folder, id, null, null);
            string folder = r.Folder;
            if (!known)
            {
                // For example a copy made in the Explorer: new recordings lie in folders that are called like their id.
                folder = Path.Combine(root, id.ToString().ToUpperInvariant() + ProjectStore.Extension);
                try
                {
                    Directory.Move(r.Folder, folder);
                }
                catch (IOException)
                {
                    folder = r.Folder;
                }
            }
            Exception problem = ProjectStore.Write(p, folder);
            if (problem != null) throw new UserException(NotSaved(problem));
            RecordingFolder.RemoveLeftovers(folder);
            return p;
        }

        /// <summary>The video is there, but project.json could not be written.</summary>
        public static string NotSaved(Exception problem)
        {
            const int diskFull = unchecked((int)0x80070070), handleDiskFull = unchecked((int)0x80070027);
            if (problem.HResult == diskFull || problem.HResult == handleDiskFull)
                return Text.Get("Diskte yer kalmadığı için proje kaydedilemedi, ama videon duruyor. Biraz yer açınca kaydı kütüphaneden kurtarabilirsin.");
            return Text.Format("Proje kaydedilemedi, ama videon duruyor; kaydı kütüphaneden kurtarabilirsin. (%@)", problem.Message.Trim());
        }
    }
}
