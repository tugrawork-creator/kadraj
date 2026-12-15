using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>Pictures of a stream that never was, for tests: a game that keeps changing and, in a corner, somebody who plays it.</summary>
    sealed class StreamPictures
    {
        public int Width = 1920, Height = 1080;
        /// <summary>Where the camera is, in pixels.</summary>
        public Rectangle Camera;
        /// <summary>Width of a line around the camera, as many streams have it.</summary>
        public int Border;
        /// <summary>The person was cut out, so there is no edge.</summary>
        public bool IsCutOut;
        public bool HasCamera = true;
        /// <summary>Somebody in the game has a face, too, and walks around.</summary>
        public bool HasOtherFace;
        /// <summary>The game shows its hero in a corner, always the same picture.</summary>
        public bool HasPortrait;
        public int Seed = 1;
        /// <summary>Where the face of the player is in the picture that was drawn last, in pixels.</summary>
        public Area Face;

        static readonly Color[] Skins = { Color.FromArgb(224, 178, 150), Color.FromArgb(198, 146, 112), Color.FromArgb(141, 96, 70), Color.FromArgb(238, 200, 176) };

        public byte[] Draw(int number)
        {
            using (Bitmap picture = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(picture))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    Game(g, new Random(Seed * 1000 + number));
                    Random random = new Random(Seed * 777 + number);
                    if (HasOtherFace) Person(g, new Rectangle(random.Next(Width / 4, Width * 3 / 4), random.Next(0, Height / 2), Width / 7, Width / 8), Skins[2], 0, 0);
                    if (HasCamera) Room(g, random);
                    if (HasPortrait) Person(g, new Rectangle(Width / 2 - Width / 14, Height - Width / 7, Width / 7, Width / 7), Skins[3], 0, 0);
                    // What is always there in a game: a map, where the camera is not, and the health.
                    g.FillRectangle(Brushes.DarkSlateGray, Camera.Left < Width / 2 ? Width - Width / 8 : 24, 24, Width / 8 - 24, Width / 9);
                    g.FillRectangle(Brushes.Firebrick, Width * 2 / 5, Height - 60, Width / 5, 22);
                }
                byte[] pixels = new byte[Width * Height * 4];
                BitmapData data = picture.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * Width * 4, Width * 4);
                picture.UnlockBits(data);
                return pixels;
            }
        }

        void Game(Graphics g, Random random)
        {
            using (LinearGradientBrush sky = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Any(random, 40, 200), Any(random, 20, 120), 90f)) g.FillRectangle(sky, 0, 0, Width, Height);
            for (int i = 0; i < 70; i++)
                using (SolidBrush b = new SolidBrush(Any(random, 10, 240)))
                {
                    int w = random.Next(20, Width / 4), h = random.Next(20, Height / 3), x = random.Next(-w, Width), y = random.Next(-h, Height);
                    if (i % 3 == 0) g.FillEllipse(b, x, y, w, h);
                    else g.FillRectangle(b, x, y, w, h);
                }
        }

        static Color Any(Random random, int least, int most)
        {
            return Color.FromArgb(random.Next(least, most), random.Next(least, most), random.Next(least, most));
        }

        void Room(Graphics g, Random random)
        {
            Rectangle c = Camera;
            int moveX = random.Next(-c.Width / 24, c.Width / 24 + 1), moveY = random.Next(-c.Height / 30, c.Height / 30 + 1);
            Color skin = Skins[Seed % Skins.Length];
            if (IsCutOut)
            {
                Face = Person(g, c, skin, moveX, moveY);
                return;
            }
            if (Border > 0) g.FillRectangle(Brushes.MediumPurple, Rectangle.Inflate(c, Border, Border));
            g.SetClip(c);
            using (LinearGradientBrush wall = new LinearGradientBrush(c, Color.FromArgb(96, 104, 118), Color.FromArgb(58, 62, 74), 20f)) g.FillRectangle(wall, c);
            // A door and a shelf: straight lines that do not move either.
            g.FillRectangle(Brushes.DimGray, c.Left + c.Width * 8 / 100, c.Top, c.Width * 12 / 100, c.Height);
            g.FillRectangle(Brushes.SaddleBrown, c.Left + c.Width * 72 / 100, c.Top + c.Height * 30 / 100, c.Width * 28 / 100, Math.Max(3, c.Height / 40));
            int side = Math.Min(c.Width, c.Height * 115 / 100);
            Face = Person(g, new Rectangle(c.Left + (c.Width - side) / 2, c.Bottom - side, side, side), skin, moveX, moveY);
            g.ResetClip();
        }

        /// <summary>Head and shoulders, with everything where people have it. Gives back where the face is.</summary>
        static Area Person(Graphics g, Rectangle place, Color skin, int moveX, int moveY)
        {
            const int s = 480;
            const float x = s * 0.5f, y = s * 0.46f, w = s * 0.19f, h = s * 0.25f;
            using (Bitmap large = new Bitmap(s, s, PixelFormat.Format32bppArgb))
            {
                using (Graphics p = Graphics.FromImage(large))
                {
                    p.SmoothingMode = SmoothingMode.AntiAlias;
                    using (SolidBrush hair = new SolidBrush(Color.FromArgb(60, 42, 34)), face = new SolidBrush(skin), dark = new SolidBrush(Dim(skin, 0.74)), darker = new SolidBrush(Dim(skin, 0.5)), light = new SolidBrush(Dim(skin, 1.06)),
                        shirt = new SolidBrush(Color.FromArgb(52, 70, 120)), white = new SolidBrush(Color.FromArgb(238, 236, 232)), eye = new SolidBrush(Color.FromArgb(46, 34, 28)), lips = new SolidBrush(Color.FromArgb(168, 84, 80)))
                    {
                        Oval(p, hair, x, y - h * 0.22f, w * 1.16f, h * 1.02f);
                        p.FillRectangle(dark, x - w * 0.42f, y + h * 0.7f, w * 0.84f, h * 0.8f);
                        Oval(p, shirt, x, y + h * 2.1f, w * 2.2f, h * 0.95f);
                        Oval(p, face, x, y, w, h);
                        p.FillPie(hair, x - w * 1.05f, y - h * 1.12f, w * 2.1f, h * 1.02f, 180, 180);
                        Oval(p, face, x, y - h * 0.26f, w * 0.9f, h * 0.5f);
                        foreach (int side in new[] { -1, 1 })
                        {
                            float ex = x + side * w * 0.42f, ey = y - h * 0.12f;
                            Oval(p, dark, ex, ey, w * 0.31f, h * 0.135f);
                            Oval(p, white, ex, ey, w * 0.21f, h * 0.066f);
                            Oval(p, eye, ex, ey, w * 0.1f, h * 0.072f);
                            p.FillRectangle(hair, ex - w * 0.29f, ey - h * 0.235f, w * 0.58f, h * 0.06f);
                            Oval(p, darker, x + side * w * 0.12f, y + h * 0.27f, w * 0.07f, h * 0.03f);
                        }
                        p.FillPolygon(light, new[] { new PointF(x - w * 0.05f, y - h * 0.1f), new PointF(x + w * 0.05f, y - h * 0.1f), new PointF(x + w * 0.16f, y + h * 0.25f), new PointF(x - w * 0.16f, y + h * 0.25f) });
                        Oval(p, lips, x, y + h * 0.54f, w * 0.36f, h * 0.08f);
                    }
                }
                Rectangle at = place;
                at.Offset(moveX, moveY);
                g.DrawImage(large, at);
                return new Area(at.Left + (x - w) * at.Width / s, at.Top + (y - h) * at.Height / s, at.Left + (x + w) * at.Width / s, at.Top + (y + h) * at.Height / s);
            }
        }

        static void Oval(Graphics g, Brush b, float x, float y, float w, float h)
        {
            g.FillEllipse(b, x - w, y - h, w * 2, h * 2);
        }

        static Color Dim(Color c, double by)
        {
            return Color.FromArgb((int)Math.Min(255, c.R * by), (int)Math.Min(255, c.G * by), (int)Math.Min(255, c.B * by));
        }

        /// <summary>The camera as it should be found.</summary>
        public Area Place
        {
            get { return new Area(Camera.Left / (double)Width, Camera.Top / (double)Height, Camera.Right / (double)Width, Camera.Bottom / (double)Height); }
        }
    }
}
