using System;
using System.IO;
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Export
{
    /// <summary>The subtitles as a file of their own: YouTube takes it, and players show it if it lies beside the video.</summary>
    static class SubtitleFile
    {
        public const string Extension = ".srt";

        /// <summary>"Video" -> "Video.tr.srt": the language in the name is how players tell several files apart.</summary>
        public static string NameFor(string video, SpokenText text)
        {
            // Whatever a damaged or prepared project says its language is, the name must not lead into another folder.
            string language = "";
            foreach (char c in text.Transcript.Language) if (c < 128 && char.IsLetterOrDigit(c) || c == '-') language += c;
            return video + (language.Length > 0 ? "." + language : "") + Extension;
        }

        /// <summary>False if all that is said was cut out of the video, or is too fast to be read.</summary>
        public static bool HasLines(Project project, SpokenText text)
        {
            return Subtitles.ForFile(project, text).Cues.Length > 0;
        }

        /// <summary>Throws IOException or UnauthorizedAccessException.</summary>
        public static void Write(Project project, SpokenText text, string path)
        {
            try
            {
                Files.WriteSafely(path, Subtitles.ForFile(project, text).ToSrt());
            }
            catch
            {
                // It lies in a folder of the user.
                File.Delete(path + ".tmp");
                throw;
            }
        }

        /// <summary>
        /// Beside a finished video, if the project asks for it. Returns where it is; null = there is nothing to write.
        /// </summary>
        /// <param name="hasReplaced">
        /// The video has taken the place of an older one. Then the subtitles of that one go too, or players would show them
        /// with the new video; but into the recycle bin, for somebody may have worked on them. Any other file that has this
        /// name is left alone: nobody was asked about it.
        /// </param>
        public static string WriteBeside(string video, bool hasReplaced, Project project, SpokenText text)
        {
            if (project.Export.Format == ExportFormat.Gif || text == null) return null;
            string start = Path.Combine(Path.GetDirectoryName(video), Path.GetFileNameWithoutExtension(video)), path = NameFor(start, text);
            bool isWanted = project.Export.SubtitleFile && HasLines(project, text);
            if (hasReplaced && File.Exists(path) && (isWanted || !Fits(path, Subtitles.ForFile(project, text).ToSrt())) && !RecycleBin.Move(path)) SetAside(path);
            if (!isWanted) return null;
            for (int i = 2; File.Exists(path) || Directory.Exists(path); i++) path = NameFor(start + " (" + i + ")", text);
            Write(project, text, path);
            return path;
        }

        /// <summary>Whether a file has the times of this cut. Its words may be others: somebody may have corrected them by hand.</summary>
        static bool Fits(string path, string srt)
        {
            try
            {
                return Times(File.ReadAllText(path)) == Times(srt);
            }
            catch (IOException)
            {
                return false;
            }
        }

        static string Times(string srt)
        {
            return string.Join("\n", Array.FindAll(srt.Replace("\r", "").Split('\n'), line => line.Contains(" --> ")));
        }

        /// <summary>Where there is no bin the old file stays, under a name that no player takes.</summary>
        static void SetAside(string path)
        {
            string old = path + ".bak";
            for (int i = 2; File.Exists(old) || Directory.Exists(old); i++) old = path + " (" + i + ").bak";
            try
            {
                File.Move(path, old);
            }
            catch (IOException) { }         // open in another program: then the new one gets another name
        }
    }
}
