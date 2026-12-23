using System;
using System.Collections.Generic;
using Kadraj.Media;

namespace Kadraj.Rendering
{
    /// <summary>How a part of a picture is brought to its size on the canvas.</summary>
    struct Resampling
    {
        public Area Destination;
        /// <summary>The part of it that can be seen.</summary>
        public Area Frame;
        /// <summary>The whole canvas pixels that are needed of it.</summary>
        public Area Visible;
        /// <summary>source position = canvas position * Scale + Offset</summary>
        public double ScaleX, OffsetX, ScaleY, OffsetY;
        /// <summary>The source pixels that may be used.</summary>
        public int FirstColumn, LastColumn, FirstRow, LastRow;

        public bool IsVisible { get { return !Visible.IsEmpty; } }
        public int Width { get { return (int)Visible.Width; } }
        public int RowCount { get { return LastRow - FirstRow + 1; } }

        public Resampling(Area source, Area destination, bool mirrored, double canvasWidth, double canvasHeight)
            : this(source, destination, mirrored, canvasWidth, canvasHeight, destination) { }

        public Resampling(Area source, Area destination, bool mirrored, double canvasWidth, double canvasHeight, Area frame)
        {
            Destination = destination;
            Frame = frame;
            Visible = frame.Outward().Intersect(new Area(0, 0, canvasWidth, canvasHeight));
            if (source.IsEmpty || destination.IsEmpty || Visible.IsEmpty) Visible = new Area();
            ScaleX = source.Width / destination.Width * (mirrored ? -1 : 1);
            OffsetX = (mirrored ? source.Right : source.Left) - destination.Left * ScaleX;
            ScaleY = source.Height / destination.Height;
            OffsetY = source.Top - destination.Top * ScaleY;
            FirstColumn = (int)Math.Floor(source.Left + 0.001);
            LastColumn = Math.Max(FirstColumn, (int)Math.Ceiling(source.Right - 0.001) - 1);
            FirstRow = (int)Math.Floor(source.Top + 0.001);
            LastRow = Math.Max(FirstRow, (int)Math.Ceiling(source.Bottom - 0.001) - 1);
            if (Visible.IsEmpty) return;
            double reach = 2 * Math.Max(1, ScaleY) + 1;
            FirstRow = Math.Min(LastRow, Math.Max(FirstRow, (int)Math.Floor(Visible.Top * ScaleY + OffsetY - reach)));
            LastRow = Math.Max(FirstRow, Math.Min(LastRow, (int)Math.Ceiling(Visible.Bottom * ScaleY + OffsetY + reach)));
        }

        /// <summary>Scale, offset, kernel scale and number of taps for a shader.</summary>
        public static Float4 Axis(double scale, double offset)
        {
            double kernel = Math.Max(1, Math.Abs(scale));
            return new Float4(scale, offset, kernel, Math.Ceiling(kernel * 4) + 1);
        }

        /// <summary>The same for a plain average, which needs no more than what the pixel covers.</summary>
        public static Float4 AverageAxis(double scale, double offset)
        {
            return new Float4(scale, offset, scale / 4 + 0.25, Math.Ceiling(scale) + 2);
        }
    }

    /// <summary>
    /// Brings pictures to another size, in two passes: along the rows into a surface of its own ("slot"), then along the
    /// columns onto the current target. Used with the lock of the graphics card held.
    /// </summary>
    sealed class Resampler : IDisposable
    {
        readonly Gpu gpu;
        readonly List<Surface> slots = new List<Surface>();

        public Resampler(Gpu gpu)
        {
            this.gpu = gpu;
        }

        public void Dispose()
        {
            foreach (Surface s in slots) if (s != null) s.Dispose();
            slots.Clear();
        }

        public Surface this[int slot] { get { return slots[slot]; } }

        /// <summary>A floating point surface of at least this size, kept for the next frames.</summary>
        public Surface Scratch(int slot, int width, int height)
        {
            while (slots.Count <= slot) slots.Add(null);
            Surface s = slots[slot];
            if (s != null && s.Width >= width && s.Height >= height) return s;
            if (s != null)
            {
                width = Math.Max(width, s.Width);
                height = Math.Max(height, s.Height);
                s.Dispose();
            }
            slots[slot] = null;
            return slots[slot] = gpu.CreateFloatSurface((width + 63) & ~63, (height + 63) & ~63);
        }

        /// <summary>One of exactly this size.</summary>
        public Surface Exactly(int slot, int width, int height)
        {
            while (slots.Count <= slot) slots.Add(null);
            Surface s = slots[slot];
            if (s != null && s.Width == width && s.Height == height) return s;
            if (s != null) s.Dispose();
            slots[slot] = null;
            return slots[slot] = gpu.CreateFloatSurface(width, height);
        }

        /// <summary>The first of the two passes: to the final width, rows as in the source.</summary>
        public void Rows(Resampling r, VideoPicture picture, int slot)
        {
            if (!r.IsVisible) return;
            Constants c = RowConstants(r, slot);
            SetColors(ref c, picture);
            gpu.Draw("RowsVideo", ref c, false, picture.Luma, picture.Chroma);
        }

