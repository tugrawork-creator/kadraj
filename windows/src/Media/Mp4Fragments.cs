using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Kadraj.App;
using Box = Kadraj.Media.Mp4Writer.Box;

namespace Kadraj.Media
{
    /// <summary>
    /// Programs that fear a crash write the index of an MP4 file in pieces between picture and sound. Windows plays such a
    /// file, but does not know how long it is and cannot jump in it, or ends after the first piece. This writes one index for
    /// all of it behind the film.
    /// </summary>
    sealed class Mp4Fragments
    {
        /// <summary>What counts for samples that do not say it themselves</summary>
        struct Usual
        {
            public uint Kind, Length, Size, Flags;
        }

        sealed class Track
        {
            public uint Id, Scale = 1;
            public Usual Usual;
            public bool IsVideo, IsOver;
            /// <summary>When the first sample is decoded and when the next one would be, in the units of the track; -1 = no sample yet</summary>
            public long First = -1, Next;
            public readonly List<uint> Sizes = new List<uint>(), Lengths = new List<uint>(), Keys = new List<uint>();
            /// <summary>How much later than it is decoded each picture is shown</summary>
            public readonly List<int> Delays = new List<int>();
            /// <summary>Runs of samples that lie together</summary>
            public readonly List<long> Places = new List<long>();
            public readonly List<uint> Counts = new List<uint>(), Kinds = new List<uint>();
            /// <summary>What the file itself says about its beginning: an empty stretch (units of the movie), and what is to be skipped</summary>
            public long Late, Skip;
        }

        /// <summary>Goes through a table that says how many samples in a row have the same value.</summary>
        sealed class Runs
        {
            readonly uint[] rows;
            int row;
            uint used;

            public Runs(uint[] rows)
            {
                this.rows = rows;
            }

            /// <summary>Of the next sample; 0 where the table has ended.</summary>
            public uint Next()
            {
                for (; row < rows.Length && used >= rows[row]; row += 2) used = 0;
                if (row >= rows.Length) return 0;
                used++;
                return rows[row + 1];
            }
        }

        /// <summary>Sample is no key picture</summary>
        const uint NotKey = 0x10000;
        const long LargestIndex = 256 << 20;
        /// <summary>Of one track. At 60 pictures a second that is more than three days, and the tables take half a gigabyte.</summary>
        const long MostSamples = 20000000;

        readonly FileStream file;
        readonly List<Track> tracks = new List<Track>();
        readonly Dictionary<uint, Usual> usuals = new Dictionary<uint, Usual>();
        byte[] moov;
        long moovPlace, length;
        uint movieScale = 1;

        /// <summary>
        /// Changes the file, so it has to be our own copy. If its end is missing, the film ends with what is there. Throws
        /// UserException if the pieces make no sense.
        /// </summary>
        public static void Complete(string path)
        {
            try
            {
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) new Mp4Fragments(s).Run();
            }
            catch (InvalidDataException)
            {
                throw new UserException(FilmFile.Broken);
            }
            catch (IndexOutOfRangeException)
            {
                throw new UserException(FilmFile.Broken);
            }
        }

        Mp4Fragments(FileStream file)
        {
            this.file = file;
            length = file.Length;
        }

        void Run()
        {
            for (long at = 0; at + 8 <= length;)
            {
                byte[] head = Bytes(at, (int)Math.Min(16, length - at));
                long size = UInt(head, 0);
                string type = Name(head, 4);
                if (size == 1) size = Long(head, 8);
                if (size == 0) size = length - at;
                bool isWhole = size >= 8 && size <= length - at;
                if ((type == "moov" || type == "moof") && size > LargestIndex) throw new InvalidDataException("Size of the index");
                if (type == "moov" && moov == null && isWhole)
                {
                    moovPlace = at;
                    moov = Bytes(at, (int)size);
                    ReadMovie();
                }
                else if (type == "moof" && moov != null && isWhole) ReadFragment(at, Bytes(at, (int)size));
                if (!isWhole) break;
                at += size;
            }
            if (!tracks.Exists(delegate(Track t) { return t.Sizes.Count > 0; })) throw new InvalidDataException("No samples");
            byte[] index = Index();
            // Everything from the first index on becomes one box of film, with the pieces hidden in it.
            byte[] cover = new Box().UInt(1).Text("mdat").Long(length - moovPlace).ToArray();
            file.Position = length;
            file.Write(index, 0, index.Length);
            file.Position = moovPlace;
            file.Write(cover, 0, cover.Length);
            file.Flush(true);
        }

