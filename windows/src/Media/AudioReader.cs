using System;
using System.Collections.Generic;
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
        FilmStream file;
        List<FilmPart> parts;
        uint stream;
        long length;
        int rate, channels;
        /// <summary>How much of each channel goes to the left and to the right</summary>
        float[] toLeft, toRight;
        /// <summary>The decoder for FLAC gives its blocks the time at which they end.</summary>
        bool timesAreEnds;
        bool ended;
        /// <summary>From here on there is nothing more. Known when the end was reached once.</summary>
        long over = long.MaxValue;
        /// <summary>The sound from start to end without gaps.</summary>
        readonly float[] cache = new float[Capacity * 2];
        long start, end;
        /// <summary>The last decoded block, until it is in the cache.</summary>
        float[] block = new float[0];
        long blockStart;
        int blockFrames;
        /// <summary>The next block is the first one after a jump: nothing before it says where it belongs but its own time.</summary>
        bool hasJumped;

        /// <summary>1 = mono: both sides carry the same.</summary>
        public int SourceChannels { get; private set; }
        /// <summary>What the file says (seconds), 0 if it does not.</summary>
        public double Duration { get { return (double)length / Rate; } }

        /// <summary>Null if the file has no sound or it cannot be decoded. Of several tracks it is the first.</summary>
        public static AudioReader Open(string path)
        {
            int tracks;
            return Open(path, out tracks);
        }

        /// <param name="tracks">How many sound tracks Windows has found in the file, also if none can be decoded</param>
        public static AudioReader Open(string path, out int tracks)
        {
            AudioReader r = new AudioReader();
            if (r.Start(path, out tracks)) return r;
            r.Dispose();
            return null;
        }

        bool Start(string path, out int tracks)
        {
            tracks = 0;
            MF.Start();
            Mp4Info info = Mp4Info.Read(path);
            if (FilmStream.Open(path, info, null, out reader, out file) < 0) return false;
            reader.SetStreamSelection(MF.AllStreams, 0);
            List<uint> streams = Streams();
            tracks = streams.Count;
            if (tracks == 0) return false;
            // Windows lists the sound tracks of MP4 and MOV files last first.
            stream = streams[info.HasIndex ? tracks - 1 : 0];
            if (reader.SetStreamSelection(stream, 1) < 0) return false;
            IMFMediaType native;
            if (reader.GetNativeMediaType(stream, 0, out native) < 0) return false;
            parts = info.AudioParts;
            uint value;
            SourceChannels = native.GetUINT32(MF.Channels, out value) >= 0 ? (int)value : 2;
            Guid subtype;
            bool isFlac = native.GetGUID(MF.Subtype, out subtype) >= 0 && subtype == MF.Flac;
            MF.Free(native);
            // Windows converts to this by itself; if it does not want to, we take what comes out of the decoder. Of more than
            // two channels we make two ourselves: how loud Windows makes them depends on the kind of file.
            uint wanted = (uint)Math.Max(2, SourceChannels);
            IMFMediaType t = MF.MediaType(MF.Audio, MF.Float);
            t.SetUINT32(MF.BitsPerSample, 32);
            t.SetUINT32(MF.SampleRate, Rate);
            t.SetUINT32(MF.Channels, wanted);
            t.SetUINT32(MF.BlockAlign, wanted * 4);
            t.SetUINT32(MF.BytesPerSecond, Rate * wanted * 4);
            int hr = reader.SetCurrentMediaType(stream, IntPtr.Zero, t);
            MF.Free(t);
            if (hr < 0)
            {
                t = MF.MediaType(MF.Audio, MF.Float);
                hr = reader.SetCurrentMediaType(stream, IntPtr.Zero, t);
                MF.Free(t);
                if (hr < 0) return false;
            }
            ReadFormat();
            PropVariant duration;
            if (reader.GetPresentationAttribute(MF.MediaSource, MF.Duration, out duration) >= 0) length = (long)(duration.Long / MF.Second * Rate);
            if (rate <= 0 || channels <= 0) return false;
            if (!isFlac) return true;
            Decode();
            timesAreEnds = blockFrames > 0 && blockStart >= blockFrames - 1;
            if (timesAreEnds) blockStart -= blockFrames;
            return true;
        }

        List<uint> Streams()
        {
            List<uint> found = new List<uint>();
            IMFMediaType t;
            for (uint i = 0; reader.GetNativeMediaType(i, 0, out t) >= 0; i++)
            {
                Guid major;
                if (t.GetGUID(MF.MajorType, out major) >= 0 && major == MF.Audio) found.Add(i);
                MF.Free(t);
            }
            return found;
        }

        void ReadFormat()
        {
            IMFMediaType t;
            MF.Check(reader.GetCurrentMediaType(stream, out t));
            uint value;
            rate = t.GetUINT32(MF.SampleRate, out value) >= 0 ? (int)value : 0;
            channels = t.GetUINT32(MF.Channels, out value) >= 0 ? (int)value : 0;
            SetSides(t.GetUINT32(MF.ChannelMask, out value) >= 0 ? value : 0);
            MF.Free(t);
        }

        /// <param name="mask">One bit for each place of a loudspeaker, in the order of the channels; 0 = unknown</param>
        void SetSides(uint mask)
        {
            const float part = 0.7071f;
            toLeft = new float[channels];
            toRight = new float[channels];
            if (channels <= 2)
            {
                if (channels > 0) toLeft[0] = toRight[channels - 1] = 1;
                return;
            }
            if (mask == 0) mask = channels == 3 ? 0x7u : channels == 4 ? 0x33 : channels == 5 ? 0x37 : channels == 6 ? 0x3Fu : 0x63F;
            for (int place = 0, channel = 0; place < 18 && channel < channels; place++)
            {
                if ((mask >> place & 1) == 0) continue;
                switch (place)
                {
                    case 0: toLeft[channel] = 1; break;
                    case 1: toRight[channel] = 1; break;
                    case 2: toLeft[channel] = toRight[channel] = part; break;           // in front: who speaks in films
                    case 3: break;                                                      // the deepest tones
                    case 4: case 6: case 9: toLeft[channel] = part; break;
                    case 5: case 7: case 10: toRight[channel] = part; break;
                    default: toLeft[channel] = toRight[channel] = 0.5f; break;          // behind and above
                }
                channel++;
            }
        }

        public void Dispose()
        {
            MF.Free(reader);
            reader = null;
            if (file != null) file.Dispose();
            file = null;
        }

        /// <summary>Fills frames (left, right) from this position on; silence before, after and wherever there is nothing.</summary>
        public void Read(long position, float[] buffer, int offset, int frames)
        {
            Array.Clear(buffer, offset * 2, frames * 2);
            foreach (FilmPart part in parts)
            {
                long begin = Math.Max(position, Frames(part.Begin)), end = Math.Min(position + frames, Frames(part.End));
                if (begin < end) ReadFile(begin + Frames(part.Skip), buffer, offset + (int)(begin - position), (int)(end - begin));
            }
        }

        static long Frames(double seconds)
        {
            return (long)Math.Round(seconds * Rate);
        }

        /// <param name="position">In the track as the file holds it</param>
        void ReadFile(long position, float[] buffer, int offset, int frames)
        {
            while (frames > 0)
            {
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
            hasJumped = true;
            ended = start >= over;
            if (ended) return;
            // Files refuse positions behind their end. Extend goes on from there.
            long place = length > 0 ? Math.Min(start, length - 1) : start;
            PropVariant v = PropVariant.FromLong((long)(place * MF.Second / Rate));
            MF.Check(reader.SetCurrentPosition(Guid.Empty, ref v));
        }

        /// <summary>Adds to the end of the cache; false at the end of the file.</summary>
        bool Extend(long position, long until)
        {
            if (blockFrames == 0 && !ended) Decode();
            if (blockFrames == 0) return false;
            // Rounded times must not tear the sound apart.
            if (!hasJumped && Math.Abs(blockStart - end) < 100) blockStart = end;
            hasJumped = false;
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
                MF.Check(reader.ReadSample(stream, 0, out index, out flags, out time, out sample));
                if ((flags & MF.TypeChangedFlag) != 0) ReadFormat();
                if ((flags & (MF.EndOfStreamFlag | MF.ErrorFlag)) != 0) ended = true;
                if (sample == null)
                {
                    if ((flags & MF.EndOfStreamFlag) != 0) over = Math.Min(over, end);
                    continue;
                }
                IMFMediaBuffer buffer;
                sample.ConvertToContiguousBuffer(out buffer);
                IntPtr data;
                uint most, size;
                buffer.Lock(out data, out most, out size);
                int frames = (int)(size / 4 / channels);
                blockStart = (long)Math.Round(time * (double)Rate / MF.Second);
                blockFrames = rate == Rate ? frames : (int)((long)frames * Rate / rate);
                if (timesAreEnds) blockStart -= blockFrames;
                if (block.Length < blockFrames * 2) block = new float[blockFrames * 2];
                float* from = (float*)data;
                for (int i = 0; i < blockFrames; i++)
                {
                    double place = rate == Rate ? i : i * (double)rate / Rate;
                    int at = (int)place, after = Math.Min(at + 1, frames - 1);
                    float part = (float)(place - at), left = 0, right = 0;
                    float* a = from + (long)at * channels, b = from + (long)after * channels;
                    for (int c = 0; c < channels; c++)
                    {
                        float v = a[c] + (b[c] - a[c]) * part;
                        left += v * toLeft[c];
                        right += v * toRight[c];
                    }
                    block[i * 2] = left;
                    block[i * 2 + 1] = right;
                }
                buffer.Unlock();
                MF.Free(buffer);
                MF.Free(sample);
            }
        }
    }
}
