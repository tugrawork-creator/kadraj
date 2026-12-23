using System;
using Kadraj.Capture;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>
    /// A clip of the last seconds that is wanted. The one that the user asks for with the shortcut can still grow: pressed
    /// again right away, it reaches back twice as far, and once more twice as far as that, until all that is kept is in it.
    /// So nobody has to know before the game how long the next good moment is going to be.
    /// </summary>
    sealed class ClipOrder
    {
        /// <summary>So long after a press the next one belongs to the same clip. The clip is not saved before that.</summary>
        internal const long Patience = 5 * RecordingClock.Second / 2;
        /// <summary>More than that is not kept for a clip that grows, in seconds.</summary>
        internal const int Longest = 120;

        /// <summary>Where it ends, in the time of the recording.</summary>
        public long Until { get; private set; }
        /// <summary>That moment on the clock on the wall.</summary>
        public Timestamp Time { get; private set; }
        /// <summary>null: the user has asked for it.</summary>
        public Reaction Reaction;
        /// <summary>Or somebody in the chat of the stream has.</summary>
        public bool IsOfChat;

        readonly int length, most;
        readonly long first;
        long pressed;
        int times = 1;

        /// <param name="length">Seconds of a clip that does not grow</param>
        /// <param name="most">Seconds that are kept</param>
        /// <param name="until">In the time of the recording</param>
        /// <param name="now">On the clock that never stands still: the recording may be paused meanwhile</param>
        public ClipOrder(int length, int most, long until, long now, Timestamp time)
        {
            this.length = length;
            this.most = Math.Max(length, most);
            Until = first = until;
            pressed = now;
            Time = time;
        }

        /// <summary>How far it reaches back from the first press, in seconds.</summary>
        public int Reach { get { return (int)Math.Min(most, (long)length * times); } }

        /// <summary>From its beginning to its end, in seconds. What has happened between the presses is in it as well.</summary>
        public double Length { get { return Reach + (Until - first) / (double)RecordingClock.Second; } }

        /// <summary>
        /// Whether a wish that does not make another clip longer is worth one of its own. A shout or a viewer right after
        /// another wish means the same moment. The user's own press always counts: it can grow, and it goes to the clipboard.
        /// </summary>
        /// <param name="since">The wish before it, whoever had it</param>
        public static bool IsNew(bool isPress, long since)
        {
            return isPress || since >= RecordingClock.Second;
        }

        /// <summary>The user could still make it longer.</summary>
        public bool IsOpen(long now)
        {
            return Reaction == null && !IsOfChat && now - pressed < Patience;
        }

        /// <summary>The shortcut once more.</summary>
        public void Grow(long until, long now, Timestamp time)
        {
            if (Reach < most) times *= 2;
            Until = until;
            Time = time;
            pressed = now;
        }

        /// <summary>
        /// So much has to stay in memory for clips of this length, in seconds: four times as much, on a computer with little
        /// memory twice. It is never more than what the longest choice needs anyway.
        /// </summary>
        /// <param name="memory">Bytes of the computer; negative: unknown</param>
        public static int Kept(int length, long memory)
        {
            return Math.Max(length, Math.Min(Longest, length * (memory < 12L << 30 ? 2 : 4)));
        }
    }
}
