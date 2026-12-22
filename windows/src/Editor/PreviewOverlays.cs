using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>From fractions of the whole recording to points of the preview, and back. Nothing is zoomed.</summary>
    struct CanvasMap
    {
        readonly Area screen, crop;
        /// <summary>What the canvas would have to be multiplied with</summary>
        public readonly double Scale;
        /// <summary>The recording can be seen.</summary>
        public readonly bool HasScreen;
        /// <summary>What a zoom fills: the frame beside the camera, or the whole canvas.</summary>
        public readonly Rect Stage;
        /// <summary>The camera as a bubble, if there is one and it lies still.</summary>
        public readonly Rect? Bubble;
        public readonly double BubbleRadius;

        /// <param name="time">SOURCE seconds</param>
        public CanvasMap(Project shown, Size size, double time)
        {
            // Worked out on a large canvas, because the parts of a frame lie on whole pixels.
            int width, height;
            Scene.CanvasSize(shown, 4000, out width, out height);
            Pose pose = Scene.PoseAt(shown, width, height, time);
            double x = size.Width / width, y = size.Height / height;
            Func<Area, Area> scaled = a => new Area(a.Left * x, a.Top * y, a.Right * x, a.Bottom * y);
            Scale = x;
            HasScreen = pose.HasScreen;
            screen = scaled(pose.HasScreen ? pose.Frame : Scene.ScreenArea(shown, width, height));
            Stage = pose.HasScreen && pose.Cut > 0.5 ? ToRect(screen) : new Rect(size);
            bool isBubble = pose.Still != null && pose.Still.Kind == LayoutKind.Bubble;
            Bubble = isBubble ? ToRect(scaled(pose.Camera)) : (Rect?)null;
            BubbleRadius = isBubble ? pose.CameraRadius * x : 0;
            crop = Scene.CropOf(shown);
        }

        public Rect Screen { get { return ToRect(screen); } }

        public Point ToView(Vec fraction)
        {
            Vec p = screen.Point(crop.Fraction(fraction));
            return new Point(p.X, p.Y);
        }

        public Vec FromView(Point p)
        {
            return crop.Point(screen.Fraction(new Vec(p.X, p.Y)));
        }

        public Rect ToView(Area fractions)
        {
            return new Rect(ToView(new Vec(fractions.Left, fractions.Top)), ToView(new Vec(fractions.Right, fractions.Bottom)));
        }

        public static Rect ToRect(Area a)
        {
            return new Rect(a.Left, a.Top, Math.Max(0, a.Width), Math.Max(0, a.Height));
        }
    }

    /// <summary>What is drawn over the preview, and takes the mouse there. All of it speaks the language of a viewfinder, see Finder.</summary>
    abstract class PreviewOverlay : FrameworkElement
    {
        /// <summary>How close the mouse has to be to take hold of an edge or a corner.</summary>
        protected const double Reach = 12;

        protected readonly EditorModel Model;

        protected PreviewOverlay(EditorModel model)
        {
            Model = model;
            ClipToBounds = true;
        }

        protected CanvasMap Map { get { return new CanvasMap(Model.Shown, RenderSize, Model.ShownSource); } }

        /// <summary>Pixels per point of the display</summary>
        protected double Density { get { return VisualTreeHelper.GetDpi(this).PixelsPerDip; } }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ Dragging

        /// <summary>These three are what dragging consists of, also for the automatic tests.</summary>
        public abstract void Press(Point p);
        public abstract void Drag(Point p);
        public abstract void Release();

        protected virtual void Hovers(Point p) { }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (CaptureMouse()) Press(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) Drag(e.GetPosition(this));
            else Hovers(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            Release();
        }
    }

    /// <summary>
    /// The fixed point of the selected zoom and what will be seen of the canvas. A click or drag moves the point; pulling
    /// a corner makes the zoom stronger or weaker.
    /// </summary>
    sealed class FocusOverlay : PreviewOverlay
    {
        const double Ring = 13;

        /// <summary>The corner that is held; none = the point.</summary>
        Grip corner;
        /// <summary>From the mouse to that corner: it does not jump when it is taken hold of.</summary>
        Vector beside;

        public FocusOverlay(EditorModel model) : base(model)
        {
            Cursor = Cursors.Cross;
        }

        /// <summary>Also where nothing is drawn, inside the frame.</summary>
        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            return new PointHitTestResult(this, p.HitPoint);
        }

        /// <summary>What the zoom shows, in a preview of that size. Null: there is nothing to choose.</summary>
        public Rect? FrameIn(Size size)
        {
            Zoom zoom = Model.EditedFocus;
            if (zoom == null) return null;
            CanvasMap map = new CanvasMap(Model.Shown, size, Model.ShownSource);
            return map.HasScreen ? ViewOf(zoom, map, zoom.Scale) : (Rect?)null;
        }

        /// <summary>The rule of the renderer: canvas / scale around the point, without leaving the canvas.</summary>
        static Rect ViewOf(Zoom zoom, CanvasMap map, double scale)
        {
            Point focus = map.ToView(new Vec(zoom.Focus.X, zoom.Focus.Y));
            Rect all = map.Stage;
            double s = Math.Max(1, scale), w = all.Width / s, h = all.Height / s;
            return new Rect(Maths.Clamp(focus.X - w / 2, all.Left, all.Right - w), Maths.Clamp(focus.Y - h / 2, all.Top, all.Bottom - h), w, h);
        }

        protected override void OnRender(DrawingContext d)
        {
            Zoom zoom = Model.EditedFocus;
            if (zoom == null || ActualWidth < 2) return;
            CanvasMap map = Map;
            if (!map.HasScreen) return;
            Point focus = map.ToView(new Vec(zoom.Focus.X, zoom.Focus.Y));
            Rect view = ViewOf(zoom, map, zoom.Scale), line = view;
            // At the edge of the picture only half of the corners would be seen.
            line.Intersect(new Rect(3.5, 3.5, Math.Max(1, ActualWidth - 7), Math.Max(1, ActualHeight - 7)));

            Finder.DrawAround(d, new Rect(RenderSize), view, 4);
            d.DrawRoundedRectangle(null, Finder.ThinShade, line, 4, 4);
            d.DrawRoundedRectangle(null, Finder.ThinLine, line, 4, 4);
            Finder.DrawCorners(d, line, 20, false);
            foreach (Pen pen in new[] { Finder.InkLine, Finder.WhiteLine })
            {
                d.DrawEllipse(null, pen, focus, Ring, Ring);
                for (int side = -1; side <= 1; side += 2)
                {
                    d.DrawLine(pen, new Point(focus.X + side * Ring, focus.Y), new Point(focus.X + side * (Ring + 9), focus.Y));
                    d.DrawLine(pen, new Point(focus.X, focus.Y + side * Ring), new Point(focus.X, focus.Y + side * (Ring + 9)));
                }
            }
            d.DrawEllipse(Theme.Ink, null, focus, 5.5, 5.5);
            d.DrawEllipse(Theme.Knob, null, focus, 4, 4);
            string factor = Format.Factor(zoom.Scale);
            if (view.Width < 180 || view.Height < 130) Finder.DrawBeside(d, RenderSize, factor, view, Density);
            // In the corner, or in the next one if the point is there.
            else if (focus.X > view.Left + 110 || focus.Y > view.Top + 80) Finder.DrawLabel(d, RenderSize, factor, new Point(view.Left + 16, view.Top + 30), 0, Density);
            else Finder.DrawLabel(d, RenderSize, factor, new Point(view.Right - 16, view.Top + 30), 1, Density);
        }

        Grip CornerAt(Point p)
        {
            Rect? view = FrameIn(RenderSize);
            return view.HasValue ? Grip.FindCorner(view.Value, p, Reach) : new Grip();
        }

        protected override void Hovers(Point p)
        {
            Cursor = CornerAt(p).Cursor ?? Cursors.Cross;
        }

        public override void Press(Point p)
        {
            corner = CornerAt(p);
            Model.BeginDrag();
            if (corner.IsNone) Drag(p);
            else
            {
                Rect view = FrameIn(RenderSize).Value;
                beside = new Point(corner.X < 0 ? view.Left : view.Right, corner.Y < 0 ? view.Top : view.Bottom) - p;
            }
        }

        public override void Drag(Point p)
        {
            Zoom zoom = Model.EditedFocus;
            if (zoom == null) return;
            CanvasMap map = Map;
            if (corner.IsNone)
            {
                Vec at = map.FromView(p).Clamp01();
                Model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = ZoomFocus.At(at.X, at.Y); });
                return;
            }
            double scale = Math.Round(ScaleFor(zoom, map, p + beside) * 20) / 20;
            if (scale != zoom.Scale) Model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Scale = scale; });
        }

        /// <summary>
        /// The scale with which the held corner lies under the mouse. The view grows around the point, but stops at the edge
        /// of the canvas and then grows to the other side only: so the scale is looked for, not worked out.
        /// </summary>
        double ScaleFor(Zoom zoom, CanvasMap map, Point p)
        {
            double weak = EditorModel.SmallestScale, strong = EditorModel.LargestScale;
            for (int i = 0; i < 24; i++)
            {
                double s = (weak + strong) / 2;
                Rect view = ViewOf(zoom, map, s);
                double x = corner.X * (p.X - (corner.X < 0 ? view.Left : view.Right)), y = corner.Y * (p.Y - (corner.Y < 0 ? view.Top : view.Bottom));
                // Both directions count for half, as with a frame that keeps its shape.
                if (x * map.Stage.Height + y * map.Stage.Width > 0) strong = s;
                else weak = s;
            }
            return (weak + strong) / 2;
        }

        public override void Release()
        {
            corner = new Grip();
            Model.EndDrag();
        }
    }

    /// <summary>Which part of a rectangle the mouse holds: -1 = left or upper side, 1 = right or lower side.</summary>
    struct Grip
    {
        public int X, Y;
        public bool IsBody;

        public bool IsNone { get { return X == 0 && Y == 0 && !IsBody; } }

        public static Grip Find(Rect r, Point p, double reach)
        {
            Grip g = new Grip();
            Rect wide = r;
            wide.Inflate(reach, reach);
            if (!wide.Contains(p)) return g;
            // Small rectangles keep a middle to take hold of.
            double x = Math.Min(reach, r.Width / 4), y = Math.Min(reach, r.Height / 4);
            g.X = p.X < r.Left + x ? -1 : p.X > r.Right - x ? 1 : 0;
            g.Y = p.Y < r.Top + y ? -1 : p.Y > r.Bottom - y ? 1 : 0;
            g.IsBody = g.X == 0 && g.Y == 0;
            return g;
        }

        /// <summary>One of the four corners, or nothing.</summary>
        public static Grip FindCorner(Rect r, Point p, double reach)
        {
            Grip g = Find(r, p, reach);
            return g.X != 0 && g.Y != 0 ? g : new Grip();
        }

        public Cursor Cursor
        {
            get
            {
                if (IsBody) return Cursors.SizeAll;
                if (X != 0 && Y != 0) return X == Y ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return X != 0 ? Cursors.SizeWE : Y != 0 ? Cursors.SizeNS : null;
            }
        }

        /// <summary>The rectangle (fractions) after moving the mouse by that much.</summary>
        public Area Drag(Area from, double dx, double dy, double smallestWidth, double smallestHeight)
        {
            if (IsBody) return from.Offset(Maths.Clamp(dx, -from.Left, 1 - from.Right), Maths.Clamp(dy, -from.Top, 1 - from.Bottom));
            Area a = from;
            if (X < 0) a.Left = Maths.Clamp(from.Left + dx, 0, Math.Max(0, from.Right - smallestWidth));
            if (X > 0) a.Right = Maths.Clamp(from.Right + dx, Math.Min(1, from.Left + smallestWidth), 1);
            if (Y < 0) a.Top = Maths.Clamp(from.Top + dy, 0, Math.Max(0, from.Bottom - smallestHeight));
            if (Y > 0) a.Bottom = Maths.Clamp(from.Bottom + dy, Math.Min(1, from.Top + smallestHeight), 1);
            return a;
        }

        /// <summary>The same for a rectangle that keeps its shape.</summary>
        /// <param name="ratio">Width / height, both of them fractions</param>
        public Area DragInShape(Area from, double dx, double dy, double smallest, double ratio)
        {
            if (IsBody) return Drag(from, dx, dy, smallest, smallest);
            // As large as the pulled edge wants it. A corner moves along the diagonal, so both directions count for half.
            double wide = from.Width + X * dx, high = (from.Height + Y * dy) * ratio, width = X == 0 ? high : Y == 0 ? wide : (wide + high) / 2;
            // The opposite edge stays where it is. Without one it grows to both sides.
            double across = X < 0 ? from.Right : X > 0 ? 1 - from.Left : 1, down = Y < 0 ? from.Bottom : Y > 0 ? 1 - from.Top : 1;
            double most = Math.Min(across, down * ratio);
            width = Maths.Clamp(width, Math.Min(most, smallest * Math.Max(1, ratio)), most);
            double height = width / ratio;
            double left = X < 0 ? from.Right - width : X > 0 ? from.Left : Maths.Clamp(from.CenterX - width / 2, 0, 1 - width);
            double top = Y < 0 ? from.Bottom - height : Y > 0 ? from.Top : Maths.Clamp(from.CenterY - height / 2, 0, 1 - height);
            return new Area(left, top, left + width, top + height);
        }
    }

    /// <summary>The selected mask: can be moved and resized where it lies.</summary>
    sealed class MaskOverlay : PreviewOverlay
    {
        Grip grip;
        Area before;
        Vec start;

        public MaskOverlay(EditorModel model) : base(model) { }

        static Area Of(Mask m)
        {
            return new Area(m.X, m.Y, m.X + m.Width, m.Y + m.Height);
        }

        /// <summary>Only the mask and its corners take the mouse.</summary>
        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            Mask m = Model.EditedMask;
            CanvasMap map = Map;
            return m != null && map.HasScreen && !Grip.Find(map.ToView(Of(m)), p.HitPoint, Reach).IsNone ? new PointHitTestResult(this, p.HitPoint) : null;
        }

        protected override void OnRender(DrawingContext d)
        {
            Mask m = Model.EditedMask;
            CanvasMap map = Map;
            if (m == null || ActualWidth < 2 || !map.HasScreen) return;
            Rect r = map.ToView(Of(m));
            double source = Model.ShownSource;
            bool isThere = source >= m.Start && source < m.End;
            d.DrawRoundedRectangle(null, Finder.ThinShade, r, 4, 4);
            // At other times of the video nothing is hidden here, only the place is shown.
            d.DrawRoundedRectangle(null, isThere ? Finder.ThinLine : Finder.Dashes, r, 4, 4);
            Finder.DrawCorners(d, r, 16, true);
        }

        protected override void Hovers(Point p)
        {
            Mask m = Model.EditedMask;
            if (m != null) Cursor = Grip.Find(Map.ToView(Of(m)), p, Reach).Cursor;
        }

        public override void Press(Point p)
        {
            Mask m = Model.EditedMask;
            if (m == null) return;
            before = Of(m);
            grip = Grip.Find(Map.ToView(before), p, Reach);
            start = Map.FromView(p);
            Model.BeginDrag();
        }

        public override void Drag(Point p)
        {
            Mask m = Model.EditedMask;
            if (m == null || grip.IsNone) return;
            Vec now = Map.FromView(p);
            Area a = grip.Drag(before, now.X - start.X, now.Y - start.Y, 0.015, 0.015);
            Model.UpdateMask(m.Id, delegate(Mask mask)
            {
                mask.X = a.Left;
                mask.Y = a.Top;
                mask.Width = a.Width;
                mask.Height = a.Height;
            });
        }

        public override void Release()
        {
            grip = new Grip();
            Model.EndDrag();
        }
    }

    /// <summary>What the shield or the finder has covered in the picture that is shown. A click chooses one of these places.</summary>
    sealed class HiddenOverlay : PreviewOverlay
    {
        Guid over;

        public HiddenOverlay(EditorModel model) : base(model)
        {
            Cursor = Cursors.Hand;
        }

        /// <summary>The smallest one there: a large one may lie around it.</summary>
        Mask At(Point p)
        {
            MaskOrigin? origin = Model.EditedGroup;
            CanvasMap map = Map;
            if (!origin.HasValue || !map.HasScreen) return null;
            Mask found = null;
            foreach (Mask m in Model.HiddenNow(origin.Value))
                if (RectOf(map, m).Contains(p) && (found == null || m.Width * m.Height < found.Width * found.Height)) found = m;
            return found;
        }

        static Rect RectOf(CanvasMap map, Mask m)
        {
            return map.ToView(new Area(m.X, m.Y, m.X + m.Width, m.Y + m.Height));
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            return At(p.HitPoint) != null ? new PointHitTestResult(this, p.HitPoint) : null;
        }

        protected override void OnRender(DrawingContext d)
        {
            MaskOrigin? origin = Model.EditedGroup;
            CanvasMap map = Map;
            if (!origin.HasValue || ActualWidth < 2 || !map.HasScreen) return;
            Mask chosen = Model.SelectedMask;
            foreach (Mask m in Model.HiddenNow(origin.Value))
            {
                if (m == chosen) continue;
                Rect r = RectOf(map, m);
                d.DrawRoundedRectangle(null, m.Id == over ? Finder.InkLine : Finder.ThinShade, r, 4, 4);
                d.DrawRoundedRectangle(null, m.Id == over ? Finder.WhiteLine : Finder.ThinLine, r, 4, 4);
            }
        }

        protected override void Hovers(Point p)
        {
            Mask m = At(p);
            Guid now = m == null ? Guid.Empty : m.Id;
            if (now == over) return;
            over = now;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            over = Guid.Empty;
            InvalidateVisual();
        }

        public override void Press(Point p)
        {
            Mask m = At(p);
            if (m != null) Model.SelectMask(m.Id);
        }

        public override void Drag(Point p) { }
        public override void Release() { }
    }

    /// <summary>
    /// The bubble of the camera can be put anywhere by dragging it, and pulling a corner makes it larger or smaller. The
    /// corners are there as soon as the mouse comes to the picture: nobody has to find out that they exist.
    /// </summary>
    sealed class BubbleOverlay : PreviewOverlay
    {
        /// <summary>From this close it jumps to the edge or the middle.</summary>
        const double Jump = 9;
        /// <summary>Fractions of the short side of the video, as in the panel.</summary>
        const double Smallest = 0.1, Largest = 0.6;

        /// <summary>The corner that is held; none = the whole bubble.</summary>
        Grip corner;
        Vec grip, place;
        Point origin;
        Rect before;
        bool isHeld, isMoving, isOffered;

        /// <summary>It was clicked and not moved.</summary>
        public event Action Clicked;

        public BubbleOverlay(EditorModel model) : base(model)
        {
            Cursor = Cursors.SizeAll;
            Ui.Tip(this, Text.Get("Taşımak için sürükle, boyutu için köşesinden çek"));
            MouseEnter += delegate { InvalidateVisual(); };
            MouseLeave += delegate { InvalidateVisual(); };
        }

        /// <summary>The mouse is over the picture.</summary>
        public bool IsOffered
        {
            get { return isOffered; }
            set
            {
                isOffered = value;
                InvalidateVisual();
            }
        }

        /// <summary>Only the bubble and its corners take the mouse.</summary>
        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            CanvasMap map = Map;
            if (!map.Bubble.HasValue) return null;
            bool isHit = !Grip.FindCorner(map.Bubble.Value, p.HitPoint, Reach).IsNone || new RectangleGeometry(map.Bubble.Value, map.BubbleRadius, map.BubbleRadius).FillContains(p.HitPoint);
            return isHit ? new PointHitTestResult(this, p.HitPoint) : null;
        }

        protected override void OnRender(DrawingContext d)
        {
            CanvasMap map = Map;
            if (!map.Bubble.HasValue || !isMoving && !isOffered && !IsMouseOver) return;
            Rect r = map.Bubble.Value, around = r;
            if (isMoving && corner.IsNone)
            {
                Vec at = Arrangement.PlaceOf(Model.EditedLayout);
                double x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
                foreach (Pen pen in new[] { Finder.ThinShade, Finder.Dashes })
                {
                    if (at.X == 0.5) d.DrawLine(pen, new Point(x, 0), new Point(x, ActualHeight));
                    if (at.Y == 0.5) d.DrawLine(pen, new Point(0, y), new Point(ActualWidth, y));
                }
            }
            if (isMoving || IsMouseOver)
            {
                d.DrawRoundedRectangle(null, Finder.InkLine, r, map.BubbleRadius, map.BubbleRadius);
                d.DrawRoundedRectangle(null, Finder.WhiteLine, r, map.BubbleRadius, map.BubbleRadius);
            }
            // A little outside, like a viewfinder that has found a face, but never beyond the picture.
            around.Inflate(4, 4);
            around.Intersect(new Rect(3.5, 3.5, Math.Max(1, ActualWidth - 7), Math.Max(1, ActualHeight - 7)));
            Finder.DrawCorners(d, around, 16, false);
        }

        protected override void Hovers(Point p)
        {
            Rect? r = Map.Bubble;
            Cursor = (r.HasValue ? Grip.FindCorner(r.Value, p, Reach) : new Grip()).Cursor ?? Cursors.SizeAll;
        }

        public override void Press(Point p)
        {
            Rect? r = Map.Bubble;
            isHeld = r.HasValue;
            if (!isHeld) return;
            origin = p;
            before = r.Value;
            corner = Grip.FindCorner(before, p, Reach);
            grip = new Vec(p.X - before.Left - before.Width / 2, p.Y - before.Top - before.Height / 2);
        }

        public override void Drag(Point p)
        {
            if (!isHeld) return;
            if (!isMoving)
            {
                if (Math.Abs(p.X - origin.X) < 3 && Math.Abs(p.Y - origin.Y) < 3) return;
                isMoving = true;
                Model.SelectLayoutHere();
                place = Arrangement.PlaceOf(Model.EditedLayout);
                Model.BeginDrag();
            }
            int width, height;
            Scene.CanvasSize(Model.Shown, 4000, out width, out height);
            if (corner.IsNone) Move(p, width, height);
            else Resize(p, width, height);
            InvalidateVisual();
        }

        void Move(Point p, int width, int height)
        {
            double scale = Map.Scale;
            Vec middle = new Vec((p.X - grip.X) / scale, (p.Y - grip.Y) / scale);
            Model.ChangeLayout(Text.Get("Kamera konumu"), delegate(IPlacement at)
            {
                Arrangement.SetPlace(at, Arrangement.PlaceAt(Model.Project, at, middle, width, height, Jump / scale));
            });
        }

        /// <summary>
        /// The held corner goes with the mouse. A bubble at an edge or in the middle stays there; otherwise it is the
        /// opposite corner that does not move.
        /// </summary>
        void Resize(Point p, int width, int height)
        {
            double scale = Map.Scale, shortSide = Math.Min(width, height) * scale;
            // Around its middle it grows to both sides. Both directions count for half, as with a frame that keeps its shape.
            double x = corner.X * (p.X - origin.X) * (place.X == 0.5 ? 2 : 1), y = corner.Y * (p.Y - origin.Y) * (place.Y == 0.5 ? 2 : 1);
            double size = Maths.Clamp(Math.Round((before.Width + (x + y) / 2) / shortSide * 200) / 200, Smallest, Largest), half = size * shortSide / 2;
            Vec middle = new Vec((corner.X < 0 ? before.Right - half : before.Left + half) / scale, (corner.Y < 0 ? before.Bottom - half : before.Top + half) / scale);
            Model.ChangeLayout(Text.Get("Kamera boyutu"), delegate(IPlacement at)
            {
                at.Size = size;
                Vec there = Arrangement.PlaceAt(Model.Project, at, middle, width, height, 0);
                Arrangement.SetPlace(at, new Vec(IsStuck(place.X) ? place.X : there.X, IsStuck(place.Y) ? place.Y : there.Y));
            });
        }

        static bool IsStuck(double place)
        {
            return place == 0 || place == 0.5 || place == 1;
        }

        public override void Release()
        {
            bool wasClicked = isHeld && !isMoving;
            if (isMoving) Model.EndDrag();
            isHeld = isMoving = false;
            InvalidateVisual();
            if (wasClicked && Clicked != null) Clicked();
        }

        /// <summary>For the automatic tests.</summary>
        public Rect? Bubble { get { return Map.Bubble; } }
    }

    /// <summary>Chooses the part of the recording that is kept. Nothing is changed before Apply.</summary>
    sealed class CropOverlay : PreviewOverlay
    {
        Area area = Area.Unit, before;
        Grip grip;
        Vec start;

        /// <summary>The user moved the frame.</summary>
        public event Action Changed;

        public CropOverlay(EditorModel model) : base(model) { }

        /// <summary>Width / height that the frame keeps, both of them fractions. Null: any shape.</summary>
        public double? Ratio { get; set; }

        public Area Area
        {
            get { return area; }
            set
            {
                area = value;
                InvalidateVisual();
                if (Changed != null) Changed();
            }
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            return new PointHitTestResult(this, p.HitPoint);
        }

        protected override void OnRender(DrawingContext d)
        {
            if (!Model.IsCropping || ActualWidth < 2) return;
            Rect r = Map.ToView(area);
            Finder.DrawCrop(d, new Rect(RenderSize), r, !grip.IsNone);
            if (!Model.IsChoosingFace) Finder.DrawSize(d, RenderSize, area.Width * Model.Project.Screen.PixelWidth, area.Height * Model.Project.Screen.PixelHeight, r, Density);
        }

        protected override void Hovers(Point p)
        {
            Cursor = Grip.Find(Map.ToView(area), p, Reach).Cursor;
        }

        public override void Press(Point p)
        {
            before = area;
            start = Map.FromView(p);
            grip = Grip.Find(Map.ToView(area), p, Reach);
        }

        public override void Drag(Point p)
        {
            if (grip.IsNone) return;
            Vec now = Map.FromView(p);
            double dx = now.X - start.X, dy = now.Y - start.Y;
            Area = Ratio.HasValue ? grip.DragInShape(before, dx, dy, EditorModel.SmallestCrop, Ratio.Value) : grip.Drag(before, dx, dy, EditorModel.SmallestCrop, EditorModel.SmallestCrop);
        }

        public override void Release()
        {
            grip = new Grip();
            InvalidateVisual();
        }

        /// <summary>What is kept, in a preview of that size.</summary>
        public Rect FrameIn(Size size)
        {
            return new CanvasMap(Model.Shown, size, Model.ShownSource).ToView(area);
        }
    }
}
