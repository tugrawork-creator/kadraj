using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Kadraj.Media
{
    /// <summary>
    /// What Windows does not tell about MP4 and MOV files: the exact size of the picture, how it has to be turned, how much
    /// of each track is to be skipped at its beginning ("edit lists", which Macs write), and whether the file is whole.
    /// </summary>
    sealed class Mp4Info
    {
        /// <summary>It is an MP4 or MOV file with an index.</summary>
        public bool HasIndex;
        /// <summary>The file ends before what it announces.</summary>
        public bool IsCut;
        /// <summary>The index is spread over the whole file, as programs write it that fear a crash.</summary>
        public bool IsFragmented { get { return fragments > 0 && Samples == 0; } }

        /// <summary>Size of the picture as it is stored; 0 = unknown.</summary>
        public int Width, Height;
        /// <summary>Four letters, such as avc1; empty = the file has no picture.</summary>
        public string Codec = "";
        /// <summary>Pictures in the index</summary>
        public long Samples;
        /// <summary>See Looks</summary>
        public int Turn;
        public bool IsMirrored;
        /// <summary>
        /// Seconds at the beginning of the first track of this kind that are not part of the film. Negative: the track begins
        /// that much later.
        /// </summary>
        public double VideoSkip, AudioSkip;
        public int SoundTracks;

        byte[] d;
        int fragments;
        double movieScale = 1;

        /// <summary>Never throws: a file that cannot be understood gives zeros.</summary>
        public static Mp4Info Read(string path)
        {
            Mp4Info info = new Mp4Info();
            try
            {
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) info.Read(s);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (IndexOutOfRangeException) { }
            info.d = null;
            return info;
        }

        void Read(FileStream s)
        {
            byte[] head = new byte[16];
            long at = 0;
            while (at + 8 <= s.Length)
            {
                s.Position = at;
                if (s.Read(head, 0, 16) < 8) return;
                d = head;
                long size = UInt(0), header = 8;
                string type = Encoding.ASCII.GetString(head, 4, 4);
                if (size == 1)
                {
                    size = UInt(8) << 32 | UInt(12);
                    header = 16;
                }
                if (size == 0) size = s.Length - at;
                if (size < header) return;
                // What cameras hang on behind the film does not count.
                if (at + size > s.Length && (type == "mdat" || type == "moov" || type == "moof")) IsCut = true;
                if (type == "moof") fragments++;
                if (type == "moov" && !HasIndex && size < 256 << 20 && at + size <= s.Length)
                {
                    byte[] moov = new byte[size - header];
                    s.Position = at + header;
                    int filled = 0, count;
                    while (filled < moov.Length && (count = s.Read(moov, filled, moov.Length - filled)) > 0) filled += count;
                    HasIndex = true;
                    d = moov;
                    Walk(0, moov.Length, new Track());
                }
                at += size;
            }
        }

        sealed class Track
        {
            public string Kind = "", Codec = "";
            public long Skip = -1, Late, Samples;
            public double Scale = 1;
            public int Width, Height, Turn;
            public bool IsMirrored;
        }

        /// <summary>
        /// Behind an empty stretch Windows begins to count at 0 by itself, but without the stretch. Without one it counts what
        /// is to be skipped.
        /// </summary>
        double SkipOf(Track t)
        {
            return t.Late > 0 ? -t.Late / movieScale : Math.Max(0, t.Skip) / t.Scale;
        }

        long UInt(int at)
        {
            return (long)d[at] << 24 | (long)d[at + 1] << 16 | (long)d[at + 2] << 8 | d[at + 3];
        }

        void Walk(int at, int end, Track track)
        {
            while (at + 8 <= end)
            {
                long size = UInt(at);
                string type = Encoding.ASCII.GetString(d, at + 4, 4);
                int body = at + 8;
                if (size == 1)
                {
                    size = UInt(at + 8) << 32 | UInt(at + 12);
                    body += 8;
                }
                if (size < 8 || at + size > end) return;
                int bodyEnd = (int)(at + size);
                bool wide = body < bodyEnd && d[body] == 1;
                switch (type)
                {
                    case "trak":
                        Track t = new Track();
                        Walk(body, bodyEnd, t);
                        Take(t);
                        break;
                    case "mvhd":
                        movieScale = Math.Max(1, UInt(body + (wide ? 20 : 12)));
                        break;
                    case "mdia":
                    case "minf":
                    case "stbl":
                    case "edts":
                        Walk(body, bodyEnd, track);
                        break;
                    case "tkhd":
                        SetTurn(track, body + (wide ? 52 : 40));
                        break;
                    case "mdhd":
                        track.Scale = Math.Max(1, UInt(body + (wide ? 20 : 12)));
                        break;
                    case "hdlr":
                        if (track.Kind == "") track.Kind = Encoding.ASCII.GetString(d, body + 8, 4);
                        break;
                    case "stsd":
                        if (bodyEnd - body < 16) break;
                        track.Codec = Encoding.ASCII.GetString(d, body + 12, 4);
                        if (track.Kind != "vide" || bodyEnd - body < 44) break;
                        track.Width = d[body + 40] << 8 | d[body + 41];
                        track.Height = d[body + 42] << 8 | d[body + 43];
                        break;
                    case "stsz":
                    case "stz2":
                        track.Samples = UInt(body + 8);
                        break;
                    case "elst":
                        int entries = (int)Math.Min(UInt(body + 4), 16), entry = body + 8;
                        for (int i = 0; i < entries && track.Skip < 0; i++, entry += wide ? 20 : 12)
                        {
                            // -1 stands for an empty stretch before the track begins.
                            long time = wide ? UInt(entry + 8) << 32 | UInt(entry + 12) : (int)UInt(entry + 4);
                            if (time >= 0) track.Skip = time;
                            else track.Late += wide ? UInt(entry) << 32 | UInt(entry + 4) : UInt(entry);
                        }
                        break;
                }
                at = bodyEnd;
            }
        }

        void Take(Track t)
        {
            if (t.Kind == "soun" && SoundTracks++ == 0) AudioSkip = SkipOf(t);
            if (t.Kind != "vide" || Codec != "") return;
            Codec = t.Codec;
            Samples = t.Samples;
            Width = t.Width;
            Height = t.Height;
            Turn = t.Turn;
            IsMirrored = t.IsMirrored;
            VideoSkip = SkipOf(t);
        }

        /// <summary>The matrix takes x to a * x + c * y and y to b * x + d * y. Only quarter turns and mirrors occur in films.</summary>
        void SetTurn(Track t, int matrix)
        {
            long a = (int)UInt(matrix), b = (int)UInt(matrix + 4), c = (int)UInt(matrix + 12), e = (int)UInt(matrix + 16);
            if (a * e - b * c < 0)
            {
                t.IsMirrored = true;
                a = -a;
            }
            t.Turn = Math.Abs(a) > Math.Abs(b) ? a < 0 ? 2 : 0 : b > 0 ? 1 : b < 0 ? 3 : 0;
        }
    }
}
