using System;

namespace Kadraj.Capture
{
    /// <summary>
    /// When the last pictures of a recording came to the screen (RecordingClock.Now). The recording has each of them, and who
    /// only looks now and then can tell what they have missed. Any thread.
    /// </summary>
    sealed class PictureTimes
    {
        /// <summary>One after the other, the oldest is overwritten: some seconds.</summary>
        readonly long[] times = new long[512];
        long count;

        public void Add(long time)
        {
            lock (times) times[count++ % times.Length] = time;
        }

        /// <summary>That of the last one; long.MinValue: there was none.</summary>
        public long Newest
        {
            get { lock (times) return count == 0 ? long.MinValue : times[(count - 1) % times.Length]; }
        }

        /// <summary>The first picture after that of this time. long.MaxValue: there was none. If nobody knows it any more, the time itself: any moment since then.</summary>
        public long After(long time)
        {
            lock (times)
            {
                long found = long.MaxValue;
                for (long i = count - 1; i >= 0 && i >= count - times.Length; i--)
                {
                    if (times[i % times.Length] <= time) return found;
                    found = times[i % times.Length];
                }
                return count > times.Length ? time : found;
            }
        }
    }
}
