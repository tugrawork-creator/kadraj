using System;
using Kadraj.Capture;

namespace Kadraj.Live
{
    /// <summary>
    /// How many bits a second a stream gets when the internet cannot carry all of them. Too many, and pictures have to be thrown
    /// away: the viewers see the stream stand still. With fewer they see it a little less sharp. As soon as what waits to be sent
    /// grows, the pictures get fewer bits, and when nothing has waited for a while, carefully more again.
    /// </summary>
    sealed class LiveQuality
    {
        /// <summary>So much waits when the connection is too slow, and so little when it is not, ms.</summary>
        const long Much = 700, Little = 250;
        /// <summary>So long it takes until fewer bits show in what waits.</summary>
        internal const long Pause = 5 * RecordingClock.Second / 2;
        internal const long Patience = 20 * RecordingClock.Second, MostPatience = 300 * RecordingClock.Second;
        const double Down = 0.7, MostDown = 0.45, Up = 1.25;
        /// <summary>So much of what the connection carries is used: what already waits has to go as well.</summary>
        const double Used = 0.8;
        /// <summary>Of the full rate. Half of it if somebody gets the stream well: they should not pay too much for a service that hangs.</summary>
        internal const double Least = 0.25, LeastForOne = 0.5;

        readonly double full;
        double rate;
        long loweredAt = -1, raisedAt = -1, calmSince = -1, waited, patience = Patience;

        public LiveQuality(double full)
        {
            this.full = full;
            rate = full;
        }

        public double Rate { get { return rate; } }
        public bool IsLowered { get { return rate < full; } }

        /// <summary>A few times a second. True: Rate has changed.</summary>
        /// <param name="most">So much waits for the slowest service, ms; -1: nobody is connected.</param>
        /// <param name="least">For the fastest</param>
        /// <param name="carried">So many bits a second the slowest took lately</param>
        public bool Follow(long now, long most, long least, double carried)
        {
            if (most < 0)
            {
                calmSince = -1;
                return false;
            }
            if (most >= Much)
            {
                calmSince = -1;
                if (loweredAt >= 0 && now - loweredAt < Pause) return false;
                double floor = full * (least >= Much ? Least : LeastForOne);
                // What waits gets less: it is enough, and only takes its time.
                bool helps = loweredAt >= 0 && now - loweredAt < 2 * Pause && most < waited - Little / 2;
                waited = most;
                loweredAt = now;
                if (helps || rate <= floor) return false;
                // It was too early to ask for more. The next time it takes longer, or the picture would change all the time.
                if (raisedAt >= 0 && now - raisedAt < Patience) patience = Math.Min(patience * 2, MostPatience);
                raisedAt = -1;
                // Straight to what goes through, but not all the way down because of a second in which nothing did.
                rate = Math.Max(floor, Math.Max(rate * MostDown, Math.Min(rate * Down, carried * Used)));
                return true;
            }
            if (most > Little)
            {
                calmSince = -1;
                return false;
            }
            if (calmSince < 0) calmSince = now;
            if (now - calmSince < patience) return false;
            if (!IsLowered)
            {
                // Well for a long time: what was before does not count any more.
                if (now - calmSince >= MostPatience) patience = Patience;
                return false;
            }
            calmSince = raisedAt = now;
            rate = Math.Min(full, rate * Up);
            return true;
        }
    }
}
