using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;
using Kadraj.Rendering;

namespace Kadraj.Highlights
{
    /// <summary>
    /// How lively a recording is from half second to half second: how loud the game and the voice are, how much is new in the
    /// picture, and how many words newly appear in it. Nobody has to know which game it is.
    /// </summary>
    sealed class RecordingPulse
    {
        /// <summary>Seconds</summary>
        public const double Step = 0.5, SpeechStep = 0.1;
        /// <summary>Nothing can be heard (dB).</summary>
        public const float Silence = -120;

        const int Rate = AudioReader.Rate, Block = 480;
        /// <summary>Nobody looks for moments in more than a day (seconds).</summary>
        const double Longest = 86400;

        /// <summary>Of the recording, in seconds</summary>
        public double Duration;
        /// <summary>How loud each step is (dB, 0 = as loud as possible). Null: that was not recorded.</summary>
        public float[] Game, Voice;
        /// <summary>The voice once more in steps of SpeechStep, fine enough to find the pauses between words</summary>
        public float[] Speech;
        /// <summary>How many bytes the pictures of each step take. Null: unknown.</summary>
        public float[] Pace;
        /// <summary>How many words appear in a second that were not there before, see ScreenWords, and how many are on the screen.
        /// Null: nobody has read them.</summary>
        public float[] News, Words;
        /// <summary>Where the user has set a mark (seconds)</summary>
        public List<double> Marks = new List<double>();
        /// <summary>Where the user got loud</summary>
        public List<Reaction> Reactions = new List<Reaction>();

        /// <summary>How many messages came in the chat of the stream (RecordingEvents.Chat). Null: there was none.</summary>
        public int[] Chat;

        public int Steps { get { return (int)Math.Ceiling(Duration / Step); } }

        /// <summary>
        /// Where reading the screen was stopped: the words of the last pictures (null = it was not), when the last one was, and
        /// the place of the next one among all.
        /// </summary>
        ScreenWords words;
        double lastRead;
        int nextToRead;

        /// <summary>Listens to all of a recording. That takes a while; MTA threads.</summary>
        public static RecordingPulse Of(Project p, RecordingEvents events, string folder, Action<double> progress, CancellationToken cancel)
        {
            string screen = Path.Combine(folder, p.Screen.File), camera = p.Camera == null ? null : Path.Combine(folder, p.Camera.File);
            RecordingPulse pulse = new RecordingPulse { Duration = p.Duration > 0 ? Math.Min(p.Duration, Longest) : 0 };
            pulse.Marks.AddRange(events.Marks);
            if (events.Chat.Any(n => n > 0)) pulse.Chat = events.Chat.ToArray();
            pulse.Pace = Mp4Info.Read(screen, Step).Pace;
            using (AudioReader game = p.Screen.HasSystemAudio ? AudioReader.Open(screen) : null)
            using (AudioReader voice = p.HasMicAudio && camera != null ? AudioReader.Open(camera) : null)
            {
                if (game != null) pulse.Game = new float[pulse.Steps];
                if (voice != null)
                {
                    pulse.Voice = new float[pulse.Steps];
                    pulse.Speech = new float[(int)(pulse.Duration / SpeechStep)];
                }
                pulse.Listen(game, voice, progress, cancel);
            }
            return pulse;
        }

        void Listen(AudioReader game, AudioReader voice, Action<double> progress, CancellationToken cancel)
        {
            if (game == null && voice == null) return;
            ReactionListener listener = new ReactionListener(HighlightFinder.Before, new VoiceLevel());
            listener.Reacted += delegate(Reaction r) { Reactions.Add(r); };
            float[] samples = new float[Block * 2];
            int perStep = (int)(Step * Rate / Block), perWord = (int)(SpeechStep * Rate / Block), count = 0, n = 0, blocks = 0;
            double played = 0, said = 0, word = 0;
            long frames = (long)(Duration * Rate);
            for (long at = 0; at < frames; at += Block)
            {
                long position = at * RecordingClock.Second / Rate;
                if (game != null)
                {
                    game.Read(at, samples, 0, Block);
                    listener.HearComputer(samples, Block, 2, position);
                    played += Power(samples);
                }
                if (voice != null)
                {
                    voice.Read(at, samples, 0, Block);
                    listener.HearMicrophone(samples, Block, 2, position);
                    double power = Power(samples);
                    said += power;
                    word += power;
                    if (++blocks % perWord == 0)
                    {
                        if (blocks / perWord <= Speech.Length) Speech[blocks / perWord - 1] = Decibels(word / perWord);
                        word = 0;
                    }
                }
                if (++count < perStep && at + Block < frames) continue;
                if (game != null) Game[n] = Decibels(played / count);
                if (voice != null) Voice[n] = Decibels(said / count);
                played = said = count = 0;
                n++;
                cancel.ThrowIfCancellationRequested();
                progress((double)at / frames);
            }
        }

