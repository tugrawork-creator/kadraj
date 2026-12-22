using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Models;

namespace Kadraj.Characters
{
    /// <summary>
    /// A character in a stream: it speaks while the user speaks, and looks where the mouse is now. There is only this moment,
    /// so it does not matter which one is asked for.
    /// </summary>
    sealed class LiveCharacter : CharacterMotion
    {
        /// <summary>
        /// So much later than in a recording the mouth moves, because nobody knows yet what comes (seconds). A stream lets the
        /// voice wait for it, see SoundMixer.VoiceDelay.
        /// </summary>
        public const double Late = 0.085;
        /// <summary>
        /// Sound comes in pieces, pictures are drawn in between. What was left over all the time during so many pictures is not
        /// needed to get from one piece to the next and only makes the mouth late.
        /// </summary>
        const int Rounds = 15;
        /// <summary>Nobody watches a character that was away for longer than this do what it has missed (steps).</summary>
        const int Longest = CharacterMind.Rate / 2;
        /// <summary>When nothing comes from the microphone for so long, the mouth closes (steps).</summary>
        const int Patience = CharacterMind.Rate / 6;

        readonly CharacterMind mind;
        readonly VoiceEar ear = new VoiceEar();
        readonly LiveVoice voice = new LiveVoice();
        readonly Queue<VoiceStep> heard = new Queue<VoiceStep>();
        Mouth mouth;
        int missing, rounds, spare = int.MaxValue;
        long done = -1;
        double lastClick = double.MinValue, lastKey = double.MinValue;
        CharacterMoment now;

        /// <param name="hasPointer">Something is known about the mouse; not so in games.</param>
        public LiveCharacter(bool hasPointer)
        {
            mind = new CharacterMind(!hasPointer);
        }

        /// <summary>What the microphone gives, at 48 kHz. On a thread of the sound.</summary>
        public void Hear(float[] samples, int frames, int channels, long position)
        {
            lock (heard)
            {
                for (int i = 0; i < frames; i++)
                {
                    double sum = 0;
                    for (int c = 0; c < channels; c++) sum += samples[i * channels + c];
                    VoiceStep step;
                    if (!ear.Hear(sum / channels, out step)) continue;
                    heard.Enqueue(step);
                    // While the recording is paused nobody takes them away.
                    if (heard.Count > Longest) heard.Dequeue();
                }
            }
        }

        /// <summary>Goes on to this moment. On the thread that draws.</summary>
        /// <param name="seconds">Of a clock that never goes back</param>
        /// <param name="lately">What the mouse and the keys did in the last moments; null: nothing is known</param>
        /// <param name="start">Where its times begin, in seconds of the recording</param>
        /// <param name="until">This moment in the same times: what the mouse does later is not to be seen yet</param>
        public void Advance(double seconds, RecordingEvents lately, double start, double until = double.MaxValue)
        {
            long wanted = (long)(seconds * CharacterMind.Rate);
            int due = (int)Math.Min(Longest, done < 0 ? 1 : wanted - done);
            if (due <= 0) return;
            done = wanted;
            Rendering.Vec? pointer = null;
            bool clicks = false, keys = false;
            if (lately != null)
            {
                int c = lately.Cursor.Count, b = lately.Clicks.Count, k = lately.Keys.Count;
                while (c > 0 && lately.Cursor[c - 1].T > until) c--;
                while (b > 0 && lately.Clicks[b - 1].T > until) b--;
                while (k > 0 && lately.Keys[k - 1].T > until) k--;
                if (c > 0) pointer = new Rendering.Vec(lately.Cursor[c - 1].X, lately.Cursor[c - 1].Y).Clamp01();
                if (b > 0) clicks = IsNew(start + lately.Clicks[b - 1].T, ref lastClick);
                if (k > 0) keys = IsNew(start + lately.Keys[k - 1].T, ref lastKey);
            }
            lock (heard)
            {
                for (int i = 0; i < due; i++)
                {
                    if (heard.Count > 0)
                    {
                        mouth = voice.Of(heard.Dequeue());
                        missing = 0;
                    }
                    else if (++missing > Patience) mouth = new Mouth();
                    now = mind.Next(mouth, pointer, i == 0 && clicks, i == 0 && keys);
                }
                spare = Math.Min(spare, heard.Count);
                if (++rounds < Rounds) return;
                for (; spare > 0; spare--) heard.Dequeue();
                spare = int.MaxValue;
                rounds = 0;
            }
        }

        static bool IsNew(double time, ref double last)
        {
            if (time <= last + 0.001) return false;
            last = time;
            return true;
        }

        public override CharacterMoment At(double time)
        {
            return now;
        }
    }
}
