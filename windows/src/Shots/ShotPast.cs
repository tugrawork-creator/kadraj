using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// The seconds before a screenshot, for whoever pressed too late. They are there if Kadraj kept the last seconds of a game
    /// anyway: a small film without sound in a folder of Kadraj's own, which belongs to the screenshot by its name. Each of its
    /// pictures can take the place of the screenshot, in the same size. It goes after a week, or when its screenshot has gone.
    /// </summary>
    sealed class ShotPast : IDisposable
    {
        /// <summary>So much of it is wanted. It is a little more: a film begins with a key picture.</summary>
        public const double Wanted = 5;
        const double LongestDays = 7;
        /// <summary>All of them together, in bytes. A film in 2560 x 1440 takes about 20 MB.</summary>
        const long Most = 1L << 30;
        /// <summary>What lies beside a film</summary>
        sealed class Note : Model
        {
            /// <summary>Seconds. The screenshot comes right after the last of them.</summary>
            public double Length;
            /// <summary>Of the screenshot, in pixels</summary>
            public int Width, Height;
            /// <summary>What the screenshot shows of the film, in fractions of its pictures</summary>
            public double Left, Top, Right = 1, Bottom = 1;
        }

        // ------------------------------------------------------------------ Files

        /// <summary>Not among the pictures of the user: they have never asked for a film.</summary>
        public static string Folder
        {
            get
            {
                string shots = Environment.GetEnvironmentVariable("KADRAJ_SHOTS");
                if (!string.IsNullOrEmpty(shots)) return Path.Combine(Path.GetFullPath(shots), "moments");
                if (KadrajWindow.IsTest) throw new InvalidOperationException("A test must not touch the films of the user: KADRAJ_SHOTS is missing.");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadraj", "moments");
            }
        }

        static string FilmOf(string name)
        {
            return Path.Combine(Folder, name + ".mp4");
        }

        static string NoteOf(string name)
        {
            return Path.Combine(Folder, name + ".json");
        }

        /// <summary>For the automatic tests, in which nobody keeps anything: the film of the seconds until this moment</summary>
        public static Func<long, Task<PastFilm>> Robot;

        /// <summary>What was seen until this moment is saved, if somebody keeps it; otherwise null comes out of it. Thread of the interface.</summary>
        public static Task<PastFilm> Save(long moment)
        {
            if (Robot != null) return Robot(moment);
            RecordingCoordinator c = RecordingCoordinator.Shared;
            if (!c.IsKeeping) return Task.FromResult<PastFilm>(null);
            long free = Desktop.FreeSpace(Path.GetPathRoot(Folder));
            if (free >= 0 && free < DiskSpace.Low) return Task.FromResult<PastFilm>(null);
            return c.SavePast(Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp"), Wanted, moment);
        }

        /// <summary>
        /// The film belongs to this screenshot from now on; or to none, then it goes. If something fails there is none, and
        /// nobody is told: the screenshot itself is there.
        /// </summary>
        /// <param name="shot">Null if nothing was taken in the end</param>
        /// <param name="path">Its file; null if there is none</param>
        public static async Task Settle(Task<PastFilm> past, Shot shot, string path)
        {
            try
            {
                PastFilm film = await past;
                if (film == null) return;
                RectI bounds = shot != null ? shot.Bounds : new RectI();
                int width = shot != null ? shot.Width : 0, height = shot != null ? shot.Height : 0;
                await Task.Run(delegate { Settle(film, bounds, width, height, path); });
            }
            catch (IOException) { }                     // the disk is full, for example
            catch (UnauthorizedAccessException) { }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        /// <summary>No screenshot has come of it.</summary>
        public static async void Drop(Task<PastFilm> past)
        {
            await Settle(past, null, null);
        }

        static void Settle(PastFilm film, RectI bounds, int width, int height, string path)
        {
            Area place = path != null ? film.PlaceOf(bounds) : new Area();
            if (place.IsEmpty)      // also if something else was filmed
            {
                File.Delete(film.Path);
                return;
            }
            string name = Path.GetFileNameWithoutExtension(path);
            Files.Move(film.Path, FilmOf(name));
            Note note = new Note { Length = film.Length, Width = width, Height = height, Left = place.Left, Top = place.Top, Right = place.Right, Bottom = place.Bottom };
            Files.WriteSafely(NoteOf(name), Json.Write(Json.From(note)));
            Tidy();
        }

        /// <summary>The screenshot goes, and its film with it.</summary>
        public static void Forget(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            Remove(NoteOf(name));
            Remove(FilmOf(name));
        }

        /// <summary>Whoever removes Kadraj does not leave them behind. What is not ours stays, and its folder with it.</summary>
        public static void ForgetAll()
        {
            DirectoryInfo folder = new DirectoryInfo(Folder);
            if (!folder.Exists) return;
            foreach (FileInfo f in folder.GetFiles().Where(f => f.Extension == ".mp4" || f.Extension == ".json" || f.Extension == ".tmp")) Remove(f.FullName);
        }

        static void Remove(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException) { }                     // the next time
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Lets go of what is too old, too much, or left over. Any thread but that of the interface.</summary>
        /// <param name="isStart">Kadraj has just been started: nothing is on its way.</param>
        /// <param name="most">Only another one for tests</param>
        public static void Tidy(bool isStart = false, long most = Most)
        {
            try
            {
                DirectoryInfo folder = new DirectoryInfo(Folder);
                if (!folder.Exists) return;
                if (isStart) foreach (FileInfo f in folder.GetFiles("*.tmp")) Remove(f.FullName);
                // The pictures may lie on a disk that is not there right now.
                bool canTell = Directory.Exists(ShotStore.Folder);
                long all = 0;
                foreach (FileInfo f in folder.GetFiles("*.mp4").OrderByDescending(f => f.LastWriteTimeUtc))
                {
                    string shot = Path.Combine(ShotStore.Folder, Path.GetFileNameWithoutExtension(f.Name) + ".png");
                    all += f.Length;
                    if (all > most || (DateTime.UtcNow - f.LastWriteTimeUtc).TotalDays > LongestDays || canTell && !File.Exists(shot)) Forget(shot);
                }
                foreach (FileInfo f in folder.GetFiles("*.json")) if (!File.Exists(Path.ChangeExtension(f.FullName, ".mp4"))) Remove(f.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------ Pictures

        readonly object sync = new object();
        readonly string film;
        readonly Area place;
        readonly Shot shot;
        readonly List<double> stops = new List<double>();
        Gpu gpu;
        VideoReader reader;
        Resampler resampler;
        /// <summary>For the pictures in the size of the screenshot: there are many while somebody looks for the right one.</summary>
        Surface canvas;
        IntPtr staging;
        bool isDisposed;

        /// <summary>Seconds</summary>
        public readonly double Length;
        /// <summary>When its pictures begin, in seconds before the screenshot, and at last 0 for the screenshot itself. Null until Scan has seen all of them.</summary>
        public double[] Stops { get; private set; }

        /// <summary>Which one of Stops comes closest</summary>
        public int IndexOf(double back)
        {
            int best = Stops.Length - 1;
            for (int i = best - 1; i >= 0 && Math.Abs(Stops[i] - back) < Math.Abs(Stops[best] - back); i--) best = i;
            return best;
        }

        ShotPast(string film, Note note, Shot shot)
        {
            this.film = film;
            this.shot = shot;
            Length = note.Length;
            place = new Area(note.Left, note.Top, note.Right, note.Bottom).Intersect(Area.Unit);
        }

        /// <summary>The seconds before a screenshot; null = there are none, or they do not fit it any more.</summary>
        /// <param name="name">Of its file, without folder and ending</param>
        public static ShotPast Of(string name, Shot shot)
        {
            try
            {
                if (!File.Exists(NoteOf(name)) || !File.Exists(FilmOf(name))) return null;
                Note note = Json.To<Note>(Json.Parse(File.ReadAllText(NoteOf(name))));
                if (note == null || note.Width != shot.Width || note.Height != shot.Height || !(note.Length > 0 && note.Length < 60)) return null;
                ShotPast past = new ShotPast(FilmOf(name), note, shot);
                return past.place.IsEmpty ? null : past;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return null;
        }

        void Open()
        {
            if (gpu != null && gpu.IsLost) Release();
            if (reader != null) return;
            try
            {
                gpu = gpu ?? new Gpu();
                resampler = resampler ?? new Resampler(gpu);
                reader = new VideoReader(gpu, film);
            }
            catch
            {
                Release();
                throw;
            }
        }

        void Release()
        {
            if (staging != IntPtr.Zero) Marshal.Release(staging);
            if (canvas != null) canvas.Dispose();
            if (reader != null) reader.Dispose();
            if (resampler != null) resampler.Dispose();
            if (gpu != null) gpu.Dispose();
            staging = IntPtr.Zero;
            canvas = null;
            reader = null;
            resampler = null;
            gpu = null;
        }

        /// <summary>May take a moment: the picture that is just being made is completed.</summary>
        public void Dispose()
        {
            lock (sync)
            {
                isDisposed = true;
                Release();
            }
        }

        /// <summary>The picture of a moment of the film. A broken one may open and fail only here, and each Windows has another number for that.</summary>
        VideoPicture Read(double seconds)
        {
            VideoPicture p = null;
            try
            {
                Open();
                p = reader.At(seconds);
            }
            catch (COMException e)
            {
                if (!MF.IsAboutMedia(e)) throw;
            }
            if (p == null) throw new UserException(FilmFile.Broken);
            return p;
        }

        /// <summary>What was seen so many seconds before the screenshot, as if that had been taken then. Null after Dispose. MTA threads.</summary>
        public Shot At(double back)
        {
            lock (sync)
            {
                if (isDisposed) return null;
                VideoPicture p = Read(Length - back);
                if (canvas == null) canvas = gpu.CreateCanvas(shot.Width, shot.Height);
                if (staging == IntPtr.Zero) staging = gpu.CreateStaging(shot.Width, shot.Height);
                Draw(p, canvas);
                return new Shot { Pixels = gpu.ReadPixels(canvas, staging), Width = shot.Width, Height = shot.Height, Source = shot.Source, Bounds = shot.Bounds };
            }
        }

        void Draw(VideoPicture p, Surface target)
        {
            resampler.Draw(p, new Area(place.Left * p.VisibleWidth, place.Top * p.VisibleHeight, place.Right * p.VisibleWidth, place.Bottom * p.VisibleHeight), target);
        }

        BitmapSource Small(VideoPicture p, int width, int height)
        {
            using (Surface target = gpu.CreateCanvas(width, height))
            {
                Draw(p, target);
                return Pictures.FromPixels(gpu.ReadPixels(target), width, height);
            }
        }

        /// <summary>
        /// Goes through all of it once, from the beginning: small pictures of its parts, as each one is in the middle, and Stops
        /// at last. Whoever wants a picture meanwhile gets it in between. MTA threads.
        /// </summary>
        /// <param name="made">Which part it is, and its picture. On this thread.</param>
        public void Scan(int parts, int width, int height, Action<int, BitmapSource> made)
        {
            // Finer than the pictures of any display can follow each other
            const double step = 1 / 500.0;
            double last = -1;
            int n = 0;
            for (int i = 0; i < parts; i++)
            {
                BitmapSource small = null;
                lock (sync)
                {
                    if (isDisposed) return;
                    for (; n * step < Length * (i + 1) / parts; n++)
                    {
                        VideoPicture p = Read(n * step);
                        if (p.Time > last)
                        {
                            stops.Add(Math.Max(0, Length - p.Time));
                            last = p.Time;
                        }
                        if (small == null && n * step >= Length * (i + 0.5) / parts) small = Small(p, width, height);
                    }
                }
                if (small != null) made(i, small);
            }
            stops.Add(0);
            Stops = stops.ToArray();
        }
    }
}