        /// <summary>
        /// Reads what newly appears on the screen, where something is being played: about one picture in a second. Only those
        /// are decoded that need no other one. Takes much longer than listening; if it is stopped, the next call goes on from
        /// there. MTA threads.
        /// </summary>
        /// <returns>False: this Windows cannot read.</returns>
        public bool ReadScreen(string path, Action<double> progress, CancellationToken cancel)
        {
            // Large enough for the small letters of a game, and small enough to be read quickly.
            const int largest = 1280;
            // Between two pictures (seconds), and after so many everything on the screen may be another one.
            const double least = 0.9, most = 4;
            if (words == null)
            {
                words = ScreenWords.Create();
                if (words == null) return false;
                News = new float[Steps];
                Words = new float[Steps];
                lastRead = -most;
                nextToRead = 0;
            }
            bool[] plays = HighlightFinder.Plays(this, Steps);
            List<double> moments = MomentsIn(path, Duration, least);
            using (Gpu gpu = new Gpu())
            using (Resampler resampler = new Resampler(gpu))
            using (VideoReader reader = new VideoReader(gpu, path))
            {
                Surface canvas = null;
                IntPtr staging = IntPtr.Zero;
                byte[] brightness = null;
                try
                {
                    for (int i = nextToRead; i < moments.Count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        progress((double)i / moments.Count);
                        double at = moments[i];
                        if (!plays[Math.Min(plays.Length - 1, (int)(at / Step))]) continue;
                        VideoPicture picture = reader.At(at);
                        if (picture == null) break;
                        if (canvas == null)
                        {
                            double k = Math.Min(1, largest / (double)Math.Max(picture.VisibleWidth, picture.VisibleHeight));
                            int width = Math.Max(16, (int)(picture.VisibleWidth * k)), height = Math.Max(16, (int)(picture.VisibleHeight * k));
                            canvas = gpu.CreateCanvas(width, height);
                            staging = gpu.CreateStaging(width, height);
                            brightness = new byte[width * height];
                        }
                        resampler.Draw(picture, canvas);
                        byte[] pixels = gpu.ReadPixels(canvas, staging);
                        for (int p = 0, q = 0; p < brightness.Length; p++, q += 4) brightness[p] = (byte)((pixels[q] * 7 + pixels[q + 1] * 72 + pixels[q + 2] * 21) / 100);
                        if (at - lastRead > most) words.Forget();
                        int all;
                        float rate = (float)(words.Next(brightness, canvas.Width, canvas.Height, out all) / Math.Max(least, at - lastRead));
                        for (int n = Math.Max(0, (int)((at - lastRead > most ? at : lastRead) / Step)); n < Math.Min(News.Length, at / Step); n++)
                        {
                            News[n] = rate;
                            Words[n] = all;
                        }
                        lastRead = at;
                        nextToRead = i + 1;
                    }
                }
                finally
                {
                    if (staging != IntPtr.Zero) System.Runtime.InteropServices.Marshal.Release(staging);
                    if (canvas != null) canvas.Dispose();
                }
            }
            words = null;
            return true;
        }

        /// <summary>Pictures that need no other one, or one in each second if the file does not name them or has too few.</summary>
        static List<double> MomentsIn(string path, double duration, double least)
        {
            // Not before it begins: times are rounded in many places.
            const double later = 0.002, rare = 2.5;
            List<double> moments = new List<double>();
            double last = -1;
            foreach (double key in Mp4Info.Read(path, Step).Keys)
            {
                if (key >= duration) break;
                for (; key - last > rare; last++) moments.Add(last + 1);
                if (key - last < least) continue;
                moments.Add(key + later);
                last = key;
            }
            for (; last + 1 < duration; last++) moments.Add(last + 1);
            return moments;
        }

        static double Power(float[] samples)
        {
            double sum = 0;
            for (int i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            return sum / samples.Length;
        }

        static float Decibels(double power)
        {
            return (float)Math.Max(Silence, 10 * Math.Log10(power + 1e-12));
        }
    }
}
