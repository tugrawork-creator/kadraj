using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>Hide makes an area unreadable; the others are drawn on top.</summary>
    enum MarkKind { Arrow, Frame, Text, Hide }

    /// <summary>What the mouse makes on the picture. The first four are the marks of the same names.</summary>
    enum ShotTool { Arrow, Frame, Text, Hide, Crop }

    /// <summary>
    /// Something that was put on a screenshot. Places are pixels of the picture, so that it stays where it is whatever is
    /// done around it.
    /// </summary>
    sealed class ShotMark : Model
    {
        [Required] public Guid Id = Guid.NewGuid();
        public MarkKind Kind;
        /// <summary>An arrow points from 1 to 2. A text has only 1, its upper left corner. Of the others these are two corners, upper left and lower right.</summary>
        public double X1, Y1, X2, Y2;
        public Rgba Color = Rgba.Hex(0xFF3B4E);
        /// <summary>One of Sizes: how thick a line is, how high letters are. What is hidden has none: it is always coarse enough.</summary>
        public double Size = 1;
        public string Text = "";
        public MaskKind Hiding = MaskKind.Blur;

        public static readonly double[] Sizes = { 0.6, 1, 1.7, 2.8 };
        public static readonly Rgba[] Colors = { Rgba.Hex(0xFF3B4E), Rgba.Hex(0xFFC83D), Rgba.Hex(0x2ECC71), Rgba.Hex(0x3D8BFF), Rgba.Hex(0xFFFFFF), Rgba.Hex(0x17151B) };

        public Vec From { get { return new Vec(X1, Y1); } }
        public Vec To { get { return new Vec(X2, Y2); } }

        public Area Area
        {
            get { return new Area(X1, Y1, X2, Y2); }
            set
            {
                X1 = value.Left;
                Y1 = value.Top;
                X2 = value.Right;
                Y2 = value.Bottom;
            }
        }

        public void Move(double x, double y)
        {
            X1 += x;
            X2 += x;
            Y1 += y;
            Y2 += y;
        }
    }

    /// <summary>What was made of a screenshot. The picture itself never changes.</summary>
    sealed class ShotEdit : Model
    {
        /// <summary>So many seconds before the screenshot its picture was seen, see ShotPast. 0: it is the screenshot.</summary>
        public double Back;
        /// <summary>The part that is shown, in pixels of the picture. Width 0: all of it</summary>
        public int CropLeft, CropTop, CropWidth, CropHeight;
        /// <summary>The picture lies on something, as Style says. Otherwise it is alone, up to its edges.</summary>
        public bool HasBackground;
        public StyleSettings Style = new StyleSettings();
        /// <summary>The last one is on top. What is hidden lies below all others.</summary>
        public List<ShotMark> Marks = new List<ShotMark>();

        public RectI PartOf(int width, int height)
        {
            RectI all = new RectI(0, 0, width, height);
            if (CropWidth <= 0 || CropHeight <= 0) return all;
            RectI part = ShotRules.Common(new RectI(CropLeft, CropTop, CropLeft + CropWidth, CropTop + CropHeight), all);
            return part.Width > 0 ? part : all;
        }

        public void SetPart(RectI part, int width, int height)
        {
            bool isAll = part.Left <= 0 && part.Top <= 0 && part.Right >= width && part.Bottom >= height;
            CropLeft = isAll ? 0 : part.Left;
            CropTop = isAll ? 0 : part.Top;
            CropWidth = isAll ? 0 : part.Width;
            CropHeight = isAll ? 0 : part.Height;
        }

        /// <summary>
        /// Shows another part. What was on the picture and is outside of it now goes with what was cut away. What lay beside the
        /// picture, for example a heading on the background, stays beside it. What covers something belongs to its place in the
        /// picture, also while that is cut away: whoever shows more again has not said that it may be read.
        /// </summary>
        /// <param name="bounds">Where a mark is</param>
        public void Crop(RectI part, int width, int height, Func<ShotMark, Area> bounds)
        {
            Area before = AreaOf(PartOf(width, height)), after = AreaOf(part);
            foreach (ShotMark m in Marks.ToArray())
            {
                if (m.Kind == MarkKind.Hide) continue;
                Area b = bounds(m);
                if (b.Intersect(before).IsEmpty)
                    m.Move(b.CenterX < before.Left ? after.Left - before.Left : b.CenterX > before.Right ? after.Right - before.Right : after.CenterX - before.CenterX,
                        b.CenterY < before.Top ? after.Top - before.Top : b.CenterY > before.Bottom ? after.Bottom - before.Bottom : after.CenterY - before.CenterY);
                else if (b.Intersect(after).IsEmpty) Marks.Remove(m);
            }
            SetPart(part, width, height);
        }

        static Area AreaOf(RectI r)
        {
            return new Area(r.Left, r.Top, r.Right, r.Bottom);
        }

        /// <summary>Marks are as large as the picture needs them: on a 4K display twice as large as in Full HD.</summary>
        public static double UnitOf(int width, int height)
        {
            return Math.Max(1, Math.Min(width, height) / 1080.0);
        }
    }

    /// <summary>What the user did last time, in the settings: the next screenshot begins with it.</summary>
    sealed class ShotHabits : Model
    {
        public Rgba Color = ShotMark.Colors[0];
        public double Size = 1;
        public MaskKind Hiding = MaskKind.Blur;
        /// <summary>For the moment when a background is wanted. Without that a screenshot has none.</summary>
        public StyleSettings Style = new StyleSettings();
        /// <summary>The tools that have been used before, one bit for each ShotTool: they need no explanation any more.</summary>
        public int Known;
    }

    /// <summary>
    /// How large the finished picture is, and where the screenshot lies on it. Its pixels stay as they are: the background goes
    /// around it, and nothing is enlarged or reduced.
    /// </summary>
    struct ShotLayout
    {
        public readonly int Width, Height;
        /// <summary>The shown part of the screenshot, and where that begins on the finished picture</summary>
        public readonly RectI Part;
        public readonly int Left, Top;
        /// <summary>Of its corners, in pixels</summary>
        public readonly double Radius;
        /// <summary>Of the whole canvas, as a fraction of its short side: see StyleSettings.Padding</summary>
        public readonly double Padding;

        public ShotLayout(ShotEdit edit, int width, int height)
        {
            Part = edit.PartOf(width, height);
            int w = Part.Width, h = Part.Height;
            if (!edit.HasBackground)
            {
                Width = w;
                Height = h;
                Left = Top = 0;
                Radius = Padding = 0;
                return;
            }
            StyleSettings style = edit.Style;
            double p = Maths.Sane(style.Padding, 0, 0.3, 0.08);
            double? ratio = Scene.Ratio(style.Aspect);
            int edge;
            if (!ratio.HasValue)
            {
                // The same width on all sides
                edge = (int)Math.Round(Math.Min(w, h) * p / (1 - 2 * p));
                Width = w + 2 * edge;
                Height = h + 2 * edge;
            }
            else
            {
                // The smallest canvas of this shape that has room for picture and edge
                double a = ratio.Value, across = a >= 1 ? Math.Max(h / (1 - 2 * p), w / (a - 2 * p)) : Math.Max(w / (1 - 2 * p), h / (1 / a - 2 * p));
                edge = (int)Math.Round(across * p);
                bool isHigh = h + 2 * edge >= (w + 2 * edge) / a;
                Height = isHigh ? h + 2 * edge : (int)Math.Ceiling((w + 2 * edge) / a);
                Width = isHigh ? Math.Max(w + 2 * edge, (int)Math.Round((h + 2 * edge) * a)) : w + 2 * edge;
                // The picture lies on whole pixels.
                Width += (Width - w) % 2;
                Height += (Height - h) % 2;
            }
            Left = (Width - w) / 2;
            Top = (Height - h) / 2;
            double shortSide = Math.Min(Width, Height);
            Padding = edge / shortSide;
            Radius = Math.Min(Maths.Sane(style.CornerRadius, 0, 300, 16) * shortSide / 1080, Math.Min(w, h) / 2.0);
        }

        /// <summary>From the finished picture to the screenshot and back</summary>
        public Vec ToShot(double x, double y)
        {
            return new Vec(x - Left + Part.Left, y - Top + Part.Top);
        }

        public Vec FromShot(double x, double y)
        {
            return new Vec(x - Part.Left + Left, y - Part.Top + Top);
        }
    }

    /// <summary>
    /// One screenshot while it is edited: the picture, what was made of it, the way back, and what the user has in the hand.
    /// Thread of the interface.
    /// </summary>
    sealed class ShotModel
    {
        const int LongestPast = 200;

        /// <summary>The screenshot itself, and what was seen in the seconds before it; null = nobody knows.</summary>
        public readonly Shot Taken;
        public readonly ShotPast Before;
        /// <summary>The picture on which everything lies now: the screenshot, or one from before it that has the same size.</summary>
        public Shot Shot { get; private set; }
        /// <summary>Edit.Back of that picture. Another one takes a moment to come.</summary>
        public double ShownBack { get; private set; }
        public readonly double Unit;
        readonly List<ShotEdit> past = new List<ShotEdit>(), future = new List<ShotEdit>();
        List<ShotEdit> futureBefore;
        ShotEdit edit = new ShotEdit(), kept;
        int selected = -1;
        bool isDragging, hasDragged;
        ShotTool tool, toolBefore;
        Rgba color = ShotMark.Colors[0];
        double size = 1;
        MaskKind hiding = MaskKind.Blur;
        int known;

        /// <summary>After each change of anything here.</summary>
        public event Action Changed;

        public ShotModel(Shot shot, ShotHabits habits = null, ShotPast before = null)
        {
            Shot = Taken = shot;
            Before = before;
            Unit = ShotEdit.UnitOf(shot.Width, shot.Height);
            kept = edit;
            if (habits == null) return;
            color = habits.Color;
            size = habits.Size;
            hiding = habits.Hiding;
            known = habits.Known;
            edit.Style = Json.Copy(habits.Style);
        }

        /// <summary>For the next one</summary>
        public ShotHabits Habits { get { return new ShotHabits { Color = color, Size = size, Hiding = hiding, Known = known, Style = Json.Copy(edit.Style) }; } }

        /// <summary>Only to be read: every change makes a new one.</summary>
        public ShotEdit Edit { get { return edit; } }
        public ShotLayout Layout { get { return new ShotLayout(edit, Shot.Width, Shot.Height); } }

        void Tell()
        {
            Action changed = Changed;
            if (changed != null) changed();
        }

        // ------------------------------------------------------------------ Changing it

        /// <summary>One step back for each call; between BeginDrag and EndDrag for all of them.</summary>
        /// <param name="isSameStep">It goes on with what was changed last.</param>
        public void Update(Action<ShotEdit> change, bool isSameStep = false)
        {
            ShotEdit next = Json.Copy(edit);
            change(next);
            if (Json.Same(next, edit)) return;
            if (!(isDragging ? hasDragged : isSameStep && past.Count > 0))
            {
                past.Add(edit);
                if (past.Count > LongestPast) past.RemoveAt(0);
            }
            hasDragged = isDragging;
            future.Clear();
            edit = next;
            if (selected >= edit.Marks.Count) selected = -1;
            Tell();
        }

        public bool IsDragging { get { return isDragging; } }

        public void BeginDrag()
        {
            isDragging = true;
            hasDragged = false;
            futureBefore = new List<ShotEdit>(future);
        }

        public void EndDrag()
        {
            isDragging = hasDragged = false;
        }

        /// <summary>As if nothing had been changed since BeginDrag</summary>
        public void CancelDrag()
        {
            if (hasDragged)
            {
                edit = past[past.Count - 1];
                past.RemoveAt(past.Count - 1);
                future.AddRange(futureBefore);
                selected = -1;
            }
            EndDrag();
            Tell();
        }

        public bool CanUndo { get { return IsCropping || past.Count > 0; } }
        public bool CanRedo { get { return future.Count > 0; } }

        /// <summary>While the shown part is being chosen, that is what was done last: only the choosing ends.</summary>
        public void Undo()
        {
            if (!IsCropping) Step(past, future);
            else if (!isDragging) CancelCrop();
        }

        public void Redo()
        {
            Step(future, past);
        }

        void Step(List<ShotEdit> from, List<ShotEdit> to)
        {
            if (from.Count == 0 || isDragging) return;
            CancelCrop();
            to.Add(edit);
            edit = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            selected = -1;
            Tell();
        }

        // ------------------------------------------------------------------ The seconds before

        /// <summary>This is the picture of that moment.</summary>
        public void Show(Shot picture, double back)
        {
            Shot = picture;
            ShownBack = back;
            Tell();
        }

        /// <summary>Another moment, in seconds before the screenshot.</summary>
        public void GoBack(double back, bool isSameStep = false)
        {
            if (Before != null) Update(e => e.Back = Maths.Clamp(back, 0, Before.Length), isSameStep);
        }

        /// <summary>By so many pictures; below zero = backwards.</summary>
        public void MoveBy(int pictures, bool isSameStep = false)
        {
            if (Before == null || Before.Stops == null) return;
            GoBack(Before.Stops[Math.Max(0, Math.Min(Before.Stops.Length - 1, Before.IndexOf(edit.Back) + pictures))], isSameStep);
        }

        // ------------------------------------------------------------------ Marks

        /// <summary>Which of the marks the user works on; -1 = none</summary>
        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value == selected) return;
                selected = value;
                Tell();
            }
        }

        public ShotMark Selected { get { return selected >= 0 && selected < edit.Marks.Count ? edit.Marks[selected] : null; } }

        public void UpdateSelected(Action<ShotMark> change, bool isSameStep = false)
        {
            int index = selected;
            if (Selected != null) Update(e => change(e.Marks[index]), isSameStep);
        }

        /// <summary>A new one, as the user wants them now</summary>
        public ShotMark NewMark(MarkKind kind)
        {
            return new ShotMark { Kind = kind, Color = color, Size = kind == MarkKind.Hide ? 1 : size, Hiding = hiding };
        }

        /// <summary>Puts one on top and selects it.</summary>
        public void Add(ShotMark mark)
        {
            Learn((ShotTool)(int)mark.Kind);
            selected = edit.Marks.Count;        // told together
            Update(e => e.Marks.Add(mark));
        }

        /// <summary>Puts several on top, as one step. None of them is selected.</summary>
        public void AddAll(List<ShotMark> marks)
        {
            Update(e => e.Marks.AddRange(marks));
        }

        public void RemoveSelected()
        {
            int index = selected;
            if (Selected == null) return;
            selected = -1;
            Update(e => e.Marks.RemoveAt(index));
        }

        // ------------------------------------------------------------------ What the user has in the hand

        /// <summary>The user has already made something with it.</summary>
        public bool IsKnown(ShotTool which)
        {
            return (known & 1 << (int)which) != 0;
        }

        void Learn(ShotTool which)
        {
            known |= 1 << (int)which;
        }

        /// <summary>Colour, size and kind belong to the selected mark, and to all that come after it.</summary>
        public Rgba Color
        {
            get { return Selected != null && Selected.Kind != MarkKind.Hide ? Selected.Color : color; }
            set
            {
                color = value;
                if (Selected != null && Selected.Kind != MarkKind.Hide) UpdateSelected(m => m.Color = value);
                Tell();
            }
        }

        public double Size
        {
            get { return Selected != null && Selected.Kind != MarkKind.Hide ? Selected.Size : size; }
            set
            {
                size = value;
                if (Selected != null && Selected.Kind != MarkKind.Hide) UpdateSelected(m => m.Size = value);
                Tell();
            }
        }

        public MaskKind Hiding
        {
            get { return Selected != null && Selected.Kind == MarkKind.Hide ? Selected.Hiding : hiding; }
            set
            {
                hiding = value;
                if (Selected != null && Selected.Kind == MarkKind.Hide) UpdateSelected(m => m.Hiding = value);
                Tell();
            }
        }

        public ShotTool Tool
        {
            get { return tool; }
            set
            {
                if (value == tool || isDragging) return;
                if (tool == ShotTool.Crop) ApplyCrop();
                else toolBefore = tool;
                tool = value;
                selected = -1;
                if (tool == ShotTool.Crop) Cropping = edit.PartOf(Shot.Width, Shot.Height);
                Tell();
            }
        }

        // ------------------------------------------------------------------ The shown part

        RectI cropping;

        public bool IsCropping { get { return tool == ShotTool.Crop; } }

        /// <summary>The part that would be shown, while the user is choosing it</summary>
        public RectI Cropping
        {
            get { return cropping; }
            set
            {
                cropping = value;
                Tell();
            }
        }

        public void ApplyCrop()
        {
            if (!IsCropping) return;
            tool = toolBefore;
            RectI part = cropping, old = edit.PartOf(Shot.Width, Shot.Height);
            if (part.Left != old.Left || part.Top != old.Top || part.Right != old.Right || part.Bottom != old.Bottom) Learn(ShotTool.Crop);
            Update(e => e.Crop(part, Shot.Width, Shot.Height, m => ShotMarks.Bounds(m, Unit)));
            Tell();
        }

        public void CancelCrop()
        {
            if (!IsCropping) return;
            tool = toolBefore;
            Tell();
        }

        // ------------------------------------------------------------------ What would be lost

        /// <summary>This is in a file or on the clipboard now.</summary>
        public void Keep(ShotEdit done)
        {
            kept = done;
        }

        /// <summary>Something would be lost.</summary>
        public bool HasNews { get { return HasAnything && !Json.Same(edit, kept); } }

        /// <summary>The finished picture is not just the screenshot.</summary>
        public bool HasAnything { get { return edit.Back > 0 || edit.HasBackground || edit.CropWidth > 0 || edit.Marks.Count > 0; } }
    }
}
