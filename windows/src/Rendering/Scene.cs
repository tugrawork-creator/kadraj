using System;
using System.Collections.Generic;
using Kadraj.Characters;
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

        public static Area Lerp(Area a, Area b, double u)
        {
            return new Area(a.Left + (b.Left - a.Left) * u, a.Top + (b.Top - a.Top) * u, a.Right + (b.Right - a.Right) * u, a.Bottom + (b.Bottom - a.Bottom) * u);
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

        /// <summary>The same as a project keeps it.</summary>
        public Crop ToCrop()
        {
            return new Crop { X = Left, Y = Top, Width = Width, Height = Height };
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
        /// <summary>The part of the camera's film that shows it, in fractions. If that film is the one of the screen, it is the face there.</summary>
        public readonly Area Face;
        /// <summary>Where that part lies on the canvas while nothing is zoomed and no camera beside it.</summary>
        public readonly Area Screen;
        public readonly LayoutTimeline Layouts;
        /// <summary>The camera is seen at some time.</summary>
        public readonly bool HasCamera;
        /// <summary>What the character does that is seen in its place. Null: there is none, or nobody knows yet what it does.</summary>
        public readonly CharacterMotion Motion;
        /// <summary>Height of the cursor for each pixel that the shown part is wide.</summary>
        public readonly double CursorScale;
        public readonly bool HasCursor;
        public readonly CursorTimeline Cursor;
        public readonly ZoomTimeline Zoom;
        /// <summary>Null if none are shown in the video.</summary>
        public readonly Subtitles Subtitles;
        readonly SpokenText spoken;
        /// <summary>The same zooms inside of a frame beside the camera; null if there is none.</summary>
        readonly ZoomTimeline inside;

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
            Face = FaceOf(project);
            Screen = ScreenArea(project, width, height);
            Layouts = new LayoutTimeline(project, width, height);
            HasCamera = Layouts.Any(a => a.Camera.HasValue);
            Motion = MotionOf(project, events);
            spoken = events.Spoken;
            if (project.Subtitles.Visible && spoken != null)
                Subtitles = previous != null && previous.Subtitles != null && previous.spoken == spoken && Subtitles.AreSame(previous.Project, project) ? previous.Subtitles
                    : new Subtitles(project, spoken);

            double captureWidth = events.CaptureWidth > 0 && Maths.IsFinite(events.CaptureWidth) ? events.CaptureWidth
                : project.Screen.PixelWidth / Math.Max(project.Screen.Scale, 1);
            if (!(captureWidth > 0)) captureWidth = Math.Max(Screen.Width, 1);
            CursorScale = 22 / (captureWidth * Crop.Width) * Maths.Sane(project.CursorStyle.Size, 0.25, 8, 1.6);
            HasCursor = events.Cursor.Count > 0;

            bool sameEvents = previous != null && previous.Events == events && previous.Project.Duration == project.Duration && Json.Same(previous.Crop, Crop);
            Cursor = sameEvents && Json.Same(previous.Project.CursorStyle, project.CursorStyle) ? previous.Cursor
                : new CursorTimeline(Shown(events, Crop), project.CursorStyle, project.Duration);

            double extentX = Screen.Width >= 1 ? width / Screen.Width : 1, extentY = Screen.Height >= 1 ? height / Screen.Height : 1;
            bool sameZooms = previous != null && previous.Cursor == Cursor && Json.Same(previous.Project.Zooms, project.Zooms)
                && Json.Same(previous.Project.ZoomSettings, project.ZoomSettings);
            Zoom = sameZooms && previous.Width / previous.Screen.Width == extentX && previous.Height / previous.Screen.Height == extentY ? previous.Zoom
                : new ZoomTimeline(Shown(project.Zooms, Crop), project.ZoomSettings, Cursor, project.Duration, extentX, extentY);
            if (!Layouts.Any(a => a.Kind == LayoutKind.Split)) return;
            inside = sameZooms && previous.inside != null ? previous.inside : new ZoomTimeline(Shown(project.Zooms, Crop), project.ZoomSettings, Cursor, project.Duration);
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
            double aspect = Aspect(project);
            width = Even(aspect >= 1 ? longSide : longSide * aspect);
            height = Even(aspect >= 1 ? longSide / aspect : longSide);
        }

        /// <summary>Width / height of the canvas, before it is made of whole pixels</summary>
        public static double Aspect(Project project)
        {
            return Ratio(project.Style.Aspect) ?? (project.Screen.PixelWidth > 0 ? ShownAspect(project, 16.0 / 9) : 16.0 / 9);
        }

        static int Even(double value)
        {
            return (int)Math.Max(2, Maths.Round(value / 2) * 2);
        }

        public static Area CropOf(Project project)
        {
            return AreaOf(project.Crop);
        }

        /// <summary>The part of its film that is the camera: all of it, or the face in a film that shows both.</summary>
        public static Area FaceOf(Project project)
        {
            return project.IsFaceInFilm ? AreaOf(project.Face) : Area.Unit;
        }

        /// <summary>Null also while nobody has listened to the voice yet.</summary>
        public static CharacterMotion MotionOf(Project project, RecordingEvents events)
        {
            return project.Character == null ? null : events.Motion;
        }

        /// <summary>Width / height of what the camera shows</summary>
        public static double CameraAspect(Project project)
        {
            if (project.Character != null) return CharacterAspect;
            Area face = FaceOf(project);
            double width = project.IsFaceInFilm ? project.Screen.PixelWidth * face.Width : project.Camera != null ? project.Camera.PixelWidth : 0;
            double height = project.IsFaceInFilm ? project.Screen.PixelHeight * face.Height : project.Camera != null ? project.Camera.PixelHeight : 0;
            return width > 0 && height > 0 ? width / height : 16.0 / 9;
        }

        /// <summary>A character fills any card, but this one it fills best.</summary>
        const double CharacterAspect = 1.25;

        public static Area AreaOf(Crop c)
        {
            if (c == null || !Maths.IsFinite(c.X + c.Y + c.Width + c.Height)) return Area.Unit;
            Area a = new Area(c.X, c.Y, c.X + c.Width, c.Y + c.Height).Intersect(Area.Unit);
            return a.Width < 0.01 || a.Height < 0.01 ? Area.Unit : a;
        }

        public static double ShownAspect(Project project, double fallback)
        {
            Area crop = CropOf(project);
            double aspect = project.Screen.PixelWidth * crop.Width / (Math.Max(project.Screen.PixelHeight, 1) * crop.Height);
            return Maths.IsFinite(aspect) && aspect > 0 ? aspect : fallback;
        }

        /// <summary>Where the recording lies on a canvas of this size while nothing is zoomed and no camera beside it.</summary>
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
            w = Arrangement.Filled(Maths.Round(w), width, padding);
            h = Arrangement.Filled(Maths.Round(h), height, padding);
            // The Mac counts from the bottom: round there, so that the result is the same.
            double left = Maths.Round(width / 2 - w / 2), top = height - h - Maths.Round(height / 2 - h / 2);
            return new Area(left, top, left + w, top + h);
        }

        /// <summary>The same for a moment of the video (SOURCE seconds), whatever its layout. Nothing is zoomed.</summary>
        public static Pose PoseAt(Project project, double width, double height, double time)
        {
            Arrangement before;
            double progress;
            ZoomState none = new ZoomState { Scale = 1 };
            Pose pose = Pose.Of(new LayoutTimeline(project, width, height).At(time, out before, out progress), ZoomTransform.Identity, none);
            return before == null ? pose : Pose.Between(Pose.Of(before, ZoomTransform.Identity, none), pose, progress);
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

        // ------------------------------------------------------------------ One moment

        /// <summary>Where everything lies at a moment (SOURCE seconds).</summary>
        public Pose PoseAt(double time)
        {
            Arrangement before;
            double progress;
            Pose pose = Still(Layouts.At(time, out before, out progress), time);
            return before == null ? pose : Pose.Between(Still(before, time), pose, progress);
        }

        Pose Still(Arrangement a, double time)
        {
            return a.Kind == LayoutKind.Split ? Pose.Of(a, ZoomTransform.Identity, inside.StateAt(time)) : Pose.Of(a, TransformAt(time), new ZoomState());
        }

        /// <summary>The part of the canvas around the focus fills the whole canvas, without leaving it.</summary>
        ZoomTransform TransformAt(double sourceTime)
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