        // ------------------------------------------------------------------ Reading

        byte[] Bytes(long at, int count)
        {
            byte[] b = new byte[count];
            file.Position = at;
            for (int done = 0, n; done < count; done += n)
                if ((n = file.Read(b, done, count - done)) <= 0) throw new InvalidDataException("End of file");
            return b;
        }

        static uint UInt(byte[] d, int at)
        {
            return (uint)d[at] << 24 | (uint)d[at + 1] << 16 | (uint)d[at + 2] << 8 | d[at + 3];
        }

        static long Long(byte[] d, int at)
        {
            return (long)UInt(d, at) << 32 | UInt(d, at + 4);
        }

        static string Name(byte[] d, int at)
        {
            return Encoding.ASCII.GetString(d, at, 4);
        }

        /// <param name="body">Where its contents begin</param>
        delegate void Visitor(string type, int start, int body, int end);

        static void Visit(byte[] d, int at, int end, Visitor visit)
        {
            while (at + 8 <= end)
            {
                long size = UInt(d, at);
                int body = at + 8;
                if (size == 1)
                {
                    size = Long(d, at + 8);
                    body += 8;
                }
                if (size < 8 || size > end - at) return;
                visit(Name(d, at + 4), at, body, at + (int)size);
                at += (int)size;
            }
        }

        void ReadMovie()
        {
            Visit(moov, 8, moov.Length, delegate(string type, int start, int body, int end)
            {
                if (type == "mvhd") movieScale = Math.Max(1, UInt(moov, body + (moov[body] == 1 ? 20 : 12)));
                else if (type == "mvex")
                    Visit(moov, body, end, delegate(string inner, int s, int b, int e)
                    {
                        if (inner == "trex") usuals[UInt(moov, b + 4)] = new Usual { Kind = UInt(moov, b + 8), Length = UInt(moov, b + 12), Size = UInt(moov, b + 16), Flags = UInt(moov, b + 20) };
                    });
                else if (type == "trak")
                {
                    Track t = new Track();
                    tracks.Add(t);
                    ReadTrack(t, body, end, 0);
                }
            });
            foreach (Track t in tracks) usuals.TryGetValue(t.Id, out t.Usual);
        }

        void ReadTrack(Track t, int at, int to, int depth)
        {
            if (depth > Mp4Info.Deepest) throw new InvalidDataException("Depth of the index");
            Visit(moov, at, to, delegate(string type, int start, int body, int end)
            {
                bool isWide = moov[body] == 1;
                if (type == "edts" || type == "mdia") ReadTrack(t, body, end, depth + 1);
                else if (type == "minf") Visit(moov, body, end, delegate(string inner, int s, int b, int e) { if (inner == "stbl") ReadSamples(t, b, e); });
                else if (type == "tkhd") t.Id = UInt(moov, body + (isWide ? 20 : 12));
                else if (type == "mdhd") t.Scale = Math.Max(1, UInt(moov, body + (isWide ? 20 : 12)));
                else if (type == "hdlr") t.IsVideo = Name(moov, body + 8) == "vide";
                else if (type == "elst")
                {
                    int entry = body + 8;
                    for (uint i = UInt(moov, body + 4); i > 0; i--, entry += isWide ? 20 : 12)
                    {
                        // -1 stands for an empty stretch before the track begins.
                        long skip = isWide ? Long(moov, entry + 8) : (int)UInt(moov, entry + 4);
                        t.Skip = Math.Max(0, skip);
                        if (skip >= 0) break;
                        t.Late += isWide ? Long(moov, entry) : UInt(moov, entry);
                    }
                }
            });
        }

        /// <summary>The numbers of a table of the index.</summary>
        uint[] Numbers(int body, int end, int perRow)
        {
            long count = (long)UInt(moov, body + 4) * perRow;
            if (count > (end - body - 8) / 4) throw new InvalidDataException("Length of a table");
            uint[] numbers = new uint[count];
            for (int i = 0; i < numbers.Length; i++) numbers[i] = UInt(moov, body + 8 + i * 4);
            return numbers;
        }

