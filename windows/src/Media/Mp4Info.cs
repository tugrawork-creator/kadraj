using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Kadraj.Media
{
    /// <summary>
    /// A film can be cut without writing it again: each track then is a list of parts of what the file holds. Between them
    /// it may be empty. Times are seconds of the film.
    /// </summary>
    struct FilmPart
    {
        public double Begin, End;
        /// <summary>So much further on it lies in the file. Negative: the track begins later than the film.</summary>
        public double Skip;

        /// <summary>Everything that the file holds</summary>
        public static readonly FilmPart All = new FilmPart { End = Forever };
        /// <summary>For the end of a part that goes on for as long as there is something</summary>
        public const double Forever = 1e9;
    }

    /// <summary>
    /// What Windows does not tell about MP4 and MOV files, or not every Windows: the exact size of the picture, how it has
    /// to be turned, what its colors mean, which parts of each track belong to the film ("edit lists", which Macs write),
    /// and whether the file is whole.
    /// </summary>
    sealed class Mp4Info
    {
        /// <summary>It is an MP4 or MOV file with an index.</summary>
        public bool HasIndex;
        /// <summary>Phones pack their photos like films, but what is in there is not listed the same way.</summary>
        public bool IsPhoto { get { return hasNotes && !HasIndex; } }
        /// <summary>The file ends before what it announces.</summary>
        public bool IsCut;
        /// <summary>The index is spread over the whole file, as programs write it that fear a crash.</summary>
        public bool IsFragmented;
        /// <summary>A part of the picture or of the sound is shown faster or slower than it was recorded, or stands still.</summary>
        public bool HasOtherSpeed { get { return picture != null && picture.HasOtherSpeed || sound != null && sound.HasOtherSpeed; } }

        /// <summary>Size of the picture as it is stored; 0 = unknown.</summary>
        public int Width, Height;
        /// <summary>Four letters, such as avc1; empty = the file has no picture.</summary>
        public string Codec = "";
        /// <summary>Of an H.264 picture, as its makers count them; 0 = unknown</summary>
        public int Profile;
        /// <summary>See Looks</summary>
        public int Turn;
        public bool IsMirrored;
        /// <summary>How colors were made into numbers and light into steps, as the standard counts the ways (ISO/IEC 23091-2);
        /// 0 = the file does not say. Windows 10 does not pass it on.</summary>
        public int Matrix, Curve;
        public bool IsFullRange;
        /// <summary>Of the first track of this kind, in the order of the film; at least one</summary>
        public List<FilmPart> VideoParts = new List<FilmPart> { FilmPart.All }, AudioParts = new List<FilmPart> { FilmPart.All };
        public int SoundTracks;
        /// <summary>How long the film says that it is (seconds); 0 = it does not.</summary>
        public double Duration;
        /// <summary>Places in the file and what Windows has to see there instead, see FilmStream. Empty: nothing.</summary>
        public readonly List<KeyValuePair<long, byte[]>> Changes = new List<KeyValuePair<long, byte[]>>();

        /// <summary>The parts of an index lie in each other, but never as deep as this.</summary>
        public const int Deepest = 16;

        byte[] d;
        double movieScale = 1;
        /// <summary>Where the index lies in the file, and where in it the film says how long it is</summary>
        long index, length;
        bool isLengthWide, hasEdits, hasNotes, goesOn;
        /// <summary>Where the edit lists begin, and how long the longest track is without them (seconds)</summary>
        readonly List<long> edits = new List<long>();
        double longest;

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
                bool isWhole = size <= s.Length - at;
                if (!isWhole && (type == "mdat" || type == "moov" || type == "moof")) IsCut = true;
                if (type == "moof") IsFragmented = true;
                if (type == "meta") hasNotes = true;
                if (!isWhole) return;
                if (type == "moov" && !HasIndex && size < 256 << 20)
                {
                    byte[] moov = new byte[size - header];
                    s.Position = at + header;
                    int filled = 0, count;
                    while (filled < moov.Length && (count = s.Read(moov, filled, moov.Length - filled)) > 0) filled += count;
                    HasIndex = true;
                    d = moov;
                    index = at + header;
                    Walk(0, moov.Length, new Track(), 0);
                    if (picture != null) VideoParts = PartsOf(picture);
                    if (sound != null) AudioParts = PartsOf(sound);
                    if (hasEdits) HideEdits();
                }
                at += size;
            }
        }

        sealed class Track
        {
            public string Kind = "", Codec = "";
            public int Profile;
            public double Scale = 1, Length;
            public int Width, Height, Turn, Matrix, Curve;
            public bool IsMirrored, IsFullRange;
            /// <summary>A part of it is shown faster or slower than it was recorded, or stands still.</summary>
            public bool HasOtherSpeed;
            /// <summary>How long each entry of the edit list lasts (units of the movie), and where it begins in the track; -1 = it is empty</summary>
            public readonly List<KeyValuePair<long, long>> Edits = new List<KeyValuePair<long, long>>();
        }

        /// <summary>The first track of each kind</summary>
        Track picture, sound;

        List<FilmPart> PartsOf(Track t)
        {
            // Where nothing is missing a part simply goes on.
            const double seam = 0.002, longest = 1e7;
            List<FilmPart> parts = new List<FilmPart>();
            double begin = 0;
            foreach (KeyValuePair<long, long> edit in t.Edits)
            {
                double end = begin + edit.Key / movieScale, skip = edit.Value / t.Scale - begin;
                if (!(end < longest && skip < longest)) break;
                if (edit.Value >= 0)
                {
                    FilmPart last = parts.Count == 0 ? new FilmPart { End = -1 } : parts[parts.Count - 1];
                    if (begin == last.End && Math.Abs(skip - last.Skip) <= seam)
                    {
                        last.End = end;
                        parts[parts.Count - 1] = last;
                    }
                    else parts.Add(new FilmPart { Begin = begin, End = end, Skip = skip });
                }
                begin = end;
            }
            if (parts.Count == 0) parts.Add(new FilmPart { Begin = begin, End = begin, Skip = -begin });
            // Of a film in pieces the edit list often speaks of the first piece only, and some programs write no length at all.
            FilmPart final = parts[parts.Count - 1];
            if (goesOn || final.End <= final.Begin) final.End = FilmPart.Forever;
            parts[parts.Count - 1] = final;
            return parts;
        }

        /// <summary>
        /// Without its edit lists the film is as long as its longest track. It has to say so, or Windows refuses the places
        /// near the end.
        /// </summary>
        void HideEdits()
        {
            foreach (long edit in edits) Changes.Add(new KeyValuePair<long, byte[]>(edit, Encoding.ASCII.GetBytes("free")));
            if (length == 0 || longest <= Duration) return;
            long units = (long)Math.Min(Math.Ceiling(longest * movieScale), uint.MaxValue - 1);
            byte[] bytes = new byte[isLengthWide ? 8 : 4];
            for (int i = bytes.Length - 1; i >= 0; i--, units >>= 8) bytes[i] = (byte)units;
            Changes.Add(new KeyValuePair<long, byte[]>(length, bytes));
        }

        long UInt(int at)
        {
            return (long)d[at] << 24 | (long)d[at + 1] << 16 | (long)d[at + 2] << 8 | d[at + 3];
        }

        /// <summary>A length that is spread over four or eight bytes; 0 = unknown.</summary>
        long Length(int at, bool wide)
        {
            long value = wide ? UInt(at) << 32 | UInt(at + 4) : UInt(at);
            return value < 0 || !wide && value == uint.MaxValue ? 0 : value;
        }

        void Walk(int at, int end, Track track, int depth)
        {
            while (at + 8 <= end && depth < Deepest)
            {
                long size = UInt(at);
                string type = Encoding.ASCII.GetString(d, at + 4, 4);
                int body = at + 8;
                if (size == 1)
                {
                    size = UInt(at + 8) << 32 | UInt(at + 12);
                    body += 8;
                }
                if (size < 8 || size > end - at) return;
                int bodyEnd = (int)(at + size);
                bool wide = body < bodyEnd && d[body] == 1;
                switch (type)
                {
                    case "trak":
                        Track t = new Track();
                        Walk(body, bodyEnd, t, depth + 1);
                        Take(t);
                        break;
                    case "mvhd":
                        movieScale = Math.Max(1, UInt(body + (wide ? 20 : 12)));
                        Duration = Length(body + (wide ? 24 : 16), wide) / movieScale;
                        length = index + body + (wide ? 24 : 16);
                        isLengthWide = wide;
                        break;
                    case "edts":
                        edits.Add(index + at + 4);
                        Walk(body, bodyEnd, track, depth + 1);
                        break;
                    case "mvex":
                        goesOn = true;
                        break;
                    case "mdia":
                    case "minf":
                    case "stbl":
                        Walk(body, bodyEnd, track, depth + 1);
                        break;
                    case "tkhd":
                        SetTurn(track, body + (wide ? 52 : 40));
                        break;
                    case "mdhd":
                        track.Scale = Math.Max(1, UInt(body + (wide ? 20 : 12)));
                        track.Length = Length(body + (wide ? 24 : 16), wide) / track.Scale;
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
                        Walk(body + 94, bodyEnd, track, depth + 1);
                        break;
                    case "avcC":
                        if (bodyEnd - body > 1) track.Profile = d[body + 1];
                        break;
                    case "colr":
                        // Called nclx in MP4 and nclc in MOV. Whole color profiles are kept in such a place as well.
                        string kind = bodyEnd - body < 10 ? "" : Encoding.ASCII.GetString(d, body, 4);
                        if (kind != "nclx" && kind != "nclc") break;
                        track.Curve = d[body + 6] << 8 | d[body + 7];
                        track.Matrix = d[body + 8] << 8 | d[body + 9];
                        track.IsFullRange = kind == "nclx" && bodyEnd - body > 10 && d[body + 10] >= 128;
                        break;
                    case "elst":
                        int entry = body + 8, width = wide ? 20 : 12;
                        for (long i = Math.Min(UInt(body + 4), (bodyEnd - entry) / width); i > 0; i--, entry += width)
                        {
                            long media = Math.Max(-1, wide ? UInt(entry + 8) << 32 | UInt(entry + 12) : (int)UInt(entry + 4));
                            track.Edits.Add(new KeyValuePair<long, long>(Math.Max(0, wide ? UInt(entry) << 32 | UInt(entry + 4) : UInt(entry)), media));
                            // 1 << 16 is the speed at which it was recorded.
                            if (media >= 0 && UInt(entry + (wide ? 16 : 8)) != 1 << 16) track.HasOtherSpeed = true;
                        }
                        break;
                }
                at = bodyEnd;
            }
        }

        void Take(Track t)
        {
            longest = Math.Max(longest, t.Length);
            if (t.Edits.Count > 1 || t.Edits.Count == 1 && t.Edits[0].Value != 0) hasEdits = true;
            // New iPhones add the same sound once more, for headphones with room sound.
            if (t.Kind == "soun" && t.Codec != "apac" && SoundTracks++ == 0) sound = t;
            if (t.Kind != "vide" || Codec != "") return;
            picture = t;
            Codec = t.Codec;
            Profile = t.Profile;
            Width = t.Width;
            Height = t.Height;
            Turn = t.Turn;
            IsMirrored = t.IsMirrored;
            Matrix = t.Matrix;
            Curve = t.Curve;
            IsFullRange = t.IsFullRange;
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
