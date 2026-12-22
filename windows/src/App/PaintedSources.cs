using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>
    /// Displays and windows that do not exist, painted for the pictures of the tests: what really is on the desktop must not
    /// be seen in them.
    /// </summary>
    static class PaintedSources
    {
        static readonly Typeface Letters = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        /// <summary>A laptop with a lesson on it, and a display with a game.</summary>
        public static List<CaptureSource> Displays()
        {
            return new List<CaptureSource>
            {
                new CaptureSource { Device = "1", Title = "Dahili Ekran", Bounds = new RectI { Right = 2560, Bottom = 1600 }, IsPrimary = true },
                new CaptureSource { Device = "2", Title = "DELL U2723QE", Bounds = new RectI { Left = 2560, Right = 2560 + 3840, Bottom = 2160 } }
            };
        }

        /// <summary>Up to eight windows of different shapes.</summary>
        public static List<CaptureSource> Windows(int count)
        {
            string[] names = { "Hesap Makinesi|Hesap Makinesi|400|640", "Not Defteri|Alışveriş listesi.txt|1100|800", "Sunum|Ders 4 - Mercekler|1600|1000", "Kanyon|Kanyon Uçuşu|1920|1080",
                "Kod|vizor.cs|1500|940", "Tablo|Bütçe 2026.xlsx|1280|960", "Tarayıcı|Hava durumu ve hafta sonu gezi planı|1440|900", "Müzik|Çalma listesi|900|900" };
            List<CaptureSource> all = new List<CaptureSource>();
            for (int i = 0; i < count; i++)
            {
                string[] s = names[i].Split('|');
                all.Add(new CaptureSource { IsWindow = true, Handle = new IntPtr(i + 1), Program = s[0], Title = s[1], Bounds = new RectI { Right = int.Parse(s[2]), Bottom = int.Parse(s[3]) } });
            }
            return all;
        }

        /// <summary>Somebody in front of a camera.</summary>
        public static BitmapSource Portrait(int width, int height)
        {
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext d = visual.RenderOpen())
            {
                double w = Fit(d, new Rect(0, 0, width, height)), c = w / 2;
                Box(d, 0xE6C8A2, 0, 0, w, 800);
                Box(d, 0xBFE0EC, c - 560, 40, 300, 420);
                Box(d, 0xF4F1EB, c - 418, 40, 16, 420);
                Box(d, 0xB98B62, c + 280, 300, 300, 18);
                uint[] books = { 0xE4703A, 0x2B66D9, 0x37A089 };
                for (int i = 0; i < 3; i++) Box(d, books[i], c + 316 + i * 58, 150 + i * 24, 46, 150 - i * 24);
                d.DrawRoundedRectangle(Brush(0x6D3F28), null, new Rect(c - 160, 130, 320, 440), 150, 150);
                d.DrawRoundedRectangle(Brush(0x2D6F62), null, new Rect(c - 270, 580, 540, 400), 170, 170);
                Box(d, 0xDBA57C, c - 56, 470, 112, 150, 50);
                d.DrawRoundedRectangle(Brush(0xF0C19A), null, new Rect(c - 112, 190, 224, 320), 110, 110);
                Shape(d, 0x6D3F28, string.Format(CultureInfo.InvariantCulture, "M{0},330 C{0},200 {1},160 {2},160 S{3},220 {3},330 C{4},250 {1},270 {0},330Z", c - 118, c - 60, c, c + 118, c + 70));
                foreach (int side in new[] { -1, 1 }) d.DrawEllipse(Brush(0x3A2318), null, new Point(c + side * 44, 356), 11, 11);
                d.DrawGeometry(null, new Pen(Brush(0x9A4A3A), 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    Geometry.Parse(string.Format(CultureInfo.InvariantCulture, "M{0},430 C{1},456 {2},456 {3},430", c - 34, c - 14, c + 14, c + 34)));
                d.Pop();
            }
            RenderTargetBitmap b = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            b.Render(visual);
            BitmapSource result = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
            result.Freeze();
            return result;
        }

        /// <summary>For SourceViews.Painter.</summary>
        public static BitmapSource Paint(CaptureSource source, int longest)
        {
            double k = longest / (double)Math.Max(source.Bounds.Width, source.Bounds.Height);
            int w = (int)(source.Bounds.Width * k), h = (int)(source.Bounds.Height * k);
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext d = visual.RenderOpen())
            {
                Rect all = new Rect(0, 0, w, h);
                d.PushClip(new RectangleGeometry(all));
                if (source.Device == "2" || source.Program == "Kanyon") Game(d, all);
                else if (!source.IsWindow) Desktop(d, all);
                else if (source.Program == "Sunum") Lesson(d, all);
                else Page(d, all, source.Handle.ToInt32());
                d.Pop();
            }
            RenderTargetBitmap b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            b.Render(visual);
            // Without transparency, as a picture of a display.
            BitmapSource result = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
            result.Freeze();
            return result;
        }

        static SolidColorBrush Brush(uint rgb)
        {
            SolidColorBrush b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            b.Freeze();
            return b;
        }

        static void Box(DrawingContext d, uint rgb, double x, double y, double w, double h, double radius = 0)
        {
            d.DrawRoundedRectangle(Brush(rgb), null, new Rect(x, y, Math.Max(0, w), Math.Max(0, h)), radius, radius);
        }

        static void Shape(DrawingContext d, uint rgb, string path)
        {
            d.DrawGeometry(Brush(rgb), null, Geometry.Parse(path));
        }

        static void Say(DrawingContext d, string text, double size, uint rgb, double x, double y)
        {
            d.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Letters, size, Brush(rgb), null, 1), new Point(x, y));
        }

        /// <summary>Everything is meant for a height of 800.</summary>
        static double Fit(DrawingContext d, Rect place)
        {
            double k = place.Height / 800;
            d.PushTransform(new MatrixTransform(k, 0, 0, k, place.X, place.Y));
            return place.Width / k;
        }

        static void Desktop(DrawingContext d, Rect place)
        {
            double w = Fit(d, place);
            LinearGradientBrush sky = new LinearGradientBrush(Color.FromRgb(0x7F, 0xB2, 0xC4), Color.FromRgb(0xE9, 0xD9, 0xB4), 90);
            d.DrawRectangle(sky, null, new Rect(0, 0, w, 800));
            d.DrawEllipse(Brush(0xFBF1DE), null, new Point(960, 235), 96, 96);
            Shape(d, 0x5D97A6, "M0,470 C240,340 420,400 640,450 S1000,360 1280,450 L1280,800 0,800Z");
            Shape(d, 0x316F7E, "M0,560 C200,500 380,600 620,560 S1040,500 1280,520 L1280,800 0,800Z");
            Shape(d, 0x1D4B5A, "M0,660 C260,600 480,690 720,660 S1080,610 1280,640 L1280,800 0,800Z");
            Lesson(d, new Rect(76, 92, 760, 500));
            Box(d, 0xF4E0A0, 910, 96, 300, 38);
            Box(d, 0xFFF4D2, 910, 134, 300, 292);
            Say(d, "Anlatılacaklar", 20, 0x2B2418, 930, 150);
            for (int i = 0; i < 5; i++)
            {
                Box(d, i < 2 ? 0x2E9A85u : 0xD9C78Cu, 930, 196 + i * 42, 20, 20, 5);
                Box(d, 0xA8986B, 964, 201 + i * 42, 90 + i * 37 % 60, 9, 4);
            }
            Box(d, 0x122C36, 0, 752, w, 48);
            uint[] signs = { 0xF4F1EA, 0xF3B23C, 0x9ECFE6, 0xE4703A, 0x37A089, 0xC7B4EA };
            for (int i = 0; i < signs.Length; i++) Box(d, signs[i], 490 + i * 52, 762, 28, 28, i % 2 == 0 ? 7 : 14);
            d.Pop();
        }

        static void Lesson(DrawingContext d, Rect place)
        {
            double k = place.Height / 500;
            d.PushTransform(new MatrixTransform(k, 0, 0, k, place.X, place.Y));
            double w = place.Width / k;
            Box(d, 0xECE6DF, 0, 0, w, 44);
            Box(d, 0xFBFAF7, 0, 44, w, 456);
            Box(d, 0xF2EEE7, 0, 44, 150, 456);
            for (int i = 0; i < 4; i++)
            {
                Box(d, i == 1 ? 0x2B66D9u : 0xDCD5CAu, 19, 66 + i * 102, 112, 72, 6);
                Box(d, 0xFFFFFF, 22, 69 + i * 102, 106, 66, 4);
                Box(d, i % 2 == 0 ? 0xF3B23Cu : 0x9ECFE6u, 60, 84 + i * 102, 30, 34, 12);
            }
            Say(d, "Işık mercekte nasıl kırılır?", 34, 0x191714, 184, 66);
            Box(d, 0xCFC8BA, 184, 122, 218, 8, 4);
            uint[] rays = { 0xE4703A, 0xF3B23C, 0x37A089, 0x2B66D9 };
            for (int i = 0; i < 4; i++)
            {
                Pen ray = new Pen(Brush(rays[i]), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                double y = 222 + i * 60;
                d.DrawLine(ray, new Point(196, y), new Point(430, y));
                d.DrawLine(ray, new Point(430, y), new Point(664, 312 + (312 - y) * 0.6));
            }
            d.DrawEllipse(Brush(0x9ECFE6), new Pen(Brush(0x4F98B8), 3), new Point(432, 312), 26, 130);
            d.DrawEllipse(Brush(0x17161A), null, new Point(576, 312), 9, 9);
            Say(d, "Odak noktası", 18, 0x191714, 524, 384);
            d.Pop();
        }

        /// <summary>A glider in a green canyon.</summary>
        static void Game(DrawingContext d, Rect place)
        {
            double w = Fit(d, place);
            d.PushTransform(new TranslateTransform((w - 1280) / 2, 0));
            LinearGradientBrush sky = new LinearGradientBrush(Color.FromRgb(0x8F, 0xB7, 0x9A), Color.FromRgb(0xF4, 0xE9, 0xBD), 90);
            d.DrawRectangle(sky, null, new Rect(-400, 0, 2080, 560));
            d.DrawEllipse(Brush(0xFFFBE8), null, new Point(700, 330), 86, 86);
            double[] towers = { 430, 120, 250, 560, 70, 330, 800, 150, 215, 960, 110, 300, 180, 190, 170, 1030, 200, 120, -180, 260, 90, 1190, 300, 60 };
            for (int i = 0; i < towers.Length; i += 3)
            {
                double x = towers[i], wide = towers[i + 1], top = towers[i + 2];
                Shape(d, i < 12 ? 0x93B38Cu : i < 18 ? 0x5F8B6Du : 0x2F5D4Cu, string.Format(CultureInfo.InvariantCulture, "M{0},560 L{1},{2} {3},{4} {5},{6} {7},560Z",
                    x, x + wide * 0.12, top + 30, x + wide * 0.3, top, x + wide * 0.8, top + 30, x + wide));
            }
            Shape(d, 0xB9C383, "M-400,480 C200,440 380,450 640,450 S1100,440 1680,474 L1680,800 -400,800Z");
            Shape(d, 0x6F955F, "M-400,540 C150,500 280,490 420,500 L80,800 -400,800Z M1680,540 C1130,500 1020,486 880,494 L1220,800 1680,800Z");
            Shape(d, 0xEAD79A, "M596,452 L688,452 C718,512 938,652 1108,800 L150,800 C330,660 560,520 596,452Z");
            Shape(d, 0xF7F4EC, "M410,540 L590,494 650,494 830,540 816,558 660,554 580,554 424,558Z");
            Shape(d, 0x2457C5, "M586,554 L598,458 C606,436 634,436 642,458 L654,554Z M410,540 L424,558 514,555 498,521Z M830,540 L816,558 726,555 742,521Z");
            Shape(d, 0xBFE0EC, "M604,476 C610,458 630,458 636,476 L640,498 600,498Z");
            d.Pop();
            Say(d, "248", 58, 0xFFFFFF, w - 190, 650);
            Box(d, 0x3C6257, w - 214, 66, 148, 110, 12);
            Say(d, "3/5", 34, 0xFFFFFF, 60, 58);
            d.Pop();
        }

        /// <summary>The window of some program.</summary>
        static void Page(DrawingContext d, Rect place, int which)
        {
            double w = Fit(d, place);
            uint[] grounds = { 0x22252B, 0xFFFDF4, 0, 0, 0x20262E, 0xFFFFFF, 0xEAF3F8, 0x2A1F33 }, heads = { 0x1A1D22, 0xEFE8D2, 0, 0, 0x161A20, 0x1F7A5C, 0xCFE1EC, 0x3C2A4A }, inks = { 0x3B404A, 0xCFC7AE, 0, 0, 0x5C6773, 0xC9D3CC, 0xA7C2D3, 0x6B5480 };
            // On GitHub's machines there are real windows as well.
            int i = which >= 1 && which <= grounds.Length ? which - 1 : 4;
            Box(d, grounds[i], 0, 0, w, 800);
            Box(d, heads[i], 0, 0, w, 64);
            if (which == 1)
            {
                Say(d, "1.248", 84, 0xFFFFFF, w - 250, 130);
                for (int k = 0; k < 20; k++) Box(d, k % 4 == 3 ? 0xF3B23Cu : inks[i], 22 + k % 4 * (w - 34) / 4, 270 + k / 4 * 104, (w - 34) / 4 - 10, 92, 12);
                d.Pop();
                return;
            }
            uint[] colors = { 0xE4703A, 0x8FC7DE, 0x9FD08F, 0xF3B23C };
            for (int k = 0; k < 13; k++)
            {
                Box(d, inks[i], 60, 118 + k * 50, (0.3 + k * 37 % 50 / 100.0) * (w - 180), 16, 8);
                if (which == 5 || which == 6 || which == 8) Box(d, colors[k % 4], w - 200 + k * 23 % 60, 118 + k * 50, 70 + k * 31 % 50, 16, 8);
            }
            if (which == 7) Box(d, 0xF6C65B, w - 420, 120, 340, 260, 24);
            d.Pop();
        }
    }
}
