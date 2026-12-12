using System;
using System.Collections.Generic;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>
    /// Draws the frames of a scene: background, shadow, screen with round corners, masks, clicks, cursor, camera. Only
    /// the background is kept between frames. One renderer is used by one thread at a time.
    /// </summary>
    sealed class FrameRenderer : IDisposable
    {
        // Slots of the intermediate surfaces; every mask has one more.
        const int ScreenRows = 0, CameraRows = 1, BlurFrom = 2, BlurTo = 3, MaskRows = 4, FirstMask = 5;

        readonly Gpu gpu;
        readonly KeyOverlay keys;
        readonly List<Surface> scratch = new List<Surface>();
        Surface baseLayer, photo;
        object[] baseKey, photoKey;

        public FrameRenderer(Gpu gpu)
        {
            this.gpu = gpu;
            keys = new KeyOverlay(gpu);
        }

        public void Dispose()
        {
            foreach (Surface s in scratch) if (s != null) s.Dispose();
            scratch.Clear();
            if (baseLayer != null) baseLayer.Dispose();
            if (photo != null) photo.Dispose();
            baseLayer = photo = null;
            baseKey = photoKey = null;
            keys.Dispose();
        }

        /// <param name="screen">The decoded picture for this moment; null = none. The same goes for camera.</param>
        /// <param name="time">SOURCE seconds</param>
        /// <param name="target">A canvas of the scene's size</param>
        public void Draw(Scene scene, VideoPicture screen, VideoPicture camera, double time, Surface target)
        {
            lock (gpu.Sync)
            {
                ZoomTransform zoom = scene.TransformAt(time);
                Surface background = BaseLayer(scene);

                // What needs targets of its own comes first.
                Resampling picture = new Resampling(), bubble = new Resampling();
                Area shown = new Area();
                List<MaskLayer> masks = null;
                if (screen != null && screen.Time >= 0)
                {
                    Area crop = scene.Crop;
                    Area source = new Area(crop.Left * screen.VisibleWidth, crop.Top * screen.VisibleHeight,
                        crop.Right * screen.VisibleWidth, crop.Bottom * screen.VisibleHeight);
                    shown = Fit(source.Width, source.Height, zoom.Apply(scene.Screen));
                    picture = new Resampling(source, shown, false, scene.Width, scene.Height);
                    Rows(picture, screen, ScreenRows);
                    masks = Masks(scene, screen, shown, time);
                }
                if (camera != null && camera.Time >= 0 && scene.Camera.HasValue)
                {
                    double w = camera.VisibleWidth, h = camera.VisibleHeight, side = Math.Min(w, h);
                    Area source = new Area((w - side) / 2, (h - side) / 2, (w + side) / 2, (h + side) / 2);
                    bubble = new Resampling(source, scene.Camera.Value, scene.Project.CameraStyle.Mirror, scene.Width, scene.Height);
                    Rows(bubble, camera, CameraRows);
                }

                gpu.Begin(target.Target, target.Width, target.Height);
                Constants c = NewConstants(scene);
                c.Quad = new Float4(0, 0, scene.Width, scene.Height);
                c.A = new Float4(1 / (zoom.Scale * scene.Width), 1 / (zoom.Scale * scene.Height),
                    -zoom.X / (zoom.Scale * scene.Width), -zoom.Y / (zoom.Scale * scene.Height));
                c.B = new Float4(1, 0, 0, 0);
                gpu.Draw("Copy", ref c, false, background.View);

                double radius = Math.Min(scene.CornerRadius * zoom.Scale, Math.Min(shown.Width, shown.Height) / 2);
                if (picture.IsVisible)
                {
                    c = NewConstants(scene);
                    Columns(ref c, picture, ScreenRows, radius);
                }
                if (masks != null) foreach (MaskLayer m in masks) DrawMask(scene, m, shown, radius);
                Pointer(scene, zoom, time);
                if (bubble.IsVisible) CameraBubble(scene, bubble);
                keys.Draw(scene, time);
                gpu.End();
            }
        }

        /// <summary>Converts a finished canvas to the two planes that video encoders take.</summary>
        public static void ToNv12(Gpu gpu, Surface canvas, IntPtr luma, IntPtr chroma)
        {
            lock (gpu.Sync)
            {
                Constants c = new Constants();
                gpu.Begin(luma, canvas.Width, canvas.Height);
                c.SetCanvas(canvas.Width, canvas.Height);
                c.Quad = new Float4(0, 0, canvas.Width, canvas.Height);
                gpu.Draw("Luma", ref c, false, canvas.Raw);
                gpu.Begin(chroma, canvas.Width / 2, canvas.Height / 2);
                c.SetCanvas(canvas.Width / 2, canvas.Height / 2);
                c.Quad = new Float4(0, 0, canvas.Width / 2, canvas.Height / 2);
                gpu.Draw("Chroma", ref c, false, canvas.Raw);
                gpu.End();
            }
        }

        static Constants NewConstants(Scene scene)
        {
            Constants c = new Constants();
            c.SetCanvas(scene.Width, scene.Height);
            return c;
        }

        static Float4 Linear(Rgba c)
        {
            return new Float4(Linear(c.R), Linear(c.G), Linear(c.B), Maths.Sane(c.A, 0, 1, 1));
        }

        static double Linear(double c)
        {
            c = Maths.Sane(c, 0, 1, 0);
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        /// <summary>The largest rectangle of the given proportions in the middle of an area.</summary>
        static Area Fit(double width, double height, Area area)
        {
            if (!(width > 0 && height > 0) || area.IsEmpty) return area;
            double k = Math.Min(area.Width / width, area.Height / height), w = width * k, h = height * k;
            // Recorders round to whole and even pixels: small differences are no bars.
            if (Math.Abs(w - area.Width) < 1.5 && Math.Abs(h - area.Height) < 1.5) return area;
            return new Area(area.CenterX - w / 2, area.CenterY - h / 2, area.CenterX + w / 2, area.CenterY + h / 2);
        }

        static bool SameKey(object[] a, object[] b)
        {
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!Json.Same(a[i], b[i])) return false;
            return true;
        }

        // ------------------------------------------------------------------ Resampling

        /// <summary>How a part of a picture is brought to its size on the canvas.</summary>
        struct Resampling
        {
            public Area Destination;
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
            {
                Destination = destination;
                Visible = destination.Outward().Intersect(new Area(0, 0, canvasWidth, canvasHeight));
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
        }

        /// <summary>A floating point surface of at least this size, kept for the next frames.</summary>
        Surface Scratch(int slot, int width, int height)
        {
            while (scratch.Count <= slot) scratch.Add(null);
            Surface s = scratch[slot];
            if (s != null && s.Width >= width && s.Height >= height) return s;
            if (s != null)
            {
                width = Math.Max(width, s.Width);
                height = Math.Max(height, s.Height);
                s.Dispose();
            }
            return scratch[slot] = gpu.CreateFloatSurface((width + 63) & ~63, (height + 63) & ~63);
        }

        /// <summary>The first of the two passes: to the final width, rows as in the source.</summary>
        void Rows(Resampling r, VideoPicture picture, int slot)
        {
            if (!r.IsVisible) return;
            Constants c = RowConstants(r, slot);
            c.C = new Float4(2.0 / picture.Width, 2.0 / picture.Height, 0, 0);
            picture.Matrix.Coefficients(out c.D, out c.E);
            gpu.Draw("RowsVideo", ref c, false, picture.Luma, picture.Chroma);
        }

        void Rows(Resampling r, Surface picture, int slot)
        {
            if (!r.IsVisible) return;
            Constants c = RowConstants(r, slot);
            gpu.Draw("RowsPicture", ref c, false, picture.Raw);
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
        void Columns(ref Constants c, Resampling r, int slot, double radius)
        {
            c.Quad = r.Visible.ToFloat4();
            c.A = Resampling.Axis(r.ScaleY, r.OffsetY - r.FirstRow);
            c.B = new Float4(0, r.RowCount - 1, r.Visible.Left, 0);
            c.C = r.Destination.ToFloat4();
            c.D = new Float4(radius > 0.5 ? radius : 0, 1, 0, 0);
            gpu.Draw("Columns", ref c, true, scratch[slot].View);
        }

        // ------------------------------------------------------------------ Background

        /// <summary>Background and shadow of the screen: they only change with the settings.</summary>
        Surface BaseLayer(Scene scene)
        {
            StyleSettings style = scene.Project.Style;
            BackgroundStyle background = style.Background;
            object[] key = { scene.Width, scene.Height, scene.Screen, scene.CornerRadius, style.ShadowOpacity, style.ShadowRadius, Json.Copy(background) };
            if (baseLayer != null && SameKey(key, baseKey)) return baseLayer;

            Surface picture = background.Kind == BackgroundKind.Image ? Photo(background.ImagePath, scene.Width, scene.Height) : null;
            double blur = Maths.Sane(background.ImageBlur, 0, 200, 0) * scene.Unit;
            if (picture != null && blur > 0.25) picture = Blurred(picture, blur);

            Surface result = gpu.CreateCanvas(scene.Width, scene.Height);
            gpu.Begin(result.Target, scene.Width, scene.Height);
            Constants c = NewConstants(scene);
            c.Quad = new Float4(0, 0, scene.Width, scene.Height);
            if (picture != null)
            {
                c.A = new Float4(1.0 / scene.Width, 1.0 / scene.Height, 0, 0);
                c.B = new Float4(1, 0, 0, 0);
                gpu.Draw("Copy", ref c, false, picture.View);
            }
            else if (background.Kind == BackgroundKind.Solid || background.Kind == BackgroundKind.None)
            {
                Float4 color = background.Kind == BackgroundKind.None ? new Float4() : Linear(background.Solid);
                c.C = new Float4(color.X * color.W, color.Y * color.W, color.Z * color.W, 1);
                gpu.Draw("Solid", ref c, false);
            }
            else
            {
                DrawGradient(gpu, Backgrounds.At(background.Kind == BackgroundKind.Gradient ? background.GradientIndex : 0), ref c, scene.Width, scene.Height);
            }

            double grain = background.Kind == BackgroundKind.None ? 0 : Maths.Sane(background.Grain ?? 0, 0, 1, 0);
            if (grain > 0.004)
            {
                Surface grained = gpu.CreateCanvas(scene.Width, scene.Height);
                gpu.Begin(grained.Target, scene.Width, scene.Height);
                c.A = new Float4(Math.Max(1, scene.Unit * 1.3), 0.06 + grain * 0.5, 0, 0);
                gpu.Draw("Grain", ref c, false, result.View);
                result.Dispose();
                result = grained;
            }

            double opacity = Maths.Sane(style.ShadowOpacity, 0, 1, 0), reach = Maths.Sane(style.ShadowRadius, 0, 300, 0) * scene.Unit;
            if (opacity > 0.001 && scene.Screen.Width >= 1 && scene.Screen.Height >= 1)
            {
                // A wide, soft shadow slightly below the screen, and a tight one that defines its edge.
                if (reach > 0.5) DrawShadow(scene, scene.Screen.Offset(0, reach * 0.3), scene.CornerRadius, reach * 0.5, opacity);
                DrawShadow(scene, scene.Screen.Offset(0, scene.Unit), scene.CornerRadius, Math.Max(1, 2.5 * scene.Unit), opacity * 0.45);
            }
            gpu.End();
            if (baseLayer != null) baseLayer.Dispose();
            baseLayer = result;
            baseKey = key;
            return result;
        }

        /// <summary>Fills the rectangle c.Quad, which starts at 0, 0.</summary>
        public static void DrawGradient(Gpu gpu, GradientPreset preset, ref Constants c, double width, double height)
        {
            double angle = preset.Angle * Math.PI / 180, x = Math.Cos(angle), y = -Math.Sin(angle);
            Rgba[] colors = preset.Colors;
            c.A = new Float4(width / 2, height / 2, x, y);
            c.B = new Float4((Math.Abs(width * x) + Math.Abs(height * y)) / 2, colors.Length, 0, 0);
            c.C = Linear(colors[0]);
            c.D = Linear(colors[1]);
            c.E = Linear(colors[colors.Length - 1]);
            gpu.Draw("Gradient", ref c, false);
            foreach (GradientGlow g in preset.Glows)
            {
                c.A = new Float4(g.X, g.Y, g.Radius, 0);
                c.B = new Float4(width, height, 0, 0);
                c.C = Linear(g.Color);
                gpu.Draw("Glow", ref c, true);
            }
        }

        void DrawShadow(Scene scene, Area shape, double radius, double sigma, double opacity)
        {
            Constants c = NewConstants(scene);
            c.Quad = shape.Inset(-3.2 * sigma).Outward().Intersect(new Area(0, 0, scene.Width, scene.Height)).ToFloat4();
            c.A = shape.ToFloat4();
            c.B = new Float4(radius, sigma, opacity, 0);
            gpu.Draw("Shadow", ref c, true);
        }

        /// <summary>The user's own picture, filling the canvas. Null if it cannot be read.</summary>
        Surface Photo(string path, int width, int height)
        {
            object[] key = { path, Pictures.Stamp(path), width, height };
            if (SameKey(key, photoKey)) return photo;
            if (photo != null) photo.Dispose();
            photo = null;
            photoKey = key;
            using (Surface source = Pictures.Load(gpu, path))
            {
                if (source == null) return null;
                double k = Math.Max(width / (double)source.Width, height / (double)source.Height);
                double w = source.Width * k, h = source.Height * k;
                Resampling r = new Resampling(new Area(0, 0, source.Width, source.Height),
                    new Area((width - w) / 2, (height - h) / 2, (width + w) / 2, (height + h) / 2), false, width, height);
                Rows(r, source, ScreenRows);
                photo = gpu.CreateCanvas(width, height);
                gpu.Begin(photo.Target, width, height);
                Constants c = new Constants();
                c.SetCanvas(width, height);
                Columns(ref c, r, ScreenRows, 0);
            }
            return photo;
        }

        /// <summary>Large blurs work on a smaller copy: nobody sees the difference, and slow cards stay alive.</summary>
        Surface Blurred(Surface picture, double sigma)
        {
            double shrink = Math.Max(1, sigma / 5);
            int w = (int)Math.Max(1, Math.Round(picture.Width / shrink)), h = (int)Math.Max(1, Math.Round(picture.Height / shrink));
            Resampling r = new Resampling(new Area(0, 0, picture.Width, picture.Height), new Area(0, 0, w, h), false, w, h);
            Rows(r, picture, ScreenRows);
            // Reading stops at the border of the surface: these two have to have exactly the size of the copy.
            Surface from = Exactly(BlurFrom, w, h), to = Exactly(BlurTo, w, h);
            gpu.Begin(from.Target, w, h);
            Constants c = new Constants();
            c.SetCanvas(w, h);
            Columns(ref c, r, ScreenRows, 0);
            double taps = sigma * w / picture.Width;
            for (int pass = 0; pass < 2; pass++)
            {
                gpu.Begin(to.Target, w, h);
                c.Quad = new Float4(0, 0, w, h);
                c.A = new Float4(pass == 0 ? 1.0 / w : 0, pass == 0 ? 0 : 1.0 / h, taps, Math.Ceiling(taps * 3));
                gpu.Draw("Blur", ref c, false, from.View);
                Surface swap = from;
                from = to;
                to = swap;
            }
            return from;
        }

        Surface Exactly(int slot, int width, int height)
        {
            Scratch(slot, 1, 1).Dispose();
            return scratch[slot] = gpu.CreateFloatSurface(width, height);
        }

        // ------------------------------------------------------------------ Masks

        struct MaskLayer
        {
            public Mask Mask;
            public Area Place;
            public int Slot, Columns, Rows;
        }

        /// <summary>
        /// Reduces each hidden area to a few cells: whatever is drawn from them later, the original cannot be read.
        /// </summary>
        List<MaskLayer> Masks(Scene scene, VideoPicture screen, Area shown, double time)
        {
            List<MaskLayer> layers = null;
            foreach (Mask mask in scene.Project.Masks)
            {
                if (time < mask.Start || time >= mask.End || !Maths.IsFinite(mask.X + mask.Y + mask.Width + mask.Height)) continue;
                Area area = new Area(mask.X, mask.Y, mask.X + mask.Width, mask.Y + mask.Height).Intersect(scene.Crop);
                if (area.IsEmpty) continue;
                Area source = new Area(area.Left * screen.VisibleWidth, area.Top * screen.VisibleHeight,
                    area.Right * screen.VisibleWidth, area.Bottom * screen.VisibleHeight);
                double cell = Math.Min(screen.VisibleWidth, screen.VisibleHeight) * (0.012 + 0.033 * Maths.Sane(mask.Strength, 0, 1, 0.5));
                MaskLayer layer = new MaskLayer();
                layer.Mask = mask;
                layer.Columns = (int)Maths.Clamp(Maths.Round(source.Width / cell), 1, 200);
                layer.Rows = (int)Maths.Clamp(Maths.Round(source.Height / cell), 1, 200);
                Vec p0 = shown.Point(scene.Crop.Fraction(new Vec(area.Left, area.Top))), p1 = shown.Point(scene.Crop.Fraction(new Vec(area.Right, area.Bottom)));
                layer.Place = new Area(p0.X, p0.Y, p1.X, p1.Y);
                if (layers == null) layers = new List<MaskLayer>();
                layer.Slot = FirstMask + layers.Count;

                Resampling r = new Resampling(source, new Area(0, 0, layer.Columns, layer.Rows), false, layer.Columns, layer.Rows);
                Rows(r, screen, MaskRows);
                Surface cells = Scratch(layer.Slot, layer.Columns, layer.Rows);
                gpu.Begin(cells.Target, cells.Width, cells.Height);
                Constants c = new Constants();
                c.SetCanvas(cells.Width, cells.Height);
                Columns(ref c, r, MaskRows, 0);
                layers.Add(layer);
            }
            return layers;
        }

        void DrawMask(Scene scene, MaskLayer layer, Area shown, double radius)
        {
            Area place = layer.Place;
            Constants c = NewConstants(scene);
            if (!Cover(scene, ref c, place)) return;
            c.A = new Float4(layer.Columns / place.Width, layer.Rows / place.Height,
                -place.Left * layer.Columns / place.Width, -place.Top * layer.Rows / place.Height);
            c.B = new Float4(layer.Columns - 1, layer.Rows - 1, layer.Mask.Kind == MaskKind.Blur ? 1 : 0, 0);
            c.C = place.ToFloat4();
            c.D = shown.ToFloat4();
            c.E = new Float4(radius > 0.5 ? radius : 0, 0, 0, 0);
            gpu.Draw("Cells", ref c, true, scratch[layer.Slot].View);
        }

        /// <summary>Sets the rectangle to draw; false if it lies outside of the canvas.</summary>
        static bool Cover(Scene scene, ref Constants c, Area area)
        {
            Area visible = area.Outward().Intersect(new Area(0, 0, scene.Width, scene.Height));
            c.Quad = visible.ToFloat4();
            return !visible.IsEmpty;
        }

        // ------------------------------------------------------------------ Cursor

        void Pointer(Scene scene, ZoomTransform zoom, double time)
        {
            CursorStyle style = scene.Project.CursorStyle;
            if (!style.Visible || !(scene.HasCursor || style.ShowClicks)) return;
            CursorState state = scene.Cursor.StateAt(time);
            foreach (Ripple r in state.Ripples) DrawRipple(scene, zoom.Apply(scene.Screen.Point(r.Position)), r.Progress, zoom.Scale);
            if (!scene.HasCursor || state.Opacity <= 0.004) return;

            Vec tip = zoom.Apply(scene.Screen.Point(state.Position));
            double height = Math.Max(4, scene.CursorHeight * zoom.Scale * state.PressScale), around = height * 0.3 + 4;
            Constants c = NewConstants(scene);
            if (!Cover(scene, ref c, new Area(tip.X - around, tip.Y - around, tip.X + height * 0.6 + around, tip.Y + height + around))) return;
            c.A = new Float4(tip.X, tip.Y, height, state.Opacity);
            gpu.Draw("Cursor", ref c, true);
        }

        void DrawRipple(Scene scene, Vec center, double progress, double zoom)
        {
            double u = Maths.Clamp(progress, 0, 1), rest = 1 - u;
            double largest = Math.Max(6, scene.CursorHeight * 0.95) * zoom, r = largest * (0.28 + 0.72 * (1 - rest * rest * rest));
            Rgba color = scene.Project.CursorStyle.ClickColor;
            double alpha = Maths.Sane(color.A, 0, 1, 0.55);
            Constants c = NewConstants(scene);
            if (!Cover(scene, ref c, new Area(center.X, center.Y, center.X, center.Y).Inset(-r - 2))) return;
            c.A = new Float4(center.X, center.Y, r, Math.Max(1.5, largest * 0.085));
            c.B = new Float4(alpha * 0.6 * Math.Pow(rest, 1.6), Math.Min(1, alpha * 1.35) * Math.Pow(rest, 1.15), 0, 0);
            c.C = Linear(color);
            gpu.Draw("Ripple", ref c, true);
        }

        // ------------------------------------------------------------------ Camera

        void CameraBubble(Scene scene, Resampling picture)
        {
            CameraStyle style = scene.Project.CameraStyle;
            Area place = scene.Camera.Value;
            double radius = scene.CameraRadius;
            if (style.Shadow) DrawShadow(scene, place.Offset(0, place.Width * 0.022), radius, Math.Max(2, place.Width * 0.045), 0.42);
            Constants c = NewConstants(scene);
            Columns(ref c, picture, CameraRows, radius);

            double border = Maths.Sane(style.BorderWidth, 0, 60, 0) * scene.Unit;
            if (border < 0.5) return;
            Cover(scene, ref c, place);
            c.A = place.ToFloat4();
            c.B = new Float4(radius, place.Width - 2 * border > 1 ? border : 0, 0, 0);
            c.C = Linear(style.BorderColor);
            gpu.Draw("Fill", ref c, true);
        }
    }
}
