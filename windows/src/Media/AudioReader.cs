using System;
using System.Runtime.InteropServices;
using Kadraj.Interop;

namespace Kadraj.Media
{
    /// <summary>Gives the sound of a file as 48 kHz stereo, at any place. MTA threads, one at a time.</summary>
    sealed class AudioReader : IDisposable
    {
        public const int Rate = 48000;

        IMFSourceReader reader;
        float[] block = new float[0];
        long blockStart, length, skip;
        int blockFrames, rate, channels;
        bool ended;

        /// <summary>1 = mono: both sides carry the same.</summary>
        public int SourceChannels { get; private set; }

        /// <summary>Null if the file has no sound or it cannot be decoded.</summary>
        public static AudioReader Open(string path)
        {
            AudioReader r = new AudioReader();
            if (r.Start(path)) return r;
            r.Dispose();
            return null;
        }

        bool Start(string path)
        {
            MF.Start();
            if (MF.MFCreateSourceReaderFromURL(path, null, out reader) < 0) return false;
            reader.SetStreamSelection(MF.AllStreams, 0);
            if (reader.SetStreamSelection(MF.FirstAudioStream, 1) < 0) return false;
            IMFMediaType native;
            if (reader.GetNativeMediaType(MF.FirstAudioStream, 0, out native) < 0) return false;
            skip = (long)Math.Round(Mp4Info.Read(path).AudioSkip * Rate);
            uint value;
            SourceChannels = native.GetUINT32(MF.Channels, out value) >= 0 ? (int)value : 2;
            MF.Free(native);
            // Windows converts to this by itself; if it does not want to, we take what comes out of the decoder.
            IMFMediaType t = MF.MediaType(MF.Audio, MF.Float);
            t.SetUINT32(MF.BitsPerSample, 32);
            t.SetUINT32(MF.SampleRate, Rate);
            t.SetUINT32(MF.Channels, 2);
            t.SetUINT32(MF.BlockAlign, 8);
            t.SetUINT32(MF.BytesPerSecond, Rate * 8);
            int hr = reader.SetCurrentMediaType(MF.FirstAudioStream, IntPtr.Zero, t);
            MF.Free(t);
            if (hr < 0)
            {
                t = MF.MediaType(MF.Audio, MF.Float);
                hr = reader.SetCurrentMediaType(MF.FirstAudioStream, IntPtr.Zero, t);
                MF.Free(t);
                if (hr < 0) return false;
            }
            ReadFormat();
            PropVariant duration;
            if (reader.GetPresentationAttribute(MF.MediaSource, MF.Duration, out duration) >= 0) length = (long)(duration.Long / MF.Second * Rate);
            return rate > 0 && channels > 0;
        }

        void ReadFormat()
        {
            IMFMediaType t;
            MF.Check(reader.GetCurrentMediaType(MF.FirstAudioStream, out t));
            uint value;
            rate = t.GetUINT32(MF.SampleRate, out value) >= 0 ? (int)value : 0;
            channels = t.GetUINT32(MF.Channels, out value) >= 0 ? (int)value : 0;
            MF.Free(t);
        }

        public void Dispose()
        {
            MF.Free(reader);
            reader = null;
        }

        /// <summary>Fills frames (left, right) from this position on; silence before, after and wherever there is nothing.</summary>
        public void Read(long position, float[] buffer, int offset, int frames)
        {
            Array.Clear(buffer, offset * 2, frames * 2);
            position += skip;
            long end = position + frames;
            bool jumped = false;
            while (position < end)
            {
                long blockEnd = blockStart + blockFrames;
                if (position < blockStart || position > blockEnd + Rate / 2)
                {
                    // In front of this block: either a gap that we just came across, or we have to go back.
                    if (position < blockStart && (jumped || position >= gapStart))
                    {
                        if (blockStart >= end) return;
                        position = blockStart;
                        continue;
                    }
                    if (position < 0)
                    {
                        position = Math.Min(0, end);
                        continue;
                    }
                    Seek(position);
                    jumped = true;
                    continue;
                }
                if (position >= blockEnd)
                {
                    if (ended || !ReadBlock()) return;
                    continue;
                }
                int count = (int)Math.Min(end, blockEnd) - (int)position;
                Array.Copy(block, (position - blockStart) * 2, buffer, (offset + frames - (end - position)) * 2, count * 2);
                position += count;
            }
        }

        /// <summary>From here to the current block the file has nothing.</summary>
        long gapStart;

        void Seek(long position)
        {
            // A decoder needs a moment to swing in; what comes before the position is thrown away.
            blockStart = Math.Max(0, position - 4096);
            blockFrames = 0;
            gapStart = blockStart;
            // Files refuse positions behind their end.
            ended = length > 0 && blockStart >= length;
            if (ended) return;
            PropVariant v = PropVariant.FromLong((long)(blockStart * MF.Second / Rate));
            MF.Check(reader.SetCurrentPosition(Guid.Empty, ref v));
        }

        unsafe bool ReadBlock()
        {
            while (true)
            {
                uint index;
                int flags;
                long time;
                IMFSample sample;
                MF.Check(reader.ReadSample(MF.FirstAudioStream, 0, out index, out flags, out time, out sample));
                if ((flags & MF.TypeChangedFlag) != 0) ReadFormat();
                if ((flags & (MF.EndOfStreamFlag | MF.ErrorFlag)) != 0) ended = true;
                if (sample == null)
                {
                    if (ended) return false;
                    continue;
                }
                IMFMediaBuffer buffer;
                sample.ConvertToContiguousBuffer(out buffer);
                IntPtr data;
                uint most, length;
                buffer.Lock(out data, out most, out length);
                int frames = (int)(length / 4 / channels);
                long start = (long)Math.Round(time * (double)Rate / MF.Second), end = blockStart + blockFrames;
                // Rounded times must not tear the sound apart.
                if (Math.Abs(start - end) < 100) start = end;
                int converted = rate == Rate ? frames : (int)((long)frames * Rate / rate);
                if (block.Length < converted * 2) block = new float[converted * 2];
                float* from = (float*)data;
                for (int i = 0; i < converted; i++)
                {
                    double place = rate == Rate ? i : i * (double)rate / Rate;
                    int at = (int)place, after = Math.Min(at + 1, frames - 1);
                    float part = (float)(place - at);
                    float* a = from + (long)at * channels, b = from + (long)after * channels;
                    int right = channels > 1 ? 1 : 0;
                    block[i * 2] = a[0] + (b[0] - a[0]) * part;
                    block[i * 2 + 1] = a[right] + (b[right] - a[right]) * part;
                }
                buffer.Unlock();
                MF.Free(buffer);
                MF.Free(sample);
                if (converted == 0) continue;
                gapStart = end;
                blockStart = start;
                blockFrames = converted;
                return true;
            }
        }
    }
}
