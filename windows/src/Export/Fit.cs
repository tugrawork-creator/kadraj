using System;
using System.Collections.Generic;
using Kadraj.App;

namespace Kadraj.Export
{
    /// <summary>
    /// Finds out how a film has to be written so that its file is not larger than allowed, and looks as good as it can.
    ///
    /// Every part of it gets the same quality instead of the same number of bytes: otherwise a calm beginning would get as
    /// many as the fight after it, and that is what everybody wants to see. (30 s of a game with 5 Mbit/s at 1080p60: with
    /// a constant average the worst twentieth of the pictures reached a VMAF of 64, with a constant quality 82.) How large
    /// such a file gets shows only when it is written. So a few short pieces are written with two qualities, which says
    /// what this film needs with this encoder. Mostly the first attempt is good then, and otherwise the second one.
    /// </summary>
    sealed class Fit
    {
        /// <summary>A size to choose from, the best first.</summary>
        sealed class Step
        {
            public double LongSide;
            public int Fps;
            /// <summary>With less quality than this the next step looks better.</summary>
            public int Least;
            /// <summary>The same in bits per second, for encoders that don't know what a quality is.</summary>
            public double LeastRate;
        }

        /// <summary>So much did the film need when it was written like this.</summary>
        sealed class Known
        {
            public double LongSide, Bytes;
            public int Fps, Quality;
            public bool Fits;
        }

        static readonly Step[] Steps =
        {
            new Step { LongSide = 1920, Fps = 60, Least = 14, LeastRate = 7e6 }, new Step { LongSide = 1280, Fps = 60, Least = 12, LeastRate = 2.4e6 },
            new Step { LongSide = 1280, Fps = 30, Least = 10, LeastRate = 1.5e6 }, new Step { LongSide = 960, Fps = 30, Least = 10, LeastRate = 0.8e6 },
            new Step { LongSide = 640, Fps = 30, Least = 1 }
        };

        /// <summary>The largest picture. What shows it is a window in a chat.</summary>
        public const double MostLongSide = 1920;
        /// <summary>1 ... 100, see VideoSettings. The short pieces are written with the first two; more than the third would only make the file larger.</summary>
        public const int Low = 20, High = 50, Best = 72;
        /// <summary>
        /// How the bytes grow with the long side and with the pictures per second at the same quality. Measured on a game
        /// with the encoder of an NVIDIA card.
        /// </summary>
        const double SideGrowth = 1.74, FpsGrowth = 0.33;
        /// <summary>What is aimed at first and later: parts of what is allowed.</summary>
        const double FirstAim = 0.88, Aim = 0.95;
        /// <summary>With what one is content, the less the longer it takes: after the first attempt, the second ...</summary>
        static readonly double[] Enough = { 0.7, 0.7, 0.5, 0.3 };
        /// <summary>Bits per second for the pictures. With fewer there is nothing to be seen any more.</summary>
        const double LeastRate = 400000;
        const int LeastSoundRate = 96000, MostAttempts = 8;

        /// <summary>Bytes</summary>
        public readonly long Most;
        readonly double seconds, mostLongSide;
        readonly int mostFps;

        /// <summary>How the film is to be written now. Quality 0: with an average of BitRate instead.</summary>
        public double LongSide { get; private set; }
        public int Fps { get; private set; }
        public int Quality { get; private set; }
        public double BitRate { get; private set; }
        public int SoundRate { get; private set; }

        /// <summary>The attempts, without the short pieces</summary>
        readonly List<Known> tried = new List<Known>();
        /// <summary>The last attempt; before the first one what the short pieces said</summary>
        Known last;
        /// <summary>So much more does every step of quality need (natural logarithm).</summary>
        double growth;
        /// <summary>Bytes of the file that are no pictures.</summary>
        double rest;
        int step, attempts;

        /// <summary>Throws UserException if that can not be done.</summary>
        /// <param name="longSide">Of the picture without a limit, up to MostLongSide</param>
        public Fit(long most, double seconds, bool hasSound, double longSide, int fps)
        {
            Most = most;
            this.seconds = Math.Max(seconds, 0.1);
            mostLongSide = Math.Min(longSide, MostLongSide);
            mostFps = fps;
            if (IsTooLong(most, seconds)) throw new UserException(WhyTooLong(most));
            // An encoder that gets less than 96 kbit/s for it is not to be had.
            SoundRate = !hasSound ? 0 : most * 8 / this.seconds > 2500000 ? 128000 : LeastSoundRate;
            rest = this.seconds * (SoundRate / 8.0 + fps * 4 + 280) + 4000;
        }

        /// <summary>Seconds, in whole minutes if there are any.</summary>
        static double LongestFor(long most)
        {
            double longest = most * Aim * 8 / (LeastRate + LeastSoundRate);
            return longest > 60 ? Math.Floor(longest / 60) * 60 : Math.Floor(longest);
        }

        public static bool IsTooLong(long most, double seconds)
        {
            return seconds > LongestFor(most) + 0.5;
        }

        public static string WhyTooLong(long most)
        {
            return Text.Format("Bu video %@'a sığmayacak kadar uzun. En fazla %@ olabilir: kısalt ya da daha büyük bir sınır seç.", Format.Bytes(most), Format.Words(LongestFor(most)));
        }

