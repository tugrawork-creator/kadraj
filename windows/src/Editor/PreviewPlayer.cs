using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;
using Microsoft.Win32.SafeHandles;

namespace Kadraj.Editor
{
    /// <summary>
    /// Draws the edited video for the editor and plays its sound, on a thread of its own. The interface only says what it
    /// wants to see; when it changes its mind faster than pictures can be made, the last word counts. All public members
    /// belong to the thread of the interface.
    /// </summary>
    sealed class PreviewPlayer : IDisposable
    {
        /// <summary>The same moments as in an export with 60 pictures per second.</summary>
        const double Rate = 60, SoftwareRate = 30;
        const int LargestSide = 2560, SoftwareSide = 1280, SmallestSide = 64;

        sealed class Wish
        {
            public Project Project;
            public double Time;
            public bool IsPlaying;
            public int Run, Width, Height;
        }

        readonly string folder;
        readonly RecordingEvents events;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly Thread thread;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile Wish wish;
        volatile bool closing, isTaken;

        Project project;
        double time;
        bool isPlaying, isClosed;
        int run, width, height;

        /// <summary>A picture was shown: its run (see Show) and its time in the edited video.</summary>
        public event Action<int, double> Shown;
        /// <summary>The playing stopped by itself, at the end or because of an error: its run and where.</summary>
        public event Action<int, double> Ended;
        /// <summary>Picture, IsLoading, LoadError or Issue is another one.</summary>
        public event Action Changed;

        public WriteableBitmap Picture { get; private set; }
        public bool IsLoading { get; private set; }
        /// <summary>Why there is no picture at all.</summary>
        public string LoadError { get; private set; }
        /// <summary>Why the picture shown is not the newest one.</summary>
        public string Issue { get; private set; }
        /// <summary>There is no graphics card: smaller and fewer pictures.</summary>
        public bool IsSlow { get; private set; }

