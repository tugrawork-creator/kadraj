using System;
using System.Collections.Generic;
using System.IO;

namespace Kadraj.Media
{
    /// <summary>Rewrites the output of video encoders into the form that MP4 files contain.</summary>
    static class Bitstream
    {
        struct Unit
        {
            public int Start, End;
        }

        /// <summary>
        /// Encoders separate the units of a picture with start codes; in MP4 files every unit begins with its length.
        /// The parameter sets move into the configuration (null if there are none in this picture).
        /// </summary>
        /// <param name="result">Gets the picture; a larger one takes its place if it is too small.</param>
        /// <returns>How many bytes of the result the picture takes</returns>
        public static int ToLengthPrefixed(Packet p, VideoCodec codec, ref byte[] result, out bool isKey, out byte[] configuration)
        {
            isKey = false;
            configuration = null;
            byte[] data = p.Data;
            List<Unit> units = Units(data, p.Length);
            List<byte[]> video = new List<byte[]>(), sequence = new List<byte[]>(), picture = new List<byte[]>();
            int size = 0;
            for (int i = units.Count - 1; i >= 0; i--)
            {
                Unit u = units[i];
                int type = codec == VideoCodec.H264 ? data[u.Start] & 0x1F : data[u.Start] >> 1 & 0x3F;
                bool drop = codec == VideoCodec.H264 ? type == 7 || type == 8 || type == 9 : type >= 32 && type <= 35;
                isKey |= codec == VideoCodec.H264 ? type == 5 : type >= 16 && type <= 21;
                if (drop)
                {
                    List<byte[]> set = codec == VideoCodec.H264 ? (type == 7 ? sequence : type == 8 ? picture : null)
                        : type == 32 ? video : type == 33 ? sequence : type == 34 ? picture : null;
                    if (set != null)
                    {
                        byte[] copy = new byte[u.End - u.Start];
                        Buffer.BlockCopy(data, u.Start, copy, 0, copy.Length);
                        if (!set.Exists(delegate(byte[] o) { return Same(o, copy); })) set.Insert(0, copy);
                    }
                    units.RemoveAt(i);
                    continue;
                }
                size += 4 + u.End - u.Start;
            }
            if (sequence.Count > 0 && picture.Count > 0 && (codec == VideoCodec.H264 || video.Count > 0))
                configuration = codec == VideoCodec.H264 ? Avc(sequence, picture) : Hevc(video, sequence, picture);

            Memory.Grow(ref result, size);
            int at = 0;
            foreach (Unit u in units)
            {
                int length = u.End - u.Start;
                result[at++] = (byte)(length >> 24);
                result[at++] = (byte)(length >> 16);
                result[at++] = (byte)(length >> 8);
                result[at++] = (byte)length;
                Buffer.BlockCopy(data, u.Start, result, at, length);
                at += length;
            }
            return size;
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static List<Unit> Units(byte[] d, int length)
        {
            List<Unit> units = new List<Unit>();
            int start = -1, i = 0, last = length - 2;
            while (i < last)
            {
                // 00 00 01. Steps over two or three bytes wherever that is safe: there is a lot of data.
                if (d[i + 2] > 1) { i += 3; continue; }
                if (d[i + 2] == 1)
                {
                    if (d[i] == 0 && d[i + 1] == 0)
                    {
                        if (start >= 0) Add(units, d, start, i);
                        start = i + 3;
                    }
                    i += 3;
                    continue;
                }
                i++;
            }
            if (start >= 0) Add(units, d, start, length);
            return units;
        }

        static void Add(List<Unit> units, byte[] d, int start, int end)
        {
            while (end > start && d[end - 1] == 0) end--;   // the first byte of a long start code, and padding
            if (end > start) units.Add(new Unit { Start = start, End = end });
        }

        /// <summary>Contents of the avcC box.</summary>
        static byte[] Avc(List<byte[]> sequence, List<byte[]> picture)
        {
            for (int i = 0; i < sequence.Count; i++) sequence[i] = WithSrgbCurve(sequence[i]);
            MemoryStream s = new MemoryStream();
            byte[] first = sequence[0];
            s.Write(new byte[] { 1, first[1], first[2], first[3], 0xFF, (byte)(0xE0 | sequence.Count) }, 0, 6);
            foreach (byte[] set in sequence) Sized(s, set);
            s.WriteByte((byte)picture.Count);
            foreach (byte[] set in picture) Sized(s, set);
            int profile = first[1];
            if (profile == 100 || profile == 110 || profile == 122 || profile == 144) s.Write(new byte[] { 0xFD, 0xF8, 0xF8, 0 }, 0, 4);   // 4:2:0, 8 bits
            return s.ToArray();
        }

        /// <summary>Contents of the hvcC box.</summary>
        static byte[] Hevc(List<byte[]> video, List<byte[]> sequence, List<byte[]> picture)
        {
            // The profile lies at a fixed place of the sequence parameter set, once the escape bytes are gone.
            byte[] sps = WithoutEscapes(sequence[0]);
            MemoryStream s = new MemoryStream();
            s.WriteByte(1);
            s.Write(sps, 3, 12);
            s.Write(new byte[] { 0xF0, 0, 0xFC, 0xFD, 0xF8, 0xF8, 0, 0, 0x0F, 3 }, 0, 10);   // 4:2:0, 8 bits, one layer, lengths of 4 bytes
            byte[] types = { 32, 33, 34 };
            List<byte[]>[] sets = { video, sequence, picture };
            for (int i = 0; i < 3; i++)
            {
                s.WriteByte((byte)(0x80 | types[i]));
                s.WriteByte(0);
                s.WriteByte((byte)sets[i].Count);
                foreach (byte[] set in sets[i]) Sized(s, set);
            }
            return s.ToArray();
        }

        /// <summary>
        /// Encoders write Windows' own number for the sRGB curve into H.264 streams, where it means something else.
        /// </summary>
        static byte[] WithSrgbCurve(byte[] set)
        {
            byte[] d = WithoutEscapes(set);
            try
            {
                Bits b = new Bits(d, 8);
                int profile = b.Read(8);
                b.Skip(16);
                b.ReadExp();
                if (profile == 100 || profile == 110 || profile == 122 || profile == 244 || profile == 44)
                {
                    if (b.ReadExp() == 3) b.Skip(1);
                    b.ReadExp();
                    b.ReadExp();
                    b.Skip(1);
                    if (b.Read(1) != 0) return set;   // scaling lists: nobody uses them
                }
                b.ReadExp();
                int order = b.ReadExp();
                if (order == 0) b.ReadExp();
                else if (order == 1) return set;
                b.ReadExp();
                b.Skip(1);
                b.ReadExp();
                b.ReadExp();
                if (b.Read(1) == 0) b.Skip(1);
                b.Skip(1);
                if (b.Read(1) != 0) for (int i = 0; i < 4; i++) b.ReadExp();
                if (b.Read(1) == 0) return set;                              // no description at all
                if (b.Read(1) != 0 && b.Read(8) == 255) b.Skip(32);
                if (b.Read(1) != 0) b.Skip(1);
                if (b.Read(1) == 0) return set;
                b.Skip(4);
                if (b.Read(1) == 0) return set;
                b.Skip(8);
                b.Write(8, 13);
            }
            catch (IndexOutOfRangeException)
            {
                return set;
            }
            return WithEscapes(d);
        }

        /// <summary>Numbers of any length, as parameter sets contain them.</summary>
        struct Bits
        {
            readonly byte[] d;
            int at;

            public Bits(byte[] data, int start)
            {
                d = data;
                at = start;
            }

            public void Skip(int count)
            {
                at += count;
            }

            public int Read(int count)
            {
                int v = 0;
                for (; count > 0; count--, at++) v = v << 1 | d[at >> 3] >> 7 - (at & 7) & 1;
                return v;
            }

            public int ReadExp()
            {
                int zeros = 0;
                while (Read(1) == 0 && zeros < 31) zeros++;
                return (1 << zeros) - 1 + Read(zeros);
            }

            public void Write(int count, int value)
            {
                for (int i = count - 1; i >= 0; i--, at++)
                {
                    int bit = 0x80 >> (at & 7);
                    d[at >> 3] = (byte)((value >> i & 1) != 0 ? d[at >> 3] | bit : d[at >> 3] & ~bit);
                }
            }
        }

        static void Sized(MemoryStream s, byte[] set)
        {
            s.WriteByte((byte)(set.Length >> 8));
            s.WriteByte((byte)set.Length);
            s.Write(set, 0, set.Length);
        }

        static byte[] WithEscapes(byte[] d)
        {
            List<byte> result = new List<byte>(d.Length + 4);
            int zeros = 0;
            foreach (byte b in d)
            {
                if (zeros >= 2 && b <= 3)
                {
                    result.Add(3);
                    zeros = 0;
                }
                zeros = b == 0 ? zeros + 1 : 0;
                result.Add(b);
            }
            return result.ToArray();
        }

        static byte[] WithoutEscapes(byte[] d)
        {
            List<byte> result = new List<byte>(d.Length);
            int zeros = 0;
            foreach (byte b in d)
            {
                if (zeros >= 2 && b == 3)
                {
                    zeros = 0;
                    continue;
                }
                zeros = b == 0 ? zeros + 1 : 0;
                result.Add(b);
            }
            return result.ToArray();
        }
    }
}