        /// <summary>The samples of the first index itself. Most programs leave it empty, for others it is the first piece.</summary>
        void ReadSamples(Track t, int at, int to)
        {
            uint[] sizes = null, lengths = null, delays = new uint[0], keys = null, groups = null, places = null;
            uint same = 0, count = 0;
            int perPlace = 1;
            Visit(moov, at, to, delegate(string type, int start, int body, int end)
            {
                if (type == "stsz")
                {
                    same = UInt(moov, body + 4);
                    count = UInt(moov, body + 8);
                    if (same == 0) sizes = Numbers(body + 4, end, 1);
                }
                else if (type == "stts") lengths = Numbers(body, end, 2);
                else if (type == "ctts") delays = Numbers(body, end, 2);
                else if (type == "stss") keys = Numbers(body, end, 1);
                else if (type == "stsc") groups = Numbers(body, end, 3);
                else if (type == "stco" || type == "co64") places = Numbers(body, end, perPlace = type == "co64" ? 2 : 1);
            });
            if (count == 0) return;
            if (lengths == null || groups == null || places == null || count > length || count > MostSamples) throw new InvalidDataException("Tables of the index");
            Runs lasts = new Runs(lengths), later = new Runs(delays);
            t.First = 0;
            for (int i = 0, group = 0; i * perPlace < places.Length && !t.IsOver; i++)
            {
                while (group + 3 < groups.Length && groups[group + 3] <= i + 1) group += 3;
                long place = perPlace == 2 ? (long)places[i * 2] << 32 | places[i * 2 + 1] : places[i], next = place;
                uint taken = 0;
                for (; taken < groups[group + 1] && t.Sizes.Count < count; taken++)
                {
                    uint size = same > 0 ? same : sizes[t.Sizes.Count];
                    next += size;
                    if (place < 0 || next > length)
                    {
                        // The end of the file is missing.
                        t.IsOver = true;
                        break;
                    }
                    t.Sizes.Add(size);
                    t.Lengths.Add(lasts.Next());
                    t.Delays.Add((int)later.Next());
                    t.Next += t.Lengths[t.Lengths.Count - 1];
                }
                AddRun(t, place, taken, groups[group + 2]);
            }
            for (uint i = 1; keys == null && i <= t.Sizes.Count; i++) t.Keys.Add(i);
            if (keys != null) t.Keys.AddRange(Array.FindAll(keys, delegate(uint key) { return key <= t.Sizes.Count; }));
        }

        static void AddRun(Track t, long place, uint count, uint kind)
        {
            if (count == 0) return;
            t.Places.Add(place);
            t.Counts.Add(count);
            t.Kinds.Add(Math.Max(1, kind));
        }

        void ReadFragment(long place, byte[] d)
        {
            long after = place;
            Visit(d, 8, d.Length, delegate(string type, int start, int body, int end)
            {
                if (type != "traf") return;
                Track t = null;
                Usual usual = new Usual();
                long from = after;
                Visit(d, body, end, delegate(string inner, int s, int b, int e)
                {
                    uint flags = UInt(d, b) & 0xFFFFFF;
                    if (inner == "tfhd")
                    {
                        uint id = UInt(d, b + 4);
                        t = tracks.Find(delegate(Track one) { return one.Id == id; });
                        if (t == null) return;
                        usual = t.Usual;
                        int at = b + 8;
                        if ((flags & 0x20000) != 0) from = place;
                        if ((flags & 1) != 0) { from = Long(d, at); at += 8; }
                        if ((flags & 2) != 0) { usual.Kind = UInt(d, at); at += 4; }
                        if ((flags & 8) != 0) { usual.Length = UInt(d, at); at += 4; }
                        if ((flags & 16) != 0) { usual.Size = UInt(d, at); at += 4; }
                        if ((flags & 32) != 0) usual.Flags = UInt(d, at);
                        after = from;
                    }
                    else if (t == null) return;
                    else if (inner == "tfdt") BeginAt(t, d[b] == 1 ? Long(d, b + 4) : UInt(d, b + 4));
                    else if (inner == "trun") after = ReadRun(t, usual, flags, d, b + 4, from, after);
                });
            });
        }

