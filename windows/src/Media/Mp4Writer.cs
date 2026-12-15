using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Kadraj.Media
{
    enum VideoCodec { H264, Hevc }

    /// <summary>
    /// One compressed picture as an encoder hands it over. Times are 100 ns units. The data is only there until the receiver
    /// returns: the next picture uses the same memory, so that a long recording leaves nothing for the garbage collector.
    /// </summary>
    struct Packet
    {
        public byte[] Data;
        /// <summary>How much of the data counts.</summary>
        public int Length;
        public long Time;
        public bool IsKey;
    }

    /// <summary>
    /// Writes MP4 files. Kadraj has its own writer because those of Windows either lose the end of a recording with
    /// irregular frame times or the whole file when something goes wrong before its end.
    ///
    /// While recording, a small index file grows beside the movie: whatever happens, Recover can finish the movie up to
    /// its last half second. For exports the table of contents lies at the front, so that browsers can start at once.
    ///
    /// Pictures come in the order in which they are shown (the encoders are told to make no B frames). Not thread safe.
    /// </summary>
    sealed class Mp4Writer : IDisposable
    {
        const uint VideoScale = 60000;
        /// <summary>Samples of one track are written together for this long (100 ns units).</summary>
        const long ChunkLength = 5000000;
        const int ChunkBytes = 4 << 20;

        public sealed class Track
        {
            internal int Number;
            internal bool IsVideo;
            internal VideoCodec Codec;
            internal int Width, Height, Channels, SampleRate, Priming;
            /// <summary>Contents of the avcC or hvcC box; AudioSpecificConfig for sound.</summary>
            internal byte[] Configuration;
            internal readonly List<uint> Sizes = new List<uint>();
            internal readonly List<long> Times = new List<long>();
            internal readonly List<int> Keys = new List<int>();
            internal readonly List<long> ChunkOffsets = new List<long>();
            internal readonly List<int> ChunkCounts = new List<int>();

            internal readonly MemoryStream Waiting = new MemoryStream();
            internal int WaitingCount;

            internal uint Scale { get { return IsVideo ? VideoScale : (uint)SampleRate; } }
        }

        readonly FileStream file;
        readonly string indexPath;
        readonly BinaryWriter index;
        readonly List<Track> tracks = new List<Track>();
        readonly long reserved, dataStart;
        DateTime lastFlush = DateTime.UtcNow;
        bool finished;
        /// <summary>The picture that is just being written.</summary>
        byte[] ready;

        Mp4Writer(string path, long reserve, bool recoverable)
        {
            file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
            Box head = new Box();
            head.Start("ftyp").Text("isom").UInt(0x200).Text("isomiso2mp41").End();
            if (reserve > 0)
            {
                reserved = reserve;
                head.UInt((uint)reserve).Text("free").Zeros((int)reserve - 8);
            }
            // A 64 bit size from the beginning: nobody knows yet how long this gets.
            head.UInt(1).Text("mdat").Long(16);
            byte[] bytes = head.ToArray();
            file.Write(bytes, 0, bytes.Length);
            dataStart = file.Position;
            if (!recoverable) return;
            indexPath = IndexPath(path);
            index = new BinaryWriter(new FileStream(indexPath, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 14));
            index.Write(IndexMark);
            index.Write(dataStart);
            index.Flush();
        }

        /// <summary>For recordings: can be recovered if it never gets finished.</summary>
        public static Mp4Writer Recording(string path)
        {
            return new Mp4Writer(path, 0, true);
        }

        /// <summary>For exports: leaves room for a table of contents at the front.</summary>
        public static Mp4Writer Export(string path, double duration, int fps, int keyframeInterval, bool withSound)
        {
            double frames = Math.Ceiling(duration * fps) + 2, chunks = Math.Ceiling(duration * 2.2) + 4;
            double size = 1600 + frames * 4 + frames / keyframeInterval * 4 + chunks * 20 + (withSound ? duration * 48000 / 1024 * 4 + 64 + chunks * 20 : 0);
            return new Mp4Writer(path, (long)Math.Min(size * 1.02, 200 << 20), false);
        }

        /// <param name="configuration">Contents of the avcC or hvcC box; null = it comes with the first key picture</param>
        public Track AddVideo(VideoCodec codec, int width, int height, byte[] configuration = null)
        {
            return Add(new Track { IsVideo = true, Codec = codec, Width = width, Height = height, Configuration = configuration });
        }

        /// <param name="configuration">AudioSpecificConfig</param>
        /// <param name="priming">Samples at the beginning that the encoder added</param>
        public Track AddAudio(int sampleRate, int channels, byte[] configuration, int priming)
        {
            return Add(new Track { SampleRate = sampleRate, Channels = channels, Configuration = configuration, Priming = priming });
        }

        Track Add(Track t)
        {
            t.Number = tracks.Count + 1;
            tracks.Add(t);
            if (t.Configuration != null) WriteTrackToIndex(t);
            return t;
        }

        // ------------------------------------------------------------------ Samples

        /// <summary>A picture as the encoders deliver it (with start codes, parameter sets before key pictures).</summary>
        public void WriteVideo(Track t, Packet p)
        {
            bool key;
            byte[] configuration;
            int length = Bitstream.ToLengthPrefixed(p, t.Codec, ref ready, out key, out configuration);
            if (t.Configuration == null)
            {
                if (configuration == null || !key) return;   // nothing can be shown before the first key picture
                t.Configuration = configuration;
                WriteTrackToIndex(t);
            }
            Append(t, ready, length, TimeOf(t, p.Time), key);
        }

        static long TimeOf(Track t, long time)
        {
            return (time * t.Scale + 5000000) / 10000000;
        }

        /// <summary>One block of 1024 samples; time counts the sound itself, without the encoder's own beginning.</summary>
        public void WriteAudio(Track t, byte[] data, long firstSample)
        {
            Append(t, data, data.Length, firstSample, true);
        }

        /// <summary>A picture (after Bitstream.ToLengthPrefixed; the track knows its configuration) or a block of sound.</summary>
        /// <param name="length">How much of bytes it takes</param>
        /// <param name="time">100 ns units for pictures, the number of the first sample for sound</param>
        public void WriteReady(Track t, byte[] bytes, int length, long time, bool key)
        {
            Append(t, bytes, length, t.IsVideo ? TimeOf(t, time) : time, key);
        }

        void Append(Track t, byte[] data, int length, long time, bool key)
        {
            int count = t.Times.Count;
            if (count > 0 && time <= t.Times[count - 1]) time = t.Times[count - 1] + 1;
            long first = t.WaitingCount > 0 ? t.Times[count - t.WaitingCount] : time;
            if (t.WaitingCount > 0 && ((time - first) * 10000000 / t.Scale >= ChunkLength || t.Waiting.Length + length > ChunkBytes)) WriteChunk(t);
            t.Sizes.Add((uint)length);
            t.Times.Add(time);
            if (key && t.IsVideo) t.Keys.Add(t.Times.Count);
            t.Waiting.Write(data, 0, length);
            t.WaitingCount++;
        }

        void WriteChunk(Track t)
        {
            if (t.WaitingCount == 0) return;
            long offset = file.Position;
            t.ChunkOffsets.Add(offset);
            t.ChunkCounts.Add(t.WaitingCount);
            file.Write(t.Waiting.GetBuffer(), 0, (int)t.Waiting.Length);
            t.Waiting.SetLength(0);
            int count = t.WaitingCount;
            t.WaitingCount = 0;
            if (index == null) return;

            file.Flush();
            index.Write('C');
            index.Write(t.Number);
            index.Write(offset);
            index.Write(count);
            int nextKey = t.Keys.Count;
            while (nextKey > 0 && t.Keys[nextKey - 1] > t.Times.Count - count) nextKey--;
            for (int i = t.Times.Count - count; i < t.Times.Count; i++)
            {
                bool key = nextKey < t.Keys.Count && t.Keys[nextKey] == i + 1;
                if (key) nextKey++;
                index.Write(t.Sizes[i]);
                index.Write(t.Times[i]);
                index.Write(key);
            }
            index.Flush();
            // Past the caches of Windows now and then, for the case that the power fails.
            if ((DateTime.UtcNow - lastFlush).TotalSeconds < 10) return;
            lastFlush = DateTime.UtcNow;
            file.Flush(true);
            ((FileStream)index.BaseStream).Flush(true);
        }

        // ------------------------------------------------------------------ End

        /// <param name="duration">Seconds; the last picture stays until then</param>
        public void Finish(double duration)
        {
            foreach (Track t in tracks) WriteChunk(t);
            WriteContents(file, tracks, dataStart, file.Position, reserved, duration);
            file.Flush(true);
            finished = true;
            Dispose();
            if (indexPath != null) File.Delete(indexPath);
        }

        /// <summary>Closes the files. An unfinished recording keeps its index and can be recovered.</summary>
        public void Dispose()
        {
            if (!finished)
            {
                try
                {
                    if (index != null) foreach (Track t in tracks) WriteChunk(t);
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                finished = true;
            }
            // On a full disk the last bytes fail once more. What matters is that both files are closed.
            try
            {
                if (index != null) index.Dispose();
            }
            catch (IOException) { }
            try
            {
                file.Dispose();
            }
            catch (IOException) { }
        }

        static void WriteContents(FileStream file, List<Track> all, long dataStart, long dataEnd, long reserved, double duration)
        {
            List<Track> tracks = all.FindAll(delegate(Track t) { return t.Times.Count > 0; });
            byte[] moov = Contents(tracks, duration);
            Box size = new Box();
            size.Long(dataEnd - dataStart + 16);
            file.Position = dataStart - 8;
            byte[] bytes = size.ToArray();
            file.Write(bytes, 0, 8);
            if (reserved > 0 && moov.Length + 8 <= reserved)
            {
                file.Position = dataStart - 16 - reserved;
                file.Write(moov, 0, moov.Length);
                Box rest = new Box();
                rest.UInt((uint)(reserved - moov.Length)).Text("free");
                file.Write(rest.ToArray(), 0, 8);
                file.Position = dataEnd;
            }
            else
            {
                file.Position = dataEnd;
                file.Write(moov, 0, moov.Length);
            }
            file.SetLength(file.Position);
        }

        static byte[] Contents(List<Track> tracks, double duration)
        {
            uint length = (uint)Math.Min(uint.MaxValue - 1, Math.Round(duration * VideoScale));
            uint now = (uint)(DateTime.UtcNow - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            Box b = new Box();
            b.Start("moov");
            b.Start("mvhd").UInt(0).UInt(now).UInt(now).UInt(VideoScale).UInt(length).UInt(0x10000).Short(0x100).Zeros(10).Matrix().Zeros(24).UInt((uint)tracks.Count + 1).End();
            foreach (Track t in tracks)
            {
                int count = t.Times.Count;
                long end = Math.Max(t.Times[count - 1] + 1, (long)Math.Round(duration * t.Scale) + t.Priming);
                if (!t.IsVideo) end = t.Times[count - 1] + 1024;
                b.Start("trak");
                b.Start("tkhd").UInt(3).UInt(now).UInt(now).UInt((uint)t.Number).UInt(0).UInt(length).Zeros(8).Short(0).Short(t.IsVideo ? 0 : 1)
                    .Short(t.IsVideo ? 0 : 0x100).Short(0).Matrix().UInt((uint)t.Width << 16).UInt((uint)t.Height << 16).End();
                // Skips what the sound encoder put before the first sample.
                if (t.Priming > 0)
                {
                    uint shown = (uint)Math.Min(length, Math.Max(0, end - t.Priming) * VideoScale / t.Scale);
                    b.Start("edts").Start("elst").UInt(0).UInt(1).UInt(shown).UInt((uint)t.Priming).UInt(0x10000).End().End();
                }
                b.Start("mdia");
                b.Start("mdhd").UInt(0).UInt(now).UInt(now).UInt(t.Scale).UInt((uint)Math.Min(uint.MaxValue - 1, end)).Short(0x55C4).Short(0).End();
                b.Start("hdlr").UInt(0).UInt(0).Text(t.IsVideo ? "vide" : "soun").Zeros(12).Text("Kadraj\0").End();
                b.Start("minf");
                if (t.IsVideo) b.Start("vmhd").UInt(1).Zeros(8).End();
                else b.Start("smhd").UInt(0).UInt(0).End();
                b.Start("dinf").Start("dref").UInt(0).UInt(1).Start("url ").UInt(1).End().End().End();
                b.Start("stbl");
                if (t.IsVideo) VideoEntry(b, t);
                else AudioEntry(b, t);

                b.Start("stts").UInt(0);
                int runs = b.Reserve();
                uint runCount = 0, run = 0, delta = 0;
                for (int i = 0; i < count; i++)
                {
                    uint d = (uint)((i + 1 < count ? t.Times[i + 1] : end) - t.Times[i]);
                    if (run > 0 && d != delta)
                    {
                        b.UInt(run).UInt(delta);
                        runCount++;
                        run = 0;
                    }
                    delta = d;
                    run++;
                }
                b.UInt(run).UInt(delta).Fill(runs, runCount + 1).End();

                if (t.IsVideo)
                {
                    b.Start("stss").UInt(0).UInt((uint)t.Keys.Count);
                    foreach (int k in t.Keys) b.UInt((uint)k);
                    b.End();
                }
                b.Start("stsc").UInt(0);
                int groups = b.Reserve();
                uint groupCount = 0;
                for (int i = 0; i < t.ChunkCounts.Count; i++)
                {
                    if (i > 0 && t.ChunkCounts[i] == t.ChunkCounts[i - 1]) continue;
                    b.UInt((uint)i + 1).UInt((uint)t.ChunkCounts[i]).UInt(1);
                    groupCount++;
                }
                b.Fill(groups, groupCount).End();
                b.Start("stsz").UInt(0).UInt(0).UInt((uint)count);
                foreach (uint size in t.Sizes) b.UInt(size);
                b.End();
                bool large = t.ChunkOffsets[t.ChunkOffsets.Count - 1] > uint.MaxValue;
                b.Start(large ? "co64" : "stco").UInt(0).UInt((uint)t.ChunkOffsets.Count);
                foreach (long offset in t.ChunkOffsets)
                {
                    if (large) b.Long(offset);
                    else b.UInt((uint)offset);
                }
                b.End();
                b.End().End().End().End();   // stbl minf mdia trak
            }
            return b.End().ToArray();
        }

        static void VideoEntry(Box b, Track t)
        {
            bool hevc = t.Codec == VideoCodec.Hevc;
            b.Start("stsd").UInt(0).UInt(1).Start(hevc ? "hvc1" : "avc1").Zeros(6).Short(1).Zeros(16).Short(t.Width).Short(t.Height)
                .UInt(0x480000).UInt(0x480000).UInt(0).Short(1).Zeros(32).Short(24).Short(0xFFFF);
            b.Start(hevc ? "hvcC" : "avcC").Bytes(t.Configuration).End();
            // What Kadraj draws: BT.709 primaries and matrix, sRGB tone curve, limited range. Labelled as plain BT.709,
            // which has another curve, the same values look washed out in browsers.
            b.Start("colr").Text("nclx").Short(1).Short(13).Short(1).Byte(0).End();
            b.Start("pasp").UInt(1).UInt(1).End();
            b.End().End();
        }

        static void AudioEntry(Box b, Track t)
        {
            b.Start("stsd").UInt(0).UInt(1).Start("mp4a").Zeros(6).Short(1).Zeros(8).Short(t.Channels).Short(16).UInt(0).UInt((uint)t.SampleRate << 16);
            int specific = t.Configuration.Length;
            b.Start("esds").UInt(0)
                .Byte(3).Byte(3 + 5 + 13 + specific + 3 - 3 + 2).Short(0).Byte(0)
                .Byte(4).Byte(13 + 2 + specific).Byte(0x40).Byte(0x15).Zeros(3).UInt(0).UInt(0)
                .Byte(5).Byte(specific).Bytes(t.Configuration)
                .Byte(6).Byte(1).Byte(2).End();
            b.End().End();
        }

        // ------------------------------------------------------------------ Recovery

        const uint IndexMark = 0x3158444B;   // "KDX1"

        public static string IndexPath(string path)
        {
            return path + ".index";
        }

        void WriteTrackToIndex(Track t)
        {
            if (index == null) return;
            index.Write('T');
            index.Write(t.Number);
            index.Write(t.IsVideo);
            index.Write((int)t.Codec);
            index.Write(t.Width);
            index.Write(t.Height);
            index.Write(t.Channels);
            index.Write(t.SampleRate);
            index.Write(t.Priming);
            index.Write(t.Configuration.Length);
            index.Write(t.Configuration);
            index.Flush();
        }

        /// <summary>
        /// Finishes a recording that was interrupted. Returns its length in seconds; 0 if there is nothing to rescue or
        /// it needs no rescue.
        /// </summary>
        public static double Recover(string path)
        {
            string indexPath = IndexPath(path);
            if (!File.Exists(path) || !File.Exists(indexPath)) return 0;
            List<Track> tracks = new List<Track>();
            long dataStart = 0, dataEnd = 0;
            double duration = 0;
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                using (BinaryReader r = new BinaryReader(new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)))
                {
                    try
                    {
                        if (r.ReadUInt32() != IndexMark) return 0;
                        dataStart = dataEnd = r.ReadInt64();
                        while (true)
                        {
                            char kind = r.ReadChar();
                            int number = r.ReadInt32();
                            if (kind == 'T')
                            {
                                Track t = new Track { Number = number, IsVideo = r.ReadBoolean(), Codec = (VideoCodec)r.ReadInt32() };
                                t.Width = r.ReadInt32();
                                t.Height = r.ReadInt32();
                                t.Channels = r.ReadInt32();
                                t.SampleRate = r.ReadInt32();
                                t.Priming = r.ReadInt32();
                                t.Configuration = r.ReadBytes(r.ReadInt32());
                                tracks.Add(t);
                                continue;
                            }
                            Track track = tracks.Find(delegate(Track t) { return t.Number == number; });
                            if (kind != 'C' || track == null) break;
                            long offset = r.ReadInt64(), end = offset;
                            int count = r.ReadInt32();
                            uint[] sizes = new uint[count];
                            long[] times = new long[count];
                            bool[] keys = new bool[count];
                            for (int i = 0; i < count; i++)
                            {
                                sizes[i] = r.ReadUInt32();
                                times[i] = r.ReadInt64();
                                keys[i] = r.ReadBoolean();
                                end += sizes[i];
                            }
                            if (count == 0 || end > file.Length) break;
                            for (int i = 0; i < count; i++)
                            {
                                track.Sizes.Add(sizes[i]);
                                track.Times.Add(times[i]);
                                if (keys[i] && track.IsVideo) track.Keys.Add(track.Times.Count);
                            }
                            track.ChunkOffsets.Add(offset);
                            track.ChunkCounts.Add(count);
                            dataEnd = Math.Max(dataEnd, end);
                            duration = Math.Max(duration, (times[count - 1] - track.Priming) / (double)track.Scale + (track.IsVideo ? 1.0 / 60 : 1024.0 / track.SampleRate));
                        }
                    }
                    catch (EndOfStreamException) { }   // the usual end: cut off in the middle of an entry
                }
                if (!tracks.Exists(delegate(Track t) { return t.Times.Count > 0; })) return 0;
                WriteContents(file, tracks, dataStart, dataEnd, 0, duration);
                file.Flush(true);
            }
            File.Delete(indexPath);
            return duration;
        }

        // ------------------------------------------------------------------ Boxes

        /// <summary>Big endian numbers and nested boxes.</summary>
        internal sealed class Box
        {
            readonly MemoryStream s = new MemoryStream();
            readonly Stack<long> open = new Stack<long>();

            public Box Start(string type)
            {
                open.Push(s.Position);
                return UInt(0).Text(type);
            }

            public Box End()
            {
                long start = open.Pop();
                Fill((int)start, (uint)(s.Length - start));
                return this;
            }

            public Box Byte(int v)
            {
                s.WriteByte((byte)v);
                return this;
            }

            public Box Short(int v)
            {
                return Byte(v >> 8).Byte(v);
            }

            public Box UInt(uint v)
            {
                return Byte((int)(v >> 24)).Byte((int)(v >> 16)).Byte((int)(v >> 8)).Byte((int)v);
            }

            public Box Long(long v)
            {
                return UInt((uint)(v >> 32)).UInt((uint)v);
            }

            public Box Text(string v)
            {
                return Bytes(Encoding.ASCII.GetBytes(v));
            }

            public Box Bytes(byte[] v)
            {
                s.Write(v, 0, v.Length);
                return this;
            }

            public Box Zeros(int count)
            {
                return Bytes(new byte[count]);
            }

            public Box Matrix()
            {
                return UInt(0x10000).Zeros(12).UInt(0x10000).Zeros(12).UInt(0x40000000);
            }

            /// <summary>A number that is known later.</summary>
            public int Reserve()
            {
                UInt(0);
                return (int)s.Length - 4;
            }

            public Box Fill(int position, uint value)
            {
                s.Position = position;
                UInt(value);
                s.Position = s.Length;
                return this;
            }

            public byte[] ToArray()
            {
                return s.ToArray();
            }
        }
    }
}
