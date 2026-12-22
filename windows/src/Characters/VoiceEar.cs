using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Kadraj.App;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>
    /// What is heard of a voice in one step: how loud it is, and where in it the sound lies. That is enough for a mouth, and
    /// nobody can tell from it what was said. All of it in dB.
    /// </summary>
    struct VoiceStep
    {
        /// <summary>0 = as loud as possible</summary>
        public float Level;
        /// <summary>How much more there is of what an open mouth makes (a, e) than of what is always there</summary>
        public float Open;
        /// <summary>How much more there is of what wide lips make (i, e) than of round ones (o, u)</summary>
        public float Front;
        /// <summary>How much more there is of what hisses (s, sh) than of what is always there</summary>
        public float Hiss;
    }

    /// <summary>Listens to a voice, step by step. For one thread.</summary>
    sealed class VoiceEar
    {
        /// <summary>Steps in a second, and samples in a step</summary>
        public const int Rate = 60, PerStep = AudioReader.Rate / Rate;
        /// <summary>Only every third sample is heard: nothing above 8 kHz matters here.</summary>
        const int Third = 3, Sampling = AudioReader.Rate / Third;

        /// <summary>Half of a Butterworth filter of the fourth order.</summary>
        sealed class Filter
        {
            readonly double b0, b1, a1, a2;
            double x1, x2, y1, y2;

            public Filter(double frequency, bool isHighPass, bool isFirst)
            {
                double w = 2 * Math.PI * frequency / Sampling, cos = Math.Cos(w), alpha = Math.Sin(w) * Math.Cos(Math.PI / (isFirst ? 8 : 8.0 / 3)), a0 = 1 + alpha;
                double b = isHighPass ? 1 + cos : 1 - cos;
                b0 = b / 2 / a0;
                b1 = (isHighPass ? -b : b) / a0;
                a1 = -2 * cos / a0;
                a2 = (1 - alpha) / a0;
            }

            public double Pass(double x)
            {
                double y = b0 * (x + x2) + b1 * x1 - a1 * y1 - a2 * y2;
                x2 = x1;
                x1 = x;
                y2 = y1;
                return y1 = Math.Abs(y) < 1e-12 ? 0 : y;       // numbers next to nothing are slow
            }
        }

        sealed class Band
        {
            readonly Filter[] filters;
            double sum;

            public Band(double from, double to)
            {
                filters = new[] { new Filter(from, true, true), new Filter(from, true, false), new Filter(to, false, true), new Filter(to, false, false) };
            }

            public void Hear(double x)
            {
                foreach (Filter f in filters) x = f.Pass(x);
                sum += x * x;
            }

            /// <summary>Its power since the last time</summary>
            public double Take(int heard)
            {
                double all = sum;
                sum = 0;
                return all / Math.Max(1, heard) + 1e-11;
            }
        }

        readonly Band voice = new Band(150, 7400), low = new Band(170, 430), open = new Band(560, 1150), back = new Band(520, 1250), front = new Band(1700, 3100), hiss = new Band(4600, 7400);
        double third;
        int thirds, count, heard;

        /// <summary>One sample at 48 kHz.</summary>
        /// <returns>True when it was the last one of a step, which is in "step" then.</returns>
        public bool Hear(double sample, out VoiceStep step)
        {
            step = new VoiceStep();
            // One number that is none would stay in the filters for ever.
            if (!(sample > -4 && sample < 4)) sample = 0;
            third += sample;
            if (++thirds == Third)
            {
                double x = third / Third;
                third = thirds = 0;
                voice.Hear(x);
                low.Hear(x);
                open.Hear(x);
                back.Hear(x);
                front.Hear(x);
                hiss.Hear(x);
                heard++;
            }
            if (++count < PerStep) return false;
            double all = voice.Take(heard), l = low.Take(heard), o = open.Take(heard), b = back.Take(heard), f = front.Take(heard), h = hiss.Take(heard);
            count = heard = 0;
            step = new VoiceStep { Level = Decibels(all), Open = Decibels(o / l), Front = Decibels(f / b), Hiss = Decibels(h / l) };
            return true;
        }

        static float Decibels(double power)
        {
            return (float)(10 * Math.Log10(power));
        }
    }

    /// <summary>What was heard of the voice in a whole recording. It stays in the memory: nothing of it is written down.</summary>
    sealed class VoiceTrack
    {
        /// <summary>Nobody speaks for more than a day (seconds).</summary>
        const double Longest = 86400;
        /// <summary>A part that is shorter is not worth a thread of its own (seconds).</summary>
        const double ShortestPart = 20;
        /// <summary>How loud silence is</summary>
        const float Nothing = -110;
        /// <summary>A part begins to listen so much earlier: then its filters know what was before (steps).</summary>
        const int Before = 30;

        public readonly VoiceStep[] Steps;

        public VoiceTrack(VoiceStep[] steps)
        {
            Steps = steps;
        }

        // Whoever draws single pictures of a recording opens it anew each time: Claude's tools, or the library for a small picture.
        const int MostKnown = 4;
        static readonly List<KeyValuePair<string, VoiceTrack>> known = new List<KeyValuePair<string, VoiceTrack>>();

        /// <summary>Listens to all of a recording, which takes a second for some minutes. Null: it has no sound. MTA threads.</summary>
        public static VoiceTrack Of(string film, double duration, CancellationToken cancel)
        {
            FileInfo file = new FileInfo(film);
            string key = file.FullName + "|" + (file.Exists ? file.Length + "|" + file.LastWriteTimeUtc.Ticks : "") + "|" + duration;
            lock (known)
            {
                int i = known.FindIndex(k => k.Key == key);
                if (i >= 0) return known[i].Value;
            }
            VoiceTrack track = Listen(film, duration, cancel);
            lock (known)
            {
                known.RemoveAll(k => k.Key == key);
                known.Add(new KeyValuePair<string, VoiceTrack>(key, track));
                if (known.Count > MostKnown) known.RemoveAt(0);
            }
            return track;
        }

        static VoiceTrack Listen(string film, double duration, CancellationToken cancel)
        {
            duration = Maths.Clamp(Maths.IsFinite(duration) ? duration : 0, 0, Longest);
            int count = (int)(duration * VoiceEar.Rate), parts = (int)Maths.Clamp(duration / ShortestPart, 1, Maths.Clamp(Environment.ProcessorCount / 2, 1, 6));
            VoiceStep[] steps = new VoiceStep[count];
            bool isSilent = false;
            Exception problem = null;
            Thread[] threads = new Thread[parts];
            for (int i = 0; i < parts; i++)
            {
                int from = (int)((long)count * i / parts), until = (int)((long)count * (i + 1) / parts);
                threads[i] = new Thread((ThreadStart)delegate
                {
                    try
                    {
                        using (AudioReader reader = AudioReader.Open(film))
                        {
                            if (reader == null) isSilent = true;
                            else Listen(reader, steps, from, until, cancel);
                        }
                    }
                    catch (Exception e)
                    {
                        problem = e;
                    }
                });
                threads[i].IsBackground = true;
                threads[i].Priority = Thread.CurrentThread.Priority;
                threads[i].SetApartmentState(ApartmentState.MTA);
                threads[i].Start();
            }
            foreach (Thread t in threads) t.Join();
            cancel.ThrowIfCancellationRequested();
            if (problem != null) throw new InvalidOperationException("The voice cannot be heard", problem);
            return isSilent ? null : new VoiceTrack(steps);
        }

        static void Listen(AudioReader reader, VoiceStep[] steps, int from, int until, CancellationToken cancel)
        {
            const int some = 6;
            VoiceEar ear = new VoiceEar();
            float[] samples = new float[some * VoiceEar.PerStep * 2];
            // The project may say that the recording is longer than its sound: there is nothing to listen to then.
            int end = (int)Maths.Clamp((Maths.IsFinite(reader.Duration) ? reader.Duration : 0) * VoiceEar.Rate + Before, from, until);
            for (int i = end; i < until; i++) steps[i] = new VoiceStep { Level = Nothing };
            until = end;
            for (int at = Math.Max(0, from - Before); at < until; at += some)
            {
                if (cancel.IsCancellationRequested) return;
                reader.Read((long)at * VoiceEar.PerStep, samples, 0, some * VoiceEar.PerStep);
                for (int step = at, i = 0; i < samples.Length; i += 2)
                {
                    VoiceStep s;
                    if (!ear.Hear((samples[i] + samples[i + 1]) * 0.5, out s)) continue;
                    if (step >= from && step < until) steps[step] = s;
                    step++;
                }
            }
        }
    }
}
