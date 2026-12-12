using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    enum Edge { None, Start, End }

    /// <summary>
    /// The ruler and the tracks for clips, zooms and masks: what can be done with the mouse there. Horizontal positions
    /// are output seconds times <see cref="Scale"/>, minus <see cref="Offset"/> (how far it is scrolled). How it looks is
    /// in TracksDrawing.cs.
    /// </summary>
    sealed partial class Tracks : FrameworkElement
    {
        public const double Leading = 16, Trailing = 48;
        const double Ruler = 26, ClipTop = 32, ClipHeight = 70, ZoomTop = 110, ZoomHeight = 36, MaskTop = 152, MaskHeight = 28;
        const double Handle = 9, Threshold = 3, Snapping = 7;

        readonly EditorModel model;
        readonly Thumbnails thumbnails;
        readonly DispatcherTimer scrolling = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        double offset, scale = 80;
        List<Bar> bars;

        /// <summary>The view was moved from inside, by dragging beyond its edge.</summary>
        public event Action Scrolled;

        sealed class Bar
        {
            public Part Part;
            public Rect Rect;
            public Clip Clip;
            public Zoom Zoom;
            public Mask Mask;
        }

        public Tracks(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            this.thumbnails = thumbnails;
            ClipToBounds = true;
            thumbnails.Added += InvalidateVisual;
            model.Changed += Refresh;
            model.StateChanged += Refresh;
            scrolling.Tick += delegate { ScrollWhileDragging(); };
            ToolTipService.SetInitialShowDelay(this, 700);
        }

        public bool HasMasks { get { return model.Project.Masks.Count > 0; } }

        /// <summary>With room for the masks, if there are any.</summary>
        public double FullHeight { get { return HasMasks ? MaskTop + MaskHeight : ZoomTop + ZoomHeight; } }

        /// <summary>The middle of a track.</summary>
        public static double MiddleOf(PartKind kind)
        {
            return kind == PartKind.Clip ? ClipTop + ClipHeight / 2 : kind == PartKind.Zoom ? ZoomTop + ZoomHeight / 2 : MaskTop + MaskHeight / 2;
        }

        void Refresh()
        {
            bars = null;
            if (grab == Grab.None) Hover(hoverPoint);
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ Scale and place

        /// <summary>Points per second of the edited video</summary>
        public double Scale
        {
            get { return scale; }
            set
            {
                scale = value;
                Refresh();
            }
        }

        public double Offset
        {
            get { return offset; }
            set
            {
                value = Math.Round(Math.Max(0, Math.Min(value, FullWidth - ActualWidth)));
                if (value == offset) return;
                offset = value;
                Refresh();
            }
        }

        public double FullWidth { get { return Leading + model.Duration * scale + Trailing; } }

        public double X(double time)
        {
            return Leading + time * scale - offset;
        }

        public double TimeAt(double x)
        {
            return Maths.Clamp((x + offset - Leading) / scale, 0, model.Duration);
        }

        List<Bar> Bars()
        {
            if (bars != null) return bars;
            bars = new List<Bar>();
            foreach (TimeMap.Entry e in model.Map.Entries)
                bars.Add(new Bar { Part = new Part(PartKind.Clip, e.Clip.Id), Clip = e.Clip, Rect = Span(e.OutputStart, e.OutputEnd, ClipTop + 2, ClipHeight - 4) });
            foreach (Zoom z in model.Project.Zooms) AddBar(new Bar { Part = new Part(PartKind.Zoom, z.Id), Zoom = z }, z.Start, z.End, ZoomTop + 2, ZoomHeight - 4);
            foreach (Mask m in model.Project.Masks) AddBar(new Bar { Part = new Part(PartKind.Mask, m.Id), Mask = m }, m.Start, m.End, MaskTop + 2, MaskHeight - 4);
            return bars;
        }

        /// <summary>What lies completely in a cut is not shown.</summary>
        void AddBar(Bar b, double start, double end, double top, double height)
        {
            double from = model.Map.NearestOutputTime(start), to = model.Map.NearestOutputTime(end);
            if (to - from <= 0.001) return;
            b.Rect = Span(from, to, top, height);
            bars.Add(b);
        }

        Rect Span(double from, double to, double top, double height)
        {
            double left = X(from) + 1;
            return new Rect(left, top, Math.Max(6, X(to) - 1 - left), height);
        }

        bool IsSelected(Bar b)
        {
            return model.Selection.HasValue && model.Selection.Value.Is(b.Part.Kind, b.Part.Id);
        }

        static bool Same(Bar a, Bar b)
        {
            return a == null ? b == null : b != null && a.Part.Is(b.Part.Kind, b.Part.Id);
        }

        Bar BarAt(Point p, out Edge edge)
        {
            edge = Edge.None;
            Bar found = null;
            // Later ones lie above earlier ones; the selected one can always be reached.
            foreach (Bar b in Bars())
                if (b.Rect.Contains(p) && (found == null || !IsSelected(found))) found = b;
            if (found == null) return null;
            double width = found.Rect.Width, reach = width < 12 ? 0 : Math.Min(Handle, Math.Max(width / 4, 3));
            if (p.X < found.Rect.Left + reach) edge = Edge.Start;
            else if (p.X > found.Rect.Right - reach) edge = Edge.End;
            return found;
        }

        /// <summary>For the automatic tests: a place to take hold of something.</summary>
        public Point PointOf(Part part, Edge edge)
        {
            foreach (Bar b in Bars())
                if (b.Part.Is(part.Kind, part.Id))
                    return new Point(edge == Edge.Start ? b.Rect.Left + 2 : edge == Edge.End ? b.Rect.Right - 2 : b.Rect.Left + b.Rect.Width / 2, b.Rect.Top + b.Rect.Height / 2);
            throw new InvalidOperationException("Not in the timeline");
        }

        // ------------------------------------------------------------------ Mouse

        enum Grab { None, Playhead, Bar, Lane, Nothing }

        /// <summary>The button of the mouse is down.</summary>
        public bool IsHeld { get { return grab != Grab.None; } }

        Grab grab;
        Bar held;
        Edge heldEdge;
        Point origin, last;
        double originOffset, heldStart, heldEnd, returnTo;
        TimeMap heldMap;
        bool hasMoved, wasPlaying;

        Point hoverPoint = new Point(-1, -1);
        Bar hovered;
        PartKind ghostKind;
        double ghostStart, ghostEnd;

        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            return new PointHitTestResult(this, p.HitPoint);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (CaptureMouse()) Press(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (grab != Grab.None) Drag(p);
            else Hover(p);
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

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            if (grab == Grab.None) Hover(new Point(-1, -1));
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            Edge edge;
            Bar b = BarAt(e.GetPosition(this), out edge);
            if (b == null) return;
            Select(b);
            ContextMenu menu = MenuFor(b.Part);
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }

        /// <summary>On a track where a click adds something.</summary>
        bool IsLane(Point p, out PartKind kind)
        {
            kind = p.Y >= MaskTop ? PartKind.Mask : PartKind.Zoom;
            bool isInside = p.Y >= ZoomTop && p.Y < ZoomTop + ZoomHeight || HasMasks && p.Y >= MaskTop && p.Y < MaskTop + MaskHeight;
            return isInside && p.X >= X(0) && p.X <= X(model.Duration);
        }

        void Hover(Point p)
        {
            hoverPoint = p;
            Edge edge = Edge.None;
            Bar b = p.X < 0 ? null : BarAt(p, out edge);
            PartKind kind;
            double start = 0, end = 0;
            if (b == null && IsLane(p, out kind))
            {
                ghostKind = kind;
                if (kind == PartKind.Zoom) model.NewZoomRange(TimeAt(p.X), out start, out end);
                else model.NewMaskRange(TimeAt(p.X), out start, out end);
            }
            bool changes = !Same(b, hovered) || start != ghostStart || end != ghostEnd;
            hovered = b;
            ghostStart = start;
            ghostEnd = end;
            bool isInRuler = p.Y >= 0 && p.Y < Ruler;
            Cursor = edge != Edge.None || isInRuler && Math.Abs(p.X - X(model.Time)) <= 11 ? Cursors.SizeWE : null;
            ToolTip = b != null ? Describe(b, edge) : isInRuler ? Text.Get("Oynatma konumunu değiştirmek için tıkla veya sürükle") : null;
            if (changes) InvalidateVisual();
        }

        static string Describe(Bar b, Edge edge)
        {
            if (b.Clip != null && edge != Edge.None) return Text.Get(edge == Edge.Start ? "Başlangıcı kırpmak için sürükle" : "Sonu kırpmak için sürükle");
            if (b.Clip != null) return Text.Format("Klip · %@", Format.Length(b.Clip.OutputDuration)) + (b.Clip.Speed != 1 ? " · " + Format.Factor(b.Clip.Speed) : "");
            if (b.Zoom != null) return Text.Format(b.Zoom.IsAuto ? "Otomatik zoom · %@" : "Zoom · %@", Format.Factor(Math.Round(b.Zoom.Scale, 1)));
            return Text.Format("Maske · %@", Titles.Of(b.Mask.Kind));
        }

        void Select(Bar b)
        {
            if (b.Part.Kind == PartKind.Mask) model.SelectMask(b.Part.Id);
            else model.Selection = b.Part;
        }

        /// <summary>The left button goes down. The automatic tests call this too, and the next two.</summary>
        public void Press(Point p)
        {
            origin = last = p;
            originOffset = offset;
            hasMoved = false;
            wasPlaying = model.IsPlaying;
            heldMap = model.Map;
            scrolling.Start();
            PartKind lane;
            if (p.Y < Ruler)
            {
                grab = Grab.Playhead;
                model.Pause();
                model.Seek(TimeAt(p.X));
                return;
            }
            held = BarAt(p, out heldEdge);
            if (held != null)
            {
                grab = Grab.Bar;
                Select(held);
                if (held.Clip != null) return;
                heldStart = heldMap.NearestOutputTime(held.Zoom != null ? held.Zoom.Start : held.Mask.Start);
                heldEnd = heldMap.NearestOutputTime(held.Zoom != null ? held.Zoom.End : held.Mask.End);
            }
            else if (IsLane(p, out lane)) grab = Grab.Lane;
            else
            {
                grab = Grab.Nothing;
                model.Selection = null;
            }
        }

        /// <summary>Clips can only be trimmed, the others also be moved.</summary>
        bool CanDrag { get { return grab == Grab.Bar && (held.Clip == null || heldEdge != Edge.None); } }

        public void Drag(Point p)
        {
            last = p;
            if (grab == Grab.Playhead) model.Seek(TimeAt(p.X));
            double moved = p.X - origin.X + offset - originOffset;
            if (!hasMoved)
            {
                if (Math.Abs(moved) < Threshold) return;
                hasMoved = true;
                if (!CanDrag) return;
                model.Pause();
                returnTo = model.Map.SourceTime(model.Time);
                model.BeginDrag();
            }
            if (!CanDrag) return;
            if (held.Clip != null) Trim(moved / scale);
            else Move(moved / scale);
        }

        void Trim(double delta)
        {
            Clip c = held.Clip;
            delta *= c.Speed;
            if (heldEdge == Edge.Start) model.Trim(c.Id, c.SourceStart + delta, c.SourceEnd);
            else model.Trim(c.Id, c.SourceStart, c.SourceEnd + delta);
            // The preview shows the place where it is being cut.
            foreach (TimeMap.Entry e in model.Map.Entries)
                if (e.Clip.Id == c.Id) model.Seek(heldEdge == Edge.Start ? e.OutputStart : Math.Max(e.OutputStart, e.OutputEnd - 0.001));
        }

        void Move(double delta)
        {
            double start = heldStart, end = heldEnd, length = end - start, total = heldMap.OutputDuration;
            double shortest = held.Zoom != null ? EditorModel.ShortestZoom : EditorModel.ShortestMask;
            if (heldEdge == Edge.None)
            {
                start += delta;
                double atStart = Snap(start) - start, atEnd = Snap(end + delta) - end - delta;
                start += atStart != 0 && (atEnd == 0 || Math.Abs(atStart) <= Math.Abs(atEnd)) ? atStart : atEnd;
                start = Maths.Clamp(start, 0, Math.Max(0, total - length));
                end = start + length;
            }
            else if (heldEdge == Edge.Start) start = Maths.Clamp(Snap(start + delta), 0, Math.Max(0, end - shortest));
            else end = Maths.Clamp(Snap(end + delta), Math.Min(total, start + shortest), total);

            // An end that is not moved keeps its place, also if that has been cut away.
            bool movesStart = heldEdge != Edge.End, movesEnd = heldEdge != Edge.Start;
            double from = heldMap.SourceTime(start), to = heldMap.SourceEndTime(end);
            if (held.Zoom != null)
                model.UpdateZoom(held.Part.Id, delegate(Zoom z)
                {
                    z.Start = movesStart ? from : held.Zoom.Start;
                    z.End = movesEnd ? to : held.Zoom.End;
                });
            else
                model.UpdateMask(held.Part.Id, delegate(Mask m)
                {
                    m.Start = movesStart ? from : held.Mask.Start;
                    m.End = movesEnd ? to : held.Mask.End;
                });
        }

        /// <summary>Edges stick to the playhead and to the cuts; not while the Alt key is held.</summary>
        double Snap(double time)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return time;
            double best = time, distance = Snapping / scale;
            Consider(model.Time, time, ref best, ref distance);
            foreach (TimeMap.Entry e in heldMap.Entries) Consider(e.OutputEnd, time, ref best, ref distance);
            return best;
        }

        static void Consider(double candidate, double time, ref double best, ref double distance)
        {
            double d = Math.Abs(candidate - time);
            if (d >= distance) return;
            distance = d;
            best = candidate;
        }

        public void Release()
        {
            if (grab == Grab.None) return;
            scrolling.Stop();
            Grab was = grab;
            bool wasDragged = CanDrag && hasMoved;
            grab = Grab.None;
            if (wasDragged)
            {
                model.EndDrag();
                if (held.Clip != null) model.Seek(model.Map.NearestOutputTime(returnTo));
            }
            held = null;
            PartKind lane;
            if (was == Grab.Playhead && wasPlaying) model.Play();
            if (was == Grab.Lane && !hasMoved && IsLane(origin, out lane))
            {
                if (lane == PartKind.Zoom) model.AddZoom(TimeAt(origin.X));
                else model.AddMask(TimeAt(origin.X));
            }
            Hover(last);
            InvalidateVisual();
        }

        /// <summary>Dragging beyond the edge moves the view along.</summary>
        void ScrollWhileDragging()
        {
            if (grab != Grab.Playhead && !(CanDrag && hasMoved)) return;
            double beyond = last.X < 0 ? last.X : last.X > ActualWidth ? last.X - ActualWidth : 0, before = offset;
            if (beyond == 0) return;
            Offset += Math.Sign(beyond) * Math.Min(40, 4 + Math.Abs(beyond) * 0.3);
            if (offset == before) return;
            if (Scrolled != null) Scrolled();
            Drag(last);
        }

        // ------------------------------------------------------------------ Menus

        static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4 }, Scales = { 1.25, 1.5, 2, 2.5, 3, 4 };

        public ContextMenu MenuFor(Part part)
        {
            ContextMenu menu = new ContextMenu();
            if (part.Kind == PartKind.Clip) AddItems(menu, model.ClipOf(part.Id));
            else if (part.Kind == PartKind.Zoom) AddItems(menu, model.ZoomOf(part.Id));
            else AddItems(menu, model.MaskOf(part.Id));
            return menu;
        }

        void AddItems(ContextMenu menu, Clip clip)
        {
            MenuItem speeds = new MenuItem { Header = Text.Get("Hız"), Icon = Ui.Icon(Glyph.Speed, 13, Theme.Text2) };
            foreach (double each in Speeds)
            {
                double speed = each;
                speeds.Items.Add(Choice(Format.Factor(speed), Math.Abs(clip.Speed - speed) < 0.001, delegate { model.SetSpeed(clip.Id, speed); }));
            }
            menu.Items.Add(speeds);
            menu.Items.Add(new Separator());
            menu.Items.Add(Deletion(Text.Get("Klibi Sil"), delegate { model.DeleteClip(clip.Id); }, model.Project.Clips.Count > 1));
        }

        void AddItems(ContextMenu menu, Zoom zoom)
        {
            MenuItem scales = new MenuItem { Header = Text.Get("Ölçek"), Icon = Ui.Icon(Glyph.Zoom, 13, Theme.Text2) };
            foreach (double each in Scales)
            {
                double scale = each;
                scales.Items.Add(Choice(Format.Factor(scale), Math.Abs(zoom.Scale - scale) < 0.001, delegate { model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Scale = scale; }); }));
            }
            menu.Items.Add(scales);
            menu.Items.Add(new Separator());
            menu.Items.Add(Choice(Text.Get("İmleci Takip Et"), !zoom.Focus.Manual, delegate { model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = new ZoomFocus(); }); }));
            menu.Items.Add(Choice(Text.Get("Sabit Odak"), zoom.Focus.Manual, delegate
            {
                ZoomFocus at = zoom.Focus.Manual ? zoom.Focus : model.CursorAt(zoom);
                model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = at; });
            }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Deletion(Text.Get("Zoomu Sil"), delegate { model.DeleteZoom(zoom.Id); }, true));
        }

        void AddItems(ContextMenu menu, Mask mask)
        {
            foreach (MaskKind each in Titles.All<MaskKind>())
            {
                MaskKind kind = each;
                menu.Items.Add(Choice(Titles.Of(kind), mask.Kind == kind, delegate { model.UpdateMask(mask.Id, delegate(Mask m) { m.Kind = kind; }); }));
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Deletion(Text.Get("Maskeyi Sil"), delegate { model.DeleteMask(mask.Id); }, true));
        }

        static MenuItem Choice(string title, bool isChosen, Action action)
        {
            MenuItem m = Ui.MenuItem(title, action);
            m.IsChecked = isChosen;
            return m;
        }

        static MenuItem Deletion(string title, Action action, bool isPossible)
        {
            MenuItem m = Ui.MenuItem(title, action, Glyph.Delete, "Del");
            m.IsEnabled = isPossible;
            Look.SetIsDangerous(m, true);
            return m;
        }
    }
}
