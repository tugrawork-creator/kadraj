using System;
using System.Diagnostics;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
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
        readonly InputTracker input;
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
        CameraPreview cameraFeed;
        VideoPicture cameraPicture;
        Surface cameraUpload;
        byte[] cameraPixels;
        int cameraWidth, cameraHeight;
        bool cameraFresh;
        volatile bool stopping;

        public LiveOutput Output { get { return output; } }
        /// <summary>The computer's sound and the microphone go here (their Listener).</summary>
        public SoundMixer Mixer { get { return mixer; } }
        /// <summary>Pictures the graphics card could not take in time.</summary>
        public int Skipped { get; private set; }

        /// <param name="gpu">That of the screen recorder: the newest picture is read from its texture</param>
        /// <param name="latest">The newest picture of the screen (ScreenRecorder.Latest), called under gpu.Sync</param>
        /// <param name="clock">That of the recording, for the pointer; null: no pointer</param>
        /// <param name="look">The project a fresh recording gets, for its style; its duration does not count</param>
        public LiveSession(Gpu gpu, Func<Surface> latest, int screenWidth, int screenHeight, CameraCapture camera, InputTracker input, RecordingClock clock,
            Project look, LiveSettings settings, RtmpAddress address, string key)
        {
            this.gpu = gpu;
            this.latest = latest;
            this.input = input;
            this.clock = clock;
            this.look = look;
            this.settings = settings;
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
                if (camera != null) cameraFeed = new CameraPreview(camera, 720, OnCamera);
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
                    if (scene == null || now - lastScene >= Second / 10)
                    {
                        start = Math.Max(0, seconds - Memory);
                        scene = new Scene(SceneProject(seconds - start + 1), Events(start), settings.Width, settings.Height);
                        lastScene = now;
                    }

                    EncoderFrame f = video.Rent(false);
                    if (f == null)
                    {
                        Skipped++;
                        continue;
                    }
                    bool hasCamera = UpdatePictures();
                    renderer.Draw(scene, screenPicture, hasCamera ? cameraPicture : null, Math.Min(seconds - start, scene.Project.Duration), canvas);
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

        Project SceneProject(double duration)
        {
            Project p = Json.Copy(look);
            p.Duration = duration;
            p.Clips.Clear();
            p.Clips.Add(new Clip { SourceStart = 0, SourceEnd = duration });
            p.Zooms.Clear();
            return p;
        }

        /// <summary>The mouse of the last seconds, in times from the beginning of that piece.</summary>
        RecordingEvents Events(double start)
        {
            if (input == null) return new RecordingEvents();
            RecordingEvents e = input.SnapshotSince(start);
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
        }
    }

    /// <summary>
    /// Mixes the computer's sound and the microphone for a stream. Each source writes where its sound belongs in the time
    /// of the stream, as it arrives, one piece after the other; a source that comes back after a pause, or drifts away,
    /// starts again where the stream is. What is read is cleared, so that a silent source stays silent.
    /// </summary>
    sealed class SoundMixer
    {
        const int Frames = AudioEncoder.Rate * 4;
        readonly float[] ring = new float[Frames * 2];
        readonly object gate = new object();
        long computerAt = -1, microphoneAt = -1, read;
        /// <summary>Where the stream is, in samples; given with every Read.</summary>
        long streamNow;

        public void Computer(float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, ref computerAt);
        }

        public void Microphone(float[] samples, int frames, int channels, long position)
        {
            Add(samples, frames, channels, ref microphoneAt);
        }

        void Add(float[] samples, int frames, int channels, ref long at)
        {
            lock (gate)
            {
                long here = streamNow;
                // A piece arrives when it is over; it began this much before.
                if (at < 0 || Math.Abs(at - (here - frames)) > AudioEncoder.Rate / 10) at = here - frames;
                for (int i = 0; i < frames; i++, at++)
                {
                    if (at < read) continue;   // too late: that part was sent already
                    if (at >= read + Frames) break;
                    int slot = (int)(at % Frames) * 2;
                    float left = samples[i * channels], right = channels > 1 ? samples[i * channels + 1] : left;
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
