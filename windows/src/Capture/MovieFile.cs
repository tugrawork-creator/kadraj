using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Capture
{
    /// <summary>How much of a recording stays in memory. It goes into a file only when somebody wants to have it.</summary>
    sealed class Keeping
    {
        /// <summary>100 ns units</summary>
        public long Length;
        /// <summary>Bytes for the pictures of one movie. When they are used up, what is kept gets shorter.</summary>
        public long Most;
    }

    /// <summary>
    /// One movie of a running recording: pictures, sound or both. They go in as they arrive, with their time in the
    /// recording (100 ns units). The file survives a crash, see <see cref="Mp4Writer"/>. Or there is no file at all: then
    /// the last part is kept in memory, and Save makes a movie of it while the recording goes on. Any MTA thread.
    /// </summary>
    sealed class MovieFile : IDisposable
    {
        const long Second = RecordingClock.Second;
        const int Rate = AudioEncoder.Rate, Block = AudioEncoder.BlockLength;
        /// <summary>Sound frames: a hole from this size on is filled with silence, an overlap from this size on is left out.</summary>
        const int Jump = Rate * 40 / 1000;
        /// <summary>Smaller deviations come from devices whose clock runs a bit faster or slower than that of the computer.</summary>
        const int Drift = Rate / 1000;

        readonly object fileSync = new object(), soundSync = new object();
        /// <summary>null: what comes is kept in memory</summary>
        readonly Mp4Writer writer;
        /// <summary>The pictures (100 ns units) and the blocks of sound (number of their first sample).</summary>
        readonly Backlog keptPictures, keptSound;
        readonly VideoSettings video;
        /// <summary>What a player has to know before the first picture.</summary>
        byte[] configuration;
        /// <summary>The picture that is just being kept. Belongs to the thread of the encoder.</summary>
        byte[] ready;
        readonly VideoEncoder pictures;
        readonly Mp4Writer.Track pictureTrack, soundTrack;
        readonly AudioEncoder sound;
        readonly int channels;
        readonly float[] silence = new float[4800 * 2];
        float[] stretched = new float[0];
        long lastPicture = -1, soundFrames, lastSound;
        double deviation;
        bool hasSound, finished;

        /// <param name="video">null = without pictures</param>
        /// <param name="channels">0 = without sound</param>
        /// <param name="keeping">Instead of a file (then path is null): how much stays in memory</param>
        public MovieFile(string path, Gpu gpu, VideoSettings video, int channels, int soundBitRate, Keeping keeping = null)
        {
            this.channels = channels;
            this.video = video;
            try
            {
                if (keeping != null)
                {
                    // A little more than wanted: a clip begins with a key picture, and the last ones are still in the encoder.
                    if (video != null)
                    {
                        keptPictures = new Backlog(keeping.Length + 3 * Second, keeping.Most, 4 << 20);
                        pictures = new VideoEncoder(gpu, video, Keep);
                    }
                    if (channels > 0)
                    {
                        keptSound = new Backlog((keeping.Length + 6 * Second) / 1000 * Rate / 10000, 64 << 20, 1 << 18);
                        sound = new AudioEncoder(channels, soundBitRate, delegate(byte[] data, long first) { keptSound.Add(data, data.Length, first, true); });
                    }
                    return;
                }
                writer = Mp4Writer.Recording(path, true);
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
            // Where a clip may begin. The screen and the camera have the same places for that.
            bool isBeginning = keptPictures != null && (lastPicture < 0 || position / Second != lastPicture / Second);
            pictures.Encode(f, position, isBeginning);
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

        // ------------------------------------------------------------------ Kept in memory

        /// <summary>On a thread of the encoder.</summary>
        internal void Keep(Packet p)
        {
            bool isKey;
            byte[] found;
            int size = Bitstream.ToLengthPrefixed(p, video.Codec, ref ready, out isKey, out found);
            if (configuration == null)
            {
                if (found == null || !isKey) return;
                configuration = found;
            }
            keptPictures.Add(ready, size, p.Time, isKey);
        }

        /// <summary>
        /// What is kept now stays until LetGo: a clip is going to be made of it, but a disk may have to wake up first, or
        /// another clip is still on its way there.
        /// </summary>
        public void Hold()
        {
            if (keptPictures != null) keptPictures.Hold();
            if (keptSound != null) keptSound.Hold();
        }

        public void LetGo()
        {
            if (keptPictures != null) keptPictures.LetGo();
            if (keptSound != null) keptSound.LetGo();
        }

        static long Frames(long time)
        {
            return time * 3 / 625;
        }

        /// <summary>
        /// Where a clip can begin that shall contain everything from the given moment on: at a key picture, and where a
        /// block of sound begins, so that both stay in step. -1 = there is no picture yet.
        /// </summary>
        public long BeginningFor(long moment)
        {
            // The first picture of every whole second is a key picture. It comes a little later than the second begins; until
            // then the one before it was on the screen, which looked the same or was gone a moment later. The camera has its
            // own a little earlier or later than the screen: from the whole second on, both of them are in the clip.
            long key = keptPictures.KeyBefore(moment / Second * Second + Second / 4);
            if (key < 0) return -1;
            long whole = key / Second * Second;
            if (key <= whole + Second / 4) key = whole;
            return Math.Max(Frames(key) / Block * Block * 625 / 3, EarliestSound);
        }

        /// <summary>Before this moment there is no sound any more. Every sound of a clip has to begin with the clip.</summary>
        public long EarliestSound { get { return keptSound != null ? Math.Max(0, keptSound.KeyBefore(0)) * 625 / 3 : 0; } }

        /// <summary>When the last picture came that is kept.</summary>
        internal long Newest { get { return keptPictures.Newest; } }

        /// <summary>How much is kept right now (100 ns units).</summary>
        public long Kept { get { return keptPictures.Span; } }

        /// <summary>Makes a movie of what is kept, while the recording goes on. See WaitFor first.</summary>
        /// <param name="from">See BeginningFor; the same for every movie of a recording</param>
        /// <param name="isSilent">Only the pictures</param>
        /// <returns>Whether there are pictures in it</returns>
        public bool Save(string path, long from, long until, bool isSilent = false)
        {
            long block = (Frames(from) + Block / 2) / Block * Block;
            List<Backlog.Piece> p = keptPictures != null ? keptPictures.Take(from, until) : new List<Backlog.Piece>();
            // Decoders only give a block once they have its successor.
            List<Backlog.Piece> s = keptSound != null && !isSilent ? keptSound.Take(block, Frames(until) + Block) : new List<Backlog.Piece>();
            try
            {
                using (Mp4Writer file = Mp4Writer.Recording(path))
                {
                    Mp4Writer.Track film = p.Count > 0 ? file.AddVideo(video.Codec, video.Width, video.Height, configuration) : null;
                    Mp4Writer.Track tone = s.Count > 0 ? file.AddAudio(Rate, channels, sound.Configuration, AudioEncoder.Priming) : null;
                    byte[] bytes = null;
                    for (int i = 0, k = 0; i < p.Count || k < s.Count; )
                    {
                        bool isPicture = k == s.Count || i < p.Count && Frames(p[i].Time) <= s[k].Time;
                        Backlog.Piece next = isPicture ? p[i] : s[k];
                        Memory.Grow(ref bytes, next.Length);
                        next.CopyTo(bytes);
                        if (isPicture)
                        {
                            // The first one is shown right from the beginning.
                            file.WriteReady(film, bytes, next.Length, i == 0 ? 0 : next.Time - from, next.IsKey);
                            i++;
                        }
                        else
                        {
                            file.WriteReady(tone, bytes, next.Length, next.Time - block, true);
                            k++;
                        }
                    }
                    file.Finish((until - from) / (double)Second);
                }
                return p.Count > 0;
            }
            finally
            {
                if (keptPictures != null) keptPictures.Release(p);
                if (keptSound != null) keptSound.Release(s);
            }
        }

        /// <summary>
        /// What was seen and heard until a moment is still on its way for a while: waits until it is kept. A graphics card that
        /// is asleep or has too much to do can be some seconds behind. As long as something comes from it, the moment will come,
        /// too: a clip without it would end before what it was made for. Where nothing has come for three seconds, nothing will.
        /// </summary>
        /// <param name="start">When this movie began, of the recording that the clock belongs to</param>
        /// <param name="delay">So long the sound may be on its way (100 ns units), if that is longer than usual</param>
        /// <param name="isSilent">Nobody wants to have the sound.</param>
        public void WaitFor(long position, RecordingClock clock, long start = 0, long delay = 0, bool isSilent = false)
        {
            delay = Math.Max(delay, 3 * Second / 10);
            long began = RecordingClock.Now, came = began, newest = -1;
            for (; RecordingClock.Now < Math.Min(came + 3 * Second, began + 20 * Second); Thread.Sleep(10))
            {
                bool isComplete = pictures == null || keptPictures.Newest >= position;
                if (!isComplete && keptPictures.Newest > newest)
                {
                    newest = keptPictures.Newest;
                    came = RecordingClock.Now;
                }
                lock (soundSync)
                {
                    if (sound == null || finished || isSilent)
                    {
                        if (isComplete) return;
                        continue;
                    }
                    if (isComplete && keptSound.Newest >= Frames(position)) return;
                    // Windows sends no sound while nothing plays: what has not come by now will not come any more.
                    if (RecordingClock.Now - lastSound > delay) Silence(Frames(clock.Position(RecordingClock.Now) - start - Second / 10) - soundFrames);
                }
                if (isComplete && keptSound.Newest >= Frames(position)) return;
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
            if (writer != null) lock (fileSync) writer.Finish(length / 10000000.0);
            if (problem != null) throw new IOException(problem.Message, problem);
        }

        /// <summary>Closes the file. Without Finish before it, it can still be recovered.</summary>
        public void Dispose()
        {
            lock (soundSync) finished = true;
            if (pictures != null) pictures.Dispose();
            if (sound != null) sound.Dispose();
            // Only now nothing comes any more.
            if (keptPictures != null) keptPictures.Dispose();
            if (keptSound != null) keptSound.Dispose();
            if (writer != null) lock (fileSync) writer.Dispose();
        }
    }
}
