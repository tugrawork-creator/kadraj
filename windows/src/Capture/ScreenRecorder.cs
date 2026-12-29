using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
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
        readonly ComputerSound sound;
        readonly Resampler resampler;
        readonly long interval;
        readonly DirectXPixelFormat format;
        readonly double white;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent firstPicture = new ManualResetEvent(false);
        readonly IDirect3DDevice device;
        GraphicsCaptureItem item;
        readonly Thread thread;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;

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
        /// <summary>How large the source is in the pictures, how large the window itself is, and since when.</summary>
        SizeInt32 size, window;
        long sizeAt, windowAt;
        /// <summary>The yellow frame around what is being recorded.</summary>
        bool hasFrame;
        /// <summary>When the last picture came, when it was last looked whether there still are any, and how long to wait for the next look</summary>
        long pictureAt, lookedAt, patience = 2 * Second;
        /// <summary>The program of Windows that puts the picture of the screen together, while this was opened</summary>
        int painter;
        /// <summary>It was opened again, and nothing has come since.</summary>
        bool isAwaited;
        volatile bool closing;
        bool isGone;
        /// <summary>Since when the display is away, and when it was last looked for; 0 = it is there</summary>
        long awaySince, soughtAt;
        /// <summary>The display as it was opened last</summary>
        IntPtr opened;
        /// <summary>The display is back under another handle: what comes from the old one is over.</summary>
        volatile bool isBack;
        Area content = Area.Unit;

        public readonly int Width, Height;

        /// <summary>
        /// Hears what the computer plays on its usual output: samples (two channels), frames, position. On a thread of the
        /// sound; a stream mixes it with the microphone.
        /// </summary>
        public Action<float[], int, int, long> Listener;
        /// <summary>Hears the other outputs (OtherOutputs) one by one: always the same object for the same one, and as above.</summary>
        public Action<object, float[], int, int, long> OthersListener;

        /// <summary>The newest picture, as large as the film. Read it under gpu.Sync; it changes whenever the screen does.</summary>
        internal Surface Latest { get { return latest; } }
        /// <summary>When that came to the screen, and the ones before it: the film has each of them from then on.</summary>
        internal readonly PictureTimes Times = new PictureTimes();

        /// <summary>The film gets a picture: when that came to the screen, where the film has it, and whether that was during a pause.</summary>
        internal Action<long, long, bool> Wrote;
        /// <summary>
        /// After a pause so long is waited for a newer picture than the last one of the pause. That may still show what the user has
        /// paused for: a computer that has much to do gives the pictures late.
        /// </summary>
        const long Catching = Second * 3 / 20;

        /// <summary>The display was unplugged, the window closed, or the recording is not possible any more.</summary>
        public event Action Ended;
        /// <summary>
        /// How long a display may be away before that is the end (100 ns units). A cable moves, a monitor is switched off and on, or
        /// it sleeps, and some leave Windows then and come back again and again. All displays get other handles each time. Until it
        /// is back the film shows what was seen last.
        /// </summary>
        public long Endures;
        /// <summary>Why it ended; null = the source is gone</summary>
        public Exception Failure { get; private set; }

        /// <summary>The pointer that Windows draws gets into the film. Otherwise the editor draws one of its own.</summary>
        readonly bool withPointer;

        /// <summary>Begins to watch. The recording itself begins with the clock.</summary>
        /// <param name="keeping">Instead of a file: how much is kept in memory, see Save</param>
        public ScreenRecorder(Gpu gpu, CaptureSource source, int fps, bool withSound, string path, RecordingClock clock, bool withPointer = false, Keeping keeping = null)
        {
            this.gpu = gpu;
            this.source = source;
            opened = source.Handle;
            this.clock = clock;
            this.withPointer = withPointer;
            interval = Second / fps;
            resampler = new Resampler(gpu);
            try
            {
                item = NewItem();
                room = size = window = item.Size;
                if (size.Width < 2 || size.Height < 2) throw new InvalidOperationException("GraphicsCaptureItem " + size.Width + "x" + size.Height);

                // Displays in HDR mode: more than 8 bits, in which ordinary white is not 1.
                DisplayDetails display = DisplayDetails.Of(source.Monitor);
                bool advanced = display.IsAdvanced || Environment.GetEnvironmentVariable("KADRAJ_HDR") == "1";
                format = advanced ? DirectXPixelFormat.R16G16B16A16Float : DirectXPixelFormat.B8G8R8A8UIntNormalized;
                white = display.IsAdvanced ? display.White : 1;

                device = GraphicsCapture.Wrap(gpu.Device);
                OpenSession();
                // The first picture says how large the video has to be. Windows 10 counts the invisible edge of a window, too.
                for (int i = 0; i < 100 && pending == null; i++)
                {
                    TakeNewest();
                    if (pending == null) wake.WaitOne(10);
                }
                sizeAt = 0;
                double k = Math.Min(1, LongestSide / (double)Math.Max(size.Width, size.Height));
                Width = Math.Max(64, (int)Math.Round(size.Width * k) & ~1);
                Height = Math.Max(64, (int)Math.Round(size.Height * k) & ~1);
                latest = gpu.CreateCanvas(Width, Height);

                VideoSettings video = new VideoSettings { Codec = VideoCodec.H264, Width = Width, Height = Height, Fps = fps, Quality = 75, KeyframeInterval = fps };
                video.BitRate = Math.Min(80e6, Width * (double)Height * fps * 0.12);
                file = new MovieFile(path, gpu, video, withSound ? 2 : 0, 192000, keeping);

                if (withSound) sound = new ComputerSound(OnSound, OnUsual, OnOther);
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
        /// <summary>Whether Windows draws its yellow frame around the source on the screen.</summary>
        public bool HasFrame { get { return hasFrame; } }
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

        /// <summary>Whether a sound belongs to the recording, and where.</summary>
        bool IsRecorded(int frames, long time, out long position)
        {
            bool starts, ends;
            position = clock.Position(time, out starts);
            clock.Position(time + (long)frames * Second / 48000, out ends);
            return (starts || position < 0 && ends) && Failure == null;
        }

        void OnUsual(float[] samples, int frames, long time, bool jumped)
        {
            long position;
            Action<float[], int, int, long> listener = Listener;
            if (listener != null && IsRecorded(frames, time, out position)) listener(samples, frames, 2, position);
        }

        void OnOther(object who, float[] samples, int frames, long time)
        {
            long position;
            Action<object, float[], int, int, long> listener = OthersListener;
            if (listener != null && IsRecorded(frames, time, out position)) listener(who, samples, frames, 2, position);
        }

        /// <summary>All of it together, for the film.</summary>
        void OnSound(float[] samples, int frames, long time, bool jumped)
        {
            long position;
            if (!IsRecorded(frames, time, out position)) return;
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
            while (pool != null)
            {
                Direct3D11CaptureFrame next = pool.TryGetNextFrame();
                if (next == null) break;
                pictureAt = RecordingClock.Now;
                isAwaited = false;
                patience = 2 * Second;
                SizeInt32 now = next.ContentSize;
                if (IsNew(now, size))
                {
                    size = now;
                    sizeAt = RecordingClock.Now;
                }
                if (size.Width > room.Width || size.Height > room.Height)
                {
                    // New textures cost some pictures. With these, the window can become as large as its display.
                    next.Dispose();
                    MakeRoom();
                    if (!Try(delegate { pool.Recreate(device, format, Buffers, room); })) break;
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
            if (HasEnded()) OpenAgain();
            else if (!isAwaited && HasLostSize()) Reopen();
        }

        GraphicsCaptureItem NewItem()
        {
            return source.IsWindow ? GraphicsCapture.ForWindow(source.Handle) : GraphicsCapture.ForMonitor(source.Handle);
        }

        /// <summary>
        /// The pictures come from two other programs of Windows, its capture service and its window manager. If one of them
        /// crashes, Windows starts it again, but nobody tells us: there simply is no picture any more, as if nothing moved.
        /// </summary>
        bool HasEnded()
        {
            long now = RecordingClock.Now;
            if (isBack)
            {
                isBack = isAwaited = false;
                patience = 2 * Second;
                lookedAt = now;
                return true;
            }
            if (now - pictureAt < Second * 3 / 2 || now - lookedAt < patience) return false;
            lookedAt = now;
            if (!source.Exists) return false;       // there is nothing to open; see IsThere
            if (isAwaited) return true;
            SizeInt32 s;
            if (!AskSize(out s)) return true;
            if (painter == 0 || !Desktop.IsGone((uint)painter)) return false;
            int p = GraphicsCapture.Painter();
            return p != 0 && p != painter;
        }

        /// <summary>False: the capture service does not know it any more.</summary>
        bool AskSize(out SizeInt32 now)
        {
            now = size;
            try
            {
                now = item.Size;
                return true;
            }
            // .NET makes a plain Exception of this one.
            catch (Exception) { return false; }
        }

        /// <summary>What was recorded so far stays, and the last picture until there is a new one.</summary>
        void OpenAgain()
        {
            // The first picture comes at once, also if nothing moves; but not from a window that is minimised.
            if (isAwaited) patience = Math.Min(30 * Second, patience * 2);
            isAwaited = true;
            Try(delegate
            {
                GraphicsCaptureItem next = NewItem();
                CloseSession();
                item = next;
                window = size = item.Size;
                sizeAt = RecordingClock.Now;
                windowAt = 0;
                MakeRoom();
                OpenSession();
            });
        }

        /// <summary>Whatever goes wrong with a capture while it runs, the recording goes on, and it is opened again in a moment.</summary>
        bool Try(Action open)
        {
            try
            {
                open();
                return true;
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                CloseSession();
                isAwaited = true;
                return false;
            }
        }

        /// <summary>
        /// Windows Server 2022 stays with the first size of a window if it is to leave out the yellow frame: it goes on
        /// telling that size and cuts off what lies beyond it. Perhaps the first Windows 11 does so, too.
        /// </summary>
        bool HasLostSize()
        {
            if (hasFrame || !source.IsWindow) return false;
            long now = RecordingClock.Now;
            SizeInt32 s;
            if (!AskSize(out s)) return false;
            if (IsNew(s, window))
            {
                window = s;
                windowAt = now;
            }
            // Usually the pictures tell a new size at about the same time as the window.
            if (windowAt == 0 || sizeAt > windowAt - Second / 2 || now - windowAt < Second * 2 / 5 || Desktop.IsIconic(source.Handle)) return false;
            RectI visible;
            return Desktop.VisibleBounds(source.Handle, out visible) && (Math.Abs(visible.Width - size.Width) > 2 || Math.Abs(visible.Height - size.Height) > 2);
        }

        /// <summary>Goes on with the frame. It is only on the screen, not in the pictures.</summary>
        void Reopen()
        {
            if (pending != null) pending.Dispose();
            pending = null;
            CloseSession();
            size = window;
            sizeAt = RecordingClock.Now;
            MakeRoom();
            hasFrame = true;
            Try(OpenSession);
        }

        void MakeRoom()
        {
            RectI display = source.Display;
            room = Larger(Larger(room, size), new SizeInt32 { Width = display.Width, Height = display.Height });
        }

        void OpenSession()
        {
            painter = GraphicsCapture.Painter();
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, format, Buffers, room);
            pool.FrameArrived += OnFrame;
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = withPointer;
            if (!hasFrame) hasFrame = GraphicsCapture.HideBorder(session) == null;
            session.StartCapture();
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
                if (!belongs && clock.HasJustResumed(RecordingClock.Now, Catching)) return Second / 100;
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
            bool belongs;
            clock.Position(pendingTime, out belongs);
            bool isStray = !belongs && last >= 0 && clock.HasResumed;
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
            Action<long, long, bool> wrote = Wrote;
            if (wrote != null) wrote(pendingTime, at, isStray);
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
                    lock (gpu.Sync)
                    {
                        gpu.Context.CopySubresourceRegion(latest.Texture, 0, 0, 0, 0, texture, 0, ref box);
                        Times.Add(pendingTime);
                    }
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
                    Times.Add(pendingTime);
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

        // ------------------------------------------------------------------ Kept in memory

        /// <summary>See MovieFile.BeginningFor.</summary>
        public long BeginningFor(long moment)
        {
            return file.BeginningFor(moment);
        }

        /// <summary>See MovieFile.Hold.</summary>
        public void Hold()
        {
            file.Hold();
        }

        public void LetGo()
        {
            file.LetGo();
        }

        /// <summary>See MovieFile.WaitFor.</summary>
        public void WaitFor(long moment, bool isSilent = false)
        {
            file.WaitFor(moment, clock, 0, sound != null ? sound.Delay : 0, isSilent);
        }

        /// <summary>See MovieFile.Save.</summary>
        public bool Save(string path, long from, long until, bool isSilent = false)
        {
            return file.Save(path, from, until, isSilent);
        }

        /// <summary>How much is kept right now (100 ns units).</summary>
        public long Kept { get { return file.Kept; } }

        // ------------------------------------------------------------------ End

        /// <summary>Call regularly while recording.</summary>
        public void Tend()
        {
            // Windows would only tell a thread that handles messages.
            if (!isGone && !IsThere())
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

        /// <summary>Whether to go on: the source is there, or it is a display that may still come back.</summary>
        bool IsThere()
        {
            bool exists = source.Exists;
            if (source.IsWindow || Endures == 0) return exists;
            long now = RecordingClock.Now;
            if (!exists)
            {
                if (awaySince == 0) awaySince = now;
                // It may sleep all night, and all of Windows waits while the displays are listed.
                if (now - soughtAt >= (now - awaySince < 60 * Second ? Second / 2 : 5 * Second))
                {
                    soughtAt = now;
                    if (exists = source.Renew()) opened = IntPtr.Zero;
                }
                if (!exists) return now - awaySince < Endures;
            }
            awaySince = 0;
            if (opened != source.Handle)
            {
                opened = source.Handle;
                isBack = true;
                wake.Set();
            }
            return true;
        }

        /// <summary>Since when the display is away, by RecordingClock.Now; 0 = it is there.</summary>
        public long AwaySince { get { return Interlocked.Read(ref awaySince); } }

        /// <summary>After the clock has been stopped: waits for the last picture of the film. "Latest" stays as it is from then on.</summary>
        public bool WaitForLast(int milliseconds)
        {
            wake.Set();
            return thread.Join(milliseconds);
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

        /// <summary>
        /// The part of Windows that takes the pictures runs elsewhere and may have ended by itself. Then nothing here can be
        /// closed any more, and that must not cost the recording.
        /// </summary>
        void CloseSession()
        {
            GraphicsCaptureSession oldSession = session;
            Direct3D11CaptureFramePool oldPool = pool;
            session = null;
            pool = null;
            Quietly(delegate { if (oldSession != null) oldSession.Dispose(); });
            Quietly(delegate { if (oldPool != null) oldPool.FrameArrived -= OnFrame; });
            Quietly(delegate { if (oldPool != null) oldPool.Dispose(); });
        }

        static void Quietly(Action close)
        {
            try
            {
                close();
            }
            // .NET makes a plain Exception of some errors of Windows.
            catch (Exception e) { CrashLog.Write(e); }
        }

        public void Dispose()
        {
            closing = true;
            wake.Set();
            if (thread != null) thread.Join(5000);
            if (sound != null) sound.Dispose();
            CloseSession();
            Quietly(delegate { if (pending != null) pending.Dispose(); });
            pending = null;
            if (file != null) file.Dispose();
            if (raw != null) raw.Dispose();
            if (latest != null) latest.Dispose();
            resampler.Dispose();
        }
    }
}
