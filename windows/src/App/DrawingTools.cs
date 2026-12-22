using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kadraj.App
{
    /// <summary>
    /// What somebody might have drawn for a character of their own, made of formulas: a blue fellow who is cut off below, with
    /// nothing around him. For the automatic tests.
    /// </summary>
    static class DrawingTools
    {
        public const int Width = 300, Height = 320;

        /// <summary>What he looks like. Everything else is the same in all of his pictures.</summary>
        [Flags]
        public enum Face { Quiet = 0, Speaks = 1, Blinks = 2, Shouts = 4 }

        /// <summary>One of his pictures: rows of BGRA bytes, opacity separate.</summary>
        /// <param name="hasGround">In front of a green wall instead of nothing, like a photo</param>
        public static byte[] Pixels(Face face, bool hasGround = false)
        {
            byte[] pixels = new byte[Width * Height * 4];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    Ink ink = new Ink();
                    if (hasGround) ink.Over(0x3A8F4C, 1);
                    ink.Over(0x2F5FD0, Box(px, py, 150, 340, 95, 110, 60));
                    ink.Over(0x4488FF, Disc(px, py, 150, 130, 105));
                    foreach (int eye in new[] { 112, 188 })
                    {
                        if ((face & Face.Blinks) != 0)
                        {
                            ink.Over(0x101830, Box(px, py, eye, 122, 18, 3, 3));
                            continue;
                        }
                        ink.Over(0xFFFFFF, Disc(px, py, eye, 120, 18));
                        ink.Over(0x101830, Disc(px, py, eye + 3, 122, 9));
                    }
                    if ((face & Face.Shouts) != 0) ink.Over(0xC02030, Disc(px, py, 150, 184, 34));
                    else if ((face & Face.Speaks) != 0) ink.Over(0xC02030, Disc(px, py, 150, 184, 20));
                    else ink.Over(0x101830, Box(px, py, 150, 184, 22, 3, 3));
                    ink.Write(pixels, (y * Width + x) * 4);
                }
            return pixels;
        }

        struct Ink
        {
            double red, green, blue, opacity;

            public void Over(uint colour, double much)
            {
                red = red * (1 - much) + (colour >> 16 & 255) * much;
                green = green * (1 - much) + (colour >> 8 & 255) * much;
                blue = blue * (1 - much) + (colour & 255) * much;
                opacity = opacity * (1 - much) + much;
            }

            public void Write(byte[] pixels, int at)
            {
                double k = opacity > 0 ? 1 / opacity : 0;
                pixels[at] = (byte)Math.Round(blue * k);
                pixels[at + 1] = (byte)Math.Round(green * k);
                pixels[at + 2] = (byte)Math.Round(red * k);
                pixels[at + 3] = (byte)Math.Round(255 * opacity);
            }
        }

        static double Disc(double x, double y, double cx, double cy, double radius)
        {
            return Math.Max(0, Math.Min(1, radius - Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) + 0.5));
        }

        /// <summary>With round corners; w and h are half its sides.</summary>
        static double Box(double x, double y, double cx, double cy, double w, double h, double round)
        {
            double dx = Math.Abs(x - cx) - w + round, dy = Math.Abs(y - cy) - h + round;
            double outside = Math.Sqrt(Math.Max(0, dx) * Math.Max(0, dx) + Math.Max(0, dy) * Math.Max(0, dy)) + Math.Min(0, Math.Max(dx, dy)) - round;
            return Math.Max(0, Math.Min(1, 0.5 - outside));
        }

        /// <summary>PNG, or JPEG if the name says so.</summary>
        /// <returns>The path</returns>
        public static string Save(string folder, string name, byte[] pixels, int width = Width, int height = Height)
        {
            string path = Path.Combine(folder, name);
            BitmapSource picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            BitmapEncoder e = name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(picture));
            Directory.CreateDirectory(folder);
            using (FileStream s = File.Create(path)) e.Save(s);
            return path;
        }

        public static string Save(string folder, string name, Face face)
        {
            return Save(folder, name, Pixels(face));
        }
    }
}
