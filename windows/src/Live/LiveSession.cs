using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Live
{
    /// <summary>
    /// The stream of a recording: while the films go to the disk as always, this draws the same picture the editor would
    /// (background, the screen with its corners and shadow, the camera, Kadraj's own pointer) at a steady rate, encodes it
    /// with a constant bit rate and sends it, together with the computer's sound and the microphone, to LiveOutput.
    ///
    /// The picture follows the newest one of the screen; the pointer is drawn from the last seconds of the mouse, as the
    /// editor draws it. There are no zooms in a stream (yet): nobody knows where the next click will be.
    /// Times of the stream are those of its own clock, so a paused recording does not stop the stream; its sound is
    /// silent then, because nothing is recorded.
    /// </summary>
    sealed class LiveSession : IDisposable
    {
        /// <summary>The pointer of so many seconds before is drawn, besides the newest.</summary>
        const double Memory = 4;
        const long Second = RecordingClock.Second;

        readonly Gpu gpu;
        /// <summary>The newest picture of the screen; called under gpu.Sync.</summary>
        readonly Func<Surface> latest;
        /// <summary>What the mouse did from a second of the recording on (InputTracker.SnapshotSince); null: no pointer.</summary>
        readonly Func<double, RecordingEvents> mouse;
        readonly RecordingClock clock;
        readonly Project look;
        readonly LiveSettings settings;
        readonly SoundMixer mixer = new SoundMixer();
        readonly AudioEncoder audio;
        readonly LiveOutput output;
        readonly VideoEncoder video;
        readonly FrameRenderer renderer;
        readonly Surface canvas;
        readonly VideoPicture screenPicture;
        readonly Stopwatch time = new Stopwatch();
        readonly Thread pictures, sound;
        readonly object cameraGate = new object();
        readonly LiveZooms zooms;
        CameraPreview cameraFeed;
        VideoPicture cameraPicture;
        /// <summary>Shown instead of screen and camera while the recording is paused (LivePause).</summary>
        readonly VideoPicture pausePicture;
        readonly Surface pauseUpload;
        readonly Scene pauseScene;
        Surface cameraUpload;
        byte[] cameraPixels;
        int cameraWidth, cameraHeight;
        bool cameraFresh;
        volatile bool stopping;

        public LiveOutput Output { get { return output; } }
        /// <summary>The computer's sound and the microphone go here (their Listener).</summary>
        public SoundMixer Mixer { get { return mixer; } }
        /// <summary>Who stands in for the camera; the microphone goes to its Hear as well. Null: nobody.</summary>
        public LiveCharacter Character { get; private set; }
        /// <summary>
        /// Who that is. Until they are ready, which takes a moment the first time, only their card is seen: the recording uses the
        /// same graphics card and would stand still meanwhile.
        /// </summary>
        readonly Figure figure;
        /// <summary>Pictures the graphics card could not take in time.</summary>
        public int Skipped { get; private set; }

        /// <param name="gpu">That of the screen recorder: the newest picture is read from its texture</param>
        /// <param name="latest">The newest picture of the screen (ScreenRecorder.Latest), called under gpu.Sync</param>
        /// <param name="clock">That of the recording, for the pointer; null: no pointer</param>
        /// <param name="look">The project a fresh recording gets, for its style; its duration does not count</param>
        public LiveSession(Gpu gpu, Func<Surface> latest, int screenWidth, int screenHeight, CameraCapture camera, Func<double, RecordingEvents> mouse, RecordingClock clock,
            Project look, LiveSettings settings, RtmpAddress address, string key)
        {
            this.gpu = gpu;
            this.latest = latest;
            this.mouse = mouse;
            zooms = new LiveZooms(look.ZoomSettings);
            this.clock = clock;
            this.look = look;
            this.settings = settings;
            if (look.Character != null)
            {
                Character = new LiveCharacter(look.Screen.HasPointer);
                mixer.VoiceDelay = LiveCharacter.Late;
                figure = Cast.Of(look.Character, Character.Folder);
                figure.StartGettingReady();
            }
            try
            {
                audio = new AudioEncoder(2, settings.AudioBitRate, delegate(byte[] data, long first)
                {
                    LiveOutput o = output;
                    if (o != null) o.AddAudio(data, first);
                });
                output = new LiveOutput(address, key, settings, audio.Configuration);
                video = new VideoEncoder(gpu, new VideoSettings
                {
                    Codec = VideoCodec.H264, Width = settings.Width, Height = settings.Height, Fps = settings.Fps,
                    BitRate = settings.VideoBitRate, Constant = true, KeyframeInterval = 2 * settings.Fps
                }, output.AddVideo);
                renderer = new FrameRenderer(gpu);
                canvas = gpu.CreateCanvas(settings.Width, settings.Height);
                screenPicture = new VideoPicture(gpu, screenWidth, screenHeight, targets: true);
                // Made at once: when the user pauses, what comes next may be something nobody should see.
                int pw = Math.Max(2, Math.Min(1920, screenWidth) & ~1), ph = Math.Max(2, (int)((long)pw * screenHeight / Math.Max(1, screenWidth)) & ~1);
                pauseUpload = gpu.CreatePicture(LivePause.Paint(pw, ph), pw, ph);
                pausePicture = new VideoPicture(gpu, pw, ph, targets: true);
                lock (gpu.Sync) FrameRenderer.ToNv12(gpu, pauseUpload, pausePicture.LumaTarget, pausePicture.ChromaTarget);
                pausePicture.Time = 0;
                Project still = Piece(look, 2, 0, null);
                still.CameraStyle.Visible = false;
                pauseScene = new Scene(still, new RecordingEvents(), settings.Width, settings.Height);
                if (camera != null && look.ShowsCameraFilm) cameraFeed = new CameraPreview(camera, 720, OnCamera);
            }
            catch
            {
                Dispose();
                throw;
            }
            time.Start();
            pictures = new Thread(DrawPictures) { IsBackground = true, Name = "Live pictures", Priority = ThreadPriority.AboveNormal };
            pictures.SetApartmentState(ApartmentState.MTA);
            pictures.Start();
            sound = new Thread(MixSound) { IsBackground = true, Name = "Live sound", Priority = ThreadPriority.AboveNormal };
            sound.Start();
        }

        /// <summary>On a thread of the camera: the newest picture is kept until the next one of the stream.</summary>
        void OnCamera(byte[] bgra, int width, int height)
        {
            lock (cameraGate)
            {
                cameraPixels = bgra;
                cameraWidth = width;
                cameraHeight = height;
                cameraFresh = true;
            }
        }

        long StreamTime { get { return time.ElapsedTicks * Second / Stopwatch.Frequency; } }

        void DrawPictures()
        {
            long interval = Second / settings.Fps;
            long next = 0, lastScene = long.MinValue, lastKey = long.MinValue;
            Scene scene = null;
            RecordingEvents events = null;
            double start = 0;
            try
            {
                while (!stopping)
                {
                    if (output.State == LiveState.Failed)
                    {
                        // Nobody would see it: the recording goes on, the graphics card rests.
                        Thread.Sleep(250);
                        continue;
                    }
                    long now = StreamTime;
                    if (now < next)
                    {
                        Thread.Sleep((int)Math.Max(1, (next - now) / 10000));
                        continue;
                    }
                    // A computer that is too slow sends fewer pictures, not later ones; nor several at once after a pause.
                    next += interval;
                    if (next <= now) next = now + interval;

                    double seconds = clock != null ? Math.Max(0, clock.Position(RecordingClock.Now) / (double)Second) : now / (double)Second;
                    bool paused = clock != null && clock.IsPaused;
                    if (!paused && (scene == null || now - lastScene >= Second / 10))
                    {
                        start = Math.Max(0, seconds - Memory);
                        events = Events(start);
                        if (Character != null && figure.IsReady) events.Motion = Character;
                        if (settings.ZoomOnClick) zooms.Follow(events, start);
                        scene = new Scene(SceneProject(seconds - start + 1, start), events, settings.Width, settings.Height);
                        lastScene = now;
                    }

                    EncoderFrame f = video.Rent(false);
                    if (f == null)
                    {
                        Skipped++;
                        continue;
                    }
                    if (paused) renderer.Draw(pauseScene, pausePicture, null, 1, canvas);
                    else
                    {
                        bool hasCamera = UpdatePictures();
                        if (Character != null) Character.Advance(now / (double)Second, events, start);
                        renderer.Draw(scene, screenPicture, hasCamera ? cameraPicture : null, Math.Min(seconds - start, scene.Project.Duration), canvas);
                    }
                    lock (gpu.Sync) FrameRenderer.ToNv12(gpu, canvas, f.Luma, f.Chroma);
                    bool key = output.WantsKey && now - lastKey >= Second;
                    if (key) lastKey = now;
                    video.Encode(f, now, key);
                }
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        /// <summary>The newest pictures of screen and camera, as the renderer takes them. False: no camera to show.</summary>
        bool UpdatePictures()
        {
            lock (gpu.Sync)
            {
                FrameRenderer.ToNv12(gpu, latest(), screenPicture.LumaTarget, screenPicture.ChromaTarget);
                screenPicture.Time = 0;
            }
            byte[] pixels = null;
            int w = 0, h = 0;
            lock (cameraGate)
            {
                if (cameraFresh)
                {
                    pixels = cameraPixels;
                    w = cameraWidth;
                    h = cameraHeight;
                    cameraFresh = false;
                }
            }
            if (pixels != null)
            {
                w &= ~1;
                h &= ~1;
                if (cameraPicture == null || cameraPicture.Width != w || cameraPicture.Height != h)
                {
                    if (cameraPicture != null) cameraPicture.Dispose();
                    cameraPicture = new VideoPicture(gpu, w, h, targets: true);
                }
                if (cameraUpload != null) cameraUpload.Dispose();
                cameraUpload = gpu.CreatePicture(pixels, cameraWidth, cameraHeight);
                lock (gpu.Sync) FrameRenderer.ToNv12(gpu, cameraUpload, cameraPicture.LumaTarget, cameraPicture.ChromaTarget);
                cameraPicture.Time = 0;
            }
            return cameraPicture != null;
        }

        Project SceneProject(double duration, double start)
        {
            return Piece(look, duration, start, zooms);
        }

        /// <summary>The project of a piece of the stream: the style of "look", and the zooms that reach into it.</summary>
        /// <param name="start">Second of the recording where the piece begins</param>
        public static Project Piece(Project look, double duration, double start, LiveZooms zooms)
        {
            Project p = Json.Copy(look);
            p.Duration = duration;
            p.Clips.Clear();
            p.Clips.Add(new Clip { SourceStart = 0, SourceEnd = duration });
            p.Zooms.Clear();
            if (zooms != null) zooms.AddTo(p, start);
            return p;
        }

        /// <summary>The mouse of the last seconds, in times from the beginning of that piece.</summary>
        RecordingEvents Events(double start)
        {
            return mouse == null ? new RecordingEvents() : Rebase(mouse(start), start);
        }

        /// <summary>Times from the beginning of a piece that begins at "start", instead of from the beginning of the recording.</summary>
        public static RecordingEvents Rebase(RecordingEvents e, double start)
        {
            for (int i = 0; i < e.Cursor.Count; i++)
            {
                CursorSample s = e.Cursor[i];
                s.T = Math.Max(0, s.T - start);
                e.Cursor[i] = s;
            }
            for (int i = 0; i < e.Clicks.Count; i++)
            {
                ClickEvent c = e.Clicks[i];
                c.T -= start;
                e.Clicks[i] = c;
            }
            for (int i = 0; i < e.Keys.Count; i++)
            {
                KeyPress k = Json.Copy(e.Keys[i]);
                k.T -= start;
                e.Keys[i] = k;
            }
            return e;
        }

        /// <summary>Sends what the mixer has, a little behind, so that the sound of both sources has arrived.</summary>
        void MixSound()
        {
            const long Latency = Second / 5;
            long sent = 0;
            float[] buffer = new float[0];
            try
            {
                while (!stopping)
                {
                    Thread.Sleep(10);
                    long due = (StreamTime - Latency) * AudioEncoder.Rate / Second;
                    if (due <= sent) continue;
                    int frames = (int)Math.Min(due - sent, AudioEncoder.Rate);
                    if (buffer.Length < frames * 2) buffer = new float[frames * 2];
                    mixer.Read(sent, frames, buffer, StreamTime * AudioEncoder.Rate / Second);
                    audio.Write(buffer, frames);
                    sent += frames;
                }
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
        }

        /// <summary>Ends the stream; the recording goes on to its own end.</summary>
        public void Finish()
        {
            if (stopping) return;
            stopping = true;
            if (pictures != null) pictures.Join(3000);
            if (sound != null) sound.Join(3000);
            if (cameraFeed != null) { cameraFeed.Dispose(); cameraFeed = null; }
            try
            {
                if (video != null) video.Finish();
                if (audio != null) audio.Finish();
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
            if (output != null) output.Finish();
        }

        public void Dispose()
        {
            Finish();
            if (video != null) video.Dispose();
            if (audio != null) audio.Dispose();
            if (output != null) output.Dispose();
            if (renderer != null) renderer.Dispose();
            if (canvas != null) canvas.Dispose();
            if (screenPicture != null) screenPicture.Dispose();
            if (cameraPicture != null) cameraPicture.Dispose();
            if (cameraUpload != null) cameraUpload.Dispose();
            if (pausePicture != null) pausePicture.Dispose();
            if (pauseUpload != null) pauseUpload.Dispose();
        }
    }

    /// <summary>
    /// The zooms of a stream, in seconds of the recording. Nobody knows the next click, so a zoom begins with its click, not
    /// before it as in the editor; and what has been sent cannot change, so a zoom only becomes longer while it has not
    /// begun to go back.
    /// </summary>
    sealed class LiveZooms
    {
        /// <summary>After the last click of a zoom it stays so long; and it lasts at least so long.</summary>
        const double Hold = 1.8, Shortest = 2;
        readonly List<Zoom> zooms = new List<Zoom>();
        readonly double transition, scale;
        double lastClick = -1;

        public LiveZooms(ZoomSettings settings)
        {
            transition = Maths.Sane(settings.TransitionDuration, 0.05, 5, 0.8);
            scale = Maths.Sane(settings.DefaultScale, 1.1, 5, 2);
        }

        public int Count { get { return zooms.Count; } }

        /// <summary>Takes the new clicks of a piece that begins at "start" (its times are from there) into the zooms.</summary>
        public void Follow(RecordingEvents piece, double start)
        {
            foreach (ClickEvent c in piece.Clicks)
            {
                double t = c.T + start;
                if (t <= lastClick) continue;
                lastClick = t;
                // Clicks beside the recorded area have nothing to zoom to.
                if (c.Button != 0 || c.X < 0 || c.X > 1 || c.Y < 0 || c.Y > 1) continue;
                Zoom last = zooms.Count > 0 ? zooms[zooms.Count - 1] : null;
                if (last != null && t <= last.End - transition) last.End = Math.Max(last.End, t + Hold);
                else zooms.Add(new Zoom { Start = t, End = t + Math.Max(Shortest, Hold), Scale = scale, IsAuto = true });
            }
            zooms.RemoveAll(delegate(Zoom z) { return z.End < start - 1; });
        }

        /// <summary>Puts them into the project of a piece that begins at "start".</summary>
        public void AddTo(Project p, double start)
        {
            foreach (Zoom z in zooms) p.Zooms.Add(new Zoom { Start = z.Start - start, End = z.End - start, Scale = z.Scale, IsAuto = true });
        }
    }

    /// <summary>
    /// Mixes the computer's sound and the microphone for a stream. Each source writes where its sound belongs in the time
    /// of the stream, as it arrives, one piece after the other; a source that comes back after a pause starts again where
    /// the stream is. What is read is cleared, so that a silent source stays silent.
    /// </summary>
    sealed class SoundMixer
    {
        const int Frames = AudioEncoder.Rate * 4;
        /// <summary>
        /// A sound card counts time by a clock of its own, a little faster or slower than the computer's: a tenth of a second
        /// in a quarter of an hour is possible. A source further off than Near gives a piece one sample less or one more, at
        /// most one in Spacing, spread over the whole piece: nobody hears that, unlike a jump of a tenth of a second or a
        /// sample that is left out at once, which clicks.
        /// </summary>
        const int Near = AudioEncoder.Rate / 100, Spacing = AudioEncoder.Rate / 100;
        readonly float[] ring = new float[Frames * 2];
        readonly object gate = new object();
        readonly Source computer = new Source(), microphone = new Source();
        long read;
        /// <summary>Where the stream is, in samples; given with every Read.</summary>
        long streamNow;

        sealed class Source
        {
            /// <summary>Where its next sample goes, in samples of the stream; -1: not known yet.</summary>
            public long At = -1;
            /// <summary>How far it is ahead of the stream, in samples, over about a second.</summary>
            public double Ahead;
            /// <summary>Samples since a piece was last made longer or shorter, up to Spacing: no more is saved up.</summary>
            public int Since;
            /// <summary>So much later than it came it is heard, in samples.</summary>
            public int Delay;
        }

        /// <summary>The voice waits so long for somebody whose mouth can only move after it was heard (seconds). Before the first sound.</summary>
        public double VoiceDelay { set { lock (gate) microphone.Delay = (int)(value * AudioEncoder.Rate); } }

        public void Computer(float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, computer);
        }

        public void Microphone(float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, microphone);
        }

        /// <summary>How far the computer's sound and the microphone are ahead of the stream, in milliseconds.</summary>
        public double ComputerAhead { get { lock (gate) return computer.Ahead * 1000 / AudioEncoder.Rate; } }
        public double MicrophoneAhead { get { lock (gate) return microphone.Ahead * 1000 / AudioEncoder.Rate; } }

        void Add(float[] samples, int frames, int channels, Source s)
        {
            lock (gate)
            {
                // A piece arrives when it is over; it began this much before.
                long due = streamNow - frames + s.Delay, ahead = s.At - due;
                if (s.At < 0 || Math.Abs(ahead) > AudioEncoder.Rate / 10)
                {
                    s.At = due;
                    s.Ahead = 0;
                }
                else s.Ahead += (ahead - s.Ahead) * Math.Min(1, frames / (double)AudioEncoder.Rate);
                s.Since = Math.Min(s.Since + frames, Spacing);
                int more = 0;
                if (Math.Abs(s.Ahead) > Near && s.Since >= Spacing && frames >= 64)
                {
                    int can = Math.Max(1, frames / Spacing), need = (int)Math.Ceiling(Math.Abs(s.Ahead) - Near);
                    more = Math.Min(can, need) * (s.Ahead > 0 ? -1 : 1);
                    s.Ahead += more;
                    s.Since = 0;
                }
                // With "more", the piece is played a little faster or slower: its first and last sample stay where they are, so
                // that it joins the next one without a step.
                int count = frames + more;
                double pace = more == 0 ? 1 : (frames - 1) / (double)(count - 1);
                for (int j = 0; j < count; j++, s.At++)
                {
                    if (s.At < read || s.At >= read + Frames) continue;   // too late: that part was sent already
                    float left, right;
                    if (more == 0)
                    {
                        left = samples[j * channels];
                        right = channels > 1 ? samples[j * channels + 1] : left;
                    }
                    else
                    {
                        double p = j * pace;
                        int i = Math.Min((int)p, frames - 1), next = Math.Min(i + 1, frames - 1);
                        float f = (float)(p - i);
                        left = samples[i * channels] + (samples[next * channels] - samples[i * channels]) * f;
                        right = channels > 1 ? samples[i * channels + 1] + (samples[next * channels + 1] - samples[i * channels + 1]) * f : left;
                    }
                    int slot = (int)(s.At % Frames) * 2;
                    ring[slot] += left;
                    ring[slot + 1] += right;
                }
            }
        }

        /// <summary>Takes frames from "from" on, interleaved stereo, and clears them.</summary>
        public void Read(long from, int frames, float[] target, long streamSample)
        {
            lock (gate)
            {
                streamNow = streamSample;
                for (int i = 0; i < frames; i++)
                {
                    int slot = (int)((from + i) % Frames) * 2;
                    float l = ring[slot], r = ring[slot + 1];
                    // Two loud sources must not wrap around.
                    target[2 * i] = l > 1 ? 1 : l < -1 ? -1 : l;
                    target[2 * i + 1] = r > 1 ? 1 : r < -1 ? -1 : r;
                    ring[slot] = ring[slot + 1] = 0;
                }
                read = from + frames;
            }
        }
    }
}
