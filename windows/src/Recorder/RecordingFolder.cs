using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Recorder
{
    // What a recording leaves in its project folder, and how to make a project out of it even when the recording did not
    // end the normal way.

    /// <summary>
    /// recording.json: everything needed to rebuild the project without the program that recorded it. It exists from the
    /// moment a recording really starts until project.json has been written.
    /// </summary>
    sealed class RecordingMarker : Model
    {
        public const string FileName = "recording.json";

        public int Version = 1;
        public Guid Id;
        public Timestamp CreatedAt;
        /// <summary>"display", "window" or "camera", see ScreenSource</summary>
        public string Kind = "display";
        public string Title = "";
        public double Scale = 1;
        public int PixelWidth, PixelHeight;
        public double PointWidth, PointHeight;
        /// <summary>What was asked for, whether or not it made it into the files.</summary>
        public bool SystemAudio, Camera, Microphone;
        /// <summary>It was recorded as a game, see RecordingOptions.</summary>
        public bool Game;
        /// <summary>It was streamed at the same time, with a shield: RecordingEvents.Hidden has to say what viewers did not get to see.</summary>
        public bool Shield;
        public CharacterStyle Character;

        /// <summary>Null if there is none or it cannot be read.</summary>
        public static RecordingMarker Load(string folder)
        {
            try
            {
                string path = Path.Combine(folder, FileName);
                using (StreamReader r = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    return Json.To<RecordingMarker>(Json.Parse(r.ReadToEnd()));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return null;
        }
    }

    /// <summary>
    /// Keeps the folder of a running recording ready for a crash: writes the marker at the start and, every now and then,
    /// the mouse and the clicks so far. Any thread.
    /// </summary>
    sealed class RecordingJournal
    {
        const double Interval = 10;
        /// <summary>
        /// So many bytes per second on average: events.json grows by about 10 MB an hour and is always written as a
        /// whole, so the pauses between saves have to grow with it.
        /// </summary>
        const double AverageRate = 100000;
        /// <summary>
        /// What a stream has hidden so far. That is little, so it has a file of its own that is written every time: if the
        /// recording is cut off, everything after it has to be hidden.
        /// </summary>
        public const string HiddenFile = "hidden.json";

        readonly string folder;
        readonly object sync = new object();
        readonly Timer timer;
        Func<RecordingEvents> events, hidden;
        /// <summary>When the events are written again</summary>
        long due;
        /// <summary>
        /// recording.json, held open while the recording lasts. Windows closes it together with the program, which is how
        /// RecordingRecovery (in this or another Kadraj) tells a running recording from one that was cut off.
        /// </summary>
        FileStream marker;

        public RecordingJournal(string folder)
        {
            this.folder = folder;
            timer = new Timer(delegate { SaveNow(); }, null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <param name="events">What has been recorded so far</param>
        /// <param name="hidden">Only what a stream has hidden so far; null: there is none, or no shield.</param>
        public void Begin(RecordingMarker m, Func<RecordingEvents> events, Func<RecordingEvents> hidden = null)
        {
            lock (sync)
            {
                this.events = events;
                this.hidden = hidden;
                marker = new FileStream(Path.Combine(folder, RecordingMarker.FileName), FileMode.Create, FileAccess.Write, FileShare.Read);
                byte[] bytes = new System.Text.UTF8Encoding(false).GetBytes(Json.Write(Json.From(m)));
                marker.Write(bytes, 0, bytes.Length);
                marker.Flush(true);
                timer.Change((int)(Interval * 1000), Timeout.Infinite);
            }
        }

        void SaveNow()
        {
            lock (sync)
            {
                if (events == null) return;
                if (hidden != null) Save(hidden(), HiddenFile);
                double left = (due - RecordingClock.Now) / (double)RecordingClock.Second;
                if (left < 1)
                {
                    left = Math.Max(Interval, Save(events(), Project.EventsFileName) / AverageRate);
                    due = RecordingClock.Now + (long)(left * RecordingClock.Second);
                }
                timer.Change((int)((hidden != null ? Interval : left) * 1000), Timeout.Infinite);
            }
        }

        long Save(RecordingEvents e, string name)
        {
            try
            {
                string path = Path.Combine(folder, name);
                e.Save(path);
                return RecordingFolder.SizeOf(path);
            }
            catch (IOException)
            {
                return 0;
            }
            catch (UnauthorizedAccessException)
            {
                return 0;
            }
        }

        /// <summary>The recording is over: writes the final events; no save of older ones follows.</summary>
        public void Finish(RecordingEvents e)
        {
            lock (sync)
            {
                events = null;
                Save(e, Project.EventsFileName);
            }
        }

        /// <summary>
        /// Lets go of the folder. The marker is deleted once project.json exists; otherwise it stays for RecordingRecovery.
        /// </summary>
        public void Close(bool deleteMarker)
        {
            lock (sync)
            {
                events = null;
                timer.Dispose();
                if (marker != null) marker.Dispose();
                marker = null;
                if (!deleteMarker) return;
                ProgramSound.RemoveLeftovers(folder);
                RecordingFolder.Remove(Path.Combine(folder, HiddenFile));
                RecordingFolder.Remove(Path.Combine(folder, RecordingMarker.FileName));
            }
        }
    }

    /// <summary>What the files in a recording's folder say.</summary>
    static class RecordingFolder
    {
        public const string ScreenFile = "screen.mov", CameraFile = "camera.mov";

        /// <summary>0 if there is none.</summary>
        public static long SizeOf(string path)
        {
            try
            {
                return File.Exists(path) ? new FileInfo(path).Length : 0;
            }
            catch (IOException)
            {
                return 0;
            }
        }

        public static void Remove(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void RemoveFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Deletes what only an unfinished recording needs.</summary>
        public static void RemoveLeftovers(string folder)
        {
            Remove(Mp4Writer.IndexPath(Path.Combine(folder, ScreenFile)));
            Remove(Mp4Writer.IndexPath(Path.Combine(folder, CameraFile)));
            ProgramSound.RemoveLeftovers(folder);
            Remove(Path.Combine(folder, RecordingJournal.HiddenFile));
            Remove(Path.Combine(folder, RecordingMarker.FileName));
        }

        /// <summary>Some movie in there holds more than the empty shell that every recording starts with.</summary>
        public static bool HoldsFootage(string folder)
        {
            return SizeOf(Path.Combine(folder, ScreenFile)) > 16384 || SizeOf(Path.Combine(folder, CameraFile)) > 16384;
        }

        /// <summary>A recording is being made in this folder right now, by this or another running Kadraj.</summary>
        public static bool IsInUse(string folder)
        {
            foreach (string name in new[] { RecordingMarker.FileName, ScreenFile, CameraFile })
            {
                string path = Path.Combine(folder, name);
                if (!File.Exists(path)) continue;
                try
                {
                    new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete).Dispose();
                }
                catch (IOException)
                {
                    return true;
                }
                catch (UnauthorizedAccessException) { }
            }
            return false;
        }
    }

    /// <summary>Turns the files of a recording into a project. MTA threads.</summary>
    static class RecordingRebuilder
    {
        /// <summary>
        /// For a recording that could not be finished normally: keeps everything that can be played. The project gets the
        /// length of the playable video; it still has to be saved. Throws UserException when no picture can be read.
        /// Never deletes anything but the index files that are no longer needed.
        /// </summary>
        public static Project Rebuild(string folder, Guid id, RecordingMarker marker, RecordingEvents known)
        {
            marker = marker ?? RecordingMarker.Load(folder);
            string screenPath = Path.Combine(folder, RecordingFolder.ScreenFile);
            Recover(screenPath);
            Recover(Path.Combine(folder, RecordingFolder.CameraFile));
            string eventsPath = Path.Combine(folder, Project.EventsFileName);
            RecordingEvents events = known ?? RecordingEvents.Load(eventsPath);
            if (known == null) HideTheRest(events, RecordingEvents.Load(Path.Combine(folder, RecordingJournal.HiddenFile)), marker != null && marker.Shield);
            using (Gpu gpu = new Gpu())
            {
                ScreenSource screen = new ScreenSource();
                double duration = 0;
                try
                {
                    // The file may open and still be broken: being able to decode a picture is the real test.
                    using (VideoReader r = new VideoReader(gpu, screenPath))
                    {
                        duration = r.Duration;
                        screen.PixelWidth = r.Width;
                        screen.PixelHeight = r.Height;
                        if (duration <= 0 || !WriteThumbnail(gpu, r, folder, events.Hidden)) duration = 0;
                    }
                }
                catch (Exception e)
                {
                    if (!IsUnplayable(e)) throw;
                    duration = 0;
                }
                if (duration <= 0) throw new UserException(Text.Get("Bu kaydın videosu yarım kalmış ve açılamıyor. İstersen Geri Dönüşüm Kutusu'na taşıyabilirsin."));

                screen.Scale = marker != null ? marker.Scale : 1;
                screen.Kind = marker != null ? marker.Kind : "display";
                screen.Game = marker != null && marker.Game;
                screen.Title = marker != null ? marker.Title : Text.Get("Ekran");
                using (AudioReader sound = AudioReader.Open(screenPath)) screen.HasSystemAudio = sound != null;

                if (events.CaptureWidth <= 0 || events.CaptureHeight <= 0)
                {
                    events.CaptureWidth = marker != null ? marker.PointWidth : screen.PixelWidth / screen.Scale;
                    events.CaptureHeight = marker != null ? marker.PointHeight : screen.PixelHeight / screen.Scale;
                }
                Trim(events, duration);
                try
                {
                    events.Save(eventsPath);
                }
                catch (IOException) { }                     // on a full disk the version saved while recording is still there
                catch (UnauthorizedAccessException) { }

                Timestamp created = marker != null ? marker.CreatedAt : Timestamp.From(Directory.GetCreationTimeUtc(folder));
                Project p = MakeProject(id, created, duration, screen, CameraSourceOf(gpu, folder), events, marker != null ? marker.Character : null);
                p.Sounds = SoundsOf(folder);
                return p;
            }
        }

        /// <summary>What can be played of the programs' own sounds.</summary>
        static List<ProgramSound> SoundsOf(string folder)
        {
            List<ProgramSound> all = ProgramSound.Load(folder);
            all.RemoveAll(delegate(ProgramSound s)
            {
                string path = Path.Combine(folder, s.File);
                try
                {
                    Mp4Writer.Recover(path);
                    using (AudioReader r = AudioReader.Open(path)) return r == null;
                }
                catch (Exception e)
                {
                    // The film has it, too.
                    if (!IsUnplayable(e)) throw;
                    return true;
                }
            });
            return ProgramSound.Worth(folder, all);
        }

        /// <summary>
        /// What viewers of a stream did not get to see is known up to a few seconds before a recording was cut off. After that
        /// nobody can tell, so nothing is to be made out any more, until the user says otherwise.
        /// </summary>
        /// <param name="later">What was saved more often</param>
        static void HideTheRest(RecordingEvents events, RecordingEvents later, bool isShielded)
        {
            if (later.ShieldedUntil > events.ShieldedUntil)
            {
                events.Hidden = later.Hidden;
                events.ShieldedUntil = later.ShieldedUntil;
            }
            if (!isShielded && events.ShieldedUntil <= 0) return;
            events.Hidden.Add(new HiddenPlace { Kind = HiddenKind.Unread, Start = events.ShieldedUntil, End = HiddenPlace.Forever, Width = 1, Height = 1 });
            events.ShieldedUntil = HiddenPlace.Forever;
        }

        /// <summary>Trouble with the file, not with Kadraj.</summary>
        public static bool IsUnplayable(Exception e)
        {
            return e is COMException || e is InvalidOperationException || e is IOException || e is UnauthorizedAccessException;
        }

        /// <summary>
        /// Makes an unfinished movie playable. Throws UserException when somebody else has opened the file or the disk is full:
        /// that works later, as long as nobody deletes the index.
        /// </summary>
        public static void Recover(string path)
        {
            try
            {
                Mp4Writer.Recover(path);
            }
            catch (IOException e)
            {
                throw new UserException(RecordingRecovery.NotSaved(e));
            }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>What can be played of camera.mov; null if nothing.</summary>
        public static CameraSource CameraSourceOf(Gpu gpu, string folder)
        {
            string path = Path.Combine(folder, RecordingFolder.CameraFile);
            if (RecordingFolder.SizeOf(path) == 0) return null;
            CameraSource c = new CameraSource { HasVideo = false };
            try
            {
                using (VideoReader r = new VideoReader(gpu, path))
                {
                    if (r.Duration > 0 && r.At(0) != null)
                    {
                        c.HasVideo = true;
                        c.PixelWidth = r.Width;
                        c.PixelHeight = r.Height;
                    }
                }
            }
            catch (Exception e)
            {
                if (!IsUnplayable(e)) throw;
            }
            using (AudioReader sound = AudioReader.Open(path)) c.HasAudio = sound != null;
            return c.HasVideo || c.HasAudio ? c : null;
        }

        /// <summary>The project of a fresh recording, not saved yet.</summary>
        /// <param name="character">Who is seen in place of the camera; null: nobody</param>
        public static Project MakeProject(Guid id, Timestamp createdAt, double duration, ScreenSource screen, CameraSource camera, RecordingEvents events, CharacterStyle character = null)
        {
            string name = Text.Format("Kayıt %@", createdAt.Local.ToString("d MMM yyyy HH.mm", Text.Culture));
            Project p = Project.New(name, duration, screen, camera);
            p.Id = id;
            p.CreatedAt = createdAt;
            // What the camera alone has seen has no place for somebody else.
            if (character != null && !screen.IsCamera) p.Character = Json.Copy(character);
            SavedStyle standard = SavedStyles.Shared.Standard;
            // What a camera has seen fills the picture, unless the user wants every new recording to look their way. A game and
            // a video from elsewhere always do: nobody wants a margin around them.
            if (screen.Game || screen.IsFilm || standard == null && screen.IsCamera) standard = SavedStyle.BuiltIn[SavedStyle.Plain];
            if (standard != null) standard.ApplyTo(p);
            if (Settings.Shared.LastExport != null) p.Export = Json.Copy(Settings.Shared.LastExport);
            // Cameras are recorded with 30 pictures a second at most: more in the video would only be the same ones twice.
            if (screen.IsCamera) p.Export.Fps = Math.Min(p.Export.Fps, 30);
            p.Zooms = AutoZoom.Generate(events, duration, p.ZoomSettings.DefaultScale);
            // The film has everything. What viewers did not get to see nobody gets to see by accident, either.
            p.Masks = Mask.Over(events.Hidden, MaskOrigin.Shield);
            if (!p.HasCameraVideo) p.CameraStyle.Visible = false;
            return p;
        }

        /// <summary>Drops everything after the end (source seconds).</summary>
        public static void Trim(RecordingEvents e, double duration)
        {
            e.Cursor.RemoveAll(delegate(CursorSample s) { return s.T > duration; });
            e.Clicks.RemoveAll(delegate(ClickEvent c) { return c.T > duration; });
            e.Keys.RemoveAll(delegate(KeyPress k) { return k.T > duration; });
            e.Marks.RemoveAll(delegate(double t) { return t > duration; });
            e.Reactions.RemoveAll(delegate(double t) { return t > duration; });
            int chat = (int)Math.Ceiling(Math.Max(0, duration) / RecordingEvents.ChatStep);
            if (e.Chat.Count > chat) e.Chat.RemoveRange(chat, e.Chat.Count - chat);
            e.Hidden.RemoveAll(delegate(HiddenPlace h) { return h.Start >= duration; });
            for (int i = 0; i < e.Hidden.Count; i++)
            {
                HiddenPlace h = e.Hidden[i];
                h.End = Math.Min(h.End, duration);
                e.Hidden[i] = h;
            }
        }

        /// <summary>thumbnail.jpg: the picture after a second. The library shows the newest one large. False if the video has no picture.</summary>
        /// <param name="hidden">What must not be seen in it, either; null: nothing</param>
        public static bool WriteThumbnail(Gpu gpu, VideoReader reader, string folder, List<HiddenPlace> hidden = null)
        {
            VideoPicture picture = reader.At(Math.Min(1, reader.Duration / 2));
            if (picture == null) return false;
            double shown = picture.VisibleWidth * reader.PixelAspect, k = Math.Min(1, 1280 / Math.Max(shown, picture.VisibleHeight));
            int width = Math.Max(2, (int)Math.Round(shown * k)), height = Math.Max(2, (int)Math.Round(picture.VisibleHeight * k));
            using (Surface canvas = gpu.CreateCanvas(width, height))
            using (Resampler resampler = new Resampler(gpu))
            {
                resampler.Draw(picture, canvas);
                try
                {
                    byte[] pixels = gpu.ReadPixels(canvas);
                    if (hidden != null) Cover(pixels, width, height, hidden.FindAll(h => picture.Time >= h.Start && picture.Time < h.End));
                    Pictures.Save(Pictures.FromPixels(pixels, width, height), Path.Combine(folder, Project.ThumbnailFileName));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return true;
        }

        /// <summary>One plain colour over each of these places</summary>
        static void Cover(byte[] pixels, int width, int height, List<HiddenPlace> hidden)
        {
            foreach (HiddenPlace h in hidden)
            {
                int left = Math.Max(0, (int)Math.Floor(h.X * width)), top = Math.Max(0, (int)Math.Floor(h.Y * height));
                int right = Math.Min(width, (int)Math.Ceiling((h.X + h.Width) * width)), bottom = Math.Min(height, (int)Math.Ceiling((h.Y + h.Height) * height));
                if (right <= left || bottom <= top) continue;
                for (int channel = 0; channel < 3; channel++)
                {
                    long sum = 0;
                    for (int y = top; y < bottom; y++)
                        for (int x = left; x < right; x++) sum += pixels[(y * width + x) * 4 + channel];
                    byte average = (byte)(sum / ((right - left) * (bottom - top)));
                    for (int y = top; y < bottom; y++)
                        for (int x = left; x < right; x++) pixels[(y * width + x) * 4 + channel] = average;
                }
            }
        }
    }
}