        public PreviewPlayer(string folder, RecordingEvents events)
        {
            this.folder = folder;
            this.events = events;
            IsLoading = true;
            thread = new Thread(Work);
            thread.Name = "Preview";
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        // ------------------------------------------------------------------ Wishes

        /// <param name="run">A new number means: begin anew at this time. While playing, everything else only changes what is drawn.</param>
        public void Show(Project project, double time, bool isPlaying, int run)
        {
            this.project = project;
            this.time = time;
            this.isPlaying = isPlaying;
            this.run = run;
            Listen();
            Send();
        }

        Job<CharacterMotion> listening;

        /// <summary>
        /// A character needs to hear the voice of the whole recording first, and to be made ready itself. Until then its card is
        /// empty.
        /// </summary>
        void Listen()
        {
            if (project.Character == null || listening != null || isClosed) return;
            Project p = project;
            Figure figure = Cast.Of(p.Character, folder);
            if (events.Motion != null && figure.IsReady) return;
            listening = new Job<CharacterMotion>("Voice", delegate(CancellationToken cancel, Action<int, double> tell)
            {
                figure.GetReady();
                return CharacterMotion.Of(p, events, folder, cancel);
            }, delegate(CharacterMotion motion, Exception problem)
            {
                // If that failed nobody tries again: it would fail each time.
                if (problem != null) CrashLog.Write(problem);
                else
                {
                    listening = null;
                    // By now somebody else may be wanted.
                    Listen();
                }
                Send();
            });
        }

        /// <summary>The room for the picture, in pixels of the display.</summary>
        public void SetRoom(int width, int height)
        {
            if (this.width == width && this.height == height) return;
            this.width = width;
            this.height = height;
            Send();
        }

        /// <summary>Tries again after an error.</summary>
        public void Retry()
        {
            LoadError = Issue = null;
            IsLoading = Picture == null;
            Raise(Changed);
            Send();
        }

        void Send()
        {
            if (isClosed || project == null || width < 2 || height < 2) return;
            wish = new Wish { Project = project, Time = time, IsPlaying = isPlaying, Run = run, Width = width, Height = height };
            wake.Set();
        }

        /// <summary>Returns once all files are closed.</summary>
        public void Dispose()
        {
            if (isClosed) return;
            isClosed = closing = true;
            if (listening != null)
            {
                listening.Cancel();
                listening.Wait(5000);
            }
            wake.Set();
            thread.Join(5000);
        }

        static void Raise(Action e)
        {
            if (e != null) e();
        }

        /// <summary>The largest canvas of the project's proportions that has room in so many pixels.</summary>
        public static void CanvasIn(Project project, double width, double height, int largestSide, out int canvasWidth, out int canvasHeight)
        {
            Scene.CanvasSize(project, 10000, out canvasWidth, out canvasHeight);
            double side = Math.Max(canvasWidth, canvasHeight) * Math.Min(width / canvasWidth, height / canvasHeight);
            Scene.CanvasSize(project, Maths.Clamp(Math.Floor(side + 1e-6), SmallestSide, largestSide), out canvasWidth, out canvasHeight);
        }

        // ------------------------------------------------------------------ The thread

        Gpu gpu;
        FrameRenderer renderer;
        VideoReader screen, camera;
        Surface canvas;
        IntPtr staging, pixels;
        Scene scene;
        AudioMix mix;
        bool hasTriedMix;
        Project mixed;
        SoundOutput sound;
        readonly Stopwatch watch = new Stopwatch();
        double begin, shownTime;
        long frame;
        int startedRun = -1, endedRun = -1;

        void Work()
        {
            IntPtr timer = Desktop.CreateExactTimer();
            AutoResetEvent tick = new AutoResetEvent(false);
            tick.SafeWaitHandle.Dispose();
            tick.SafeWaitHandle = new SafeWaitHandle(timer, true);
            WaitHandle[] signals = { wake, tick };
            Wish last = null;
            int losses = 0;
            try
            {
                while (!closing)
                {
                    Wish w = wish;
                    bool isRunning = w != null && w.IsPlaying && w.Run != endedRun;
                    if (w == null || w == last && !isRunning)
                    {
                        wake.WaitOne();
                        continue;
                    }
                    try
                    {
                        double wait = Step(w, w != last);
                        last = w;
                        losses = 0;
                        if (wait <= 0) continue;
                        Desktop.SetTimer(timer, (long)(wait * 1e7));
                        WaitHandle.WaitAny(signals, 1000);
                    }
                    catch (Exception e)
                    {
                        bool isLost = gpu != null && gpu.IsLost;
                        Release();
                        // The driver of the graphics card was started anew: so do we.
                        last = isLost && losses++ < 3 ? null : w;
                        if (last == null) continue;
                        endedRun = w.Run;
                        Report(w, e);
                    }
                }
            }
            finally
            {
                Release();
                tick.Dispose();
            }
        }

        void Release()
        {
            StopSound();
            if (mix != null) mix.Dispose();
            mix = null;
            hasTriedMix = false;
            if (screen != null) screen.Dispose();
            if (camera != null) camera.Dispose();
            screen = camera = null;
            ReleaseCanvas();
            if (renderer != null) renderer.Dispose();
            renderer = null;
            scene = null;
            if (gpu != null) gpu.Dispose();
            gpu = null;
            startedRun = -1;
        }

        void ReleaseCanvas()
        {
            if (canvas != null) canvas.Dispose();
            canvas = null;
            D3D.Release(ref staging);
            Marshal.FreeHGlobal(pixels);
            pixels = IntPtr.Zero;
        }

        void Report(Wish w, Exception e)
        {
            string text = e is UserException ? e.Message : e.Message.Trim();
            bool isOurs = e is UserException;
            double at = shownTime;
            if (!isOurs) CrashLog.Write(e);
            dispatcher.BeginInvoke(new Action(delegate
            {
                if (isClosed) return;
                IsLoading = false;
                if (Picture == null) LoadError = isOurs ? text : Text.Format("Önizleme hazırlanamadı: %@", text);
                else Issue = isOurs ? text : Text.Format("Önizleme güncellenemedi: %@", text);
                if (w.IsPlaying && Ended != null) Ended(w.Run, at);
                Raise(Changed);
            }));
        }

        /// <summary>Draws what is wanted now. Returns how many seconds nothing new is to be done.</summary>
        double Step(Wish w, bool isNew)
        {
            if (isNew) Prepare(w);
            double duration = w.Project.OutputDuration;
            if (!w.IsPlaying || w.Run == endedRun)
            {
                if (startedRun >= 0) StopSound();
                startedRun = -1;
                Draw(w, w.IsPlaying ? duration : w.Time, false);
                return 0;
            }
            if (startedRun != w.Run) Start(w);
            double now = Now(), rate = gpu.IsSoftware ? SoftwareRate : Rate;
            if (now >= duration)
            {
                StopSound();
                startedRun = -1;
                endedRun = w.Run;
                Draw(w, duration, true);
                return 0;
            }
            long next = (long)Math.Floor(now * rate + 1e-4);
            if (next == frame && !isNew) return (next + 1) / rate - now;
            frame = next;
            Draw(w, Math.Max(w.Time, next / rate), false);
            return (next + 1) / rate - Now();
        }

        // ------------------------------------------------------------------ Time and sound

        void Start(Wish w)
        {
            StopSound();
            startedRun = w.Run;
            begin = w.Time;
            frame = -1;
            if (!hasTriedMix)
            {
                hasTriedMix = true;
                mixed = null;
                try
                {
                    mix = new AudioMix(w.Project, folder);
                }
                catch (Exception e)
                {
                    // The picture can be edited without the sound.
                    CrashLog.Write(e);
                }
            }
            if (mix != null && mix.HasSound)
            {
                if (mixed == null || !Json.Same(mixed.Clips, w.Project.Clips)) mix.SetClips(w.Project.TimeMap);
                mixed = w.Project;
                mix.SetVolumes(w.Project.Audio);
                Sound();
            }
            watch.Restart();
        }

        void Sound()
        {
            mix.Seek((long)Math.Round(begin * AudioMix.Rate));
            sound = new SoundOutput(mix.Read);
        }

        void StopSound()
        {
            if (sound != null) sound.Dispose();
            sound = null;
        }

        /// <summary>Where the playing has got to. What is heard decides; without sound it is the clock.</summary>
        double Now()
        {
            if (sound != null)
            {
                double heard = sound.Heard;
                // Wireless headphones take a while to wake up.
                if (sound.Failure == 0 && (heard > 0 || watch.Elapsed.TotalSeconds < 3)) return begin + heard;
                StopSound();
                begin += heard;
                watch.Restart();
                // The device was unplugged: go on with the one that Windows uses now.
                if (heard > 0) Sound();
            }
            return begin + (sound != null ? 0 : watch.Elapsed.TotalSeconds);
        }

        // ------------------------------------------------------------------ Pictures

        void Prepare(Wish w)
        {
            if (gpu != null && gpu.IsLost) throw new InvalidOperationException("The graphics device is lost");
            if (gpu == null) gpu = new Gpu();
            IsSlow = gpu.IsSoftware;
            if (renderer == null) renderer = new FrameRenderer(gpu) { IsPatient = false };
            if (screen == null) screen = Open(w.Project.Screen.File);
            if (mix != null) mix.SetVolumes(w.Project.Audio);

            int width, height;
            CanvasIn(w.Project, w.Width, w.Height, gpu.IsSoftware ? SoftwareSide : LargestSide, out width, out height);
            if (canvas == null || canvas.Width != width || canvas.Height != height)
            {
                ReleaseCanvas();
                canvas = gpu.CreateCanvas(width, height);
                TextureDesc d = new TextureDesc(width, height, D3D.FormatBgra8Typeless, 0) { Usage = D3D.UsageStaging, CpuAccess = D3D.CpuRead };
                staging = gpu.CreateTexture(ref d, IntPtr.Zero);
                pixels = Marshal.AllocHGlobal(width * 4 * height);
            }
            if (scene == null || scene.Project != w.Project || scene.Width != width || scene.Height != height || scene.Motion != Scene.MotionOf(w.Project, events))
                scene = new Scene(w.Project, events, width, height, scene);
            if (camera == null && scene.HasCamera && w.Project.ShowsCameraFilm) camera = Open(w.Project.Camera.File);
        }

        VideoReader Open(string file)
        {
            string path = Path.Combine(folder, file);
            if (!File.Exists(path))
                throw new UserException(Text.Format("Ekran kaydı dosyası (%@) bulunamadı. Proje klasörü taşınmış ya da silinmiş olabilir.", file));
            try
            {
                return new VideoReader(gpu, path);
            }
            catch (COMException e)
            {
                throw new UserException(VideoReader.Explain(e, file));
            }
        }

        unsafe void Draw(Wish w, double at, bool isEnd)
        {
            // At the end it is still the last picture, and not the first one behind the cut.
            double source = w.Project.TimeMap.SourceTime(Math.Min(at, Math.Max(0, w.Project.OutputDuration - 0.001)));
            // Shortly before it appears the camera's film is wound on, so that the picture does not stop for it.
            renderer.Draw(scene, screen.At(source), camera != null && scene.Layouts.ShowsCamera(source, 1) ? camera.At(source) : null, source, canvas);
            int width = canvas.Width, height = canvas.Height, stride = width * 4;
            lock (gpu.Sync)
            {
                gpu.Context.CopyResource(staging, canvas.Texture);
                MappedSubresource m;
                MF.Check(gpu.Context.Map(staging, 0, D3D.MapRead, 0, out m));
                for (int y = 0; y < height; y++)
                    Buffer.MemoryCopy((byte*)m.Data + (long)m.RowPitch * y, (byte*)pixels + (long)stride * y, stride, stride);
                gpu.Context.Unmap(staging, 0);
            }
            shownTime = at;
            isTaken = false;
            IntPtr data = pixels;
            dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate { Take(w, at, isEnd, data, width, height); }));
            // The memory is written again for the next picture: wait until the interface has taken this one.
            while (!isTaken && !closing) wake.WaitOne();
            // Perhaps that was a new wish and not (only) the answer.
            wake.Set();
        }

        void Take(Wish w, double at, bool isEnd, IntPtr data, int width, int height)
        {
            if (isClosed) return;
            if (w.IsPlaying && !isPlaying)
            {
                // It was paused while this one was drawn. The playhead stays on the picture before it, so that one has to stay, too.
                isTaken = true;
                wake.Set();
                return;
            }
            bool isNew = Picture == null || Picture.PixelWidth != width || Picture.PixelHeight != height;
            if (isNew) Picture = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            Picture.WritePixels(new Int32Rect(0, 0, width, height), data, width * 4 * height, width * 4);
            isTaken = true;
            wake.Set();
            if (isNew || IsLoading || Issue != null || LoadError != null)
            {
                IsLoading = false;
                Issue = LoadError = null;
                Raise(Changed);
            }
            if (isEnd && Ended != null) Ended(w.Run, at);
            else if (!isEnd && Shown != null) Shown(w.Run, at);
        }
    }
}