        /// <summary>The time at which the next samples begin. If it leaves a gap, the last sample before it lasts longer.</summary>
        static void BeginAt(Track t, long time)
        {
            int last = t.Lengths.Count - 1;
            if (last >= 0) t.Lengths[last] = (uint)Math.Max(0, Math.Min(uint.MaxValue, t.Lengths[last] + time - t.Next));
            else t.First = time;
            t.Next = time;
        }

        /// <returns>Where its data end</returns>
        long ReadRun(Track t, Usual usual, uint flags, byte[] d, int at, long from, long after)
        {
            uint count = UInt(d, at), firstFlags = usual.Flags, taken = 0;
            at += 4;
            long place = after;
            if ((flags & 1) != 0) { place = from + (int)UInt(d, at); at += 4; }
            if ((flags & 4) != 0) { firstFlags = UInt(d, at); at += 4; }
            long sample = place;
            // No file has more samples than bytes. Samples without bytes count as well: they would fill the memory.
            if (place < 0 || count > length - t.Sizes.Count || t.Sizes.Count + (long)count > MostSamples) throw new InvalidDataException("Samples of a piece");
            if (t.First < 0) t.First = 0;
            for (uint i = 0; i < count; i++)
            {
                uint lasts = usual.Length, size = usual.Size, kind = i == 0 ? firstFlags : usual.Flags;
                int delay = 0;
                if ((flags & 0x100) != 0) { lasts = UInt(d, at); at += 4; }
                if ((flags & 0x200) != 0) { size = UInt(d, at); at += 4; }
                if ((flags & 0x400) != 0) { kind = UInt(d, at); at += 4; }
                if ((flags & 0x800) != 0) { delay = (int)UInt(d, at); at += 4; }
                sample += size;
                // The end of the file is missing.
                if (sample > length) t.IsOver = true;
                if (t.IsOver) continue;
                t.Sizes.Add(size);
                t.Lengths.Add(lasts);
                t.Delays.Add(delay);
                if ((kind & NotKey) == 0) t.Keys.Add((uint)t.Sizes.Count);
                t.Next += lasts;
                taken++;
            }
            AddRun(t, place, taken, usual.Kind);
            return sample;
        }

        // ------------------------------------------------------------------ Writing

        byte[] Index()
        {
            double begin = double.MaxValue;
            foreach (Track t in tracks) if (t.Sizes.Count > 0) begin = Math.Min(begin, t.First / (double)t.Scale);
            long longest = 0;
            foreach (Track t in tracks)
            {
                // No picture may be shown before it is decoded: rather all of them later, and that much to skip.
                int least = 0;
                foreach (int delay in t.Delays) least = Math.Min(least, delay);
                for (int i = 0; least < 0 && i < t.Delays.Count; i++) t.Delays[i] -= least;
                t.Skip = Math.Max(0, t.Skip - Math.Max(0, t.First)) - least;
                if (t.Sizes.Count > 0) t.Late += (long)Math.Round((t.First / (double)t.Scale - begin) * movieScale);
                longest = Math.Max(longest, t.Late + Shown(t));
            }
            Box b = new Box();
            b.Start("moov");
            int track = 0;
            Visit(moov, 8, moov.Length, delegate(string type, int start, int body, int end)
            {
                if (type == "mvhd") Copy(b, start, end, body + (moov[body] == 1 ? 24 : 16), moov[body] == 1, longest);
                else if (type == "trak")
                {
                    Track t = tracks[track++];
                    if (t.Sizes.Count > 0) WriteTrack(b, t, start, body, end, 0);
                }
                else if (type != "mvex") Copy(b, start, end);
            });
            return b.End().ToArray();
        }

        /// <summary>How long a track is shown without what is skipped, units of the movie</summary>
        long Shown(Track t)
        {
            return (long)Math.Round(Math.Max(0, t.Next - Math.Max(0, t.First) - t.Skip) * (double)movieScale / t.Scale);
        }

