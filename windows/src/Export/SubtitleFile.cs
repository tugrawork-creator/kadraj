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
            string language = text.Transcript.Language;
            return video + (language.Length > 0 ? "." + language : "") + Extension;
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
            if (!project.Export.SubtitleFile || project.Export.Format == ExportFormat.Gif || text == null) return null;
            string start = Path.Combine(Path.GetDirectoryName(video), Path.GetFileNameWithoutExtension(video)), path = NameFor(start, text);
            if (hasReplaced && File.Exists(path)) RecycleBin.Move(path);
            for (int i = 2; File.Exists(path) || Directory.Exists(path); i++) path = NameFor(start + " (" + i + ")", text);
            Write(project, text, path);
            return path;
        }
    }
}
