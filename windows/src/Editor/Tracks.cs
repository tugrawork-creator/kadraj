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
    /// The ruler and the tracks for clips, zooms, layouts and masks: what can be done with the mouse there. Horizontal positions
    /// are output seconds times <see cref="Scale"/>, minus <see cref="Offset"/> (how far it is scrolled). How it looks is
    /// in TracksDrawing.cs.
    /// </summary>
    sealed partial class Tracks : FrameworkElement
    {
        /// <summary>What stays free before the beginning of the video and behind its end.</summary>
        public const double Leading = 4, Trailing = 20;
        /// <summary>What was covered without the user is one bar as long as there is less room between it (points).</summary>
        const double Nearby = 8;
        const double Ruler = 26, Threshold = 3, Snapping = 7;

        /// <summary>From the top to the bottom, in points: the strip of the clips and the lanes below it.</summary>
        sealed class Measures
        {
            public double ClipTop, ClipHeight, LaneTop, LaneHeight, Gap;
        }

        static readonly Measures Usual = new Measures { ClipTop = 32, ClipHeight = 66, LaneTop = 114, LaneHeight = 36, Gap = 10 },
            Low = new Measures { ClipTop = 30, ClipHeight = 48, LaneTop = 86, LaneHeight = 30, Gap = 6 };

        readonly EditorModel model;
        readonly Thumbnails thumbnails;
        readonly DispatcherTimer scrolling = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        double offset, scale = 80;
        List<Bar> bars;
        List<Pause> pauses;
        List<Flag> flags;
        Measures measures = Usual;

        /// <summary>The view was moved from inside, by dragging beyond its edge.</summary>
        public event Action Scrolled;

        sealed class Bar
        {
            public Part Part;
            public Rect Rect;
            /// <summary>Seconds of the recording</summary>
            public double Start, End;
            /// <summary>One of these</summary>
            public Clip Clip;
            public Zoom Zoom;
            public Mask Mask;
            public LayoutPart Layout;
            /// <summary>What the shield or the finder has covered, and how many places that are in the whole video</summary>
            public MaskOrigin? Group;
            public int Count;
        }

        public Tracks(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            this.thumbnails = thumbnails;
            ClipToBounds = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            thumbnails.Added += InvalidateVisual;
            model.Idle.Changed += Refresh;
            model.Changed += Refresh;
            model.StateChanged += Refresh;
            scrolling.Tick += delegate { ScrollWhileDragging(); };
            ToolTipService.SetInitialShowDelay(this, 700);
        }

        /// <summary>Layouts and masks have a track only if there are any.</summary>
        public bool Has(PartKind kind)
        {
            if (kind == PartKind.Layout) return model.Project.HasCameraVideo && model.Project.Layouts.Count > 0;
            return kind != PartKind.Mask || model.Project.Masks.Count > 0;
        }

        /// <summary>For a window that is too low for the usual heights.</summary>
        public bool IsLow
        {
            get { return measures == Low; }
            set
            {
                if (value == IsLow) return;
                measures = value ? Low : Usual;
                Refresh();
            }
        }

        double TopOf(PartKind kind)
        {
            if (kind == PartKind.Clip) return measures.ClipTop;
            int above = kind == PartKind.Zoom ? 0 : kind == PartKind.Mask && Has(PartKind.Layout) ? 2 : 1;
            return measures.LaneTop + above * (measures.LaneHeight + measures.Gap);
        }

        double HeightOf(PartKind kind)
        {
            return kind == PartKind.Clip ? measures.ClipHeight : measures.LaneHeight;
        }

        public double FullHeight { get { return HeightWith(measures); } }

        /// <summary>What it needs if nothing has to be saved.</summary>
        public double UsualHeight { get { return HeightWith(Usual); } }

        double HeightWith(Measures m)
        {
            int lanes = 1 + (Has(PartKind.Layout) ? 1 : 0) + (Has(PartKind.Mask) ? 1 : 0);
            // The last three are for the frame around something in the last lane.
            return m.LaneTop + lanes * (m.LaneHeight + m.Gap) - m.Gap + 3;
        }

        /// <summary>The middle of a track.</summary>
        public double MiddleOf(PartKind kind)
        {
            return TopOf(kind) + HeightOf(kind) / 2;
        }

        /// <summary>The bars are as high as their tracks. Between two that follow each other there is a little room.</summary>
        Rect Span(PartKind kind, double from, double to)
        {
            double left = X(from) + 1;
            return new Rect(left, TopOf(kind), Math.Max(6, X(to) - 1 - left), HeightOf(kind));
        }

        void Refresh()
        {
            bars = null;
            pauses = null;
            flags = null;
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
                bars.Add(new Bar { Part = new Part(PartKind.Clip, e.Clip.Id), Clip = e.Clip, Rect = Span(PartKind.Clip, e.OutputStart, e.OutputEnd) });
            foreach (Zoom z in model.Project.Zooms) AddBar(new Bar { Part = new Part(PartKind.Zoom, z.Id), Zoom = z, Start = z.Start, End = z.End });
            if (Has(PartKind.Layout)) foreach (LayoutPart l in model.Project.Layouts) AddBar(new Bar { Part = new Part(PartKind.Layout, l.Id), Layout = l, Start = l.Start, End = l.End });
            foreach (MaskOrigin origin in Titles.All<MaskOrigin>()) AddGroup(origin);
            foreach (Mask m in model.Project.Masks)
                if (m.Origin == null || model.SelectedMask == m) AddBar(new Bar { Part = new Part(PartKind.Mask, m.Id), Mask = m, Start = m.Start, End = m.End });
            return bars;
        }

        /// <summary>One bar for every stretch of the video in which something of it is covered. There may be hundreds of places.</summary>
        void AddGroup(MaskOrigin origin)
        {
            List<Mask> all = model.MasksBy(origin);
            all.Sort((a, b) => a.Start.CompareTo(b.Start));
            Bar last = null;
            double from = 0, to = 0;
            foreach (Mask m in all)
            {
                double start = model.Map.NearestOutputTime(m.Start), end = model.Map.NearestOutputTime(m.End);
                if (end - start <= 0.001) continue;
                if (last == null || start > to + Nearby / scale)
                {
                    last = new Bar { Part = EditorModel.GroupOf(origin), Group = origin, Count = all.Count, Start = m.Start, End = m.End };
                    from = start;
                    to = end;
                    bars.Add(last);
                }
                to = Math.Max(to, end);
                last.End = Math.Max(last.End, m.End);
                last.Rect = Span(PartKind.Mask, from, to);
            }
        }

        /// <summary>What lies completely in a cut is not shown.</summary>
        void AddBar(Bar b)
        {
            double from = model.Map.NearestOutputTime(b.Start), to = model.Map.NearestOutputTime(b.End);
            if (to - from <= 0.001) return;
            b.Rect = Span(b.Part.Kind, from, to);
            bars.Add(b);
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
                if (b.Rect.Contains(p) && (found == null || found.Group.HasValue || !IsSelected(found))) found = b;
            if (found == null || found.Group.HasValue) return found;
            // As far as the grips of what is chosen reach, see TracksDrawing.
            double width = found.Rect.Width, reach = width < 12 ? 0 : Math.Min(found.Clip != null ? ClipGrip : LaneGrip, Math.Max(width / 4, 3));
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
        /// <summary>beside = how far the mouse is from the line of the playhead that it holds.</summary>
        double originOffset, heldStart, heldEnd, playhead, returnTo, beside;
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
            kind = PartKind.Zoom;
            if (p.X < X(0) || p.X > X(model.Duration)) return false;
            foreach (PartKind each in new[] { PartKind.Zoom, PartKind.Layout, PartKind.Mask })
            {
                kind = each;
                if (Has(each) && p.Y >= TopOf(each) && p.Y < TopOf(each) + HeightOf(each)) return true;
            }
            return false;
        }

        /// <summary>The plate of the playhead on the ruler: it can be taken hold of all over.</summary>
        bool IsOnPlayhead(Point p)
        {
            return p.Y < Ruler && Math.Abs(p.X - Playhead.MiddleOfPlate(X(model.Time), 0, ActualWidth, Playhead.PlateWidth)) <= Playhead.PlateWidth / 2;
        }

        /// <summary>The marked moment whose flag or name is there.</summary>
        double? MarkAt(Point p)
        {
            double? found = null;
            foreach (Flag f in Flags()) if (f.Room.Contains(p)) found = f.Time;
            return found;
        }

        /// <summary>The mouse is there, but no button is down. The pictures for the tests call it too.</summary>
        public void Hover(Point p)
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
                else if (kind == PartKind.Layout) model.NewLayoutRange(TimeAt(p.X), out start, out end);
                else model.NewMaskRange(TimeAt(p.X), out start, out end);
            }
            bool changes = !Same(b, hovered) || start != ghostStart || end != ghostEnd;
            hovered = b;
            ghostStart = start;
            ghostEnd = end;
            bool isInRuler = p.Y >= 0 && p.Y < Ruler, isOnPlayhead = isInRuler && IsOnPlayhead(p);
            double? mark = isInRuler && !isOnPlayhead ? MarkAt(p) : null;
            Cursor = edge != Edge.None || isOnPlayhead ? Cursors.SizeWE : mark.HasValue ? Cursors.Hand : null;
            ToolTip = b != null ? Describe(b, edge) + DescribeIdle(b, edge, p.X)
                : mark.HasValue ? Text.Format(model.Events.Reactions.Count == 0 ? "İşaretlediğin an · %@" : "Sesinin yükseldiği an · %@", Format.Timecode(mark.Value))
                    + "\n" + Text.Get("Oraya gitmek için tıkla. Page Up ve Page Down işaretler arasında gezer.")
                : isInRuler ? Text.Get("Oynatma konumunu değiştirmek için tıkla veya sürükle") : null;
            if (changes) InvalidateVisual();
        }

        /// <summary>One more line if nothing happens at this place of a clip.</summary>
        string DescribeIdle(Bar b, Edge edge, double x)
        {
            if (b.Clip != null && edge == Edge.None)
                foreach (Pause p in Pauses()) if (x >= p.Left && x < p.Right) return "\n" + p.Name + " · " + Format.Length(p.Seconds);
            return "";
        }

        static string Describe(Bar b, Edge edge)
        {
            if (b.Clip != null && edge != Edge.None) return Text.Get(edge == Edge.Start ? "Başlangıcı kırpmak için sürükle" : "Sonu kırpmak için sürükle");
            if (b.Clip != null) return Text.Format("Klip · %@", Format.Length(b.Clip.OutputDuration)) + (b.Clip.Speed != 1 ? " · " + Format.Factor(b.Clip.Speed) : "");
            if (b.Zoom != null) return Text.Format(b.Zoom.IsAuto ? "Otomatik zoom · %@" : "Zoom · %@", Format.Factor(b.Zoom.Scale));
            if (b.Layout != null) return Text.Format(b.Layout.IsAuto ? "Yönetmen · %@" : "Görünüm · %@", Titles.Of(b.Layout.Layout, b.Layout.Side));
            if (b.Group.HasValue) return Text.Format(b.Group == MaskOrigin.Shield ? "Kalkanın kapattıkları · %lld yer" : "Bulunan özel bilgiler · %lld yer", b.Count);
            return Text.Format("Maske · %@", Titles.Of(b.Mask.Kind));
        }

        void Select(Bar b)
        {
            if (b.Group.HasValue) model.SelectGroup(b.Group.Value, b.Start);
            else if (b.Part.Kind == PartKind.Mask) model.SelectMask(b.Part.Id);
            else if (b.Part.Kind == PartKind.Layout) model.SelectLayout(b.Part.Id);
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
                // Whoever takes hold of its plate beside the line does not want it to jump, and a flag stands for its very moment.
                bool isOnPlayhead = IsOnPlayhead(p);
                double? mark = isOnPlayhead ? null : MarkAt(p);
                if (!isOnPlayhead) model.Seek(mark ?? TimeAt(p.X));
                beside = isOnPlayhead || mark.HasValue ? X(model.Time) - p.X : 0;
                return;
            }
            held = BarAt(p, out heldEdge);
            if (held != null)
            {
                grab = Grab.Bar;
                // An edge may be meant to go to the playhead: that stays where it is.
                if (heldEdge == Edge.None) Select(held);
                else model.Selection = held.Part;
                playhead = model.Time;
                if (held.Clip != null) return;
                heldStart = heldMap.NearestOutputTime(held.Start);
                heldEnd = heldMap.NearestOutputTime(held.End);
            }
            else if (IsLane(p, out lane)) grab = Grab.Lane;
            else
            {
                grab = Grab.Nothing;
                model.Selection = null;
            }
        }

        /// <summary>Clips can only be trimmed, the others also be moved. What the shield has covered stays where it is.</summary>
        bool CanDrag { get { return grab == Grab.Bar && !held.Group.HasValue && (held.Clip == null || heldEdge != Edge.None); } }

        public void Drag(Point p)
        {
            last = p;
            double moved = p.X - origin.X + offset - originOffset;
            if (grab == Grab.Playhead)
            {
                if (!hasMoved && beside != 0 && Math.Abs(moved) < Threshold) return;
                hasMoved = true;
                model.Seek(TimeAt(p.X + beside));
                return;
            }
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
            double shortest = held.Zoom != null ? EditorModel.ShortestZoom : held.Layout != null ? EditorModel.ShortestLayout : EditorModel.ShortestMask;
            if (heldEdge == Edge.None)
            {
                start += delta;
                end += delta;
                double atStart = Snap(start) - start, atEnd = Snap(end) - end;
                start += atStart != 0 && (atEnd == 0 || Math.Abs(atStart) <= Math.Abs(atEnd)) ? atStart : atEnd;
                start = Maths.Clamp(start, 0, Math.Max(0, total - length));
                end = start + length;
            }
            else if (heldEdge == Edge.Start) start = Maths.Clamp(Snap(start + delta), 0, Math.Max(0, end - shortest));
            else end = Maths.Clamp(Snap(end + delta), Math.Min(total, start + shortest), total);

            // An end that is not moved keeps its place, also if that has been cut away.
            model.SetRange(held.Part, heldEdge != Edge.End ? heldMap.SourceTime(start) : held.Start, heldEdge != Edge.Start ? heldMap.SourceEndTime(end) : held.End);
        }

        /// <summary>Edges stick to the playhead and to the cuts, and those of layouts to each other; not while the Alt key is held.</summary>
        double Snap(double time)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return time;
            double best = time, distance = Snapping / scale;
            Consider(playhead, time, ref best, ref distance);
            foreach (TimeMap.Entry e in heldMap.Entries) Consider(e.OutputEnd, time, ref best, ref distance);
            if (held.Layout == null) return best;
            foreach (LayoutPart other in model.Project.Layouts)
            {
                if (other.Id == held.Part.Id) continue;
                Consider(heldMap.NearestOutputTime(other.Start), time, ref best, ref distance);
                Consider(heldMap.NearestOutputTime(other.End), time, ref best, ref distance);
            }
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
            if (was == Grab.Bar && !hasMoved) Select(held);
            held = null;
            PartKind lane;
            if (was == Grab.Playhead && wasPlaying) model.Play();
            if (was == Grab.Lane && !hasMoved && IsLane(origin, out lane))
            {
                if (lane == PartKind.Zoom) model.AddZoom(TimeAt(origin.X));
                else if (lane == PartKind.Layout) model.AddLayout(TimeAt(origin.X));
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
            else if (EditorModel.OriginOf(part).HasValue) AddItems(menu, EditorModel.OriginOf(part).Value);
            else if (part.Kind == PartKind.Mask) AddItems(menu, model.MaskOf(part.Id));
            else AddItems(menu, model.LayoutOf(part.Id));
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
            MenuItem scales = new MenuItem { Header = Text.Get("Büyütme"), Icon = Ui.Icon(Glyph.Zoom, 13, Theme.Text2) };
            foreach (double each in Scales)
            {
                double scale = each;
                scales.Items.Add(Choice(Format.Factor(scale), Math.Abs(zoom.Scale - scale) < 0.001, delegate { model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Scale = scale; }); }));
            }
            menu.Items.Add(scales);
            menu.Items.Add(new Separator());
            // Only where there is a pointer to follow.
            if (model.Project.Screen.HasPointer || !zoom.Focus.Manual)
            {
                menu.Items.Add(Choice(Text.Get("İmleci Takip Et"), !zoom.Focus.Manual, delegate { model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = new ZoomFocus(); }); }));
                menu.Items.Add(Choice(Text.Get("Sabit Nokta"), zoom.Focus.Manual, delegate
                {
                    ZoomFocus at = zoom.Focus.Manual ? zoom.Focus : model.CursorAt(zoom);
                    model.UpdateZoom(zoom.Id, delegate(Zoom z) { z.Focus = at; });
                }));
                menu.Items.Add(new Separator());
            }
            menu.Items.Add(Deletion(Text.Get("Zoom'u Sil"), delegate { model.DeleteZoom(zoom.Id); }, true));
        }

        void AddItems(ContextMenu menu, MaskOrigin origin)
        {
            MenuItem now = Ui.MenuItem(Text.Get("Bu Andakileri Aç"), delegate { model.Uncover(origin, true); });
            now.IsEnabled = model.HiddenNow(origin).Count > 0;
            menu.Items.Add(now);
            menu.Items.Add(Ui.MenuItem(Text.Get("Hepsini Aç…"), delegate { MaskPage.AskToUncover(Window.GetWindow(this), model, origin); }));
        }

        void AddItems(ContextMenu menu, Mask mask)
        {
            foreach (MaskKind each in Titles.All<MaskKind>())
            {
                MaskKind kind = each;
                menu.Items.Add(Choice(Titles.Of(kind), mask.Kind == kind, delegate { model.UpdateMask(mask.Id, delegate(Mask m) { m.Kind = kind; }); }));
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Deletion(Text.Get(mask.Origin == null ? "Maskeyi Sil" : "Bu Yeri Aç"), delegate { model.DeleteMask(mask.Id); }, true));
        }

        void AddItems(ContextMenu menu, LayoutPart part)
        {
            bool isWide = Arrangement.IsWide(model.Project);
            foreach (LayoutKind each in Titles.All<LayoutKind>())
            {
                LayoutKind kind = each;
                menu.Items.Add(Choice(Titles.Of(kind, Arrangement.Like(part, kind, isWide).Side), part.Layout == kind, delegate
                {
                    model.UpdateLayout(part.Id, delegate(LayoutPart l) { Arrangement.Become(l, kind, isWide); });
                }));
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(Deletion(Text.Get("Görünümü Sil"), delegate { model.DeleteLayout(part.Id); }, true));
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
