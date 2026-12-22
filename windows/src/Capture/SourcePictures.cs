using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Kadraj.Interop;

namespace Kadraj.Capture
{
    /// <summary>
    /// Small still pictures of displays and windows, so that whoever chooses what to record sees it instead of reading its
    /// name. They are taken while the recorder window is in front, stay in memory and are gone when it closes.
    /// </summary>
    static class SourcePictures
    {
        /// <param name="longest">How many points the longer side of the picture gets at most</param>
        /// <returns>Null if there is nothing to be seen. Not on the thread of the interface: other programs draw here.</returns>
        public static BitmapSource Of(CaptureSource source, int longest)
        {
            try
            {
                return source.IsWindow ? OfWindow(source.Handle, longest) : OfDisplay(source, longest);
            }
            catch (Win32Exception) { }          // no memory for it
            catch (ArgumentOutOfRangeException) { }
            return null;
        }

        static BitmapSource OfDisplay(CaptureSource source, int longest)
        {
            RectI place = source.Bounds;
            source.Locate(ref place);
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            try
            {
                return Shrink(screen, place, longest);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        static BitmapSource OfWindow(IntPtr window, int longest)
        {
            RectI all, visible;
            // A program that does not answer would keep us waiting.
            if (!Desktop.IsWindow(window) || Desktop.IsIconic(window) || IsHungAppWindow(window)) return null;
            if (!Desktop.GetWindowRect(window, out all) || all.Width < 1 || all.Height < 1) return null;
            if (!Desktop.VisibleBounds(window, out visible)) visible = all;
            const uint everything = 2;          // PW_RENDERFULLCONTENT: also what the graphics card has drawn
            using (GdiPicture full = new GdiPicture(all.Width, all.Height))
            {
                if (!PrintWindow(window, full.Context, everything)) return null;
                // Without the invisible edges by which one makes a window larger.
                int left = Math.Max(0, visible.Left - all.Left), top = Math.Max(0, visible.Top - all.Top);
                int right = Math.Min(all.Width, visible.Right - all.Left), bottom = Math.Min(all.Height, visible.Bottom - all.Top);
                return right <= left || bottom <= top ? null : Shrink(full.Context, new RectI(left, top, right, bottom), longest);
            }
        }

        /// <summary>A part of what a device context shows, as a small picture.</summary>
        internal static BitmapSource Shrink(IntPtr from, RectI part, int longest)
        {
            if (part.Width < 1 || part.Height < 1) return null;
            double k = Math.Min(1, longest / (double)Math.Max(part.Width, part.Height));
            using (GdiPicture small = new GdiPicture(Math.Max(1, (int)Math.Round(part.Width * k)), Math.Max(1, (int)Math.Round(part.Height * k))))
                return small.Fill(from, part.Left, part.Top, part.Width, part.Height) ? small.ToBitmap() : null;
        }

        /// <summary>Waits until Windows has put together the next picture of the desktop.</summary>
        public static void WaitForDesktop()
        {
            DwmFlush();
            DwmFlush();
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern int ReleaseDC(IntPtr window, IntPtr dc);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool IsHungAppWindow(IntPtr window);

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmFlush();
    }
}
