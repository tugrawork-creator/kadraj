using System;
using System.Runtime.InteropServices;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Media
{
    /// <summary>What a file says about showing its picture. Decoders do not pass this on.</summary>
    sealed class Looks
    {
        /// <summary>Quarter turns to the right that make the picture upright: phones store it as the sensor sees it.</summary>
        public readonly int Turn;
        /// <summary>After that its sides have to be swapped.</summary>
        public readonly bool IsMirrored;
        /// <summary>0 = ordinary, 1 = HLG, 2 = PQ (the two kinds of HDR)</summary>
        public readonly int Light;
        /// <summary>Of the upright picture</summary>
        public readonly double PixelAspect = 1;
        /// <summary>How colors were made into numbers, as Windows counts the ways; 0 = the file does not say</summary>
        public readonly uint Matrix;
        /// <summary>The numbers go from 0 to 255, not only from 16 to 235.</summary>
        public readonly bool IsFullRange;

        public bool IsLying { get { return Turn % 2 == 1; } }
        public bool IsHdr { get { return Light > 0; } }

        public Looks() { }

        /// <param name="native">The type of the video stream as it is in the file</param>
        public Looks(IMFMediaType native, Mp4Info info)
        {
            uint value;
            if (info.HasIndex)
            {
                Turn = info.Turn;
                IsMirrored = info.IsMirrored;
            }
            else if (native.GetUINT32(MF.Rotation, out value) >= 0) Turn = (int)(value / 90 % 4);
            if (native.GetUINT32(MF.Transfer, out value) >= 0) Light = value == MF.TransferHlg ? 1 : value == MF.TransferPq ? 2 : 0;
            if (native.GetUINT32(MF.YuvMatrix, out value) >= 0) Matrix = value;
            IsFullRange = info.IsFullRange || native.GetUINT32(MF.NominalRange, out value) >= 0 && value == 1;
            // 2 = the one who wrote the file did not know.
            if (info.Curve > 0 && info.Curve != 2) Light = info.Curve == 18 ? 1 : info.Curve == 16 ? 2 : 0;
            if (info.Matrix > 0 && info.Matrix != 2) Matrix = Counted(info.Matrix);
            ulong ratio;
            if (native.GetUINT64(MF.PixelAspect, out ratio) < 0) return;
            double aspect = (ratio >> 32) / (double)(ratio & 0xFFFFFFFF);
            if (aspect > 0.2 && aspect < 5) PixelAspect = IsLying ? 1 / aspect : aspect;
        }

        /// <summary>The standard counts the ways differently from Windows: BT.709 and BT.2020 are 1, 9 and 10 there, and the rest
        /// are BT.601 or so close to it that nobody sees a difference.</summary>
        static uint Counted(int matrix)
        {
            return matrix == 1 ? 1u : matrix == 9 || matrix == 10 ? 4u : matrix == 7 ? 3u : matrix >= 4 && matrix <= 6 ? 2u : 0;
        }
    }

    /// <summary>What the pictures of a decoder or a camera look like, and how they get into a texture of ours.</summary>
    sealed class SampleFormat
    {
        readonly int codedWidth, codedHeight, stride;
        readonly ColorMatrix matrix;
        readonly bool wide;
        readonly Looks looks;

        /// <summary>Visible pixels, as they are stored</summary>
        public readonly int Width, Height;

        /// <param name="type">The media type that the pictures have</param>
        /// <param name="width">Visible size if it is known from elsewhere; 0 = it is not</param>
        public SampleFormat(IMFMediaType type, int width, int height, Looks looks = null)
        {
            this.looks = looks = looks ?? new Looks();
            ulong size;
            uint value, written;
            MF.Check(type.GetUINT64(MF.FrameSize, out size));
            Guid subtype;
            wide = type.GetGUID(MF.Subtype, out subtype) >= 0 && subtype == MF.P010;
            codedWidth = Width = (int)(size >> 32);
            codedHeight = Height = (int)(size & 0xFFFFFFFF);
            stride = type.GetUINT32(MF.DefaultStride, out value) >= 0 && (int)value > 0 ? (int)value : codedWidth * (wide ? 2 : 1);
            // MFVideoArea: x and y (fraction, integer), width, height. Decoders round the stored size up.
            byte[] area = new byte[16];
            if (type.GetBlob(MF.MinimumAperture, area, 16, out written) >= 0 && written == 16)
            {
                int x = BitConverter.ToInt16(area, 2), y = BitConverter.ToInt16(area, 6);
                int w = BitConverter.ToInt32(area, 8), h = BitConverter.ToInt32(area, 12);
                if (x == 0 && y == 0 && w > 0 && h > 0 && w <= codedWidth && h <= codedHeight)
                {
                    Width = w;
                    Height = h;
                }
            }
            else if (width > 0 && width <= codedWidth && height <= codedHeight && codedWidth - width < 64 && codedHeight - height < 64)
            {
                // The decoder for HEVC does not tell.
                Width = width;
                Height = height;
            }
            // What the file says counts more than what the pictures themselves say. If nobody says it, both kinds of HDR are
            // BT.2020: what a decoder tells of HDR is a guess. The same as CompositionBuilder.relabel on a Mac.
            uint way = looks.Matrix;
            if (way == 0 && !looks.IsHdr && type.GetUINT32(MF.YuvMatrix, out value) >= 0) way = value;
            matrix.Bt2020 = way == 0 ? looks.IsHdr : way == 4 || way == 5;
            matrix.Bt601 = !matrix.Bt2020 && (way == 0 ? codedHeight <= 576 : way == 2);
            // That it is not so is also written by programs that do not know.
            matrix.FullRange = looks.IsFullRange || type.GetUINT32(MF.NominalRange, out value) >= 0 && value == 1;
        }

        static uint FormatOf(IntPtr texture)
        {
            ID3D11Texture2D t = (ID3D11Texture2D)Marshal.GetObjectForIUnknown(texture);
            TextureDesc d;
            t.GetDesc(out d);
            MF.Free(t);
            return d.Format;
        }

        /// <summary>Copies a picture into a texture that can be kept; decoders need theirs back soon.</summary>
        /// <param name="picture">Used again if it fits, otherwise replaced</param>
        public void Copy(Gpu gpu, IMFSample sample, ref VideoPicture picture)
        {
            IMFMediaBuffer buffer;
            sample.GetBufferByIndex(0, out buffer);
            try
            {
                IMFDXGIBuffer onGpu = buffer as IMFDXGIBuffer;
                IntPtr texture = IntPtr.Zero;
                bool isWide = wide;
                if (onGpu != null)
                {
                    onGpu.GetResource(D3D.IidTexture2D, out texture);
                    // The one for AV1 says NV12 and gives P010.
                    isWide = FormatOf(texture) == D3D.FormatP010;
                }
                if (picture == null || picture.Width != codedWidth || picture.Height != codedHeight || picture.IsWide != isWide ||
                    picture.ChromaTexture == IntPtr.Zero != (onGpu != null))
                {
                    if (picture != null) picture.Dispose();
                    picture = null;
                    picture = new VideoPicture(gpu, codedWidth, codedHeight, onGpu == null, isWide);
                }
                picture.VisibleWidth = looks.IsLying ? Height : Width;
                picture.VisibleHeight = looks.IsLying ? Width : Height;
                picture.Looks = looks;
                picture.Matrix = matrix;
                if (onGpu != null)
                {
                    uint slice;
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
