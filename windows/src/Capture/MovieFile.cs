using System;
using System.IO;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Capture
{
    /// <summary>
    /// One movie of a running recording: pictures, sound or both. They go in as they arrive, with their time in the
    /// recording (100 ns units). The file survives a crash, see <see cref="Mp4Writer"/>. Any MTA thread.
    /// </summary>
    sealed class MovieFile : IDisposable
    {
        const int Rate = AudioEncoder.Rate;
        /// <summary>Sound frames: a hole from this size on is filled with silence, an overlap from this size on is left out.</summary>
        const int Jump = Rate * 40 / 1000;
        /// <summary>Smaller deviations come from devices whose clock runs a bit faster or slower than that of the computer.</summary>
        const int Drift = Rate / 1000;

        readonly object fileSync = new object(), soundSync = new object();
        readonly Mp4Writer writer;
        readonly VideoEncoder pictures;
        readonly Mp4Writer.Track pictureTrack, soundTrack;
        readonly AudioEncoder sound;
        readonly int channels;
        readonly float[] silence = new float[4800 * 2];
        float[] stretched = new float[0];
        long lastPicture = -1, soundFrames, lastSound;
        double deviation;
        bool hasSound, finished;

        public readonly string Path;

        /// <param name="video">null = without pictures</param>
        /// <param name="channels">0 = without sound</param>
        public MovieFile(string path, Gpu gpu, VideoSettings video, int channels, int soundBitRate)
        {
            Path = path;
            this.channels = channels;
            writer = Mp4Writer.Recording(path);
            try
            {
                if (video != null)
                {
                    pictureTrack = writer.AddVideo(video.Codec, video.Width, video.Height);
                    pictures = new VideoEncoder(gpu, video, delegate(Packet p) { lock (fileSync) writer.WriteVideo(pictureTrack, p); });
                }
                if (channels > 0)
                {
                    sound = new AudioEncoder(channels, soundBitRate, delegate(byte[] data, long first) { lock (fileSync) writer.WriteAudio(soundTrack, data, first); });
                    soundTrack = writer.AddAudio(Rate, channels, sound.Configuration, AudioEncoder.Priming);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public bool HasPictures { get { return lastPicture >= 0; } }
        /// <summary>Whether a device ever sent something; the track itself is always as long as the recording.</summary>
        public bool HasSound { get { lock (soundSync) return hasSound; } }
        public string EncoderName { get { return pictures != null ? pictures.Name : ""; } }

        // ------------------------------------------------------------------ Pictures

        /// <summary>Something to draw the next picture into; null if the encoder is still busy with the last ones.</summary>
        public EncoderFrame Rent()
        {
            return pictures.Rent(false);
        }

        public void Return(EncoderFrame f)
        {
            pictures.Return(f);
        }

        /// <summary>Takes a drawn picture. The first one is shown right from the beginning.</summary>
        public void WritePicture(EncoderFrame f, long position)
        {
            position = lastPicture < 0 ? 0 : Math.Max(position, lastPicture + 167);
            pictures.Encode(f, position);
            lastPicture = position;
        }

        // ------------------------------------------------------------------ Sound

        /// <param name="position">When the first of the samples sounded</param>
        /// <param name="jumped">The device says that something is missing before it</param>
        public void WriteSound(float[] samples, int offset, int frames, long position, bool jumped)
        {
            lock (soundSync)
            {
                if (sound == null || finished) return;
                double start = position / 10000000.0 * Rate;
                if (start < 0)
                {
                    int early = (int)Math.Min(frames, Math.Ceiling(-start));
                    offset += early;
                    frames -= early;
                    start += early;
                }
                if (frames <= 0) return;
                double late = start - soundFrames;
                if (!hasSound || late > Jump || jumped && late > Drift * 5)
                {
                    Silence((long)Math.Round(late));
                    deviation = 0;
                }
                else if (late < -Jump) return;
                else deviation += (late - deviation) * 0.02;
                hasSound = true;
                lastSound = RecordingClock.Now;

                // One sample more or less now and then keeps devices in step that count differently, inaudibly.
                int step = deviation > Drift ? 1 : deviation < -Drift ? -1 : 0;
                if (step == 0 || frames < 100)
                {
                    if (offset == 0) sound.Write(samples, frames);
                    else
                    {
                        float[] part = new float[frames * channels];
                        Array.Copy(samples, offset * channels, part, 0, part.Length);
                        sound.Write(part, frames);
                    }
                    soundFrames += frames;
                    return;
                }
                int wanted = frames + step;
                if (stretched.Length < wanted * channels) stretched = new float[wanted * channels];
                for (int i = 0; i < wanted; i++)
                {
                    double x = i * (frames - 1.0) / (wanted - 1);
                    int a = Math.Min((int)x, frames - 2);
                    float f = (float)(x - a);
                    for (int c = 0; c < channels; c++)
                    {
                        int at = (offset + a) * channels + c;
                        stretched[i * channels + c] = samples[at] * (1 - f) + samples[at + channels] * f;
                    }
                }
                sound.Write(stretched, wanted);
                soundFrames += wanted;
                deviation -= step;
            }
        }

        void Silence(long frames)
        {
            while (frames > 0)
            {
                int n = (int)Math.Min(frames, silence.Length / channels);
                sound.Write(silence, n);
                soundFrames += n;
                frames -= n;
            }
        }

        /// <summary>
        /// Lets the track grow although nothing arrives: Windows sends no sound while nothing plays, and a microphone can
        /// be unplugged. Call now and then.
        /// </summary>
        public void FillSilence(long position)
        {
            lock (soundSync)
            {
                if (sound == null || finished || RecordingClock.Now - lastSound < 2 * RecordingClock.Second) return;
                Silence((position - RecordingClock.Second) / 1000 * Rate / 10000 - soundFrames);
            }
        }

        // ------------------------------------------------------------------ End

        /// <summary>
        /// Completes the file. If something goes wrong with the last pictures, the file still contains everything before.
        /// </summary>
        /// <param name="length">The length of the recording</param>
        public void Finish(long length)
        {
            Exception problem = null;
            lock (soundSync)
            {
                if (finished) return;
                finished = true;
                if (sound != null)
                {
                    try
                    {
                        Silence(length / 1000 * Rate / 10000 - soundFrames);
                        sound.Finish();
                    }
                    catch (Exception e)
                    {
                        problem = e;
                    }
                }
            }
            try
            {
                if (pictures != null) pictures.Finish();
            }
            catch (Exception e)
            {
                problem = problem ?? e;
            }
            lock (fileSync) writer.Finish(length / 10000000.0);
            if (problem != null) throw new IOException(problem.Message, problem);
        }

        /// <summary>Closes the file. Without Finish before it, it can still be recovered.</summary>
        public void Dispose()
        {
            lock (soundSync) finished = true;
            if (pictures != null) pictures.Dispose();
            if (sound != null) sound.Dispose();
            lock (fileSync) writer.Dispose();
        }
    }
}
