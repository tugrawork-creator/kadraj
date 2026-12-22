using System;
using System.Runtime.InteropServices;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Brings the brightness of a picture (or its colours) from the graphics card into main memory. The card copies it when
    /// it gets there; whoever needs it asks again a moment later instead of waiting. For one thread.
    /// </summary>
    sealed class PlaneReader : IDisposable
    {
        const uint DoNotWait = 0x100000;
        const int StillDrawing = unchecked((int)0x887A000A);
        readonly Gpu gpu;
        readonly uint format;
        readonly int bytes;
        IntPtr staging;
        /// <summary>For pictures that have no planes yet</summary>
        VideoPicture converted;
        bool isAsked;

        /// <summary>Of the plane that was asked for last</summary>
        public int Width { get; private set; }
        public int Height { get; private set; }

        /// <param name="colors">The colours: two bytes for each four points of the picture</param>
        public PlaneReader(Gpu gpu, bool colors = false)
        {
            this.gpu = gpu;
            format = colors ? D3D.FormatRg8 : D3D.FormatR8;
            bytes = colors ? 2 : 1;
        }

        /// <summary>Asks for the brightness of a picture as it is now.</summary>
        public void Ask(Surface picture)
        {
            lock (gpu.Sync)
            {
                int w = picture.Width & ~1, h = picture.Height & ~1;
                if (converted == null || converted.Width != w || converted.Height != h)
                {
                    if (converted != null) converted.Dispose();
                    converted = null;
                    converted = new VideoPicture(gpu, w, h, targets: true);
                }
                FrameRenderer.ToNv12(gpu, picture, converted.LumaTarget, IntPtr.Zero);
                Ask(converted);
            }
        }

        /// <summary>Asks for the picture as it is now. It has to have been made with targets.</summary>
        public void Ask(VideoPicture picture)
        {
            int w = bytes == 2 ? picture.Width / 2 : picture.Width, h = bytes == 2 ? picture.Height / 2 : picture.Height;
            lock (gpu.Sync)
            {
                if (staging == IntPtr.Zero || w != Width || h != Height)
                {
                    D3D.Release(ref staging);
                    TextureDesc d = new TextureDesc(w, h, format, 0) { Usage = D3D.UsageStaging, CpuAccess = D3D.CpuRead };
                    staging = gpu.CreateTexture(ref d, IntPtr.Zero);
                    Width = w;
                    Height = h;
                }
                gpu.Context.CopyResource(staging, bytes == 2 ? picture.ChromaTexture : picture.Texture);
                isAsked = true;
            }
        }

        /// <summary>Lets somebody look at what was asked for, right where it lies: its first point, and the bytes of a row. False: it is not there yet.</summary>
        /// <param name="waits">Until it is there. The graphics card does nothing else meanwhile.</param>
        public bool Look(Action<IntPtr, int> at, bool waits = false)
        {
            if (!isAsked) return false;
            MappedSubresource m;
            lock (gpu.Sync)
            {
                int hr = gpu.Context.Map(staging, 0, D3D.MapRead, waits ? 0 : DoNotWait, out m);
                if (hr == StillDrawing) return false;
                MF.Check(hr);
            }
            // The card can do something else from here on.
            try
            {
                at(m.Data, (int)m.RowPitch);
            }
            finally
            {
                lock (gpu.Sync) gpu.Context.Unmap(staging, 0);
                isAsked = false;
            }
            return true;
        }

        /// <summary>A copy of it, row by row without gaps. Waits for it.</summary>
        public byte[] Take()
        {
            byte[] plane = null;
            Look(delegate(IntPtr data, int pitch)
            {
                plane = new byte[Width * bytes * Height];
                for (int y = 0; y < Height; y++) Marshal.Copy(IntPtr.Add(data, pitch * y), plane, y * Width * bytes, Width * bytes);
            }, true);
            return plane;
        }

        public void Dispose()
        {
            D3D.Release(ref staging);
            if (converted != null) converted.Dispose();
            converted = null;
            isAsked = false;
        }
    }
}
