using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>A mouth at one moment, see CharacterPose, and what else there is to know about a voice.</summary>
    struct Mouth
    {
        public double Open, Wide, Teeth;
        /// <summary>Somebody speaks.</summary>
        public bool IsVoice;
        /// <summary>How loud, measured against how they usually speak: 1 = as usual, 0 = nothing</summary>
        public double Loud;
        /// <summary>How much louder than usual (dB)</summary>
        public double Above;
    }

    /// <summary>
    /// How somebody usually sounds. Every voice and every microphone is different, so a mouth opens not where a sound has a
    /// certain strength but where it has more than is usual for this one.
    /// </summary>
    sealed class VoiceScale
    {
        /// <summary>Below this there is nobody (dB).</summary>
        double least = -48, usual = -32;
        double openMiddle = 0, openSpread = 6, frontMiddle = -10, frontSpread = 7;

        /// <summary>Somebody spoke in what it was made from.</summary>
        public bool IsKnown { get; private set; }

        /// <summary>Nobody has been heard yet: what most microphones give.</summary>
        public VoiceScale()
        {
        }

        /// <param name="steps">All of a recording, or what was heard lately</param>
        public VoiceScale(IEnumerable<VoiceStep> steps)
        {
            VoiceStep[] all = steps.ToArray();
            const int enough = 2 * VoiceEar.Rate;
            if (all.Length < enough) return;
            double peak = At(Sorted(all, s => s.Level), 0.97), limit = Math.Max(Math.Max(Noise(all) + 9, peak - 32), -64);
            VoiceStep[] voice = all.Where(s => s.Level > limit).ToArray();
            // Something that is hardly ever there is no voice, but a chair or a door. A noisy room is none either.
            if (peak < -58 || voice.Length < enough / 2)
            {
                least = Math.Max(least, limit);
                usual = Math.Max(usual, least + 12);
                return;
            }
            IsKnown = true;
            least = limit;
            usual = At(Sorted(voice, s => s.Level), 0.55);
            VoiceStep[] vowels = voice.Where(s => s.Level > usual - 7 && s.Hiss < -12).ToArray();
            if (vowels.Length < enough / 4) return;
            float[] open = Sorted(vowels, s => s.Open), front = Sorted(vowels, s => s.Front);
            openMiddle = At(open, 0.5);
            openSpread = Math.Max(2.5, (At(open, 0.85) - At(open, 0.15)) / 2);
            frontMiddle = At(front, 0.5);
            frontSpread = Math.Max(3, (At(front, 0.85) - At(front, 0.15)) / 2);
        }

        /// <summary>How loud it is where nobody speaks: a fan, a street, a game from the loudspeakers (dB)</summary>
        static double Noise(VoiceStep[] all)
        {
            // Longer than the gaps inside of words
            const int some = 6;
            float[] mean = new float[all.Length / some];
            for (int i = 0; i < mean.Length; i++)
            {
                double sum = 0;
                for (int j = 0; j < some; j++) sum += Math.Pow(10, all[i * some + j].Level / 10.0);
                mean[i] = (float)(10 * Math.Log10(sum / some));
            }
            Array.Sort(mean);
            return At(mean, 0.06);
        }

        static float[] Sorted(VoiceStep[] steps, Func<VoiceStep, float> what)
        {
            float[] all = Array.ConvertAll(steps, s => what(s));
            Array.Sort(all);
            return all;
        }

        static double At(float[] sorted, double share)
        {
            return sorted[(int)Math.Min(sorted.Length - 1, share * sorted.Length)];
        }

        /// <summary>For the tests</summary>
        public override string ToString()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "from {0:0} dB, usually {1:0} dB, open {2:0.0}+-{3:0.0}, wide {4:0.0}+-{5:0.0}",
                least, usual, openMiddle, openSpread, frontMiddle, frontSpread);
        }

        public Mouth Of(VoiceStep s)
        {
            Mouth m = new Mouth();
            double above = s.Level - least;
            if (above <= 0) return m;
            m.IsVoice = true;
            m.Above = s.Level - usual;
            m.Loud = Maths.Clamp(1 + m.Above / Math.Max(10, usual - least + 4), 0, 1.6);
            // s and sh: the teeth are together, whatever the rest says. For sh the lips are round, and more of it is lower.
            double hiss = Maths.Clamp((s.Hiss + 9) / 16, 0, 1), sh = Maths.Clamp((6 - (s.Hiss - s.Open - s.Front)) / 10, 0, 1);
            double open = Between((s.Open - openMiddle) / openSpread), front = Math.Tanh((s.Front - frontMiddle) / frontSpread * 0.9);
            double loud = Maths.Clamp(m.Loud, 0, 1.25);
            m.Open = Maths.Clamp(loud * (0.22 + 0.62 * open) * (1 - 0.75 * hiss) + 0.10 * hiss * Math.Min(1, above / 6), 0, 1);
            // With the mouth wide open the lips are neither round nor wide.
            m.Wide = Maths.Clamp((front * (1 - 0.55 * open) + 0.12 * open) * (1 - hiss) + (0.55 - 1.1 * sh) * hiss, -1, 1);
            m.Teeth = hiss * Math.Min(1, above / 6);
            return m;
        }

        /// <summary>From -1 ... 1 and beyond to 0 ... 1, softly</summary>
        static double Between(double x)
        {
            return 0.5 + 0.5 * Math.Tanh(x * 1.1);
        }
    }

    /// <summary>Gets used to a voice while it speaks, because nobody knows yet what comes: for streams and for the recorder.</summary>
    sealed class LiveVoice
    {
        /// <summary>So much of the past counts, and so often it is looked at again (steps).</summary>
        const int Memory = 45 * VoiceEar.Rate, Often = 2 * VoiceEar.Rate;

        readonly VoiceStep[] lately = new VoiceStep[Memory];
        long heard;
        VoiceScale scale = new VoiceScale();

        public Mouth Of(VoiceStep step)
        {
            lately[heard++ % Memory] = step;
            if (heard % Often == 0)
            {
                VoiceScale now = new VoiceScale(heard < Memory ? lately.Take((int)heard) : lately);
                // Somebody who says nothing for a while still has the same voice.
                if (now.IsKnown) scale = now;
            }
            return scale.Of(step);
        }
    }
}
