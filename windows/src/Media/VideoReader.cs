using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Media
{
    /// <summary>Gives the picture of a video file that is shown at a certain time. MTA threads, one at a time.</summary>
    sealed class VideoReader : IDisposable
    {
        /// <summary>Further ahead than this it is quicker to jump than to decode everything in between.</summary>
        const double SkipAhead = 0.75;
        /// <summary>No time of a picture. Those that began before the film does have negative ones.</summary>
        const long None = long.MinValue;

        readonly Gpu gpu;
        IMFSourceReader reader;
        FilmStream stream;
        readonly List<FilmPart> parts;
        FilmPart part;
        VideoPicture picture;
        IMFSample next;
        long nextTime, shownTime = None, skip;
        /// <summary>Of what Windows sees, 0 = unknown</summary>
        long length;
        bool ended, shownIsFirst, seeked;
        int fileWidth, fileHeight;
        Looks looks = new Looks();
        SampleFormat format;

        /// <summary>The picture as it is to be shown: upright, pixels of the file.</summary>
        public int Width { get { return looks.IsLying ? format.Height : format.Width; } }
        public int Height { get { return looks.IsLying ? format.Width : format.Height; } }
        /// <summary>The file has it turned to one side.</summary>
        public bool IsLying { get { return looks.IsLying; } }
        /// <summary>How wide a pixel is compared to its height. Only films of old camcorders and discs do not have 1.</summary>
        public double PixelAspect { get { return looks.PixelAspect; } }
        /// <summary>Seconds</summary>
        public double Duration { get; private set; }
        /// <summary>Pictures per second on average, as the file says; 0 if it does not</summary>
        public double Rate { get; private set; }

        /// <summary>Throws if the file has no picture that can be decoded here.</summary>
        public VideoReader(Gpu gpu, string path) : this(gpu, path, null) { }

        /// <summary>An MP4 film that is in memory.</summary>
        public VideoReader(Gpu gpu, byte[] film) : this(gpu, null, film) { }

        VideoReader(Gpu gpu, string path, byte[] film)
        {
            this.gpu = gpu;
            MF.Start();
            IMFAttributes a = MF.Attributes();
            if (!gpu.IsSoftware)
            {
                a.SetUnknown(MF.D3DManager, gpu.Manager);
                a.SetUINT32(MF.HardwareTransforms, 1);
            }
            Mp4Info info = film != null ? Mp4Info.Read(new System.IO.MemoryStream(film), 0) : Mp4Info.Read(path);
            parts = info.VideoParts;
            GoInto(parts[0]);
            MF.Check(FilmStream.Open(path, info, a, out reader, out stream, film));
            MF.Free(a);
            try
            {
                reader.SetStreamSelection(MF.AllStreams, 0);
                MF.Check(reader.SetStreamSelection(MF.FirstVideoStream, 1));
                fileWidth = info.Width;
                fileHeight = info.Height;
                IMFMediaType native;
                MF.Check(reader.GetNativeMediaType(MF.FirstVideoStream, 0, out native));
                looks = new Looks(native, info);
                ulong rate;
                if (native.GetUINT64(MF.FrameRate, out rate) >= 0 && (uint)rate > 0) Rate = (rate >> 32) / (double)(uint)rate;
                MF.Free(native);
                // With 8 bits the dark parts of HDR would get steps.
                if (!looks.IsHdr || Ask(MF.P010) < 0) MF.Check(Ask(MF.Nv12));
                ReadFormat();
                PropVariant duration;
                if (reader.GetPresentationAttribute(MF.MediaSource, MF.Duration, out duration) >= 0) length = duration.Long;
                Duration = stream == null ? length / MF.Second : info.Duration > 0 ? info.Duration : (length - skip) / MF.Second;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        int Ask(Guid subtype)
        {
            IMFMediaType t = MF.MediaType(MF.Video, subtype);
            int hr = reader.SetCurrentMediaType(MF.FirstVideoStream, IntPtr.Zero, t);
            MF.Free(t);
            return hr;
        }

        public void Dispose()
        {
            MF.Free(next);
            next = null;
            MF.Free(reader);
            reader = null;
            if (stream != null) stream.Dispose();
            stream = null;
            if (picture != null) picture.Dispose();
            picture = null;
        }

        /// <summary>Why a file could not be opened, for the user.</summary>
        public static string Explain(COMException e, string file)
        {
            if (e.ErrorCode == MF.TopologyCodecNotFound || e.ErrorCode == MF.InvalidMediaType)
                return Text.Format("%@ açılamadı: Windows'ta bu video biçimi için kod çözücü yok. Kayıt HEVC ise Microsoft Store'daki “HEVC Video Uzantıları” gerekir.", file);
            return Text.Format("%@ açılamadı: %@", file, e.Message.Trim());
        }

        void ReadFormat()
        {
            IMFMediaType t;
            MF.Check(reader.GetCurrentMediaType(MF.FirstVideoStream, out t));
            try
            {
                format = new SampleFormat(t, fileWidth, fileHeight, looks);
            }
            finally
            {
                MF.Free(t);
            }
        }

        void GoInto(FilmPart next)
        {
            part = next;
            skip = (long)(part.Skip * MF.Second);
        }

        /// <summary>
        /// The picture at this time (seconds): the last one that began before it. It belongs to the reader and changes
        /// with the next call. Null only if the file has no picture at all.
        /// </summary>
        public VideoPicture At(double seconds)
        {
            // A tenth of a millisecond, because times are rounded in many places.
            const double rounding = 0.0001;
            FilmPart now = parts[Math.Max(0, parts.FindLastIndex(delegate(FilmPart p) { return p.Begin <= seconds + rounding; }))];
            // Before the film has something its first picture stands still, and where a part is over its last one.
            seconds = Math.Max(now.Begin, Math.Min(seconds, now.End - 2 * rounding));
            long t = (long)((seconds + rounding) * MF.Second);
            if (now.Begin != part.Begin)
            {
                GoInto(now);
                Seek(t);
            }
            long far = (long)(SkipAhead * MF.Second), here = next != null ? nextTime : shownTime != None ? shownTime : -skip;
            if (shownTime != None && t < shownTime && !shownIsFirst) Seek(t);
            else if ((next != null || !ended) && t > here + far) Seek(t);

            IMFSample best = null;
            long bestTime = 0;
            while (true)
            {
                if (next == null && !ended) ReadNext();
                if (next == null) break;
                bool nothingYet = best == null && shownTime == None;
                if (nextTime > t && !nothingYet) break;
                MF.Free(best);
                best = next;
                bestTime = nextTime;
                next = null;
                if (nothingYet) shownIsFirst = !seeked;
                else shownIsFirst = false;
                if (bestTime > t) break;   // the first picture comes late: show it right from the beginning
            }
            if (best != null)
            {
                try
                {
                    format.Copy(gpu, best, ref picture);
                }
                finally
                {
                    MF.Free(best);
                }
                shownTime = bestTime;
                picture.Time = bestTime / MF.Second;
            }
            return shownTime != None ? picture : null;
        }

        void Seek(long t)
        {
            // Files refuse positions behind their end. At() goes on from there.
            long place = t + skip;
            if (length > 0) place = Math.Min(place, length - 1);
            PropVariant position = PropVariant.FromLong(Math.Max(0, place));
            MF.Check(reader.SetCurrentPosition(Guid.Empty, ref position));
            MF.Free(next);
            next = null;
            ended = false;
            shownTime = None;
            seeked = true;
        }

        void ReadNext()
        {
            while (next == null && !ended)
            {
                uint index;
                int flags;
                MF.Check(reader.ReadSample(MF.FirstVideoStream, 0, out index, out flags, out nextTime, out next));
                if ((flags & MF.ErrorFlag) != 0) throw new InvalidOperationException("ReadSample");
                nextTime -= skip;
                if ((flags & MF.TypeChangedFlag) != 0) ReadFormat();
                if ((flags & MF.EndOfStreamFlag) != 0) ended = true;
            }
        }
    }
}
