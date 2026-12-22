using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Finds what is private in a film that is there already: mail addresses, telephone numbers, cards, keys and the like. New
    /// text is read as soon as it stands still, and ten times a second while it does not (TextWatch). What is private is gone
    /// after from there, back and forth (FilmTracks). Whoever made the film can look at it afterwards: what cannot be read stays
    /// as it is, unless a label tells what it is. Several parts of the film at the same time, on this computer, without the
    /// internet.
    /// </summary>
    static class FilmSearch
    {
        const double Second = RecordingClock.Second;
        /// <summary>Not more pictures than this are looked at in a second.</summary>
        const double Looks = 30;
        /// <summary>So far back and ahead something is gone after from where it was read (seconds). Parts of a film overlap by that.</summary>
        const double Reach = 1;
        /// <summary>When nothing has changed for so long, nothing new is found until something does.</summary>
        const double Rest = 0.5;
        /// <summary>Of a film with more points than this a smaller picture has to do.</summary>
        const int MostWide = 3840, MostHigh = 2160;
        /// <summary>So many parts at once, and so long they are (seconds).</summary>
        const int MostWorkers = 6;
        /// <summary>What one of them needs at most, for a film of 2560 x 1440 (bytes). Half of what is free stays for the others.</summary>
        const long Need = 500L << 20;
        const double Shortest = 6, Longest = 30;

        /// <summary>A part of the film</summary>
        sealed class Part
        {
            public double Start, End, Done;
            /// <summary>What was seen when it began</summary>
            public FilmTracks.Shot Before;
            public readonly List<FilmTracks.Shot> Shots = new List<FilmTracks.Shot>();
        }

        /// <summary>Places that have to be covered, in order. Null: it was stopped. MTA threads.</summary>
        /// <param name="letters">So much larger than usual is everything in it (1.5: the display was set to 150 %)</param>
        /// <param name="never">What the user never wants to be seen</param>
        /// <param name="tells">How far it is (0 ... 1); from any thread, one after the other</param>
        public static List<HiddenPlace> Find(string path, double duration, double letters, string[] never, Action<double> tells, Func<bool> stops)
        {
            if (PrivatePlaces.Create() == null) throw new UserException(Text.Get("Bu Windows'ta yazı tanıma yok. Ayarlar > Zaman ve dil > Dil bölümünden bir dilin “Optik karakter tanıma” özelliğini ekleyince çalışır."));
            int workers = Math.Max(1, Math.Min(MostWorkers, Environment.ProcessorCount / 2 - 1));
            long free = Desktop.FreeMemory;
            if (free >= 0) workers = (int)Math.Max(1, Math.Min(workers, free / 2 / Need));
            double length = Math.Max(Shortest, Math.Min(Longest, duration / (3 * workers)));
            int count = Math.Max(1, (int)Math.Round(duration / length));
            Part[] parts = new Part[count];
            for (int i = 0; i < count; i++) parts[i] = new Part { Start = duration * i / count, End = duration * (i + 1) / count };
            int next = -1;
            Exception problem = null;
            bool isOver = false;
            object gate = new object();
            Func<bool> ends = () => isOver || stops();
            Thread[] threads = new Thread[Math.Min(workers, count)];
            for (int n = 0; n < threads.Length; n++)
            {
                threads[n] = new Thread(delegate()
                {
                    try
                    {
                        using (Gpu gpu = new Gpu())
                        using (VideoReader film = new VideoReader(gpu, path))
                            for (int i; !ends() && (i = Interlocked.Increment(ref next)) < count;)
                            {
                                Part part = parts[i];
                                Search(gpu, film, duration, letters, never, part, delegate
                                {
                                    lock (gate) tells(parts.Sum(p => p.Done) / duration);
                                }, ends);
                            }
                    }
                    catch (Exception e)
                    {
                        lock (gate) problem = problem ?? e;
                        isOver = true;
                    }
                }) { IsBackground = true, Name = "Film search " + n, Priority = ThreadPriority.BelowNormal };
                threads[n].SetApartmentState(ApartmentState.MTA);
                threads[n].Start();
            }
            foreach (Thread t in threads) t.Join();
            if (problem != null) throw new InvalidOperationException(problem.Message, problem);
            if (stops()) return null;
            tells(1);

            ShieldNotes notes = new ShieldNotes { AreTextsRead = true };
            int names = 0;
            foreach (Part part in parts)
            {
                int most = -1;
                foreach (FilmTracks.Shot s in part.Shots)
                {
                    foreach (NamedPlace p in s.Places) most = Math.Max(most, p.Name);
                    notes.AddTexts(s.Time, s.Since, s.First, s.Places.ConvertAll(p => new NamedPlace { Place = p.Place, Name = names + p.Name }), new List<Area>(), s.Lower.ToArray());
                }
                names += most + 1;
            }
            List<HiddenPlace> all = notes.Of(time => time);
            for (int i = 0; i < all.Count; i++)
            {
                HiddenPlace h = all[i];
                h.End = Math.Min(h.End, duration);
                all[i] = h;
            }
            return all.Where(h => h.End > h.Start).ToList();
        }

        static void Search(Gpu gpu, VideoReader film, double duration, double letters, string[] never, Part part, Action tells, Func<bool> stops)
        {
            double scale = Math.Min(1, Math.Min(MostWide / (double)Math.Max(film.Width, film.Height), MostHigh / (double)Math.Min(film.Width, film.Height)));
            int width = Math.Max(2, (int)(film.Width * scale)) & ~1, height = Math.Max(2, (int)(film.Height * scale)) & ~1;
            double from = Math.Max(0, part.Start - Reach), to = Math.Min(duration, part.End + Reach);
            double rate = film.Rate > Looks * 1.05 ? 2 * Looks : Looks, shown = double.NaN, changed = from, looked = double.NegativeInfinity;
            long since = Ticks(from), first = -1;
            byte[] picture = null;
            SteadyPicture steady = new SteadyPicture();
            FilmTracks tracks = new FilmTracks(width, height, Ticks(Reach));
            using (TextWatch watch = TextWatch.Create(null, () => never))
            using (Resampler resampler = new Resampler(gpu))
            using (PlaneReader light = new PlaneReader(gpu))
            using (Surface canvas = gpu.CreateCanvas(width, height))
            {
                watch.IsPatient = true;
                watch.HidesUnread = false;
                watch.Letters = letters * scale;
                int read = 0;
                for (long n = (long)Math.Round(from * rate); !stops(); n++)
                {
                    double t = Math.Min(n / rate, to);
                    bool isLast = t >= to;
                    VideoPicture p = film.At(t);
                    if (p == null) break;
                    if (p.Time != shown)
                    {
                        shown = p.Time;
                        changed = t;
                        since = Ticks(Math.Max(from, Math.Min(t, p.Time)));
                        if (first < 0) first = since;
                        picture = null;
                    }
                    if (isLast || t - looked > 0.99 / Looks && (picture == null || t - changed <= Rest))
                    {
                        if (picture == null)
                        {
                            resampler.Draw(p, canvas);
                            light.Ask(canvas);
                            byte[] room = steady.Room(width, height);
                            light.Look(delegate(IntPtr data, int pitch)
                            {
                                for (int y = 0; y < height; y++) Marshal.Copy(IntPtr.Add(data, pitch * y), room, y * width, width);
                            }, true);
                            tracks.Add(room, Ticks(t), since, first < 0 ? since : first);
                            picture = steady.Next();
                        }
                        first = -1;
                        looked = t;
                        watch.Scrolls = tracks.Scrolls;
                        watch.Look(picture, width, height, Ticks(t), since, since);
                        if (!watch.Wait(stops)) return;
                        if (watch.Count != read)
                        {
                            read = watch.Count;
                            tracks.Found(watch.Newest());
                        }
                    }
                    Keep(part, tracks.Done(isLast));
                    part.Done = Math.Max(0, Math.Min(part.End, t) - part.Start);
                    tells();
                    if (isLast) break;
                }
                Keep(part, tracks.Done(true));
                Begin(part);
                part.Done = part.End - part.Start;
            }
        }

        /// <summary>What belongs to this part of the film, and says something</summary>
        static void Keep(Part part, List<FilmTracks.Shot> shots)
        {
            foreach (FilmTracks.Shot s in shots)
            {
                if (s.Time <= Ticks(part.Start)) part.Before = s;
                else if (s.Time < Ticks(part.End))
                {
                    Begin(part);
                    if (s.Places.Count > 0 || part.Shots.Count == 0 || part.Shots[part.Shots.Count - 1].Places.Count > 0) part.Shots.Add(s);
                }
            }
        }

        static void Begin(Part part)
        {
            if (part.Before == null) return;
            part.Before.Time = part.Before.Since = part.Before.First = Ticks(part.Start);
            part.Shots.Add(part.Before);
            part.Before = null;
        }

        static long Ticks(double seconds)
        {
            return (long)Math.Round(seconds * Second);
        }
    }
}
