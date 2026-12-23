using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Kadraj.Capture
{
    /// <summary>
    /// Translates the clock of the computer into the time of the recording, which begins at zero and stands still during
    /// pauses. Pictures, sound, the camera and the mouse all use the same one, so they cannot drift apart. All times
    /// are 100 ns units. Any thread.
    /// </summary>
    sealed class RecordingClock
    {
        public const long Second = 10000000;

        readonly object sync = new object();
        /// <summary>Beginning and end of every pause.</summary>
        readonly List<long> pauses = new List<long>();
        long start = long.MaxValue, end = long.MaxValue;

        /// <summary>The clock that Windows uses to date captured pictures and sound.</summary>
        public static long Now { get { return Time(Stopwatch.GetTimestamp()); } }

        /// <summary>What a Stopwatch has counted, in 100 ns. "ticks * Second / Frequency" would be too large for a long after a day.</summary>
        public static long Time(long ticks)
        {
            long f = Stopwatch.Frequency;
            return f == Second ? ticks : ticks / f * Second + ticks % f * Second / f;
        }

        public bool HasStarted { get { lock (sync) return start != long.MaxValue; } }
        public bool IsPaused { get { lock (sync) return pauses.Count % 2 == 1; } }
        public bool HasStopped { get { lock (sync) return end != long.MaxValue; } }

        public void Start(long at)
        {
            lock (sync) start = at;
        }

        public void Pause(long at)
        {
            lock (sync) if (start != long.MaxValue && end == long.MaxValue && pauses.Count % 2 == 0) pauses.Add(Math.Max(at, start));
        }

        public void Resume(long at)
        {
            lock (sync) if (end == long.MaxValue && pauses.Count % 2 == 1) pauses.Add(Math.Max(at, pauses[pauses.Count - 1]));
        }

        public void Stop(long at)
        {
            lock (sync) if (end == long.MaxValue) end = Math.Max(at, start);
        }

        /// <summary>The time of the recording, which stands still in pauses and after the end. Negative before the beginning.</summary>
        public long Position(long time)
        {
            bool running;
            return Position(time, out running);
        }

        /// <param name="running">Whether this moment belongs to the recording</param>
        public long Position(long time, out bool running)
        {
            lock (sync)
            {
                running = false;
                if (start == long.MaxValue) return -Second;
                if (time < start) return time - start;
                running = time < end;
                time = Math.Min(time, end);
                long position = time - start;
                for (int i = 0; i < pauses.Count; i += 2)
                {
                    if (time < pauses[i]) break;
                    long until = i + 1 < pauses.Count ? pauses[i + 1] : long.MaxValue;
                    if (time < until) running = false;
                    position -= Math.Min(time, until) - pauses[i];
                }
                return position;
            }
        }

        /// <summary>The length of the recording so far.</summary>
        public long Length { get { return Math.Max(0, Position(Now)); } }

        /// <summary>Whether the last pause is over. False if there was none.</summary>
        public bool HasResumed { get { lock (sync) return pauses.Count > 0 && pauses.Count % 2 == 0; } }

        /// <summary>Whether a pause has ended at most so long before this time.</summary>
        public bool HasJustResumed(long time, long within)
        {
            lock (sync) return pauses.Count > 0 && pauses.Count % 2 == 0 && time - pauses[pauses.Count - 1] < within;
        }

        /// <summary>When the pause began that has not ended yet; long.MaxValue: there is none.</summary>
        public long PausedSince
        {
            get { lock (sync) return pauses.Count % 2 == 1 ? pauses[pauses.Count - 1] : long.MaxValue; }
        }
    }
}
