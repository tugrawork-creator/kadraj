using System;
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

        readonly Gpu gpu;
        IMFSourceReader reader;
        VideoPicture picture;
        IMFSample next;
        long nextTime, shownTime = -1, skip;
        bool ended, shownIsFirst, seeked;
        int fileWidth, fileHeight, codedWidth, codedHeight, stride;
        Area visible;
        ColorMatrix matrix;

        public int Width { get { return (int)visible.Width; } }
        public int Height { get { return (int)visible.Height; } }
        /// <summary>Seconds</summary>
        public double Duration { get; private set; }

        /// <summary>Throws if the file has no picture that can be decoded here.</summary>
        public VideoReader(Gpu gpu, string path)
        {
            this.gpu = gpu;
            MF.Start();
            IMFAttributes a = MF.Attributes();
            if (!gpu.IsSoftware)
            {
                a.SetUnknown(MF.D3DManager, gpu.Manager);
                a.SetUINT32(MF.HardwareTransforms, 1);
            }
            MF.Check(MF.MFCreateSourceReaderFromURL(path, a, out reader));
            MF.Free(a);
            try
            {
                reader.SetStreamSelection(MF.AllStreams, 0);
                MF.Check(reader.SetStreamSelection(MF.FirstVideoStream, 1));
                Mp4Info info = Mp4Info.Read(path);
                skip = (long)(info.VideoSkip * MF.Second);
                fileWidth = info.Width;
                fileHeight = info.Height;
                IMFMediaType t = MF.MediaType(MF.Video, MF.Nv12);
                MF.Check(reader.SetCurrentMediaType(MF.FirstVideoStream, IntPtr.Zero, t));
                MF.Free(t);
                ReadFormat();
                PropVariant duration;
                if (reader.GetPresentationAttribute(MF.MediaSource, MF.Duration, out duration) >= 0) Duration = duration.Long / MF.Second;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            MF.Free(next);
            next = null;
            MF.Free(reader);
            reader = null;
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
                ulong size;
                uint value, written;
                MF.Check(t.GetUINT64(MF.FrameSize, out size));
                codedWidth = (int)(size >> 32);
                codedHeight = (int)(size & 0xFFFFFFFF);
                stride = t.GetUINT32(MF.DefaultStride, out value) >= 0 && (int)value > 0 ? (int)value : codedWidth;
                visible = new Area(0, 0, codedWidth, codedHeight);
                // MFVideoArea: x and y (fraction, integer), width, height. Decoders round the stored size up.
                byte[] area = new byte[16];
                if (t.GetBlob(MF.MinimumAperture, area, 16, out written) >= 0 && written == 16)
                {
                    int x = BitConverter.ToInt16(area, 2), y = BitConverter.ToInt16(area, 6);
                    int w = BitConverter.ToInt32(area, 8), h = BitConverter.ToInt32(area, 12);
                    if (x == 0 && y == 0 && w > 0 && h > 0 && w <= codedWidth && h <= codedHeight) visible = new Area(0, 0, w, h);
                }
                else if (fileWidth > 0 && fileWidth <= codedWidth && fileHeight <= codedHeight && codedWidth - fileWidth < 64 && codedHeight - fileHeight < 64)
                {
                    // The decoder for HEVC does not tell.
                    visible = new Area(0, 0, fileWidth, fileHeight);
                }
                matrix = new ColorMatrix();
                matrix.Bt601 = t.GetUINT32(MF.YuvMatrix, out value) >= 0 && value != 0 ? value == 2 : codedHeight <= 576;
                matrix.FullRange = t.GetUINT32(MF.NominalRange, out value) >= 0 && value == 1;
            }
            finally
            {
                MF.Free(t);
            }
        }

        /// <summary>
        /// The picture at this time (seconds): the last one that began before it. It belongs to the reader and changes
        /// with the next call. Null only if the file has no picture at all.
        /// </summary>
        public VideoPicture At(double seconds)
        {
            // A tenth of a millisecond, because times are rounded in many places.
            long t = (long)(Math.Max(0, seconds) * MF.Second) + 1000;
            long far = (long)(SkipAhead * MF.Second);
            if (shownTime >= 0 && t < shownTime && !shownIsFirst) Seek(t);
            else if (next != null ? t > nextTime + far : !ended && t > Math.Max(shownTime, 0) + far) Seek(t);

            IMFSample best = null;
            long bestTime = 0;
            while (true)
            {
                if (next == null && !ended) ReadNext();
                if (next == null) break;
                bool nothingYet = best == null && shownTime < 0;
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
                    Show(best);
                }
                finally
                {
                    MF.Free(best);
                }
                shownTime = bestTime;
                picture.Time = bestTime / MF.Second;
            }
            return shownTime >= 0 ? picture : null;
        }

        void Seek(long t)
        {
            // Files refuse positions behind their end.
            if (Duration > 0) t = Math.Min(t, (long)(Duration * MF.Second) - 1);
            PropVariant position = PropVariant.FromLong(Math.Max(0, t) + skip);
            MF.Check(reader.SetCurrentPosition(Guid.Empty, ref position));
            MF.Free(next);
            next = null;
            ended = false;
            shownTime = -1;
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

        /// <summary>Copies a decoded picture into the texture that everybody sees. Decoders need theirs back soon.</summary>
        void Show(IMFSample sample)
        {
            IMFMediaBuffer buffer;
            sample.GetBufferByIndex(0, out buffer);
            try
            {
                IMFDXGIBuffer onGpu = buffer as IMFDXGIBuffer;
                if (picture == null || picture.Width != codedWidth || picture.Height != codedHeight || picture.ChromaTexture == IntPtr.Zero != (onGpu != null))
                {
                    if (picture != null) picture.Dispose();
                    picture = null;
                    picture = new VideoPicture(gpu, codedWidth, codedHeight, onGpu == null);
                }
                picture.VisibleWidth = Width;
                picture.VisibleHeight = Height;
                picture.Matrix = matrix;
                if (onGpu != null)
                {
                    IntPtr texture;
                    uint slice;
                    onGpu.GetResource(D3D.IidTexture2D, out texture);
                    onGpu.GetSubresourceIndex(out slice);
                    Box box = new Box();
                    box.Right = (uint)codedWidth;
                    box.Bottom = (uint)codedHeight;
                    box.Back = 1;
                    lock (gpu.Sync) gpu.Context.CopySubresourceRegion(picture.Texture, 0, 0, 0, 0, texture, slice, ref box);
                    Marshal.Release(texture);
                    return;
                }
                IMF2DBuffer rows = buffer as IMF2DBuffer;
                IntPtr data;
                if (rows != null)
                {
                    int pitch;
                    rows.Lock2D(out data, out pitch);
                    picture.Upload(gpu, data, IntPtr.Add(data, pitch * codedHeight), pitch);
                    rows.Unlock2D();
                    return;
                }
                uint most, length;
                buffer.Lock(out data, out most, out length);
                if (length >= stride * codedHeight * 3L / 2) picture.Upload(gpu, data, IntPtr.Add(data, stride * codedHeight), stride);
                buffer.Unlock();
            }
            finally
            {
                MF.Free(buffer);
            }
        }
    }
}
