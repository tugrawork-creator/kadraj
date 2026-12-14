using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>A made-up window and somebody in front of the camera: what small pictures of a look consist of.</summary>
    static class Miniature
    {
        static readonly Brush Paper = Theme.Brush(0xFFF1F3F7), Bar = Theme.Brush(0xFFD9DEE7), Line = Theme.Brush(0xFFC3CAD6), Person = Theme.Brush(0xB3FFFFFF),
            Room = Theme.Gradient(0xFF6E7BFF, 0xFFB65CF2), Blurred = Theme.Gradient(0xFF8B909A, 0xFF62676F);

        /// <summary>The numbers of a look are for a picture twenty times as large: corners and shadows would not be seen.</summary>
        public const double Exaggeration = 2.4;

        /// <param name="photo">The picture of the background, if it is one and could be read</param>
        public static Brush Behind(BackgroundStyle b, Brush photo)
        {
            if (b.Kind == BackgroundKind.None) return Brushes.Black;
            if (b.Kind == BackgroundKind.Solid) return Theme.Brush(ColorWell.ToColor(b.Solid));
            if (b.Kind == BackgroundKind.Video) return Blurred;
            if (photo != null) return photo;
            BitmapSource s = Swatches.At(Backgrounds.At(b.GradientIndex).Index);
            return s == null ? (Brush)Theme.Fill : new ImageBrush(s) { Stretch = Stretch.UniformToFill };
        }

        public static void Shadow(DrawingContext d, StyleSettings s, Rect r, double corner)
        {
            for (int i = 4; i >= 1 && s.ShadowOpacity > 0.01; i--)
            {
                Rect shade = r;
                double grow = i * (0.3 + s.ShadowRadius / 60);
                shade.Inflate(grow, grow);
                shade.Offset(0, 1);
                d.DrawRoundedRectangle(Theme.Brush((uint)(Maths.Sane(s.ShadowOpacity, 0, 1, 0.5) * 46) << 24), null, shade, corner + grow, corner + grow);
            }
        }

        public static void Screen(DrawingContext d, Rect window, double corner)
        {
            d.PushClip(new RectangleGeometry(window, corner, corner));
            d.DrawRectangle(Paper, null, window);
            d.DrawRectangle(Bar, null, new Rect(window.X, window.Y, window.Width, window.Height * 0.17));
            double x = window.X + window.Width * 0.1, y = window.Y + window.Height * 0.32, line = Math.Max(1, window.Height * 0.07);
            foreach (double length in new[] { 0.5, 0.36, 0.43 })
            {
                d.DrawRectangle(Line, null, new Rect(x, y, window.Width * length, line));
                y += line * 2.2;
            }
            d.Pop();
        }

        public static void Camera(DrawingContext d, Rect r, double corner)
        {
            d.PushClip(new RectangleGeometry(r, corner, corner));
            d.DrawRectangle(Room, null, r);
            double size = Math.Min(r.Height, r.Width * 1.6), x = r.X + r.Width / 2;
            d.DrawEllipse(Person, null, new Point(x, r.Bottom - size * 0.58), size * 0.17, size * 0.19);
            d.DrawEllipse(Person, null, new Point(x, r.Bottom), size * 0.34, size * 0.32);
            d.Pop();
        }

        public static void Border(DrawingContext d, CameraStyle c, Rect r, double corner, double unit)
        {
            if (!(c.BorderWidth > 0.1)) return;
            double width = Math.Max(0.8, c.BorderWidth / 1080 * unit * Exaggeration);
            r.Inflate(width, width);
            d.DrawRoundedRectangle(Theme.Brush(ColorWell.ToColor(c.BorderColor)), null, r, corner + width, corner + width);
        }

        public static Rect Within(Rect r, double ratio)
        {
            double w = Math.Min(r.Width, r.Height * ratio), h = Math.Min(r.Height, r.Width / ratio);
            return new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }

        /// <summary>Screen and camera where an arrangement puts them, in this part of the picture.</summary>
        public static void Draw(DrawingContext d, Project p, IPlacement placement, Rect video)
        {
            const double side = 2000;       // everything lies on whole pixels
            double ratio = video.Width / video.Height, width = ratio >= 1 ? side : side * ratio, height = ratio >= 1 ? side / ratio : side, scale = video.Width / width;
            double unit = Math.Min(video.Width, video.Height);
            Arrangement a = new Arrangement(p, placement, width, height);
            Func<Area, Rect> place = r => new Rect(video.X + r.Left * scale, video.Y + r.Top * scale, r.Width * scale, r.Height * scale);
            if (a.Screen.HasValue)
            {
                Rect r = place(a.Screen.Value);
                double corner = Math.Min(a.ScreenRadius * scale * Exaggeration, Math.Min(r.Width, r.Height) / 2);
                Shadow(d, p.Style, r, corner);
                Screen(d, r, corner);
            }
            if (a.Camera.HasValue)
            {
                Rect r = place(a.Camera.Value);
                double corner = Math.Min(a.CameraRadius * scale * (a.Kind == LayoutKind.Split ? Exaggeration : 1), Math.Min(r.Width, r.Height) / 2);
                if (a.Kind == LayoutKind.Split) Shadow(d, p.Style, r, corner);
                if (a.Kind != LayoutKind.Camera) Border(d, p.CameraStyle, r, corner, unit);
                Camera(d, r, corner);
            }
        }
    }

    /// <summary>The photo of a background, in small.</summary>
    sealed class SmallPhoto
    {
        readonly Action whenRead;
        string path;

        /// <summary>null: there is none, or it has not been read yet.</summary>
        public Brush Brush { get; private set; }

        public SmallPhoto(Action whenRead)
        {
            this.whenRead = whenRead;
        }

        public async void Open(BackgroundStyle background)
        {
            string wanted = background.Kind == BackgroundKind.Image ? background.ImagePath : null;
            if (wanted == path) return;
            path = wanted;
            Brush = null;
            if (wanted == null) return;
            BitmapSource s = await Task.Run(() => Pictures.Open(wanted, 160));
            if (s == null || wanted != path) return;
            Brush = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
            whenRead();
        }
    }

    /// <summary>The video that is being edited, in small and with another layout.</summary>
    sealed class LayoutPicture : FrameworkElement
    {
        readonly SmallPhoto photo;
        Project project;
        IPlacement placement;

        public LayoutPicture(SmallPhoto photo)
        {
            this.photo = photo;
            Height = 62;
            Swatches.WhenReady(InvalidateVisual);
        }

        public void Show(Project p, IPlacement like)
        {
            project = p;
            placement = like;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            if (project == null || all.Width < 8 || all.Height < 8) return;
            d.DrawRoundedRectangle(Theme.Fill, null, all, 7, 7);
            all.Inflate(-5, -5);
            int width, height;
            Scene.CanvasSize(project, 1000, out width, out height);
            Rect video = Miniature.Within(all, width / (double)height);
            d.PushClip(new RectangleGeometry(video, 4, 4));
            d.DrawRectangle(Miniature.Behind(project.Style.Background, photo.Brush), null, video);
            Miniature.Draw(d, project, placement, video);
            d.Pop();
        }
    }

    /// <summary>A layout as a sign: the picture with the camera's part of it filled.</summary>
    static class LayoutSign
    {
        public const double Width = 16, Height = 11;

        public static void Draw(DrawingContext d, IPlacement p, Point at, Brush color)
        {
            Rect all = new Rect(at.X, at.Y, Width, Height), line = all;
            line.Inflate(-0.6, -0.6);
            if (p.Kind == LayoutKind.Camera)
            {
                d.DrawRoundedRectangle(color, null, all, 2.5, 2.5);
                return;
            }
            d.DrawRoundedRectangle(null, new Pen(color, 1.2), line, 2, 2);
            if (p.Kind == LayoutKind.Split)
            {
                bool isBeside = p.Side == CameraSide.Left || p.Side == CameraSide.Right;
                double w = isBeside ? 5 : Width - 5, h = isBeside ? Height - 5 : 3;
                d.DrawRectangle(color, null, new Rect(p.Side == CameraSide.Right ? all.Right - 2.5 - w : all.X + 2.5, p.Side == CameraSide.Bottom ? all.Bottom - 2.5 - h : all.Y + 2.5, w, h));
            }
            else if (p.Kind == LayoutKind.Bubble)
            {
                Vec place = Arrangement.PlaceOf(p);
                const double r = 2;
                d.DrawEllipse(color, null, new Point(all.X + 2.4 + r + place.X * (Width - 4.8 - 2 * r), all.Y + 2.4 + r + place.Y * (Height - 4.8 - 2 * r)), r, r);
            }
        }
    }
}
