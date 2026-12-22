using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kadraj.Interop
{
    /// <summary>A picture in memory that Windows can draw into: 32 bits for each point, the top row first.</summary>
    sealed class GdiPicture : IDisposable
    {
        public readonly int Width, Height;
        /// <summary>Its device context.</summary>
        public IntPtr Context { get; private set; }

        IntPtr bitmap, before, pixels;

        public GdiPicture(int width, int height)
        {
            if (width < 1 || height < 1 || width > 16384 || height > 16384) throw new ArgumentOutOfRangeException("width", width + "x" + height);
            Width = width;
            Height = height;
            BitmapInfo info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            Context = CreateCompatibleDC(IntPtr.Zero);
            if (Context != IntPtr.Zero) bitmap = CreateDIBSection(Context, ref info, 0, out pixels, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
            {
                Dispose();
                throw new Win32Exception(8);        // not enough memory
            }
            before = SelectObject(Context, bitmap);
        }

        /// <summary>Draws a part of something larger into all of this picture, smoothly.</summary>
        public bool Fill(IntPtr from, int x, int y, int width, int height)
        {
            const int halftone = 4;
            const uint copy = 0x00CC0020;
            SetStretchBltMode(Context, halftone);
            SetBrushOrgEx(Context, 0, 0, IntPtr.Zero);
            return StretchBlt(Context, 0, 0, Width, Height, from, x, y, width, height, copy);
        }

        /// <summary>For WPF, on every thread.</summary>
        public BitmapSource ToBitmap()
        {
            GdiFlush();
            BitmapSource b = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, pixels, Width * Height * 4, Width * 4);
            b.Freeze();
            return b;
        }

        public void Dispose()
        {
            if (before != IntPtr.Zero) SelectObject(Context, before);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (Context != IntPtr.Zero) DeleteDC(Context);
            before = bitmap = pixels = Context = IntPtr.Zero;
        }

        /// <summary>BITMAPINFO without colours</summary>
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfo
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, ImageSize, PerMeterX, PerMeterY, Used, Important, Colors;
        }

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern bool DeleteDC(IntPtr dc);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern bool DeleteObject(IntPtr thing);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern int SetStretchBltMode(IntPtr dc, int mode);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr before);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern bool StretchBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        static extern bool GdiFlush();
    }
}
