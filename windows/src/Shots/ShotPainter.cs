using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// Makes what lies below the marks: the shown part of the screenshot with everything hidden that shall be, on its
    /// background. What is hidden is replaced first of all, so that nothing that comes later has ever seen it. Without a
    /// background the pixels are those of the screenshot; with one the renderer of the videos lays them on it, in their own
    /// size. MTA threads, one after the other.
    /// </summary>
    sealed class ShotPainter : IDisposable
    {
        /// <summary>Larger pictures no graphics card takes.</summary>
        const int LongestSide = 16384;

        /// <summary>A picture for the stage</summary>
        public sealed class Painting
        {
            public BitmapSource Picture;
            public ShotLayout Layout;
            /// <summary>Where the screenshot lies on it, in fractions</summary>
            public Area Screen;
        }

        readonly object sync = new object();
        Gpu gpu;
        FrameRenderer renderer;
        /// <summary>The screenshot on the graphics card, and what was hidden and cut away then</summary>
        Surface source;
        Shot sourceShot;
        ShotEdit sourceEdit;
        bool isDisposed;

        public void Dispose()
        {
            lock (sync)
            {
                isDisposed = true;
                Release();
            }
        }

        void Release()
        {
            if (source != null) source.Dispose();
            if (renderer != null) renderer.Dispose();
            if (gpu != null) gpu.Dispose();
            source = null;
            sourceShot = null;
            renderer = null;
            gpu = null;
        }

        /// <summary>The shown part without what is hidden. Always pixels of its own: the screenshot itself is never changed.</summary>
        static Shot Covered(Shot shot, ShotEdit edit)
        {
            double unit = ShotEdit.UnitOf(shot.Width, shot.Height);
            Shot all = new Shot { Pixels = (byte[])shot.Pixels.Clone(), Width = shot.Width, Height = shot.Height, Source = shot.Source, Bounds = shot.Bounds };
            foreach (ShotMark m in edit.Marks)
            {
                if (m.Kind != MarkKind.Hide) continue;
                // Two that overlap: each of them is made of the original, so that the order does not matter.
                ShotHiding hiding = ShotHiding.Of(shot, m, unit);
                if (hiding != null) hiding.Apply(all.Pixels, all.Width);
            }
            return all.Part(edit.PartOf(shot.Width, shot.Height));
        }

        /// <summary>The finished picture, but for its marks (ShotMarks.Paint).</summary>
        public Shot Finish(Shot shot, ShotEdit edit)
        {
            Shot covered = Covered(shot, edit);
            if (!edit.HasBackground) return covered;
            ShotLayout layout = new ShotLayout(edit, shot.Width, shot.Height);
            lock (sync)
            {
                Area screen;
                Card();
                // One of its own, because this needs much more memory than the stage does.
                using (Surface picture = gpu.CreatePicture(covered.Pixels, covered.Width, covered.Height))
                using (FrameRenderer once = new FrameRenderer(gpu))
                {
                    byte[] pixels = Draw(once, picture, edit, layout, layout.Width, layout.Height, out screen);
                    Restore(pixels, layout, covered);
                    return new Shot { Pixels = pixels, Width = layout.Width, Height = layout.Height, Source = shot.Source, Bounds = shot.Bounds };
                }
            }
        }

        /// <summary>
        /// The picture has its own size there, so that its pixels come back as they were. Graphics cards may differ in the last
        /// bit, though: only the corners are taken from them.
        /// </summary>
        static void Restore(byte[] pixels, ShotLayout layout, Shot covered)
        {
            int corner = (int)Math.Ceiling(layout.Radius) + 1, w = covered.Width, h = covered.Height;
            for (int y = 0; y < h; y++)
            {
                int inset = layout.Radius > 0.5 && (y < corner || y >= h - corner) ? corner : 0;
                if (w > 2 * inset) Buffer.BlockCopy(covered.Pixels, (y * w + inset) * 4, pixels, ((layout.Top + y) * layout.Width + layout.Left + inset) * 4, (w - 2 * inset) * 4);
            }
        }

        /// <summary>The same for the eye. Only for pictures with a background. Null if the window is closed already.</summary>
        /// <param name="scale">Pixels of the display for each one of the finished picture</param>
        public Painting Preview(Shot shot, ShotEdit edit, double scale)
        {
            ShotLayout layout = new ShotLayout(edit, shot.Width, shot.Height);
            int width = Math.Max(1, (int)Math.Round(layout.Width * scale)), height = Math.Max(1, (int)Math.Round(layout.Height * scale));
            lock (sync)
            {
                if (isDisposed) return null;
                Card();
                ShotEdit now = Below(edit);
                if (source == null || shot != sourceShot || !IsSameSource(now, sourceEdit))
                {
                    Shot covered = Covered(shot, edit);
                    if (source != null) source.Dispose();
                    source = null;
                    source = gpu.CreatePicture(covered.Pixels, covered.Width, covered.Height);
                    sourceShot = shot;
                    sourceEdit = now;
                }
                Painting p = new Painting { Layout = layout };
                byte[] pixels = Draw(renderer, source, edit, layout, width, height, out p.Screen);
                p.Picture = Pictures.FromPixels(pixels, width, height);
                return p;
            }
        }

        /// <summary>What the marks on top have nothing to do with. The same = the same picture</summary>
        public static ShotEdit Below(ShotEdit edit)
        {
            ShotEdit e = Json.Copy(edit);
            e.Marks.RemoveAll(m => m.Kind != MarkKind.Hide);
            return e;
        }

        static bool IsSameSource(ShotEdit a, ShotEdit b)
        {
            return a.CropLeft == b.CropLeft && a.CropTop == b.CropTop && a.CropWidth == b.CropWidth && a.CropHeight == b.CropHeight && Json.Same(a.Marks, b.Marks);
        }

        void Card()
        {
            if (gpu != null && gpu.IsLost) Release();
            if (gpu != null) return;
            gpu = new Gpu();
            renderer = new FrameRenderer(gpu);
        }

        byte[] Draw(FrameRenderer renderer, Surface picture, ShotEdit edit, ShotLayout layout, int width, int height, out Area screen)
        {
            if (Math.Max(layout.Width, layout.Height) > LongestSide) throw new UserException(Text.Get("Görüntü bu arka plan için çok büyük. Kenar boşluğunu azalt."));
            Project p = Project.New("", 1, new ScreenSource { File = "-", PixelWidth = picture.Width, PixelHeight = picture.Height }, null);
            p.Style = Json.Copy(edit.Style);
            // Never quite zero: then a line that is left over on the canvas would be filled (Arrangement.Filled). But the pixels of
            // a screenshot stay what they are.
            p.Style.Padding = Math.Max(layout.Padding, 1e-9);
            Scene scene = new Scene(p, new RecordingEvents(), width, height);
            screen = new Area(scene.Screen.Left / width, scene.Screen.Top / height, scene.Screen.Right / width, scene.Screen.Bottom / height);
            using (Surface canvas = gpu.CreateCanvas(width, height))
            {
                renderer.Draw(scene, picture, canvas);
                return gpu.ReadPixels(canvas);
            }
        }
    }
}
