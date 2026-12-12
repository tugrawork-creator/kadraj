using System;
using System.Collections.Generic;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>A rectangle. Origin TOP-LEFT; pixels of the canvas or fractions of the recording.</summary>
    struct Area
    {
        public double Left, Top, Right, Bottom;

        public Area(double left, double top, double right, double bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public double Width { get { return Right - Left; } }
        public double Height { get { return Bottom - Top; } }
        public double CenterX { get { return (Left + Right) / 2; } }
        public double CenterY { get { return (Top + Bottom) / 2; } }
        public bool IsEmpty { get { return !(Right > Left && Bottom > Top); } }
        public static readonly Area Unit = new Area(0, 0, 1, 1);

        public Area Inset(double d)
        {
            return new Area(Left + d, Top + d, Right - d, Bottom - d);
        }

        public Area Offset(double x, double y)
        {
            return new Area(Left + x, Top + y, Right + x, Bottom + y);
        }

        public Area Intersect(Area o)
        {
            return new Area(Math.Max(Left, o.Left), Math.Max(Top, o.Top), Math.Min(Right, o.Right), Math.Min(Bottom, o.Bottom));
        }

        /// <summary>Whole pixels that cover it.</summary>
        public Area Outward()
        {
            return new Area(Math.Floor(Left), Math.Floor(Top), Math.Ceiling(Right), Math.Ceiling(Bottom));
        }

        /// <summary>Where a point given in fractions of this area lies.</summary>
        public Vec Point(Vec fraction)
        {
            return new Vec(Left + fraction.X * Width, Top + fraction.Y * Height);
        }

        /// <summary>The opposite of Point.</summary>
        public Vec Fraction(Vec point)
        {
            return new Vec((point.X - Left) / Width, (point.Y - Top) / Height);
        }

        public bool Contains(double x, double y)
        {
            return x >= Left && x < Right && y >= Top && y < Bottom;
        }

        public Float4 ToFloat4()
        {
            return new Float4(Left, Top, Right, Bottom);
        }
    }

    /// <summary>Enlarges the whole canvas: p -> p * Scale + offset.</summary>
    struct ZoomTransform
    {
        public double Scale, X, Y;

        public static readonly ZoomTransform Identity = new ZoomTransform { Scale = 1 };

        public Vec Apply(Vec p)
        {
            return new Vec(p.X * Scale + X, p.Y * Scale + Y);
        }

        public Area Apply(Area a)
        {
            return new Area(a.Left * Scale + X, a.Top * Scale + Y, a.Right * Scale + X, a.Bottom * Scale + Y);
        }

        public Vec Undo(Vec p)
        {
            return new Vec((p.X - X) / Scale, (p.Y - Y) / Scale);
        }
    }

    /// <summary>
    /// Everything that decides how the frames of a project look at one canvas size, worked out once. Immutable, so that
    /// the preview can draw one scene while the editor prepares the next. The rules are those of
    /// Sources/Kadraj/Rendering/FrameRenderer.swift.
    /// </summary>
    sealed class Scene
    {
        public readonly Project Project;
        public readonly RecordingEvents Events;
        public readonly int Width, Height;
        /// <summary>Reference pixels -> pixels (short side of the canvas / 1080)</summary>
        public readonly double Unit;
        /// <summary>The shown part of the recording, in fractions of it.</summary>
        public readonly Area Crop;
        /// <summary>Where that part lies on the canvas while nothing is zoomed.</summary>
        public readonly Area Screen;
        /// <summary>The camera bubble; null = none</summary>
        public readonly Area? Camera;
        public readonly double CornerRadius, CursorHeight;
        public readonly bool HasCursor;
        public readonly CursorTimeline Cursor;
        public readonly ZoomTimeline Zoom;

        /// <param name="previous">An earlier scene of the same project: what did not change is taken from it.</param>
        public Scene(Project project, RecordingEvents events, int width, int height, Scene previous = null)
        {
            Project = project;
            Events = events;
            Width = width;
            Height = height;
            double shortSide = Math.Min(width, height);
            Unit = shortSide / 1080;
            Crop = CropOf(project);
            Screen = ScreenArea(project, width, height);
            Camera = CameraArea(project, width, height);
            CornerRadius = Math.Min(Maths.Sane(project.Style.CornerRadius, 0, 1000, 0) * Unit, Math.Min(Screen.Width, Screen.Height) / 2);

            double captureWidth = events.CaptureWidth > 0 && Maths.IsFinite(events.CaptureWidth) ? events.CaptureWidth
                : project.Screen.PixelWidth / Math.Max(project.Screen.Scale, 1);
            if (!(captureWidth > 0)) captureWidth = Math.Max(Screen.Width, 1);
            CursorHeight = 22 * Screen.Width / (captureWidth * Crop.Width) * Maths.Sane(project.CursorStyle.Size, 0.25, 8, 1.6);
            HasCursor = events.Cursor.Count > 0;

            bool sameEvents = previous != null && previous.Events == events && previous.Project.Duration == project.Duration && Json.Same(previous.Crop, Crop);
            Cursor = sameEvents && Json.Same(previous.Project.CursorStyle, project.CursorStyle) ? previous.Cursor
                : new CursorTimeline(Shown(events, Crop), project.CursorStyle, project.Duration);

            double extentX = Screen.Width >= 1 ? width / Screen.Width : 1, extentY = Screen.Height >= 1 ? height / Screen.Height : 1;
            bool sameZoom = previous != null && previous.Cursor == Cursor && Json.Same(previous.Project.Zooms, project.Zooms)
                && Json.Same(previous.Project.ZoomSettings, project.ZoomSettings)
                && previous.Width / previous.Screen.Width == extentX && previous.Height / previous.Screen.Height == extentY;
            Zoom = sameZoom ? previous.Zoom : new ZoomTimeline(Shown(project.Zooms, Crop), project.ZoomSettings, Cursor, project.Duration, extentX, extentY);
        }

        // ------------------------------------------------------------------ Layout

        public static double? Ratio(AspectRatio aspect)
        {
            switch (aspect)
            {
                case AspectRatio.Landscape16x9: return 16.0 / 9;
                case AspectRatio.Portrait9x16: return 9.0 / 16;
                case AspectRatio.Square: return 1;
                case AspectRatio.Standard4x3: return 4.0 / 3;
                case AspectRatio.Portrait4x5: return 4.0 / 5;
                default: return null;
            }
        }

        /// <summary>Canvas size whose long side has the given length (even numbers, as video needs them).</summary>
        public static void CanvasSize(Project project, double longSide, out int width, out int height)
        {
            double aspect = Ratio(project.Style.Aspect) ?? (project.Screen.PixelWidth > 0 ? ShownAspect(project, 16.0 / 9) : 16.0 / 9);
            width = Even(aspect >= 1 ? longSide : longSide * aspect);
            height = Even(aspect >= 1 ? longSide / aspect : longSide);
        }

        static int Even(double value)
        {
            return (int)Math.Max(2, Maths.Round(value / 2) * 2);
        }

        public static Area CropOf(Project project)
        {
            Crop c = project.Crop;
            if (c == null || !Maths.IsFinite(c.X + c.Y + c.Width + c.Height)) return Area.Unit;
            Area a = new Area(c.X, c.Y, c.X + c.Width, c.Y + c.Height).Intersect(Area.Unit);
            return a.Width < 0.01 || a.Height < 0.01 ? Area.Unit : a;
        }

        static double ShownAspect(Project project, double fallback)
        {
            Area crop = CropOf(project);
            double aspect = project.Screen.PixelWidth * crop.Width / (Math.Max(project.Screen.PixelHeight, 1) * crop.Height);
            return Maths.IsFinite(aspect) && aspect > 0 ? aspect : fallback;
        }

        /// <summary>Where the recording lies on a canvas of this size while nothing is zoomed.</summary>
        public static Area ScreenArea(Project project, double width, double height)
        {
            double padding = Maths.Sane(project.Style.Padding, 0, 0.45, 0.08) * Math.Min(width, height);
            double availableWidth = Math.Max(0, width - padding * 2), availableHeight = Math.Max(0, height - padding * 2);
            double aspect = ShownAspect(project, 16.0 / 10), w = availableWidth, h = w / aspect;
            if (h > availableHeight)
            {
                h = availableHeight;
                w = h * aspect;
            }
            w = Maths.Round(w);
            h = Maths.Round(h);
            // The Mac counts from the bottom: round there, so that the result is the same.
            double left = Maths.Round(width / 2 - w / 2), top = height - h - Maths.Round(height / 2 - h / 2);
            return new Area(left, top, left + w, top + h);
        }

        static Area? CameraArea(Project project, double width, double height)
        {
            CameraStyle c = project.CameraStyle;
            if (!project.HasCameraVideo || !c.Visible) return null;
            double shortSide = Math.Min(width, height);
            double side = Math.Max(2, Maths.Round(Maths.Sane(c.Size, 0.05, 0.9, 0.24) * shortSide));
            double margin = Maths.Round(Maths.Sane(c.Margin, 0, 0.3, 0.04) * shortSide);
            bool right = c.Corner == ScreenCorner.TopRight || c.Corner == ScreenCorner.BottomRight;
            bool bottom = c.Corner == ScreenCorner.BottomLeft || c.Corner == ScreenCorner.BottomRight;
            double x = right ? width - margin - side : margin, y = bottom ? height - margin - side : margin;
            return new Area(x, y, x + side, y + side);
        }

        public double CameraRadius
        {
            get
            {
                if (!Camera.HasValue) return 0;
                double side = Camera.Value.Width;
                switch (Project.CameraStyle.Shape)
                {
                    case CameraShape.Circle: return side / 2;
                    case CameraShape.RoundedRect: return Maths.Sane(Project.CameraStyle.Roundness, 0, 0.5, 0.22) * side;
                    default: return 0;
                }
            }
        }

        // ------------------------------------------------------------------ From the whole recording to its shown part

        static RecordingEvents Shown(RecordingEvents events, Area crop)
        {
            if (Json.Same(crop, Area.Unit)) return events;
            RecordingEvents e = new RecordingEvents();
            e.CaptureWidth = events.CaptureWidth * crop.Width;
            e.CaptureHeight = events.CaptureHeight * crop.Height;
            foreach (CursorSample s in events.Cursor)
            {
                Vec p = crop.Fraction(new Vec(s.X, s.Y));
                e.Cursor.Add(new CursorSample { T = s.T, X = p.X, Y = p.Y });
            }
            foreach (ClickEvent c in events.Clicks)
            {
                Vec p = crop.Fraction(new Vec(c.X, c.Y));
                e.Clicks.Add(new ClickEvent { T = c.T, X = p.X, Y = p.Y, Button = c.Button });
            }
            return e;
        }

        static List<Zoom> Shown(List<Zoom> zooms, Area crop)
        {
            if (Json.Same(crop, Area.Unit)) return zooms;
            List<Zoom> list = new List<Zoom>();
            foreach (Zoom z in zooms)
            {
                Zoom copy = Json.Copy(z);
                if (z.Focus.Manual)
                {
                    Vec p = crop.Fraction(new Vec(z.Focus.X, z.Focus.Y)).Clamp01();
                    copy.Focus = ZoomFocus.At(p.X, p.Y);
                }
                list.Add(copy);
            }
            return list;
        }

        // ------------------------------------------------------------------ Zoom

        /// <summary>The part of the canvas around the focus fills the whole canvas, without leaving it.</summary>
        public ZoomTransform TransformAt(double sourceTime)
        {
            ZoomState state = Zoom.StateAt(sourceTime);
            double s = Maths.Clamp(state.Scale, 1, 20);
            if (s <= 1.0001) return ZoomTransform.Identity;
            Vec focus = Screen.Point(state.Center);
            double w = Width / s, h = Height / s;
            ZoomTransform z = new ZoomTransform();
            z.Scale = s;
            z.X = -Maths.Clamp(focus.X - w / 2, 0, Width - w) * s;
            z.Y = -Maths.Clamp(focus.Y - h / 2, 0, Height - h) * s;
            return z;
        }
    }
}
