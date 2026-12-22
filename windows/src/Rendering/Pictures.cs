using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>Picture files, through the decoders of Windows.</summary>
    static class Pictures
    {
        /// <summary>Larger ones are reduced while loading.</summary>
        const int LargestSide = 8192;

        /// <summary>Changes whenever the file does.</summary>
        public static long Stamp(string path)
        {
            try
            {
                return string.IsNullOrEmpty(path) ? 0 : File.GetLastWriteTimeUtc(path).Ticks;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>Null if there is no such picture or nobody can read it.</summary>
        public static Surface Load(Gpu gpu, string path)
        {
            BitmapSource b = Open(path, LargestSide);
            if (b == null) return null;
            byte[] pixels = new byte[b.PixelWidth * b.PixelHeight * 4];
            b.CopyPixels(pixels, b.PixelWidth * 4, 0);
            return gpu.CreatePicture(pixels, b.PixelWidth, b.PixelHeight);
        }

        /// <summary>Upright, premultiplied BGRA, with sides of at most the given length.</summary>
        /// <param name="isPremultiplied">False: with the colours as they are, whatever the opacity</param>
        /// <param name="mostPixels">Of a file that says it has more nothing else is read: it could need all the memory there is.</param>
        public static BitmapSource Open(string path, int largestSide, bool isPremultiplied = true, long mostPixels = long.MaxValue)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                BitmapFrame frame;
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (mostPixels < long.MaxValue)
                    {
                        BitmapFrame head = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                        if ((long)head.PixelWidth * head.PixelHeight > mostPixels) return null;
                        s.Position = 0;
                    }
                    frame = BitmapFrame.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                }
                BitmapSource b = frame;
                double k = Math.Min(1, largestSide / (double)Math.Max(b.PixelWidth, b.PixelHeight));
                TransformGroup t = new TransformGroup();
                if (k < 1) t.Children.Add(new ScaleTransform(k, k));
                Orient(t, Orientation(frame));
                // What is transparent may have any colour, and must not mix with what is not.
                if (t.Children.Count > 0) b = new TransformedBitmap(isPremultiplied ? b : new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0), t);
                b = new FormatConvertedBitmap(b, isPremultiplied ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, 0);
                b.Freeze();
                return b;
            }
            catch (Exception)
            {
                // Damaged files make the decoders throw nearly anything; for Kadraj they all mean "no picture".
                return null;
            }
        }

        /// <summary>The same in another size, in the same format.</summary>
        public static BitmapSource Sized(BitmapSource picture, int width, int height)
        {
            BitmapSource b = picture.Format == PixelFormats.Bgra32 ? new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0) : picture;
            b = new TransformedBitmap(b, new ScaleTransform((double)width / picture.PixelWidth, (double)height / picture.PixelHeight));
            if (b.Format != picture.Format) b = new FormatConvertedBitmap(b, picture.Format, null, 0);
            b.Freeze();
            return b;
        }

        static int Orientation(BitmapFrame frame)
        {
            try
            {
                BitmapMetadata m = frame.Metadata as BitmapMetadata;
                object value = m == null ? null : m.GetQuery("System.Photo.Orientation");
                return value is ushort ? (ushort)value : 1;
            }
            catch (Exception)
            {
                return 1;   // formats without metadata
            }
        }

        static void Orient(TransformGroup t, int orientation)
        {
            if (orientation == 2 || orientation == 4 || orientation == 5 || orientation == 7) t.Children.Add(new ScaleTransform(-1, 1));
            double angle = orientation == 3 || orientation == 4 ? 180 : orientation == 6 || orientation == 7 ? 90 : orientation == 5 || orientation == 8 ? 270 : 0;
            if (angle > 0) t.Children.Add(new RotateTransform(angle));
        }

        /// <summary>From rows of sRGB BGRA bytes.</summary>
        public static BitmapSource FromPixels(byte[] bgra, int width, int height)
        {
            BitmapSource b = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, bgra, width * 4);
            b.Freeze();
            return b;
        }

        /// <summary>PNG or JPEG, by the name of the file.</summary>
        public static void Save(BitmapSource picture, string path)
        {
            bool jpeg = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
            BitmapEncoder e = jpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 85 } : new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(picture));
            string temporary = path + ".tmp";
            using (FileStream s = File.Create(temporary)) e.Save(s);
            Files.Move(temporary, path);
        }
    }
}
