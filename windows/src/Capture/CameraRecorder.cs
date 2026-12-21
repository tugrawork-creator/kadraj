using System;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Capture
{
    /// <summary>Records a camera, a microphone or both into one file.</summary>
    sealed class CameraRecorder : IDisposable
    {
        const long Second = RecordingClock.Second;

        readonly CameraCapture camera;
        readonly RecordingClock clock;
        readonly MovieFile file;
        readonly SoundCapture microphone;
        readonly int microphoneChannels;
        readonly Resampler resampler;
        readonly Surface latest;
        readonly object sync = new object();
        long latestTime = long.MinValue, last = -1;
        bool stopped;
        Exception failure;

        public readonly int Width, Height;

        /// <param name="camera">null = only sound. Stays the property of the caller.</param>
        /// <param name="microphoneId">null = only pictures</param>
        /// <param name="keeping">Instead of a file: how much is kept in memory, see Save</param>
        public CameraRecorder(CameraCapture camera, string microphoneId, string path, RecordingClock clock, Keeping keeping = null)
        {
            this.camera = camera;
            this.clock = clock;
            int channels = microphoneChannels = microphoneId != null ? SoundCapture.ChannelsOf(microphoneId) : 0;
            VideoSettings video = null;
            if (camera != null)
            {
                Width = camera.Width & ~1;
                Height = camera.Height & ~1;
                int fps = FpsOf(camera);
                video = new VideoSettings { Codec = VideoCodec.H264, Width = Width, Height = Height, Fps = fps, KeyframeInterval = fps };
                video.BitRate = BitRateOf(camera);
                latest = camera.Gpu.CreateCanvas(Width, Height);
                resampler = new Resampler(camera.Gpu);
            }
            try
            {
                file = new MovieFile(path, camera != null ? camera.Gpu : null, video, channels, channels == 1 ? 128000 : 192000, keeping);
                if (microphoneId != null) microphone = SoundCapture.Microphone(microphoneId, channels, OnSound);
                if (camera != null) camera.SetRecorder(this);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        static int FpsOf(CameraCapture camera)
        {
            return (int)Math.Round(Math.Max(15, Math.Min(60, camera.Fps)));
        }

        /// <summary>For the pictures of this camera: bits per second.</summary>
        public static double BitRateOf(CameraCapture camera)
        {
            return (camera.Width & ~1) * (double)(camera.Height & ~1) * Math.Sqrt(FpsOf(camera) / 30.0) * 6;
        }

        public SoundCapture Microphone { get { return microphone; } }
        /// <summary>Hears the microphone as it goes into the film: samples, frames, channels, position. On a thread of the sound.</summary>
        public Action<float[], int, int, long> Listener;
        public bool HasPictures { get { return file.HasPictures; } }
        public bool HasSound { get { return file.HasSound; } }
        /// <summary>The loudest sample of the whole recording.</summary>
        public float Loudest { get; private set; }
        /// <summary>Why nothing more can be written; null = all is well</summary>
        public Exception Failure { get { return failure; } }

        void OnSound(float[] samples, int frames, long time, bool jumped)
        {
            bool starts, ends;
            long position = clock.Position(time, out starts);
            clock.Position(time + (long)frames * Second / AudioEncoder.Rate, out ends);
            if (!starts && !(position < 0 && ends)) return;
            for (int i = 0; i < frames * microphoneChannels; i++) if (Math.Abs(samples[i]) > Loudest) Loudest = Math.Abs(samples[i]);
            Action<float[], int, int, long> listener = Listener;
            if (listener != null) listener(samples, frames, microphoneChannels, position);
            if (failure != null) return;
            try
            {
                file.WriteSound(samples, 0, frames, position, jumped);
            }
            catch (Exception e)
            {
                failure = e;
            }
        }

        /// <summary>On a thread of the camera.</summary>
        internal void OnPicture(VideoPicture picture, long time)
        {
            lock (sync)
            {
                if (stopped || failure != null) return;
                try
                {
                    resampler.Draw(picture, latest);
                    latestTime = time;
                    if (!clock.HasStarted) return;
                    bool running;
                    long position = clock.Position(time, out running);
                    if (running || last < 0 && !clock.HasStopped) Write(position);
                }
                catch (Exception e)
                {
                    failure = e;
                }
            }
        }

        /// <summary>The recording has begun: the newest picture is its first.</summary>
        public void Begin()
        {
            if (camera == null) return;
            lock (sync)
            {
                if (stopped || failure != null || last >= 0 || RecordingClock.Now - latestTime > Second / 2) return;
                try
                {
                    Write(0);
                }
                catch (Exception e)
                {
                    failure = e;
                }
            }
        }

        void Write(long position)
        {
            EncoderFrame f = file.Rent();
            if (f == null) return;
            FrameRenderer.ToNv12(camera.Gpu, latest, f.Luma, f.Chroma);
            position = last < 0 ? 0 : Math.Max(position, last + 1);
            file.WritePicture(f, position);
            last = position;
        }

        /// <summary>See MovieFile.EarliestSound.</summary>
        public long EarliestSound { get { return file.EarliestSound; } }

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
        public void WaitFor(long moment)
        {
            file.WaitFor(moment, clock);
        }

        /// <summary>See MovieFile.Save.</summary>
        public bool Save(string path, long from, long until)
        {
            return file.Save(path, from, until);
        }

        /// <summary>Call regularly while recording.</summary>
        public void Tend()
        {
            try
            {
                if (failure == null) file.FillSilence(clock.Position(RecordingClock.Now));
            }
            catch (Exception e)
            {
                failure = e;
            }
        }

        /// <summary>Completes the file after the clock has been stopped. Takes a moment.</summary>
        public void Finish()
        {
            if (camera != null) camera.SetRecorder(null);
            lock (sync) stopped = true;
            if (microphone != null)
            {
                // The last sound is still on its way.
                if (microphone.Failure == 0) System.Threading.Thread.Sleep(60);
                microphone.Dispose();
            }
            file.Finish(clock.Position(long.MaxValue));
        }

        public void Dispose()
        {
            if (camera != null) camera.SetRecorder(null);
            lock (sync) stopped = true;
            if (microphone != null) microphone.Dispose();
            if (file != null) file.Dispose();
            if (latest != null) latest.Dispose();
            if (resampler != null) resampler.Dispose();
        }
    }
}
