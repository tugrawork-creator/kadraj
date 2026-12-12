using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Rendering;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace Kadraj.Capture
{
    /// <summary>
    /// Records a display or a window, and what the computer plays. The mouse pointer is left out: Kadraj draws its own.
    ///
    /// Windows hands over a picture whenever something has changed. They keep the time at which they were on the screen;
    /// how busy the computer is at that moment makes no difference.
    /// </summary>
    sealed class ScreenRecorder : IDisposable
    {
        /// <summary>The encoders of most graphics cards refuse larger H.264 pictures.</summary>
        const int LongestSide = 4096;
        const long Second = RecordingClock.Second;
        const int Buffers = 3;
        /// <summary>A still picture is repeated after this time.</summary>
        const long Idle = Second / 5;
        /// <summary>Changes may come this much before their turn, and the next one is waited for this long after it.</summary>
        const long Early = Second / 500, Grace = Second / 125;

        readonly Gpu gpu;
        readonly CaptureSource source;
        readonly RecordingClock clock;
        readonly MovieFile file;
        readonly SoundCapture sound;
        readonly Resampler resampler;
        readonly long interval;
        readonly DirectXPixelFormat format;
        readonly double white;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent firstPicture = new ManualResetEvent(false);
        readonly IDirect3DDevice device;
        readonly GraphicsCaptureItem item;
        readonly Direct3D11CaptureFramePool pool;
        readonly GraphicsCaptureSession session;
        readonly Thread thread;

        /// <summary>The newest picture as it goes into the file, and as it came if it has another size.</summary>
        readonly Surface latest;
        Surface raw;
        Direct3D11CaptureFrame pending;
        SizeInt32 pendingSize;
        long pendingTime, last = -1, due;
        /// <summary>The textures that the pictures come in. They only grow.</summary>
        SizeInt32 room;
        /// <summary>How many pictures may still come in smaller ones.</summary>
        int late;
        /// <summary>How large the source is, and what the pictures and the window said last about it.</summary>
        SizeInt32 size, told, measured;
        long toldAt, measuredAt;
        bool isSilent;
        volatile bool closing;
        bool isGone;
        Area content = Area.Unit;

        public readonly int Width, Height;

        /// <summary>The display was unplugged, the window closed, or the recording is not possible any more.</summary>
        public event Action Ended;
        /// <summary>Why it ended; null = the source is gone</summary>
        public Exception Failure { get; private set; }

        /// <summary>Begins to watch. The recording itself begins with the clock.</summary>
        public ScreenRecorder(Gpu gpu, CaptureSource source, int fps, bool withSound, string path, RecordingClock clock)
        {
            this.gpu = gpu;
            this.source = source;
            this.clock = clock;
            interval = Second / fps;
            resampler = new Resampler(gpu);
            try
            {
                item = source.IsWindow ? GraphicsCapture.ForWindow(source.Handle) : GraphicsCapture.ForMonitor(source.Handle);
                size = told = measured = item.Size;
                if (size.Width < 2 || size.Height < 2) throw new InvalidOperationException("GraphicsCaptureItem " + size.Width + "x" + size.Height);
                double k = Math.Min(1, LongestSide / (double)Math.Max(size.Width, size.Height));
                Width = Math.Max(64, (int)Math.Round(size.Width * k) & ~1);
                Height = Math.Max(64, (int)Math.Round(size.Height * k) & ~1);
                latest = gpu.CreateCanvas(Width, Height);

                // Displays in HDR mode: more than 8 bits, in which ordinary white is not 1.
                DisplayDetails display = DisplayDetails.Of(source.Monitor);
                bool advanced = display.IsAdvanced || Environment.GetEnvironmentVariable("KADRAJ_HDR") == "1";
                format = advanced ? DirectXPixelFormat.R16G16B16A16Float : DirectXPixelFormat.B8G8R8A8UIntNormalized;
                white = display.IsAdvanced ? display.White : 1;

                VideoSettings video = new VideoSettings { Codec = VideoCodec.H264, Width = Width, Height = Height, Fps = fps, Quality = 75, KeyframeInterval = fps };
                video.BitRate = Math.Min(80e6, Width * (double)Height * fps * 0.12);
                file = new MovieFile(path, gpu, video, withSound ? 2 : 0, 192000);

                device = GraphicsCapture.Wrap(gpu.Device);
                room = size;
                pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, format, Buffers, room);
                pool.FrameArrived += OnFrame;
                session = pool.CreateCaptureSession(item);
                session.IsCursorCaptureEnabled = false;
                GraphicsCapture.HideBorder(session);
                session.StartCapture();
                if (withSound) sound = SoundCapture.Computer(OnSound);
            }
            catch
            {
                Dispose();
                throw;
            }
            thread = new Thread(Run);
            thread.Name = "Screen";
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public bool WaitForPicture(int milliseconds)
        {
            return firstPicture.WaitOne(milliseconds);
        }

        /// <summary>Whether the computer played something.</summary>
        public bool HasSound { get { return file.HasSound; } }
        public string EncoderName { get { return file.EncoderName; } }

        /// <summary>Where the source lies in the picture (fractions): smaller than all of it after a window has changed its shape.</summary>
        public Area Content
        {
            get { lock (firstPicture) return content; }
        }

        void OnFrame(Direct3D11CaptureFramePool sender, object e)
        {
            wake.Set();
        }

        void OnSound(float[] samples, int frames, long time, bool jumped)
        {
            bool starts, ends;
            long position = clock.Position(time, out starts);
            clock.Position(time + (long)frames * Second / 48000, out ends);
            if (!starts && !(position < 0 && ends) || Failure != null) return;
            try
            {
                file.WriteSound(samples, 0, frames, position, jumped);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        void Fail(Exception e)
        {
            if (Failure != null) return;
            Failure = e;
            Action ended = Ended;
            if (ended != null && !closing) ended();
        }

        // ------------------------------------------------------------------ Pictures

        void Run()
        {
            try
            {
                while (!closing)
                {
                    TakeNewest();
                    long wait = Second;
                    if (!clock.HasStarted)
                    {
                        if (pending != null) firstPicture.Set();
                    }
                    else wait = Write();
                    if (clock.HasStopped) break;
                    if (wait > 0) wake.WaitOne((int)Math.Min(1000, wait / 10000 + 1));
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        void TakeNewest()
        {
            while (true)
            {
                Direct3D11CaptureFrame next = pool.TryGetNextFrame();
                if (next == null) return;
                Measure(next);
                if (size.Width > room.Width || size.Height > room.Height)
                {
                    // New textures cost some pictures. With these, the window can become as large as its display.
                    next.Dispose();
                    RectI display = source.Display;
                    room = Larger(Larger(room, size), new SizeInt32 { Width = display.Width, Height = display.Height });
                    pool.Recreate(device, format, Buffers, room);
                    late = Buffers + 1;
                    continue;
                }
                if (late > 0)
                {
                    late--;
                    TextureDesc texture = GraphicsCapture.Describe(next.Surface);
                    if (texture.Width < size.Width || texture.Height < size.Height)
                    {
                        next.Dispose();     // a part of it is missing
                        continue;
                    }
                }
                if (pending != null) pending.Dispose();
                pending = next;
                pendingSize = size;
                pendingTime = next.SystemRelativeTime.Ticks;
            }
        }

        /// <summary>
        /// How large the source is in this picture. Some versions of Windows 10 do not tell it with the pictures, if they
        /// are to come without the pointer or the frame; then the window itself has to be asked.
        /// </summary>
        void Measure(Direct3D11CaptureFrame picture)
        {
            long now = RecordingClock.Now;
            SizeInt32 s = picture.ContentSize;
            if (IsNew(s, told))
            {
                size = told = s;
                toldAt = now;
                isSilent = false;
            }
            if (!source.IsWindow) return;
            s = item.Size;
            if (IsNew(s, measured))
            {
                measured = s;
                measuredAt = now;
            }
            if (measuredAt <= toldAt || !IsNew(measured, size) || !isSilent && now - measuredAt < Second / 5) return;
            isSilent = true;
            size = measured;
        }

        static bool IsNew(SizeInt32 now, SizeInt32 before)
        {
            return now.Width > 0 && now.Height > 0 && (now.Width != before.Width || now.Height != before.Height);
        }

        static SizeInt32 Larger(SizeInt32 a, SizeInt32 b)
        {
            return new SizeInt32 { Width = Math.Max(a.Width, b.Width), Height = Math.Max(a.Height, b.Height) };
        }

        /// <summary>Writes what is due and gives the time until the next thing is (100 ns units).</summary>
        long Write()
        {
            long now = clock.Position(RecordingClock.Now);
            if (clock.HasStopped)
            {
                // The last change still counts, however early it comes.
                bool belongs;
                long at = clock.Position(pendingTime, out belongs);
                if (pending != null && (belongs || last < 0)) WritePending(Math.Min(at, now - Second / 1000), true);
                return 0;
            }
            if (last < 0)
            {
                if (pending == null) return Second;
                return WritePending(0, false);
            }
            if (pending != null)
            {
                bool belongs;
                long shown = clock.Position(pendingTime, out belongs);
                // What changes during a pause is not shown before it goes on; what came earlier has nothing to wait for.
                if (clock.IsPaused) return belongs ? WritePending(shown, false) : Second / 50;
                if (shown >= due - Early) return WritePending(shown, false);
                if (now >= due + Grace) return WritePending(due, false);
                return due + Grace - now;
            }
            if (now - last >= Idle)
            {
                // A little in the past, because the next change may be on its way already.
                EncoderFrame f = file.Rent();
                if (f == null) return Second / 200;
                last = Math.Max(last + 1, now - Second / 100);
                Encode(f);
            }
            return last + Idle - now;
        }

        long WritePending(long at, bool wait)
        {
            EncoderFrame f = file.Rent();
            for (int tries = 0; f == null && wait && tries < 200; tries++)
            {
                Thread.Sleep(5);
                f = file.Rent();
            }
            // The encoder is busy: a newer picture will take the place of this one.
            if (f == null) return Second / 500;
            try
            {
                Convert(pending);
            }
            catch
            {
                file.Return(f);
                throw;
            }
            pending.Dispose();
            pending = null;
            at = Math.Max(at, last + 1);
            due = last < 0 || at - due > interval ? at + interval : due + interval;
            last = at;
            Encode(f);
            return Math.Min(Idle, due - at);
        }

        void Encode(EncoderFrame f)
        {
            FrameRenderer.ToNv12(gpu, latest, f.Luma, f.Chroma);
            file.WritePicture(f, last);
        }

        /// <summary>Copies a captured picture into "latest".</summary>
        void Convert(Direct3D11CaptureFrame frame)
        {
            TextureDesc whole = GraphicsCapture.Describe(frame.Surface);
            int width = Math.Min((int)whole.Width, pendingSize.Width), height = Math.Min((int)whole.Height, pendingSize.Height);
            IntPtr texture = GraphicsCapture.TextureOf(frame.Surface);
            try
            {
                bool advanced = format == DirectXPixelFormat.R16G16B16A16Float;
                Box box = new Box { Right = (uint)width, Bottom = (uint)height, Back = 1 };
                // One odd row or column of pixels is simply cut off.
                bool same = (width & ~1) == Width && (height & ~1) == Height;
                if (same && !advanced)
                {
                    box.Right = (uint)Width;
                    box.Bottom = (uint)Height;
                    lock (gpu.Sync) gpu.Context.CopySubresourceRegion(latest.Texture, 0, 0, 0, 0, texture, 0, ref box);
                    SetContent(Area.Unit);
                    return;
                }
                if (raw == null || raw.Width != width || raw.Height != height)
                {
                    if (raw != null) raw.Dispose();
                    raw = null;
                    raw = gpu.CreateCanvas(width, height);
                }
                lock (gpu.Sync)
                {
                    if (advanced)
                    {
                        // Linear light with ordinary white at "white"; what is brighter is cut off.
                        IntPtr view = gpu.CreateView(texture, D3D.FormatRgba16Float);
                        Constants c = new Constants();
                        c.SetCanvas(width, height);
                        c.Quad = new Float4(0, 0, width, height);
                        c.A = new Float4(1.0 / whole.Width, 1.0 / whole.Height, 0, 0);
                        c.B = new Float4(1 / white, 0, 0, 0);
                        gpu.Begin(raw.Target, width, height);
                        gpu.Draw("Copy", ref c, false, view);
                        gpu.End();
                        D3D.Release(ref view);
                    }
                    else gpu.Context.CopySubresourceRegion(raw.Texture, 0, 0, 0, 0, texture, 0, ref box);
                    Fit(width, height);
                }
            }
            finally
            {
                Marshal.Release(texture);
            }
        }

        /// <summary>Draws "raw" into the middle of "latest", as large as possible.</summary>
        void Fit(int width, int height)
        {
            double k = Math.Min(Width / (double)width, Height / (double)height), w = width * k, h = height * k;
            if (Math.Abs(w - Width) < 2) w = Width;
            if (Math.Abs(h - Height) < 2) h = Height;
            Area target = new Area((Width - w) / 2, (Height - h) / 2, (Width + w) / 2, (Height + h) / 2);
            Resampling r = new Resampling(new Area(0, 0, width, height), target, false, Width, Height);
            resampler.Rows(r, raw, 0);
            gpu.Begin(latest.Target, Width, Height);
            gpu.Context.ClearRenderTargetView(latest.Target, new[] { 0f, 0f, 0f, 1f });
            Constants c = new Constants();
            c.SetCanvas(Width, Height);
            resampler.Columns(ref c, r, 0, 0);
            gpu.End();
            SetContent(new Area(target.Left / Width, target.Top / Height, target.Right / Width, target.Bottom / Height));
        }

        void SetContent(Area area)
        {
            lock (firstPicture) content = area;
        }

        // ------------------------------------------------------------------ End

        /// <summary>Call regularly while recording.</summary>
        public void Tend()
        {
            // Windows would only tell a thread that handles messages.
            if (!isGone && !source.Exists)
            {
                isGone = true;
                Action ended = Ended;
                if (ended != null) ended();
            }
            try
            {
                if (Failure == null) file.FillSilence(clock.Position(RecordingClock.Now));
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>Completes the file after the clock has been stopped. Takes a moment.</summary>
        public void Finish()
        {
            wake.Set();
            thread.Join(5000);
            // The last sound is still on its way.
            if (sound != null)
            {
                Thread.Sleep(60);
                sound.Dispose();
            }
            CloseSession();
            file.Finish(clock.Position(long.MaxValue));
        }

        void CloseSession()
        {
            if (session != null) session.Dispose();
            if (pool != null)
            {
                pool.FrameArrived -= OnFrame;
                pool.Dispose();
            }
        }

        public void Dispose()
        {
            closing = true;
            wake.Set();
            if (thread != null) thread.Join(5000);
            if (sound != null) sound.Dispose();
            try
            {
                CloseSession();
            }
            catch (COMException) { }
            catch (ObjectDisposedException) { }
            if (pending != null) pending.Dispose();
            pending = null;
            if (file != null) file.Dispose();
            if (raw != null) raw.Dispose();
            if (latest != null) latest.Dispose();
            resampler.Dispose();
        }
    }
}
