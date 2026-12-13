using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>The pressed keyboard shortcut, as key caps at the bottom of the video or of the screen beside a camera.</summary>
    sealed class KeyOverlay : IDisposable
    {
        /// <summary>Seconds a shortcut stays after it was pressed.</summary>
        const double Stay = 1.4, FadeIn = 0.1, FadeOut = 0.3;

        readonly Gpu gpu;
        Surface picture;
        string pictureKey;

        public KeyOverlay(Gpu gpu)
        {
            this.gpu = gpu;
        }

        public void Dispose()
        {
            if (picture != null) picture.Dispose();
            picture = null;
            pictureKey = null;
        }

        /// <summary>The shortcut shown at a moment and how visible it is; null = none</summary>
        public static KeyPress At(RecordingEvents events, double time, out double opacity)
        {
            opacity = 0;
            KeyPress shown = null;
            double before = double.NegativeInfinity;
            foreach (KeyPress k in events.Keys)
            {
                if (k.T > time) break;
                if (shown != null) before = shown.T;
                shown = k;
            }
            if (shown == null || shown.Keys.Count == 0) return null;
            double age = time - shown.T;
            if (age >= Stay) return null;
            // One that follows directly replaces the last one without fading in again.
            double fadeIn = shown.T - before < Stay - FadeOut ? 1 : Maths.Clamp(age / FadeIn, 0, 1);
            opacity = Math.Min(fadeIn, Maths.Clamp((Stay - age) / FadeOut, 0, 1));
            return shown;
        }

        /// <summary>Draws onto the current target of the graphics card.</summary>
        public void Draw(Scene scene, double time)
        {
            if (!scene.Project.KeyStyle.Visible || scene.Events.Keys.Count == 0) return;
            double opacity;
            KeyPress press = At(scene.Events, time, out opacity);
            if (press == null || opacity <= 0) return;
            double height = 64 * scene.Unit * Maths.Sane(scene.Project.KeyStyle.Size, 0.5, 3, 1);
            string key = height.ToString("R", CultureInfo.InvariantCulture) + "|" + string.Join("|", press.Keys.ToArray());
            if (picture == null || key != pictureKey)
            {
                Dispose();
                picture = Paint(press.Keys, height);
                pictureKey = key;
            }
            // The place is that of the layout in which it was pressed: it does not jump.
            Arrangement a = scene.Layouts.At(press.T);
            Area room = a.Kind == LayoutKind.Split ? a.Screen.Value : new Area(0, 0, scene.Width, scene.Height);
            double left = Maths.Round(room.CenterX - picture.Width / 2.0), top = Maths.Round(room.Bottom - 60 * scene.Unit - picture.Height);
            // Where somebody has put the camera or the subtitles there, it is at the top. A camera in a corner changes nothing, however large.
            if (scene.Subtitles != null && scene.Subtitles.Cues.Length > 0 && scene.Project.Subtitles.Position == SubtitlePosition.Bottom || a.IsFree && !new Area(left, top, left + picture.Width, top + picture.Height).Intersect(a.Camera.Value).IsEmpty) top = Maths.Round(60 * scene.Unit);
            Constants c = new Constants();
            c.SetCanvas(scene.Width, scene.Height);
            c.Quad = new Float4(left, top, left + picture.Width, top + picture.Height);
            c.A = new Float4(1.0 / picture.Width, 1.0 / picture.Height, -left / picture.Width, -top / picture.Height);
            c.B = new Float4(opacity, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, picture.View);
        }

        Surface Paint(List<string> keys, double height)
        {
            Typeface face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            double size = height * 0.36, gap = height * 0.12, around = height * 0.15, x = around, width = 2 * around - gap;
            List<FormattedText> texts = new List<FormattedText>();
            foreach (string k in keys)
            {
                FormattedText text = new FormattedText(k, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, 1);
                texts.Add(text);
                width += CapWidth(text, height, around) + gap;
            }
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext d = visual.RenderOpen())
            {
                d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(205, 18, 18, 22)), null, new Rect(0, 0, width, height), height * 0.28, height * 0.28);
                foreach (FormattedText text in texts)
                {
                    double cap = CapWidth(text, height, around);
                    d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), null, new Rect(x, around, cap, height - 2 * around), height * 0.16, height * 0.16);
                    d.DrawText(text, new Point(x + (cap - text.Width) / 2, (height - text.Height) / 2));
                    x += cap + gap;
                }
            }
            return ToSurface(gpu, visual, width, height);
        }

        public static Surface ToSurface(Gpu gpu, Visual visual, double width, double height)
        {
            int w = Math.Max(1, (int)Math.Ceiling(width)), h = Math.Max(1, (int)Math.Ceiling(height));
            RenderTargetBitmap bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            byte[] pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            Premultiply(pixels);
            return gpu.CreatePicture(pixels, w, h);
        }

        static double CapWidth(FormattedText text, double height, double around)
        {
            return Math.Max(height - 2 * around, text.Width + height * 0.36);
        }

        /// <summary>
        /// WPF multiplies the stored sRGB values with alpha. The shaders blend in linear light and need the product made
        /// there.
        /// </summary>
        static void Premultiply(byte[] p)
        {
            for (int i = 0; i < p.Length; i += 4)
            {
                double a = p[i + 3] / 255.0;
                if (a <= 0 || a >= 1) continue;
                for (int k = 0; k < 3; k++)
                {
                    double c = Math.Min(1, p[i + k] / 255.0 / a);
                    c = (c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)) * a;
                    c = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
                    p[i + k] = (byte)(c * 255 + 0.5);
                }
            }
        }
    }
}
