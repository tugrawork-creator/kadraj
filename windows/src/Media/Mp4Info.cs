using System;
using System.IO;
using System.Text;

namespace Kadraj.Media
{
    /// <summary>
    /// What Windows does not tell about MP4 and MOV files: the exact size of the picture, and how much of each track is
    /// to be skipped at its beginning ("edit lists", which Macs write).
    /// </summary>
    sealed class Mp4Info
    {
        /// <summary>Size of the picture; 0 = unknown.</summary>
        public int Width, Height;
        /// <summary>Seconds at the beginning of the track that are not part of the recording.</summary>
        public double VideoSkip, AudioSkip;

        byte[] d;

        /// <summary>Never throws: a file that cannot be understood gives zeros.</summary>
        public static Mp4Info Read(string path)
        {
            Mp4Info info = new Mp4Info();
            try
            {
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] head = new byte[16];
                    long at = 0;
                    while (at + 8 <= s.Length)
                    {
                        s.Position = at;
                        if (s.Read(head, 0, 16) < 8) break;
                        info.d = head;
                        long size = info.UInt(0), header = 8;
                        if (size == 1)
                        {
                            size = info.UInt(8) << 32 | info.UInt(12);
                            header = 16;
                        }
                        if (size == 0) size = s.Length - at;
                        if (size < header) break;
                        if (Encoding.ASCII.GetString(head, 4, 4) == "moov" && size < 256 << 20)
                        {
                            byte[] moov = new byte[size - header];
                            s.Position = at + header;
                            int filled = 0, count;
                            while (filled < moov.Length && (count = s.Read(moov, filled, moov.Length - filled)) > 0) filled += count;
                            info.d = moov;
                            info.Walk(0, moov.Length, new Track());
                            break;
                        }
                        at += size;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (IndexOutOfRangeException) { }
            info.d = null;
            return info;
        }

        sealed class Track
        {
            public string Kind = "";
            public long Skip = -1;
            public double Scale = 1;
            public int Width, Height;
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
                switch (type)
                {
                    case "trak":
                        Track t = new Track();
                        Walk(body, bodyEnd, t);
                        if (t.Kind == "vide" && Width == 0)
                        {
                            Width = t.Width;
                            Height = t.Height;
                            VideoSkip = Math.Max(0, t.Skip) / t.Scale;
                        }
                        if (t.Kind == "soun" && AudioSkip == 0) AudioSkip = Math.Max(0, t.Skip) / t.Scale;
                        break;
                    case "mdia":
                    case "minf":
                    case "stbl":
                    case "edts":
                        Walk(body, bodyEnd, track);
                        break;
                    case "mdhd":
                        track.Scale = Math.Max(1, UInt(body + (d[body] == 1 ? 20 : 12)));
                        break;
                    case "hdlr":
                        if (track.Kind == "") track.Kind = Encoding.ASCII.GetString(d, body + 8, 4);
                        break;
                    case "stsd":
                        if (track.Kind != "vide" || bodyEnd - body < 44) break;
                        track.Width = d[body + 40] << 8 | d[body + 41];
                        track.Height = d[body + 42] << 8 | d[body + 43];
                        break;
                    case "elst":
                        bool wide = d[body] == 1;
                        int entries = (int)Math.Min(UInt(body + 4), 16), entry = body + 8;
                        for (int i = 0; i < entries && track.Skip < 0; i++, entry += wide ? 20 : 12)
                        {
                            // -1 stands for an empty stretch before the track begins.
                            long time = wide ? UInt(entry + 8) << 32 | UInt(entry + 12) : (int)UInt(entry + 4);
                            if (time >= 0) track.Skip = time;
                        }
                        break;
                }
                at = bodyEnd;
            }
        }
    }
}
