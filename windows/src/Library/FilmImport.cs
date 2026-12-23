using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.Library
{
    /// <summary>A video that has become a recording.</summary>
    sealed class ImportedFilm
    {
        public Project Project;
        /// <summary>What the user has to know about it; null = nothing</summary>
        public string Note;
    }

    /// <summary>
    /// Puts a video that was not recorded with Kadraj into the library, as a recording of its own. The file itself is only
    /// read. The recording appears in the library all at once, or not at all.
    /// </summary>
    static class FilmImport
    {
        /// <summary>So much stays free on the disk (bytes).</summary>
        const long Reserve = 1L << 30;
        /// <summary>What is smaller is always copied (bytes), see Link.</summary>
        const long Small = 1L << 30;

        /// <summary>MTA threads. Throws UserException, or OperationCanceledException.</summary>
        /// <param name="copied">0 ... 1; not called if nothing has to be copied</param>
        /// <param name="title">Null: as the file is called</param>
        public static ImportedFilm Run(string path, string library, CancellationToken cancel, Action<double> copied, string title = null)
        {
            string place = null;
            try
            {
                // Held open until the end: whoever is still writing into it cannot have it open, and nobody can begin to.
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (Gpu gpu = new Gpu())
                {
                    FilmFile film = FilmFile.Look(gpu, path);
                    cancel.ThrowIfCancellationRequested();
                    Guid id = Guid.NewGuid();
                    place = Path.Combine(library, id.ToString().ToUpperInvariant() + ProjectStore.Unfinished);
                    Directory.CreateDirectory(place);
                    string name = "film" + film.Extension, file = Path.Combine(place, name);
                    if (film.IsInPieces || !Link(path, file)) Copy(path, file, cancel, copied);
                    if (film.IsInPieces)
                    {
                        Mp4Fragments.Complete(file);
                        film = FilmFile.Look(gpu, file);
                    }
                    cancel.ThrowIfCancellationRequested();
                    Project p = Describe(gpu, film, id, title ?? Path.GetFileNameWithoutExtension(path), place, name);
                    string final = Path.ChangeExtension(place, ProjectStore.Extension);
                    Directory.Move(place, final);
                    place = null;
                    return new ImportedFilm { Project = p, Note = NoteOf(film) };
                }
            }
            catch (IOException e)
            {
                throw new UserException(Explain(e));
            }
            catch (UnauthorizedAccessException e)
            {
                throw new UserException(UserException.Describe(e, Text.Get("Video kütüphaneye alınamadı.")));
            }
            finally
            {
                if (place != null) RecordingFolder.RemoveFolder(place);
            }
        }

        /// <summary>Everything in the folder besides the film.</summary>
        static Project Describe(Gpu gpu, FilmFile film, Guid id, string title, string folder, string file)
        {
            using (VideoReader reader = new VideoReader(gpu, Path.Combine(folder, file))) RecordingRebuilder.WriteThumbnail(gpu, reader, folder);
            RecordingEvents events = new RecordingEvents { CaptureWidth = film.Width, CaptureHeight = film.Height };
            events.Save(Path.Combine(folder, Project.EventsFileName));
            ScreenSource screen = new ScreenSource
            {
                File = file, PixelWidth = film.Width, PixelHeight = film.Height, Scale = 1, Kind = ScreenSource.FilmKind, Title = title, HasSystemAudio = false
            };
            // Picture and sound lie in the same file. As the sound of a microphone it can be transcribed and cut by its pauses.
            CameraSource sound = film.HasSound ? new CameraSource { File = file, HasVideo = false, HasAudio = true } : null;
            Project p = RecordingRebuilder.MakeProject(id, Timestamp.Now, film.Duration, screen, sound, events);
            p.Name = title;
            if (film.Rate > 0 && film.Rate < 31) p.Export.Fps = Math.Min(p.Export.Fps, 30);
            Exception problem = ProjectStore.Write(p, folder);
            if (problem != null) throw problem;
            return p;
        }

        static string NoteOf(FilmFile film)
        {
            if (film.HasSound) return film.SoundTracks > 1 ? Text.Format("Videoda %lld ses kanalı var; Kadraj ilkini kullanıyor.", film.SoundTracks) : null;
            return film.SoundTracks > 0 ? Text.Get("Windows bu videonun sesini açamıyor; görüntüsü sessiz olarak eklendi.") : null;
        }

        static string Explain(IOException e)
        {
            const int inUse = unchecked((int)0x80070020), locked = unchecked((int)0x80070021);
            if (e.HResult == inUse || e.HResult == locked) return Text.Get("Bu dosyayı şu anda başka bir program kullanıyor. Onun işi bitince yeniden dene.");
            return UserException.Describe(e, Text.Get("Video kütüphaneye alınamadı."));
        }

        // ------------------------------------------------------------------ The film

        /// <summary>
        /// The same file under a second name: takes no time and no room, and stays when the first name is deleted. But what is
        /// written over the first one is in the second, too. That happens to videos that somebody exports again under the same
        /// name; hours of a game or the files of a camera stay what they are, so only what is large is shared. And nothing that
        /// could not be shared without changing something about the first one.
        /// </summary>
        static bool Link(string path, string second)
        {
            if (new FileInfo(path).Length < Small) return false;
            const FileAttributes apart = FileAttributes.ReadOnly | FileAttributes.ReparsePoint | FileAttributes.Encrypted | FileAttributes.Offline;
            if ((File.GetAttributes(path) & apart) != 0) return false;
            // What a cloud keeps in step may have only one name.
            if (Desktop.IsInCloud(path) || Desktop.IsInCloud(Path.GetDirectoryName(second))) return false;
            return Files.Link(path, second);
        }

        static void Copy(string path, string second, CancellationToken cancel, Action<double> copied)
        {
            long size = new FileInfo(path).Length, free = Desktop.FreeSpace(Path.GetDirectoryName(second));
            if (free >= 0 && free < size + Reserve)
                throw new UserException(Text.Format("Diskte yeterli yer yok: %@ boş yer gerekiyor, şu anda %@ var.", Format.Bytes(size + Reserve), Format.Bytes(free)));
            copied(0);
            Files.Copy(path, second, cancel, copied);
            // Otherwise the recording could not be deleted later.
            File.SetAttributes(second, FileAttributes.Normal);
        }
    }
}
