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
    /// <summary>The recording and somebody in front of the camera: what small pictures of a look consist of.</summary>
    static class Miniature
    {
        /// <summary>A made-up window, as long as there is no picture of the recording.</summary>
        static readonly Brush Paper = Theme.Brush(0xFFF1F1F1), Bar = Theme.Brush(0xFFDADADA), Line = Theme.Brush(0xFFC4C4C4);
        static readonly Brush Room = Theme.Brush(0xFF4B5563), Person = Theme.Brush(0xFFE5E7EB), Haze = Theme.Brush(0xFF6B6B6B);
        static readonly Brush Sky = Theme.Brush(0xFF9FD0F5), Sun = Theme.Brush(0xFFFFE38A), Hill = Theme.Brush(0xFF5DA271), NearHill = Theme.Brush(0xFF3E7D55);

        /// <summary>The numbers of a look are for a picture twenty times as large: corners and shadows would not be seen.</summary>
        public const double Exaggeration = 2.4;

        /// <param name="photo">The picture of the background, if it is one and could be read</param>
        public static Brush Behind(BackgroundStyle b, Brush photo, Glimpse own)
        {
            return Behind(b, b.Kind, photo, own);
        }

        /// <summary>What lies behind the video if the background is of this kind and everything else as it is.</summary>
        public static Brush Behind(BackgroundStyle b, BackgroundKind kind, Brush photo, Glimpse own)
        {
            if (kind == BackgroundKind.None) return Brushes.Black;
            if (kind == BackgroundKind.Solid) return Theme.Brush(ColorWell.ToColor(b.Solid));
            if (kind == BackgroundKind.Video) return own.Coarse ?? Haze;
            if (photo != null) return photo;
            BitmapSource s = Swatches.At(Backgrounds.At(b.GradientIndex).Index);
            return s == null ? Haze : new ImageBrush(s) { Stretch = Stretch.UniformToFill };
        }

        /// <summary>A picture that nobody has taken: for the kind of background that one has yet to choose.</summary>
        public static void Landscape(DrawingContext d, Rect r)
        {
            d.DrawRectangle(Sky, null, r);
            d.DrawEllipse(Sun, null, new Point(r.X + r.Width * 0.8, r.Y + r.Height * 0.2), r.Height * 0.13, r.Height * 0.13);
            d.DrawEllipse(Hill, null, new Point(r.X + r.Width * 0.2, r.Bottom + r.Height * 0.2), r.Width * 0.6, r.Height * 0.62);
            d.DrawEllipse(NearHill, null, new Point(r.X + r.Width * 0.9, r.Bottom + r.Height * 0.3), r.Width * 0.6, r.Height * 0.6);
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

        /// <param name="own">The picture of the recording; null: there is none yet</param>
        public static void Screen(DrawingContext d, Rect window, double corner, Brush own)
        {
            if (own != null)
            {
                d.DrawRoundedRectangle(own, null, window, corner, corner);
                return;
            }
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
            Camera(d, r, corner, Room, Person);
        }

        /// <summary>Where somebody could be, but nobody is.</summary>
        public static void Nobody(DrawingContext d, Rect r, double corner)
        {
            Camera(d, r, corner, (Brush)Theme.Studio["Fill"], (Brush)Theme.Studio["FillStrong"]);
        }

        static void Camera(DrawingContext d, Rect r, double corner, Brush room, Brush person)
        {
            double size = Math.Min(r.Height, r.Width * 1.6), x = r.X + r.Width / 2;
            d.DrawRoundedRectangle(room, null, r, corner, corner);
            // One shape: where two of them lie over each other, a brush that lets something through would be brighter.
            Geometry head = new EllipseGeometry(new Point(x, r.Bottom - size * 0.58), size * 0.17, size * 0.19), body = new EllipseGeometry(new Point(x, r.Bottom), size * 0.34, size * 0.32);
            Geometry all = Geometry.Combine(new CombinedGeometry(GeometryCombineMode.Union, head, body), new RectangleGeometry(r, corner, corner), GeometryCombineMode.Intersect, null);
            d.DrawGeometry(person, null, all);
        }

        /// <summary>The camera where it lies over the recording, or whoever stands there without a card.</summary>
        public static void Bubble(DrawingContext d, Project p, Rect r, double corner, double unit)
        {
            if (!p.IsCutOut)
            {
                Border(d, p.CameraStyle, r, corner, unit);
                Camera(d, r, corner);
                return;
            }
            // A large head, as all of them have, and nothing behind it.
            double size = Math.Min(r.Width, r.Height), x = r.X + r.Width / 2;
            Geometry head = new EllipseGeometry(new Point(x, r.Bottom - size * 0.62), size * 0.36, size * 0.33), body = new EllipseGeometry(new Point(x, r.Bottom - size * 0.06), size * 0.40, size * 0.30);
            d.DrawGeometry(Person, new Pen(Room, Math.Max(1, size * 0.05)), Geometry.Combine(head, body, GeometryCombineMode.Union, null));
        }

        public static void Border(DrawingContext d, CameraStyle c, Rect r, double corner, double unit)
        {
            if (!(c.BorderWidth > 0.1)) return;
            double width = Math.Max(0.8, c.BorderWidth / 1080 * unit * Exaggeration);
            r.Inflate(width, width);
            d.DrawRoundedRectangle(Theme.Brush(ColorWell.ToColor(c.BorderColor)), null, r, corner + width, corner + width);
        }

        /// <summary>
        /// The place of a video in a small picture, and nothing is drawn beyond it until the next Pop. Wide ones fill the
        /// picture; upright ones lie on its plain surface, with corners of their own.
        /// </summary>
        /// <param name="ratio">Null: that of the picture</param>
        public static Rect Video(DrawingContext d, Rect all, double? ratio)
        {
            const double gap = 4, corner = 4;
            bool isFilled = !ratio.HasValue || Within(all, ratio.Value).Width > all.Width * 0.85;
            if (!isFilled) all.Inflate(0, -gap);
            Rect video = isFilled ? all : Within(all, ratio.Value);
            d.PushClip(new RectangleGeometry(video, isFilled ? 0 : corner, isFilled ? 0 : corner));
            return video;
        }

        public static Rect Within(Rect r, double ratio)
        {
            double w = Math.Min(r.Width, r.Height * ratio), h = Math.Min(r.Height, r.Width / ratio);
            return new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }

        /// <summary>Screen and camera where an arrangement puts them, in this part of the picture.</summary>
        public static void Draw(DrawingContext d, Project p, IPlacement placement, Rect video, Brush own)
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
                Screen(d, r, corner, own);
            }
            if (a.Camera.HasValue)
            {
                Rect r = place(a.Camera.Value);
                double corner = Math.Min(a.CameraRadius * scale * (a.Kind == LayoutKind.Split ? Exaggeration : 1), Math.Min(r.Width, r.Height) / 2);
                if (a.Kind == LayoutKind.Bubble)
                {
                    Bubble(d, p, r, corner, unit);
                    return;
                }
                if (a.Kind == LayoutKind.Split)
                {
                    Shadow(d, p.Style, r, corner);
                    Border(d, p.CameraStyle, r, corner, unit);
                }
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

        public void Open(BackgroundStyle background)
        {
            Open(background.Kind == BackgroundKind.Image ? background.ImagePath : null);
        }

        public async void Open(string wanted)
        {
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
    sealed class LayoutPicture : SmallPicture
    {
        readonly SmallPhoto photo;
        Project project;
        IPlacement placement;

        public LayoutPicture(Glimpse own, SmallPhoto photo) : base(own, 66)
        {
            this.photo = photo;
            Swatches.WhenReady(InvalidateVisual);
        }

        public void Show(Project p, IPlacement like)
        {
            project = p;
            placement = like;
            InvalidateVisual();
        }

        protected override void Draw(DrawingContext d, Rect all)
        {
            if (project == null) return;
            int width, height;
            Scene.CanvasSize(project, 1000, out width, out height);
            Rect video = Miniature.Video(d, all, width / (double)height);
            d.DrawRectangle(Miniature.Behind(project.Style.Background, photo.Brush, Own), null, video);
            Miniature.Draw(d, project, placement, video, Own.Picture);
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
