using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Claude
{
    /// <summary>A moment that is louder than the rest.</summary>
    struct Peak
    {
        /// <summary>Seconds of the recording</summary>
        public double Time;
        /// <summary>How much louder than usual (dB)</summary>
        public double Above;
    }

    sealed class Loudness
    {
        /// <summary>Half of what can be heard is louder than this (dB, 0 = as loud as possible).</summary>
        public double Usual;
        /// <summary>The loudest moments, in order; none if it is about as loud everywhere.</summary>
        public readonly List<Peak> Peaks = new List<Peak>();
    }

    /// <summary>The loudness of a film in steps of SpeechSound.Step (mean squares), as soon as somebody has listened to it.</summary>
    sealed class Listening
    {
        public volatile bool IsDone;
        /// <summary>Null: it cannot be heard.</summary>
        public float[] Power;
        public double Progress;
    }

    /// <summary>
    /// What can be heard in a recording without understanding it: when somebody speaks, and where it gets loud. That
    /// takes a while if it is hours long, longer than others like to wait. So it goes on by itself, and what was heard
    /// once is remembered.
    /// </summary>
    sealed class Hearing : IDisposable
    {
        /// <summary>For the loudest moments: the length of one field, how far a field looks around itself, and how far two moments are apart (seconds).</summary>
        const double Field = 0.25, Around = 0.5, Apart = 6;
        /// <summary>From here on something is louder than usual (dB).</summary>
        const double Louder = 6;
        /// <summary>Below this nothing can be heard (dB).</summary>
        const double Silence = -80;
        const int Most = 12;

        readonly Dictionary<string, Listening> known = new Dictionary<string, Listening>();
        readonly CancellationTokenSource stop = new CancellationTokenSource();

        /// <summary>Returns when the films are closed: then their folder may go.</summary>
        public void Dispose()
        {
            stop.Cancel();
            Listening[] all;
            lock (known) all = known.Values.ToArray();
            for (Stopwatch waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < 2000 && all.Any(l => !l.IsDone); ) Thread.Sleep(5);
        }

        /// <summary>Begins to listen to a film, unless that was done before.</summary>
        public Listening Begin(string path, double duration)
        {
            // A version of a recording has the same films under another name.
            FileInfo file = new FileInfo(path);
            string key = file.Length + " " + file.LastWriteTimeUtc.Ticks + " " + Arguments.Say(duration, 3);
            lock (known)
            {
                Listening to;
                if (known.TryGetValue(key, out to)) return to;
                known[key] = to = new Listening();
                Thread thread = new Thread(delegate() { Listen(to, path, duration); }) { Name = "Hearing", IsBackground = true };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                return to;
            }
        }

        void Listen(Listening to, string path, double duration)
        {
            try
            {
                using (SpeechSound sound = new SpeechSound(path, duration, new List<Passage> { new Passage { Start = 0, End = duration } }))
                    to.Power = sound.Listen(stop.Token, delegate(double p) { to.Progress = p; });
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                CrashLog.Write(e);
            }
            to.IsDone = true;
        }

        /// <summary>Waits until all of them are done, but not longer than that (milliseconds).</summary>
        public static void Wait(IEnumerable<Listening> all, Action<double, string> progress, CancellationToken cancel, int patience)
        {
            for (Stopwatch waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < patience && all.Any(l => !l.IsDone); Thread.Sleep(20))
            {
                cancel.ThrowIfCancellationRequested();
                progress(all.Min(l => l.IsDone ? 1 : l.Progress), "Listening to the recording");
            }
        }

        /// <summary>Compares the moments of a part with the whole recording. Null: there is only silence.</summary>
        public static Loudness Measure(float[] power, double from, double to)
        {
            int count = (int)Math.Round(Field / SpeechSound.Step), around = (int)Math.Round(Around / Field);
            double[] level = new double[power.Length / count];
            for (int i = 0; i < level.Length; i++)
            {
                double sum = 0;
                int first = Math.Max(0, i - around) * count, end = Math.Min(level.Length, i + around + 1) * count;
                for (int k = first; k < end; k++) sum += power[k];
                level[i] = 10 * Math.Log10(sum / (end - first) + 1e-12);
            }
            List<double> heard = new List<double>();
            foreach (double v in level) if (v > Silence) heard.Add(v);
            if (heard.Count == 0) return null;
            heard.Sort();
            Loudness result = new Loudness { Usual = heard[heard.Count / 2] };
            List<Peak> peaks = result.Peaks;
            List<int> order = new List<int>();
            for (int i = 0; i < level.Length; i++)
                if (level[i] >= result.Usual + Louder && (i + 0.5) * Field >= from && (i + 0.5) * Field <= to) order.Add(i);
            order.Sort(delegate(int a, int b) { return level[b].CompareTo(level[a]); });
            foreach (int i in order)
            {
                double time = (i + 0.5) * Field;
                if (peaks.Count == Most) break;
                if (!peaks.Exists(delegate(Peak p) { return Math.Abs(p.Time - time) < Apart; })) peaks.Add(new Peak { Time = time, Above = level[i] - result.Usual });
            }
            peaks.Sort(delegate(Peak a, Peak b) { return a.Time.CompareTo(b.Time); });
            return result;
        }
    }
}
