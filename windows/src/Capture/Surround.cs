using System;

namespace Kadraj.Capture
{
    /// <summary>
    /// Makes two channels of the sound of a device that has more of them. Windows would do that, too, but makes everything so
    /// much quieter that all channels together could never be too loud: a game in stereo on a headset with eight channels comes
    /// out with a fifth of its loudness. Here the front ones stay as they are, and only what is really too loud is taken back.
    /// </summary>
    sealed class Surround
    {
        /// <summary>By their bits in the channel mask of Windows, from the lowest: how much of each goes to the left and to the right.</summary>
        const float Side = 0.7071f;
        static readonly float[] Left = { 1, 0, Side, 0, Side, 0, Side, 0, 0.5f, Side, 0, 0.5f, Side, 0.5f, 0, Side, 0.5f, 0 };
        static readonly float[] Right = { 0, 1, Side, 0, 0, Side, 0, Side, 0.5f, 0, Side, 0.5f, 0, 0.5f, Side, 0, 0.5f, Side };
        /// <summary>After something that was too loud, each block may be so much louder than the one before.</summary>
        const float Recovery = 1.003f;

        public readonly int Channels;
        public readonly uint Mask;
        readonly float[] left, right;
        float gain = 1;

        Surround(int channels, uint mask)
        {
            Channels = channels;
            Mask = mask;
            left = new float[channels];
            right = new float[channels];
            for (int bit = 0, c = 0; c < channels; bit++)
            {
                if ((mask >> bit & 1) == 0) continue;
                left[c] = Left[bit];
                right[c++] = Right[bit];
            }
        }

        /// <summary>null: one or two channels, or an order that nobody knows. Then Windows is asked for two.</summary>
        public static Surround Of(int channels, uint mask)
        {
            if (channels <= 2 || channels > 18 || mask >> Left.Length != 0 || (mask & 3) != 3) return null;
            int bits = 0;
            for (uint m = mask; m != 0; m >>= 1) bits += (int)(m & 1);
            return bits == channels ? new Surround(channels, mask) : null;
        }

        /// <param name="all">As the device has them, one after the other</param>
        /// <param name="stereo">Gets two for each of the frames</param>
        public void Fold(float[] all, int frames, float[] stereo)
        {
            float loudest = 0;
            for (int i = 0, at = 0; i < frames; i++)
            {
                float l = 0, r = 0;
                for (int c = 0; c < Channels; c++, at++)
                {
                    float v = all[at];
                    l += v * left[c];
                    r += v * right[c];
                }
                stereo[i * 2] = l;
                stereo[i * 2 + 1] = r;
                loudest = Math.Max(loudest, Math.Max(Math.Abs(l), Math.Abs(r)));
            }
            if (loudest <= 1 && gain == 1) return;
            // Down within a millisecond, up again over a second or two, so that it is not heard as a change.
            float from = gain, to = Math.Min(Math.Min(1, gain * Recovery), loudest > 1 ? 1 / loudest : 1);
            int way = to < from ? Math.Min(frames, 48) : frames;
            for (int i = 0; i < frames; i++)
            {
                float g = i < way ? from + (to - from) * (i + 1) / way : to;
                stereo[i * 2] = Math.Max(-1, Math.Min(1, stereo[i * 2] * g));
                stereo[i * 2 + 1] = Math.Max(-1, Math.Min(1, stereo[i * 2 + 1] * g));
            }
            gain = to;
        }
    }
}