        void Copy(Box b, int start, int end)
        {
            byte[] part = new byte[end - start];
            Array.Copy(moov, start, part, 0, part.Length);
            b.Bytes(part);
        }

        /// <summary>A box with another length in it.</summary>
        void Copy(Box b, int start, int end, int at, bool isWide, long value)
        {
            byte[] number = isWide ? new Box().Long(value).ToArray() : new Box().UInt((uint)Math.Min(uint.MaxValue - 1, value)).ToArray();
            Array.Copy(number, 0, moov, at, number.Length);
            Copy(b, start, end);
        }

        void WriteTrack(Box b, Track t, int from, int at, int to, int depth)
        {
            if (depth > Mp4Info.Deepest) throw new InvalidDataException("Depth of the index");
            b.Start(Name(moov, from + 4));
            Visit(moov, at, to, delegate(string type, int start, int body, int end)
            {
                bool isWide = moov[body] == 1;
                if (type == "tkhd")
                {
                    Copy(b, start, end, body + (isWide ? 28 : 20), isWide, t.Late + Shown(t));
                    if (t.Late > 0 || t.Skip > 0) WriteBeginning(b, t);
                }
                else if (type == "mdhd") Copy(b, start, end, body + (isWide ? 24 : 16), isWide, t.Next - Math.Max(0, t.First));
                else if (type == "mdia" || type == "minf") WriteTrack(b, t, start, body, end, depth + 1);
                else if (type == "stbl") WriteSamples(b, t, body, end);
                else if (type != "edts") Copy(b, start, end);
            });
            b.End();
        }

        void WriteBeginning(Box b, Track t)
        {
            b.Start("edts").Start("elst").UInt(0).UInt(t.Late > 0 ? 2u : 1);
            if (t.Late > 0) b.UInt((uint)t.Late).UInt(uint.MaxValue).UInt(0x10000);
            b.UInt((uint)Shown(t)).UInt((uint)t.Skip).UInt(0x10000).End().End();
        }

        void WriteSamples(Box b, Track t, int at, int to)
        {
            b.Start("stbl");
            Visit(moov, at, to, delegate(string type, int start, int body, int end) { if (type == "stsd") Copy(b, start, end); });
            int count = t.Sizes.Count;
            WriteRuns(b, "stts", count, delegate(int i) { return t.Lengths[i]; });
            if (t.Delays.Exists(delegate(int delay) { return delay != 0; })) WriteRuns(b, "ctts", count, delegate(int i) { return (uint)t.Delays[i]; });
            if (t.IsVideo && t.Keys.Count < count)
            {
                b.Start("stss").UInt(0).UInt((uint)t.Keys.Count);
                foreach (uint key in t.Keys) b.UInt(key);
                b.End();
            }
            b.Start("stsc").UInt(0);
            int groups = b.Reserve();
            uint written = 0;
            for (int i = 0; i < t.Counts.Count; i++)
            {
                if (i > 0 && t.Counts[i] == t.Counts[i - 1] && t.Kinds[i] == t.Kinds[i - 1]) continue;
                b.UInt((uint)i + 1).UInt(t.Counts[i]).UInt(t.Kinds[i]);
                written++;
            }
            b.Fill(groups, written).End();
            b.Start("stsz").UInt(0).UInt(0).UInt((uint)count);
            foreach (uint size in t.Sizes) b.UInt(size);
            b.End();
            bool isLarge = length > uint.MaxValue;
            b.Start(isLarge ? "co64" : "stco").UInt(0).UInt((uint)t.Places.Count);
            foreach (long place in t.Places)
            {
                if (isLarge) b.Long(place);
                else b.UInt((uint)place);
            }
            b.End().End();
        }

        /// <summary>A table that says how many samples in a row have the same value.</summary>
        static void WriteRuns(Box b, string type, int count, Func<int, uint> value)
        {
            b.Start(type).UInt(0);
            int runs = b.Reserve();
            uint written = 0;
            for (int i = 0, first = 0; i < count; i++)
            {
                if (i + 1 < count && value(i + 1) == value(i)) continue;
                b.UInt((uint)(i + 1 - first)).UInt(value(i));
                first = i + 1;
                written++;
            }
            b.Fill(runs, written).End();
        }
    }
}
