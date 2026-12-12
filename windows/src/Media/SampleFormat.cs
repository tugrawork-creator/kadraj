using System;
using System.Runtime.InteropServices;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Media
{
    /// <summary>What the NV12 pictures of a decoder or a camera look like, and how they get into a texture of ours.</summary>
    sealed class SampleFormat
    {
        readonly int codedWidth, codedHeight, stride;
        readonly ColorMatrix matrix;

        /// <summary>Visible pixels</summary>
        public readonly int Width, Height;

        /// <param name="type">The media type that the pictures have</param>
        /// <param name="width">Visible size if it is known from elsewhere; 0 = it is not</param>
        public SampleFormat(IMFMediaType type, int width, int height)
        {
            ulong size;
            uint value, written;
            MF.Check(type.GetUINT64(MF.FrameSize, out size));
            codedWidth = Width = (int)(size >> 32);
            codedHeight = Height = (int)(size & 0xFFFFFFFF);
            stride = type.GetUINT32(MF.DefaultStride, out value) >= 0 && (int)value > 0 ? (int)value : codedWidth;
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
            matrix.Bt601 = type.GetUINT32(MF.YuvMatrix, out value) >= 0 && value != 0 ? value == 2 : codedHeight <= 576;
            matrix.FullRange = type.GetUINT32(MF.NominalRange, out value) >= 0 && value == 1;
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
