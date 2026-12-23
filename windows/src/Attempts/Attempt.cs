using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Editor;
using Kadraj.Highlights;
using Kadraj.Models;

namespace Kadraj.Attempts
{
    /// <summary>Where somebody begins to try once more, and what the user has decided about it.</summary>
    sealed class Beginning
    {
        /// <summary>Seconds of the recording</summary>
        public double At;
        /// <summary>
        /// From here on there was something to wait for before this one could begin: that it loads, a menu. So the one before it was
        /// over by then. Kadraj has found that out; null = there was nothing.
        /// </summary>
        public double? Waiting;
        /// <summary>
        /// The user says that whatever is going on there is over then. That is another try if they have added one in between only
        /// afterwards, see Attempt.EndOf.
        /// </summary>
        public double? End;
        /// <summary>It does not get into the film.</summary>
        public bool IsOut;
    }

    /// <summary>
    /// Somebody tries the same thing in a game again and again. This is one of the tries: from where it begins until the next
    /// one does.
    /// </summary>
    sealed class Attempt
    {
        /// <summary>A shorter one is nothing to look at (seconds in the film).</summary>
        public const double Least = 0.2;

        /// <summary>Seconds of the recording</summary>
        public double From, Until;
        /// <summary>The first one is number 1. Those that the user does not want are not counted, those that are too short are.</summary>
        public int Number;
        /// <summary>What is left of it: what the user has cut out of the recording stays out.</summary>
        public List<Clip> Parts;

        /// <summary>How long it is in the film (seconds)</summary>
        public double Length { get { return Parts.Sum(c => c.OutputDuration); } }

        /// <param name="beginnings">One after the other</param>
        /// <param name="speed">So many times faster than in the recording; no part of it gets faster than an editor allows.</param>
        public static List<Attempt> Of(Project recording, IList<Beginning> beginnings, double speed = 1)
        {
            List<Attempt> all = new List<Attempt>();
            int number = 0;
            for (int i = 0; i < beginnings.Count; i++)
            {
                Beginning b = beginnings[i];
                Attempt a = new Attempt { From = b.At, Until = UntilOf(recording, beginnings, i), Number = number + 1 };
                if (b.IsOut || !(a.Until > a.From)) continue;
                number++;
                a.Parts = HighlightClips.Parts(recording, new[] { new Highlight { From = a.From, Until = a.Until } });
                foreach (Clip c in a.Parts) c.Speed = Math.Min(EditorModel.FastestSpeed, c.Speed * speed);
                if (a.Length >= Least) all.Add(a);
            }
            return all;
        }

        /// <summary>Where one of them is over (seconds of the recording)</summary>
        public static double UntilOf(Project recording, IList<Beginning> beginnings, int i)
        {
            Beginning next = i + 1 < beginnings.Count ? beginnings[i + 1] : null;
            double? end = EndOf(beginnings, i);
            if (!end.HasValue && next != null && next.Waiting - beginnings[i].At >= Least) end = next.Waiting;
            double until = next == null ? recording.Duration : next.At;
            return Math.Min(until, end ?? until);
        }

        /// <summary>Where one of them is over because the user has said so; null = they have not.</summary>
        public static double? EndOf(IList<Beginning> beginnings, int i)
        {
            double? first = null;
            for (int k = 0; k <= i; k++)
            {
                double? end = beginnings[k].End;
                if (end - beginnings[i].At >= Least && !(end >= first)) first = end;
            }
            return first;
        }

        /// <summary>The recording with nothing but a piece of this attempt.</summary>
        /// <param name="from">Seconds in the film, from where the attempt begins</param>
        public Project PieceOf(Project recording, double from, double until)
        {
            Project piece = Json.Copy(recording);
            piece.VideoTexts = null;        // they tell about the whole recording
            piece.Clips = new List<Clip>();
            double t = 0;
            foreach (Clip c in Parts)
            {
                double first = Math.Max(from - t, 0), last = Math.Min(until - t, c.OutputDuration);
                t += c.OutputDuration;
                if (last - first <= 0.001) continue;
                piece.Clips.Add(new Clip { SourceStart = c.SourceStart + first * c.Speed, SourceEnd = c.SourceStart + last * c.Speed, Speed = c.Speed });
            }
            return piece;
        }
    }
}
