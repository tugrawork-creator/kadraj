using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Claude
{
    /// <summary>Draws single moments of a project. For one MTA thread.</summary>
    sealed class Painter : IDisposable
    {
        readonly Gpu gpu = new Gpu();
        readonly FrameRenderer renderer;
        readonly Surface canvas;
        readonly VideoReader screen, camera;
        readonly Scene scene;

        /// <param name="longSide">Of the pictures, in pixels</param>
        public Painter(Project p, RecordingEvents events, string folder, double longSide)
        {
            try
            {
                int width, height;
                Scene.CanvasSize(p, longSide, out width, out height);
                renderer = new FrameRenderer(gpu);
                canvas = gpu.CreateCanvas(width, height);
                if (p.Character != null) CharacterMotion.Of(p, events, folder, CancellationToken.None);
                scene = new Scene(p, events, width, height);
                screen = new VideoReader(gpu, Path.Combine(folder, p.Screen.File));
                if (p.ShowsCameraFilm && scene.HasCamera) camera = new VideoReader(gpu, Path.Combine(folder, p.Camera.File));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <param name="source">Seconds of the recording</param>
        public BitmapSource At(double source)
        {
            renderer.Draw(scene, screen.At(source), camera == null ? null : camera.At(source), source, canvas);
            return Pictures.FromPixels(gpu.ReadPixels(canvas), scene.Width, scene.Height);
        }

        public void Dispose()
        {
            foreach (IDisposable d in new IDisposable[] { camera, screen, canvas, renderer, gpu }) if (d != null) d.Dispose();
        }
    }

    /// <summary>Several moments of a recording in one picture, each with its time.</summary>
    static class Sheet
    {
        /// <summary>So many moments fit into one picture and can still be made out.</summary>
        public const int Most = 16;
        /// <summary>Larger pictures would only be made smaller again before Claude sees them (pixels).</summary>
        const double Largest = 1568;
        const double Gap = 8;
        /// <summary>The line above each picture that says its time. On the picture it would cover what is in the corner.</summary>
        const double Caption = 24;
        /// <summary>Programs refuse answers that are too large. In text form a picture grows by a third (bytes).</summary>
        const int Heaviest = 700000;

        /// <summary>The recording itself, without anything that was made of it. Only what the user has covered stays covered.</summary>
        /// <param name="area">The part of it that is wanted; null = all of it</param>
        public static Project ScreenOnly(Project p, Crop area)
        {
            p = Json.Copy(p);
            p.Character = null;
            p.CameraStyle.Visible = false;
            Plain(p);
            p.Crop = area;
            p.Style.Aspect = AspectRatio.Auto;
            return p;
        }

        /// <summary>What the camera saw, all of it.</summary>
        public static Project CameraOnly(Project p)
        {
            p = Json.Copy(p);
            // Whoever is seen in its place in the video is not what it saw.
            if (p.HasCameraFilm || p.Face != null) p.Character = null;
            p.CameraStyle.Visible = true;
            p.CameraStyle.Layout = LayoutKind.Camera;
            Plain(p);
            // A camera with a film of its own has nothing to do with what is covered on the screen.
            if (!p.IsFaceInFilm) p.Masks.Clear();
            double aspect = Scene.CameraAspect(p), nearest = double.PositiveInfinity;
            foreach (AspectRatio a in Enum.GetValues(typeof(AspectRatio)))
            {
                double? ratio = Scene.Ratio(a);
                if (!ratio.HasValue || Math.Abs(Math.Log(ratio.Value / aspect)) >= nearest) continue;
                nearest = Math.Abs(Math.Log(ratio.Value / aspect));
                p.Style.Aspect = a;
            }
            return p;
        }

        static void Plain(Project p)
        {
            p.Layouts.Clear();
            p.Zooms.Clear();
            p.Subtitles.Visible = p.KeyStyle.Visible = false;
            p.Style.Background.Kind = BackgroundKind.None;
            p.Style.Padding = p.Style.CornerRadius = p.Style.ShadowOpacity = 0;
            p.CursorStyle.Size = 1;
        }

        /// <param name="times">Seconds of the recording; NaN: there is nothing to see at that moment.</param>
        /// <param name="labels">What is written on each of them</param>
        /// <returns>A JPEG file</returns>
        public static byte[] Draw(Project p, RecordingEvents events, string folder, List<double> times, List<string> labels, Action<double> progress, CancellationToken cancel)
        {
            double aspect = Scene.Aspect(p), width = 0;
            int columns = 1;
            for (int c = times.Count; c >= 1; c--)
            {
                int rows = (times.Count + c - 1) / c;
                double w = Math.Min((Largest - Gap * (c - 1)) / c, ((Largest - Gap * (rows - 1)) / rows - Caption) * aspect);
                // Fewer columns make a larger picture, which has to be worth it.
                if (w < width * 1.1) continue;
                width = w;
                columns = c;
            }
            List<BitmapSource> pictures = new List<BitmapSource>();
            using (Painter painter = new Painter(p, events, folder, Math.Floor(Math.Max(width, width / aspect))))
                foreach (double t in times)
                {
                    cancel.ThrowIfCancellationRequested();
                    pictures.Add(double.IsNaN(t) ? null : painter.At(t));
                    progress((double)pictures.Count / times.Count);
                }
            return Encode(Arrange(pictures, labels, columns, Math.Floor(width), Math.Floor(width / aspect)));
        }

        static BitmapSource Arrange(List<BitmapSource> pictures, List<string> labels, int columns, double width, double height)
        {
            int rows = (pictures.Count + columns - 1) / columns;
            double right = width + Gap, down = height + Caption + Gap;
            DrawingVisual visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext d = visual.RenderOpen())
            {
                d.DrawRectangle(Brushes.Black, null, new Rect(0, 0, columns * right, rows * down));
                for (int i = 0; i < pictures.Count; i++)
                {
                    Rect place = new Rect(i % columns * right, i / columns * down + Caption, width, height);
                    if (pictures[i] == null) d.DrawRectangle(new SolidColorBrush(Color.FromRgb(40, 40, 44)), null, place);
                    else d.DrawImage(pictures[i], place);
                    FormattedText label = new FormattedText(labels[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 17, Brushes.White, null, TextFormattingMode.Display, 1);
                    d.DrawText(label, new Point(place.X + 4, place.Y - Caption + Math.Round((Caption - label.Height) / 2)));
                }
            }
            RenderTargetBitmap all = new RenderTargetBitmap((int)(columns * right - Gap), (int)(rows * down - Gap), 96, 96, PixelFormats.Pbgra32);
            all.Render(visual);
            all.Freeze();
            return all;
        }

        static byte[] Encode(BitmapSource picture)
        {
            for (int quality = 86; ; quality -= 12)
            {
                JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = quality };
                e.Frames.Add(BitmapFrame.Create(picture));
                using (MemoryStream s = new MemoryStream())
                {
                    e.Save(s);
                    if (s.Length <= Heaviest || quality <= 30) return s.ToArray();
                }
            }
        }
    }
}
