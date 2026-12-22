using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>What both small pictures of the video have in common: the corners of the viewfinder around what one sets.</summary>
    static class Pad
    {
        public const double Round = 9;
        /// <summary>Over everything that is not meant.</summary>
        static readonly Brush Shade = Theme.Brush(0x99000000);
        static readonly Pen White = Paint.Line(0xFFFFFFFF, 2.5);
        /// <summary>Below the white lines: a recording can be white as well.</summary>
        static readonly Pen Dark = Paint.Line(0x66000000, 4.5);

        public static void Darken(DrawingContext d, Rect all, Geometry but)
        {
            d.DrawGeometry(Shade, null, but == null ? (Geometry)new RectangleGeometry(all) : new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), but));
        }

        /// <param name="within">They do not leave it</param>
        public static void Mark(DrawingContext d, Rect r, Rect within)
        {
            const double inset = 2.5;
            within.Inflate(-inset, -inset);
            r.Intersect(within);
            if (r.IsEmpty || r.Width < 6 || r.Height < 6) return;
            double least = Math.Min(r.Width, r.Height);
            Geometry corner = Corners.UpperLeft(Math.Min(12, least * 0.3), Math.Min(5, least * 0.2));
            Corners.Draw(d, r, corner, Dark);
            Corners.Draw(d, r, corner, White);
        }
    }

    /// <summary>The whole recording in small, with the viewfinder around what the selected zoom shows of it.</summary>
    sealed class FocusPad : Border
    {
        readonly EditorModel model;
        readonly Thumbnails thumbnails;

        public FocusPad(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            this.thumbnails = thumbnails;
            CornerRadius = new CornerRadius(Pad.Round);
            Theme.Paint(this, BackgroundProperty, Theme.Fill);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            HorizontalAlignment = HorizontalAlignment.Center;
            thumbnails.Added += InvalidateVisual;
            Cursor = Cursors.Cross;
            Ui.Tip(this, Text.Get("Büyütülecek yeri taşımak için tıkla ya da sürükle"));
        }

        public void Update()
        {
            InvalidateVisual();
        }

        double Aspect
        {
            get { return Maths.Sane(model.Project.Screen.PixelWidth / (double)Math.Max(1, model.Project.Screen.PixelHeight), 0.3, 4, 16.0 / 9); }
        }

        protected override Size MeasureOverride(Size available)
        {
            const double highest = 190;
            double width = Math.Min(double.IsInfinity(available.Width) ? 260 : available.Width, highest * Aspect);
            return new Size(width, width / Aspect);
        }

        protected override void OnRender(DrawingContext d)
        {
            base.OnRender(d);
            Zoom zoom = model.SelectedZoom;
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            if (zoom == null || all.Width < 4) return;
            d.PushClip(new RectangleGeometry(all, Pad.Round, Pad.Round));
            BitmapSource picture = thumbnails.At((zoom.Start + zoom.End) / 2);
            if (picture != null) d.DrawImage(picture, all);

            // What is cut away is never seen; what the zoom shows lies inside of the rest.
            Area crop = Scene.CropOf(model.Project);
            Rect kept = new Rect(crop.Left * all.Width, crop.Top * all.Height, crop.Width * all.Width, crop.Height * all.Height);
            double s = Math.Max(1, zoom.Scale), w = kept.Width / s, h = kept.Height / s;
            Rect view = new Rect(Maths.Clamp(zoom.Focus.X * all.Width - w / 2, kept.Left, kept.Right - w), Maths.Clamp(zoom.Focus.Y * all.Height - h / 2, kept.Top, kept.Bottom - h), w, h);
            Pad.Darken(d, all, new RectangleGeometry(view, 3, 3));
            Pad.Mark(d, view, all);
            d.Pop();
        }

        void Take(Point p)
        {
            Zoom zoom = model.SelectedZoom;
            if (zoom == null || ActualWidth < 4) return;
            double x = Maths.Clamp(p.X / ActualWidth, 0, 1), y = Maths.Clamp(p.Y / ActualHeight, 0, 1);
            model.UpdateZoom(zoom.Id, z => z.Focus = ZoomFocus.At(x, y));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!CaptureMouse()) return;
            model.BeginDrag();
            Take(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) Take(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            model.EndDrag();
        }
    }

    /// <summary>
    /// The video in small with the camera where it is, and nine places to put it with one click. Each has a button of
    /// its own, so that the keyboard and those who listen find them, too.
    /// </summary>
    sealed class PlacePad : Grid
    {
        const double Highest = 180;

        readonly CameraPage page;
        readonly PlacePicture picture;
        readonly Button[] buttons = new Button[9];
        double ratio = 16.0 / 9;

        public PlacePad(CameraPage page, Glimpse own)
        {
            this.page = page;
            HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(picture = new PlacePicture(own));
            string[] names =
            {
                Text.Get("Sol Üst"), Text.Get("Üst"), Text.Get("Sağ Üst"), Text.Get("Sol"), Text.Get("Orta"), Text.Get("Sağ"), Text.Get("Sol Alt"), Text.Get("Alt"), Text.Get("Sağ Alt")
            };
            UniformGrid grid = Ui.OneStop(new UniformGrid { Columns = 3 });
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                Button b = buttons[i] = new Button { Style = Theme.Style("BareButton"), FocusVisualStyle = Theme.Style("RoundedFocus"), Cursor = Cursors.Hand, Content = new Border { Background = Brushes.Transparent } };
                Ui.Tip(b, names[i]);
                b.Click += delegate { page.Put(PlaceOf(index)); };
                b.MouseEnter += delegate { picture.Pointed = index; };
                b.MouseLeave += delegate { picture.Pointed = -1; };
                grid.Children.Add(b);
            }
            Children.Add(grid);
            page.WhenChanged(Update);
        }

        /// <summary>From the upper left to the lower right.</summary>
        public static Vec PlaceOf(int index)
        {
            return new Vec(index % 3 / 2.0, index / 3 / 2.0);
        }

        void Update()
        {
            int width, height;
            Scene.CanvasSize(page.Video, 1000, out width, out height);
            double now = width / (double)height;
            if (now != ratio)
            {
                ratio = now;
                InvalidateMeasure();
            }
            Vec place = Arrangement.PlaceOf(page.Edited);
            for (int i = 0; i < buttons.Length; i++)
            {
                Vec p = PlaceOf(i);
                bool isHere = Math.Abs(place.X - p.X) < 0.001 && Math.Abs(place.Y - p.Y) < 0.001;
                buttons[i].TabIndex = isHere ? 0 : int.MaxValue;
                AutomationProperties.SetItemStatus(buttons[i], isHere ? Text.Get("Seçili") : "");
            }
            picture.Show(page.Video, page.Edited);
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = Math.Min(double.IsInfinity(available.Width) ? 260 : available.Width, Highest * ratio);
            Size size = new Size(width, width / ratio);
            base.MeasureOverride(size);
            return size;
        }

        /// <summary>The video, darkened, with the camera in the viewfinder and a ring at every other place that it can be put.</summary>
        sealed class PlacePicture : SmallPicture
        {
            static readonly Pen Ring = Paint.Line(0xCCFFFFFF, 1.5);
            static readonly Brush Lit = Theme.Brush(0x80FFFFFF);

            readonly SmallPhoto photo;
            Project video;
            IPlacement placement;
            int pointed = -1;

            public PlacePicture(Glimpse own) : base(own, double.NaN)
            {
                photo = new SmallPhoto(InvalidateVisual);
                Swatches.WhenReady(InvalidateVisual);
            }

            /// <summary>Under the mouse; -1: none.</summary>
            public int Pointed
            {
                set
                {
                    pointed = value;
                    InvalidateVisual();
                }
            }

            public void Show(Project p, IPlacement like)
            {
                video = p;
                placement = like;
                photo.Open(p.Style.Background);
                InvalidateVisual();
            }

            protected override void Draw(DrawingContext d, Rect all)
            {
                if (video == null || placement.Kind != LayoutKind.Bubble) return;
                bool isWide = Arrangement.IsWide(video);
                d.DrawRectangle(Miniature.Behind(video.Style.Background, photo.Brush, Own), null, all);
                Miniature.Draw(d, video, Arrangement.Like(placement, LayoutKind.Screen, isWide), all, Own.Picture);
                Pad.Darken(d, all, null);

                double scale = all.Width / 2000;
                Rect here = CameraOf(placement, all, scale);
                CameraStyle c = video.CameraStyle;
                double corner = c.Shape == CameraShape.Circle ? here.Width / 2 : c.Shape == CameraShape.RoundedRect ? c.Roundness * here.Width : 0;
                Miniature.Bubble(d, video, here, corner, Math.Min(all.Width, all.Height));
                here.Inflate(5, 5);
                Pad.Mark(d, here, all);

                const double r = 6;
                here.Inflate(r, r);
                LayoutPart other = Arrangement.Like(placement, LayoutKind.Bubble, isWide);
                for (int i = 0; i < 9; i++)
                {
                    Arrangement.SetPlace(other, PlaceOf(i));
                    Rect there = CameraOf(other, all, scale);
                    Point center = new Point(there.X + there.Width / 2, there.Y + there.Height / 2);
                    // Half a ring beside the camera looks like a mistake; under the mouse one sees it nevertheless.
                    if (here.Contains(center) && i != pointed) continue;
                    d.DrawEllipse(i == pointed ? Lit : null, Ring, center, r, r);
                }
            }

            Rect CameraOf(IPlacement p, Rect all, double scale)
            {
                Area? camera = new Arrangement(video, p, all.Width / scale, all.Height / scale).Camera;
                if (!camera.HasValue) return new Rect(all.Width / 2, all.Height / 2, 0, 0);
                return new Rect(camera.Value.Left * scale, camera.Value.Top * scale, camera.Value.Width * scale, camera.Value.Height * scale);
            }
        }
    }
}