        /// <summary>Both passes for the cells of a mask: each one is the average of what it covers.</summary>
        public void Average(Resampling r, VideoPicture picture, int rows, int cells)
        {
            Constants c = RowConstants(r, rows);
            c.A = Resampling.AverageAxis(r.ScaleX, r.OffsetX);
            SetColors(ref c, picture);
            gpu.Draw("AverageRows", ref c, false, picture.Luma, picture.Chroma);
            Surface target = Scratch(cells, r.Width, (int)r.Visible.Height);
            gpu.Begin(target.Target, target.Width, target.Height);
            c = new Constants();
            c.SetCanvas(target.Width, target.Height);
            c.Quad = r.Visible.ToFloat4();
            c.A = Resampling.AverageAxis(r.ScaleY, r.OffsetY - r.FirstRow);
            c.B = new Float4(0, r.RowCount - 1, r.Visible.Left, 0);
            gpu.Draw("AverageColumns", ref c, false, slots[rows].View);
        }

        public void Rows(Resampling r, Surface picture, int slot)
        {
            if (!r.IsVisible) return;
            Constants c = RowConstants(r, slot);
            gpu.Draw("RowsPicture", ref c, false, picture.Raw);
        }

        /// <summary>Where the colours of a video are, and what they mean.</summary>
        static void SetColors(ref Constants c, VideoPicture picture)
        {
            Looks looks = picture.Looks;
            int width = looks.IsLying ? picture.VisibleHeight : picture.VisibleWidth, height = looks.IsLying ? picture.VisibleWidth : picture.VisibleHeight;
            c.C = new Float4(2.0 / picture.Width, 2.0 / picture.Height, (width + 1) / 2 - 0.5, (height + 1) / 2 - 0.5);
            picture.Matrix.Coefficients(out c.D, out c.E);
            // 10 bits sit at the top of 16: 940 becomes 60160 of 65535, where 235 of 255 is meant.
            c.E.Z = picture.IsWide ? 65535f / 65280 : 1;
            c.F = new Float4(looks.Turn + (looks.IsMirrored ? 4 : 0), width, height, looks.Light);
        }

        Constants RowConstants(Resampling r, int slot)
        {
            Surface s = Scratch(slot, r.Width, r.RowCount);
            gpu.Begin(s.Target, s.Width, s.Height);
            Constants c = new Constants();
            c.SetCanvas(s.Width, s.Height, r.Visible.Left, 0);
            c.Quad = new Float4(r.Visible.Left, 0, r.Visible.Right, r.RowCount);
            c.A = Resampling.Axis(r.ScaleX, r.OffsetX);
            c.B = new Float4(r.FirstColumn, r.LastColumn, r.FirstRow, 0);
            return c;
        }

        /// <summary>The second pass: to the final height, onto the current target and inside a rounded rectangle.</summary>
        /// <param name="shader">Or FadedColumns, which wants to know more in E</param>
        public void Columns(ref Constants c, Resampling r, int slot, double radius, double opacity = 1, string shader = "Columns")
        {
            c.Quad = r.Visible.ToFloat4();
            c.A = Resampling.Axis(r.ScaleY, r.OffsetY - r.FirstRow);
            c.B = new Float4(0, r.RowCount - 1, r.Visible.Left, 0);
            c.C = r.Frame.ToFloat4();
            c.D = new Float4(radius > 0.5 ? radius : 0, opacity, 0, 0);
            gpu.Draw(shader, ref c, true, slots[slot].View);
        }

        /// <summary>Fills a canvas with a whole picture that is no video. Takes the lock itself.</summary>
        public void Draw(Surface picture, Surface canvas)
        {
            Resampling r = new Resampling(new Area(0, 0, picture.Width, picture.Height), new Area(0, 0, canvas.Width, canvas.Height), false, canvas.Width, canvas.Height);
            lock (gpu.Sync)
            {
                Rows(r, picture, 0);
                gpu.Begin(canvas.Target, canvas.Width, canvas.Height);
                Constants c = new Constants();
                c.SetCanvas(canvas.Width, canvas.Height);
                Columns(ref c, r, 0, 0);
                gpu.End();
            }
        }

        /// <summary>Fills a canvas with a whole picture. Takes the lock itself.</summary>
        public void Draw(VideoPicture picture, Surface canvas)
        {
            Draw(picture, new Area(0, 0, picture.VisibleWidth, picture.VisibleHeight), canvas);
        }

        /// <summary>The same with a part of a picture.</summary>
        /// <param name="source">In its pixels</param>
        public void Draw(VideoPicture picture, Area source, Surface canvas)
        {
            Resampling r = new Resampling(source, new Area(0, 0, canvas.Width, canvas.Height), false, canvas.Width, canvas.Height);
            lock (gpu.Sync)
            {
                Rows(r, picture, 0);
                gpu.Begin(canvas.Target, canvas.Width, canvas.Height);
                Constants c = new Constants();
                c.SetCanvas(canvas.Width, canvas.Height);
                Columns(ref c, r, 0, 0);
                gpu.End();
            }
        }
    }
}