        /// <summary>What the short pieces said: bits per second for the pictures in full size, with both qualities.</summary>
        public void Begin(double low, double high)
        {
            low = Math.Max(low, 1);
            growth = Math.Log(Math.Max(high, low) / low) / (High - Low);
            last = new Known { LongSide = mostLongSide, Fps = mostFps, Quality = Low, Bytes = low / 8 * seconds };
            // An encoder that makes the same of both doesn't know what a quality is. They all know what an average is.
            if (growth < 0.005 && last.Bytes > Most * Enough[0]) TakeAverage(Room(FirstAim));
            else Plan(Room(FirstAim));
        }

        double Room(double aim)
        {
            return Math.Max(Most * aim - rest, 1);
        }

        void Take(Step s)
        {
            LongSide = Math.Min(s.LongSide, mostLongSide);
            Fps = Math.Min(s.Fps, mostFps);
        }

        /// <summary>The best size and quality for so many bytes, from what is known.</summary>
        void Plan(double room)
        {
            for (; ; step++)
            {
                Take(Steps[step]);
                double q = QualityFor(room);
                if (q < Steps[step].Least && step < Steps.Length - 1) continue;
                Quality = (int)Math.Max(1, Math.Min(Math.Floor(q), Best));
                return;
            }
        }

        /// <summary>The same for the size that was taken. May be less than there is.</summary>
        double QualityFor(double room)
        {
            Known below = null, above = null;
            foreach (Known k in tried)
            {
                if (!IsLike(k)) continue;
                if (k.Fits && (below == null || k.Quality > below.Quality)) below = k;
                if (!k.Fits && (above == null || k.Quality < above.Quality)) above = k;
            }
            if (below != null && above != null && below.Quality < above.Quality)
            {
                // It lies between them.
                double part = Math.Log(room / below.Bytes) / Math.Log(Math.Max(above.Bytes / below.Bytes, 1.01));
                return Math.Max(below.Quality, Math.Min(below.Quality + (above.Quality - below.Quality) * part, above.Quality - 1));
            }
            Known near = below ?? above ?? last;
            double needed = near.Bytes * Math.Pow(LongSide / near.LongSide, SideGrowth) * Math.Pow(Fps / (double)near.Fps, FpsGrowth);
            double q = near.Quality + Math.Log(room / needed) / Math.Max(growth, 0.005);
            // One step of quality may change nothing at all.
            return above != null ? Math.Min(q, above.Quality - 2) : q;
        }

        /// <summary>Whether that was the same size.</summary>
        bool IsLike(Known k)
        {
            return k.LongSide == LongSide && k.Fps == Fps;
        }

        void TakeAverage(double room)
        {
            Quality = 0;
            BitRate = room * 8 / seconds;
            while (step < Steps.Length - 1 && BitRate < Steps[step].LeastRate) step++;
            Take(Steps[step]);
        }

        /// <summary>
        /// It was written like this. True: that will do. Otherwise once more, with the new values. Throws UserException when
        /// nothing helps.
        /// </summary>
        /// <param name="file">Its size</param>
        /// <param name="pictures">So much of it are pictures. If it was given up because it got too large: what it would have been</param>
        public bool IsDone(long file, double pictures, bool wasGivenUp)
        {
            bool fits = file <= Most && !wasGivenUp;
            // What has been tried before, and was better than what came after it, is as good as it gets.
            if (fits && (Quality == 0 || Quality == Best || attempts >= Enough.Length || file >= Most * Enough[attempts] || tried.Exists(k => IsLike(k) && k.Quality == Quality))) return true;
            attempts++;
            if (attempts == MostAttempts) throw new UserException(Text.Format("Bu video %@'a sığdırılamadı. Kısaltıp yeniden dene.", Format.Bytes(Most)));
            if (!wasGivenUp) rest = file - pictures;
            pictures = Math.Max(pictures, 1);
            // The more often it did not work, the more careful.
            double room = Room(Aim - 0.03 * (attempts - 1));
            if (Quality == 0)
            {
                Known good = tried.FindLast(k => k.Fits);
                if (good != null)
                {
                    LongSide = good.LongSide;
                    Fps = good.Fps;
                    Quality = good.Quality;
                    return false;
                }
                if (step < Steps.Length - 1) step++;
                TakeAverage(Math.Min(BitRate / 8 * seconds * Math.Min(room / pictures, 0.9), room));
                return false;
            }
            last = new Known { LongSide = LongSide, Fps = Fps, Quality = Quality, Bytes = pictures, Fits = fits };
            // Two attempts in the same size say more than the short pieces did.
            Known other = tried.FindLast(k => IsLike(k) && k.Quality != Quality);
            if (other != null) growth = Math.Max(0.02, Math.Min(Math.Log(pictures / other.Bytes) / (Quality - other.Quality), 0.12));
            tried.Add(last);
            if (attempts > Enough.Length)
            {
                TakeAverage(room * 0.95);
                return false;
            }
            // Until now it was only a guess. After this it never goes back to a larger picture.
            if (attempts == 1) step = 0;
            Plan(room);
            return false;
        }
    }
}
