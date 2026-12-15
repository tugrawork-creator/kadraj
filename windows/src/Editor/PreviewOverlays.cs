using System;
using System.Globalization;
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

    /// <summary>What is drawn over the preview, and takes the mouse there.</summary>
    abstract class PreviewOverlay : FrameworkElement
    {
        protected static readonly Brush Dim = Theme.Brush(0x6B000000);
        protected static readonly Pen WhiteLine = MakePen(0xF2FFFFFF, 1.5), ShadeLine = MakePen(0x66000000, 3.5), FaintLine = MakePen(0x40FFFFFF, 1, 4);

        protected readonly EditorModel Model;

        protected PreviewOverlay(EditorModel model)
        {
            Model = model;
            ClipToBounds = true;
        }

        protected CanvasMap Map { get { return new CanvasMap(Model.Shown, RenderSize, Model.ShownSource); } }

        protected static Pen MakePen(uint color, double width, double dash = 0)
        {
            Pen p = new Pen(Theme.Brush(color), width);
            if (dash > 0) p.DashStyle = new DashStyle(new[] { dash, dash }, 0);
            p.Freeze();
            return p;
        }

        /// <summary>Everything except a hole.</summary>
        protected void DrawAround(DrawingContext d, Rect hole, double radius)
        {
            GeometryGroup g = new GeometryGroup { FillRule = FillRule.EvenOdd };
            g.Children.Add(new RectangleGeometry(new Rect(RenderSize)));
            g.Children.Add(new RectangleGeometry(hole, radius, radius));
            d.DrawGeometry(Dim, null, g);
        }

        protected static void DrawLabel(DrawingContext d, string text, Point middle)
        {
            FormattedText t = Label(text);
            d.DrawRoundedRectangle(Theme.Brush(0xB3000000), null, new Rect(middle.X - t.Width / 2 - 7, middle.Y - 10, t.Width + 14, 20), 10, 10);
            d.DrawText(t, new Point(middle.X - t.Width / 2, middle.Y - t.Height / 2));
        }

        static FormattedText Label(string text)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11, Brushes.White, 1);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ Dragging

        protected virtual void DragBegins(Point p) { }
        protected virtual void DragMoves(Point p) { }
        protected virtual void DragEnds() { }
        protected virtual void Hovers(Point p) { }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (CaptureMouse()) DragBegins(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) DragMoves(e.GetPosition(this));
            else Hovers(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            DragEnds();
        }
    }

    /// <summary>The fixed point of the selected zoom and what will be seen of the canvas. A click or drag moves it.</summary>
    sealed class FocusOverlay : PreviewOverlay
    {
        static readonly Brush Dot = Theme.Accent;
        static readonly Pen Ring = MakePen(0xFFFFFFFF, 2), RingShade = MakePen(0x80000000, 4), Tick = MakePen(0xFFFFFFFF, 1.5);

        public FocusOverlay(EditorModel model) : base(model)
        {
            Cursor = Cursors.Cross;
        }

        protected override void OnRender(DrawingContext d)
        {
            Zoom zoom = Model.EditedFocus;
            if (zoom == null || ActualWidth < 2) return;
            CanvasMap map = Map;
            if (!map.HasScreen) return;
            Point focus = map.ToView(new Vec(zoom.Focus.X, zoom.Focus.Y));
            // The rule of the renderer: canvas / scale around the point, without leaving the canvas.
            Rect all = map.Stage;
            double s = Math.Max(1, zoom.Scale), w = all.Width / s, h = all.Height / s;
            Rect view = new Rect(Maths.Clamp(focus.X - w / 2, all.Left, all.Right - w), Maths.Clamp(focus.Y - h / 2, all.Top, all.Bottom - h), w, h);

            DrawAround(d, view, 4);
            d.DrawRectangle(null, FaintLine, map.Screen);
            d.DrawRoundedRectangle(null, ShadeLine, view, 4, 4);
            d.DrawRoundedRectangle(null, WhiteLine, view, 4, 4);
            DrawLabel(d, Format.Factor(Math.Round(zoom.Scale, 1)), new Point(Maths.Clamp(view.Left + 26, 26, Math.Max(26, ActualWidth - 26)), Maths.Clamp(view.Top + 16, 16, Math.Max(16, ActualHeight - 16))));
            d.DrawEllipse(null, RingShade, focus, 14, 14);
            d.DrawEllipse(null, Ring, focus, 14, 14);
            d.DrawEllipse(Dot, null, focus, 3.5, 3.5);
            for (int side = -1; side <= 1; side += 2)
            {
                d.DrawLine(Tick, new Point(focus.X + side * 14, focus.Y), new Point(focus.X + side * 26, focus.Y));
                d.DrawLine(Tick, new Point(focus.X, focus.Y + side * 14), new Point(focus.X, focus.Y + side * 26));
            }
        }

        protected override void DragBegins(Point p)
        {
            Model.BeginDrag();
            DragMoves(p);
        }

        protected override void DragMoves(Point p)
        {
            Zoom zoom = Model.EditedFocus;
            if (zoom == null) return;
            Vec at = Map.FromView(p).Clamp01();
            Model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = ZoomFocus.At(at.X, at.Y); });
        }

        protected override void DragEnds()
        {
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
        const double Reach = 9;
        static readonly Pen Frame = MakePen(0xFF2F86FF, 2), Absent = MakePen(0xB3FFFFFF, 1.5, 3), KnobLine = MakePen(0xFF2F86FF, 1.5);

        Grip grip;
        Area before;
        Vec start;

        public MaskOverlay(EditorModel model) : base(model) { }

        static Area Of(Mask m)
        {
            return new Area(m.X, m.Y, m.X + m.Width, m.Y + m.Height);
        }

        /// <summary>Only the mask and its knobs take the mouse.</summary>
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
            d.DrawRectangle(null, ShadeLine, r);
            d.DrawRectangle(null, isThere ? Frame : Absent, r);
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    if (x != 0 || y != 0)
                        d.DrawEllipse(Brushes.White, KnobLine, new Point(r.Left + r.Width * (x + 1) / 2, r.Top + r.Height * (y + 1) / 2), x != 0 && y != 0 ? 5 : 3.5, x != 0 && y != 0 ? 5 : 3.5);
        }

        protected override void Hovers(Point p)
        {
            Mask m = Model.EditedMask;
            if (m != null) Cursor = Grip.Find(Map.ToView(Of(m)), p, Reach).Cursor;
        }

        protected override void DragBegins(Point p)
        {
            Mask m = Model.EditedMask;
            if (m == null) return;
            before = Of(m);
            grip = Grip.Find(Map.ToView(before), p, Reach);
            start = Map.FromView(p);
            Model.BeginDrag();
        }

        protected override void DragMoves(Point p)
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

        protected override void DragEnds()
        {
            grip = new Grip();
            Model.EndDrag();
        }
    }

    /// <summary>The bubble of the camera can be put anywhere by dragging it.</summary>
    sealed class BubbleOverlay : PreviewOverlay
    {
        /// <summary>From this close it jumps to the edge or the middle.</summary>
        const double Reach = 9;
        static readonly Pen Guide = MakePen(0xFF2F86FF, 1.25, 4), GuideShade = MakePen(0x40000000, 3);

        Vec grip;
        Point origin;
        bool isHeld, isMoving;

        /// <summary>It was clicked and not moved.</summary>
        public event Action Clicked;

        public BubbleOverlay(EditorModel model) : base(model)
        {
            Cursor = Cursors.SizeAll;
            Ui.Tip(this, Text.Get("Kamerayı taşımak için sürükle"));
            MouseEnter += delegate { InvalidateVisual(); };
            MouseLeave += delegate { InvalidateVisual(); };
        }

        /// <summary>Only the bubble takes the mouse.</summary>
        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            CanvasMap map = Map;
            if (!map.Bubble.HasValue) return null;
            return new RectangleGeometry(map.Bubble.Value, map.BubbleRadius, map.BubbleRadius).FillContains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;
        }

        protected override void OnRender(DrawingContext d)
        {
            CanvasMap map = Map;
            if (!map.Bubble.HasValue || !isMoving && !IsMouseOver) return;
            Rect r = map.Bubble.Value;
            if (isMoving)
            {
                Vec place = Arrangement.PlaceOf(Model.EditedLayout);
                double x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
                foreach (Pen pen in new[] { GuideShade, Guide })
                {
                    if (place.X == 0.5) d.DrawLine(pen, new Point(x, 0), new Point(x, ActualHeight));
                    if (place.Y == 0.5) d.DrawLine(pen, new Point(0, y), new Point(ActualWidth, y));
                }
            }
            d.DrawRoundedRectangle(null, ShadeLine, r, map.BubbleRadius, map.BubbleRadius);
            d.DrawRoundedRectangle(null, WhiteLine, r, map.BubbleRadius, map.BubbleRadius);
        }

        protected override void DragBegins(Point p)
        {
            Press(p);
        }

        protected override void DragMoves(Point p)
        {
            Drag(p);
        }

        protected override void DragEnds()
        {
            Release();
        }

        /// <summary>These three are what dragging consists of, also for the automatic tests.</summary>
        public void Press(Point p)
        {
            Rect? r = Map.Bubble;
            isHeld = r.HasValue;
            if (!isHeld) return;
            origin = p;
            grip = new Vec(p.X - r.Value.Left - r.Value.Width / 2, p.Y - r.Value.Top - r.Value.Height / 2);
        }

        public void Drag(Point p)
        {
            if (!isHeld) return;
            if (!isMoving)
            {
                if (Math.Abs(p.X - origin.X) < 3 && Math.Abs(p.Y - origin.Y) < 3) return;
                isMoving = true;
                Model.SelectLayoutHere();
                Model.BeginDrag();
            }
            int width, height;
            Scene.CanvasSize(Model.Shown, 4000, out width, out height);
            double scale = Map.Scale;
            Vec middle = new Vec((p.X - grip.X) / scale, (p.Y - grip.Y) / scale);
            Model.ChangeLayout(Text.Get("Kamera konumu"), delegate(IPlacement at)
            {
                Arrangement.SetPlace(at, Arrangement.PlaceAt(at, Model.Project.CameraStyle.Margin, middle, width, height, Reach / scale));
            });
            InvalidateVisual();
        }

        public void Release()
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
        const double Reach = 12, Corner = 18;
        static readonly Pen Edge = MakePen(0xE6FFFFFF, 1), Handle = MakePen(0xFFFFFFFF, 4), HandleShade = MakePen(0x59000000, 6);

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
            DrawAround(d, r, 0);
            if (!grip.IsNone)
                for (int i = 1; i < 3; i++)
                {
                    d.DrawLine(FaintLine, new Point(r.Left + r.Width * i / 3, r.Top), new Point(r.Left + r.Width * i / 3, r.Bottom));
                    d.DrawLine(FaintLine, new Point(r.Left, r.Top + r.Height * i / 3), new Point(r.Right, r.Top + r.Height * i / 3));
                }
            d.DrawRectangle(null, Edge, r);
            Handles(d, HandleShade, r);
            Handles(d, Handle, r);
        }

        static void Handles(DrawingContext d, Pen pen, Rect r)
        {
            // Inside the frame, because it may reach to the edge of the preview.
            Rect i = r;
            if (i.Width > 8 && i.Height > 8) i.Inflate(-2, -2);
            double x = Math.Min(Corner, i.Width / 3), y = Math.Min(Corner, i.Height / 3);
            foreach (double left in new[] { i.Left, i.Right })
                foreach (double top in new[] { i.Top, i.Bottom })
                {
                    d.DrawLine(pen, new Point(left, top), new Point(left == i.Left ? left + x : left - x, top));
                    d.DrawLine(pen, new Point(left, top), new Point(left, top == i.Top ? top + y : top - y));
                }
            double cx = i.Left + i.Width / 2, cy = i.Top + i.Height / 2;
            d.DrawLine(pen, new Point(cx - x / 2, i.Top), new Point(cx + x / 2, i.Top));
            d.DrawLine(pen, new Point(cx - x / 2, i.Bottom), new Point(cx + x / 2, i.Bottom));
            d.DrawLine(pen, new Point(i.Left, cy - y / 2), new Point(i.Left, cy + y / 2));
            d.DrawLine(pen, new Point(i.Right, cy - y / 2), new Point(i.Right, cy + y / 2));
        }

        protected override void Hovers(Point p)
        {
            Cursor = Grip.Find(Map.ToView(area), p, Reach).Cursor;
        }

        protected override void DragBegins(Point p)
        {
            before = area;
            start = Map.FromView(p);
            grip = Grip.Find(Map.ToView(area), p, Reach);
        }

        protected override void DragMoves(Point p)
        {
            if (grip.IsNone) return;
            Vec now = Map.FromView(p);
            double dx = now.X - start.X, dy = now.Y - start.Y;
            Area = Ratio.HasValue ? grip.DragInShape(before, dx, dy, EditorModel.SmallestCrop, Ratio.Value) : grip.Drag(before, dx, dy, EditorModel.SmallestCrop, EditorModel.SmallestCrop);
        }

        protected override void DragEnds()
        {
            grip = new Grip();
            InvalidateVisual();
        }
    }
}
