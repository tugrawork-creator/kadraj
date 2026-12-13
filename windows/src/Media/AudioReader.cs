using System;
using System.Runtime.InteropServices;
using Kadraj.Interop;

namespace Kadraj.Media
{
    /// <summary>Gives the sound of a file as 48 kHz stereo, at any place. MTA threads, one at a time.</summary>
    sealed class AudioReader : IDisposable
    {
        public const int Rate = 48000;

        /// <summary>So much stays readable behind the current place (frames): time stretching steps back all the time.</summary>
        const int Behind = 8192, Capacity = 1 << 16;

        IMFSourceReader reader;
        long length, skip;
        int rate, channels;
        bool ended;
        /// <summary>The sound from start to end without gaps.</summary>
        readonly float[] cache = new float[Capacity * 2];
        long start, end;
        /// <summary>The last decoded block, until it is in the cache.</summary>
        float[] block = new float[0];
        long blockStart;
        int blockFrames;

        /// <summary>1 = mono: both sides carry the same.</summary>
        public int SourceChannels { get; private set; }
        /// <summary>What the file says (seconds), 0 if it does not.</summary>
        public double Duration { get { return (double)length / Rate; } }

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
            while (frames > 0)
            {
                if (position < 0)
                {
                    int silent = (int)Math.Min(frames, -position);
                    position += silent;
                    offset += silent;
                    frames -= silent;
                    continue;
                }
                if (position < start || position > end + Rate / 2) Seek(position);
                int wanted = Math.Min(frames, Capacity / 2);
                while (end < position + wanted && Extend(position, position + wanted)) { }
                int count = (int)Math.Min(wanted, end - position);
                if (count <= 0) return;
                Array.Copy(cache, (position - start) * 2, buffer, offset * 2, count * 2);
                position += count;
                offset += count;
                frames -= count;
            }
        }

        void Seek(long position)
        {
            // A decoder needs a moment to swing in.
            start = end = Math.Max(0, position - 4096);
            blockFrames = 0;
            // Files refuse positions behind their end.
            ended = length > 0 && start >= length;
            if (ended) return;
            PropVariant v = PropVariant.FromLong((long)(start * MF.Second / Rate));
            MF.Check(reader.SetCurrentPosition(Guid.Empty, ref v));
        }

        /// <summary>Adds to the end of the cache; false at the end of the file.</summary>
        bool Extend(long position, long until)
        {
            if (blockFrames == 0 && !ended) Decode();
            if (blockFrames == 0) return false;
            // Rounded times must not tear the sound apart.
            if (Math.Abs(blockStart - end) < 100) blockStart = end;
            int drop = (int)Math.Min(blockFrames, Math.Max(0, end - blockStart));
            int count = blockStart > end ? (int)Math.Min(blockStart - end, until - end) : blockFrames - drop;
            if (end - start + count > Capacity)
            {
                long keep = Math.Max(start, Math.Min(end, position - Behind));
                Array.Copy(cache, (keep - start) * 2, cache, 0, (end - keep) * 2);
                start = keep;
            }
            count = (int)Math.Min(count, Capacity - (end - start));
            if (blockStart > end)
            {
                Array.Clear(cache, (int)(end - start) * 2, count * 2);
                end += count;
                return true;
            }
            Array.Copy(block, drop * 2, cache, (end - start) * 2, count * 2);
            end += count;
            if (drop + count >= blockFrames)
            {
                blockFrames = 0;
                return true;
            }
            blockStart = end;
            blockFrames -= drop + count;
            Array.Copy(block, (drop + count) * 2, block, 0, blockFrames * 2);
            return true;
        }

        unsafe void Decode()
        {
            while (!ended && blockFrames == 0)
            {
                uint index;
                int flags;
                long time;
                IMFSample sample;
                MF.Check(reader.ReadSample(MF.FirstAudioStream, 0, out index, out flags, out time, out sample));
                if ((flags & MF.TypeChangedFlag) != 0) ReadFormat();
                if ((flags & (MF.EndOfStreamFlag | MF.ErrorFlag)) != 0) ended = true;
                if (sample == null) continue;
                IMFMediaBuffer buffer;
                sample.ConvertToContiguousBuffer(out buffer);
                IntPtr data;
                uint most, size;
                buffer.Lock(out data, out most, out size);
                int frames = (int)(size / 4 / channels);
                blockStart = (long)Math.Round(time * (double)Rate / MF.Second);
                blockFrames = rate == Rate ? frames : (int)((long)frames * Rate / rate);
                if (block.Length < blockFrames * 2) block = new float[blockFrames * 2];
                float* from = (float*)data;
                int right = channels > 1 ? 1 : 0;
                for (int i = 0; i < blockFrames; i++)
                {
                    double place = rate == Rate ? i : i * (double)rate / Rate;
                    int at = (int)place, after = Math.Min(at + 1, frames - 1);
                    float part = (float)(place - at);
                    float* a = from + (long)at * channels, b = from + (long)after * channels;
                    block[i * 2] = a[0] + (b[0] - a[0]) * part;
                    block[i * 2 + 1] = a[right] + (b[right] - a[right]) * part;
                }
                buffer.Unlock();
                MF.Free(buffer);
                MF.Free(sample);
            }
        }
    }
}
