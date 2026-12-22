using System;
using System.Collections.Generic;
using Kadraj.Characters;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>
    /// Draws the frames of a scene: background, shadow, screen with round corners, masks, clicks, cursor, camera. Where
    /// they lie says the pose of the moment. Only the background is kept between frames, unless it is the recording itself.
    /// One renderer is used by one thread at a time.
    /// </summary>
    sealed class FrameRenderer : IDisposable
    {
        // Slots of the intermediate surfaces; every mask has one more.
        const int ScreenRows = 0, CameraRows = 1, BlurFrom = 2, BlurTo = 3, MaskRows = 4, WholeCamera = 5, FirstMask = 6;

        readonly Gpu gpu;
        readonly KeyOverlay keys;
        readonly SubtitleOverlay subtitles;
        readonly Resampler resampler;
        CharacterPainter characters;
        Surface baseLayer, plain, photo, grained;
        object[] baseKey, plainKey, photoKey;

        public FrameRenderer(Gpu gpu)
        {
            this.gpu = gpu;
            keys = new KeyOverlay(gpu);
            subtitles = new SubtitleOverlay(gpu);
            resampler = new Resampler(gpu);
        }

        public void Dispose()
        {
            resampler.Dispose();
            foreach (Surface s in new[] { baseLayer, plain, photo, grained }) if (s != null) s.Dispose();
            baseLayer = plain = photo = grained = null;
            baseKey = plainKey = photoKey = null;
            if (characters != null) characters.Dispose();
            characters = null;
            keys.Dispose();
            subtitles.Dispose();
        }

        /// <param name="screen">The decoded picture for this moment; null = none.</param>
        /// <param name="camera">The same from the film of the camera. Not needed if the face is in the film of the screen, or for a character.</param>
        /// <param name="time">SOURCE seconds</param>
        /// <param name="target">A canvas of the scene's size</param>
        public void Draw(Scene scene, VideoPicture screen, VideoPicture camera, double time, Surface target)
        {
            lock (gpu.Sync)
            {
                Pose pose = scene.PoseAt(time);
                ZoomTransform zoom = pose.Zoom;
                bool isFaceInFilm = scene.Project.IsFaceInFilm;
                if (isFaceInFilm) camera = screen;
                bool isFilled = scene.Project.Style.Background.Kind == BackgroundKind.Video;
                Surface background = isFilled ? null : pose.Still != null ? BaseLayer(scene, pose.Still) : Plain(scene);

                // What needs targets of its own comes first.
                Surface fading = null;
                Resampling picture = new Resampling(), face = new Resampling();
                Area shown = new Area(), frame = new Area();
                List<MaskLayer> masks = null, faceMasks = null;
                if (screen != null && !screen.IsEmpty && pose.HasScreen)
                {
                    Area crop = scene.Crop;
                    Area source = new Area(crop.Left * screen.VisibleWidth, crop.Top * screen.VisibleHeight,
                        crop.Right * screen.VisibleWidth, crop.Bottom * screen.VisibleHeight);
                    shown = Fit(source.Width * screen.Looks.PixelAspect, source.Height, pose.Picture);
                    frame = pose.Frame.Intersect(shown);
                    masks = Masks(scene, screen, crop, shown, time, FirstMask);
                    if (isFilled) background = Filling(scene, r => resampler.Rows(r, screen, ScreenRows), source, source.Width * screen.Looks.PixelAspect / source.Height, shown, masks);
                    picture = new Resampling(source, shown, false, scene.Width, scene.Height, frame);
                    resampler.Rows(picture, screen, ScreenRows);
                }
                if (camera != null && !camera.IsEmpty && pose.HasCamera)
                {
                    // The middle of the picture, as much of it as its place has room for.
                    double aspect = pose.Camera.Width / pose.Camera.Height / camera.Looks.PixelAspect, w = camera.VisibleWidth * scene.Face.Width, h = camera.VisibleHeight * scene.Face.Height;
                    double usedWidth = Math.Min(w, h * aspect), usedHeight = Math.Min(h, w / aspect);
                    double x = scene.Face.CenterX * camera.VisibleWidth, y = scene.Face.CenterY * camera.VisibleHeight;
                    Area source = new Area(x - usedWidth / 2, y - usedHeight / 2, x + usedWidth / 2, y + usedHeight / 2);
                    // A camera shows its own user as a mirror does. In a film everybody has seen the face as it is.
                    face = new Resampling(source, pose.Camera, scene.Project.CameraStyle.Mirror && !isFaceInFilm, scene.Width, scene.Height, pose.Camera);
                    resampler.Rows(face, camera, CameraRows);
                    // What is covered in the film stays covered here.
                    if (isFaceInFilm)
                        faceMasks = Masks(scene, camera, new Area(source.Left / camera.VisibleWidth, source.Top / camera.VisibleHeight, source.Right / camera.VisibleWidth, source.Bottom / camera.VisibleHeight),
                            pose.Camera, time, FirstMask + (masks != null ? masks.Count : 0));
                    if (faceMasks != null && face.IsVisible && pose.CameraOpacity < 0.999) fading = Covered(scene, pose, face, faceMasks);
                }
                Surface character = null;
                Area stage = new Area();
                bool isCharacter = scene.Project.Character != null && pose.HasCamera;
                if (isCharacter)
                {
                    if (scene.Motion != null) character = Character(scene, pose, time, out stage);
                    if (pose.CameraOpacity < 0.999) fading = Together(scene, pose, character, stage);
                }

                gpu.Begin(target.Target, target.Width, target.Height);
                Constants c = NewConstants(scene);
                c.Quad = new Float4(0, 0, scene.Width, scene.Height);
                c.A = new Float4(1 / (zoom.Scale * scene.Width), 1 / (zoom.Scale * scene.Height),
                    -zoom.X / (zoom.Scale * scene.Width), -zoom.Y / (zoom.Scale * scene.Height));
                c.B = new Float4(1, 0, 0, 0);
                c.C = new Float4(0, 0, 0, 1);
                if (background != null) gpu.Draw("Copy", ref c, false, background.View);
                else gpu.Draw("Solid", ref c, false);
                // While things move their shadows cannot come from a picture that is kept.
                bool hasShadows = pose.Still != null && !isFilled;
                if (!hasShadows && pose.HasScreen) ScreenShadow(scene, pose.Frame, pose.Radius, zoom.Scale, 1);
                if (!hasShadows && pose.Framing > 0) ScreenShadow(scene, pose.Camera, pose.CameraRadius, 1, pose.Framing * pose.CameraOpacity);

                double radius = Math.Min(pose.Radius, Math.Min(frame.Width, frame.Height) / 2);
                if (picture.IsVisible)
                {
                    c = NewConstants(scene);
                    resampler.Columns(ref c, picture, ScreenRows, radius);
                }
                if (masks != null) foreach (MaskLayer m in masks) DrawMask(m, m.Place, frame, radius, scene.Width, scene.Height);
                if (pose.HasScreen) Pointer(scene, pose, frame, radius, time);
                if (isCharacter) CharacterPicture(scene, pose, character, stage, fading);
                else if (pose.HasCamera) CameraPicture(scene, pose, face, faceMasks, fading);
                keys.Draw(scene, time);
                subtitles.Draw(scene, time);
                gpu.End();
            }
        }

        /// <summary>
        /// A picture in place of a film: a screenshot on its background. If the scene gives it as many pixels as it has, they
        /// come out as they went in, except in its round corners.
        /// </summary>
        /// <param name="picture">All of it is shown. The masks of the project are not looked at.</param>
        /// <param name="target">A canvas of the scene's size</param>
        public void Draw(Scene scene, Surface picture, Surface target)
        {
            lock (gpu.Sync)
            {
                Arrangement still = scene.PoseAt(0).Still;
                Area source = new Area(0, 0, picture.Width, picture.Height), frame = still.Screen.Value;
                bool isFilled = scene.Project.Style.Background.Kind == BackgroundKind.Video;
                Surface background = isFilled ? Filling(scene, r => resampler.Rows(r, picture, ScreenRows), source, source.Width / source.Height, frame, null) : BaseLayer(scene, still);
                Resampling whole = new Resampling(source, frame, false, scene.Width, scene.Height);
                resampler.Rows(whole, picture, ScreenRows);

                gpu.Begin(target.Target, target.Width, target.Height);
                Constants c = NewConstants(scene);
                c.Quad = new Float4(0, 0, scene.Width, scene.Height);
                c.A = new Float4(1.0 / scene.Width, 1.0 / scene.Height, 0, 0);
                c.B = new Float4(1, 0, 0, 0);
                c.C = new Float4(0, 0, 0, 1);
                gpu.Draw("Copy", ref c, false, background.View);
                if (isFilled) ScreenShadow(scene, frame, still.ScreenRadius, 1, 1);
                c = NewConstants(scene);
                resampler.Columns(ref c, whole, ScreenRows, still.ScreenRadius);
                gpu.End();
            }
        }

        /// <summary>Converts a finished canvas to the two planes that video encoders take.</summary>
        /// <param name="chroma">Zero: only the brightness is wanted.</param>
        public static void ToNv12(Gpu gpu, Surface canvas, IntPtr luma, IntPtr chroma)
        {
            lock (gpu.Sync)
            {
                Constants c = new Constants();
                gpu.Begin(luma, canvas.Width, canvas.Height);
                c.SetCanvas(canvas.Width, canvas.Height);
                c.Quad = new Float4(0, 0, canvas.Width, canvas.Height);
                gpu.Draw("Luma", ref c, false, canvas.Raw);
                if (chroma != IntPtr.Zero)
                {
                    gpu.Begin(chroma, canvas.Width / 2, canvas.Height / 2);
                    c.SetCanvas(canvas.Width / 2, canvas.Height / 2);
                    c.Quad = new Float4(0, 0, canvas.Width / 2, canvas.Height / 2);
                    gpu.Draw("Chroma", ref c, false, canvas.Raw);
                }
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

        // ------------------------------------------------------------------ Background

        /// <summary>Background and shadows of an arrangement: they only change with the settings and with the layout.</summary>
        Surface BaseLayer(Scene scene, Arrangement a)
        {
            StyleSettings style = scene.Project.Style;
            Area? screen = a.Screen, camera = a.Kind == LayoutKind.Split ? a.Camera : null;
            object[] key = { scene.Width, scene.Height, screen, a.ScreenRadius, camera, style.ShadowOpacity, style.ShadowRadius, Json.Copy(style.Background) };
            if (baseLayer != null && SameKey(key, baseKey)) return baseLayer;

            Surface result;
            if (HasPlain(scene))
            {
                result = gpu.CreateCanvas(scene.Width, scene.Height);
                gpu.Context.CopyResource(result.Texture, plain.Texture);
            }
            else result = Background(scene);
            gpu.Begin(result.Target, scene.Width, scene.Height);
            if (screen.HasValue) ScreenShadow(scene, screen.Value, a.ScreenRadius, 1, 1);
            if (camera.HasValue) ScreenShadow(scene, camera.Value, a.CameraRadius, 1, 1);
            gpu.End();
            if (baseLayer != null) baseLayer.Dispose();
            baseLayer = result;
            baseKey = key;
            return result;
        }

        bool HasPlain(Scene scene)
        {
            return plain != null && SameKey(new object[] { scene.Width, scene.Height, scene.Project.Style.Background }, plainKey);
        }

        /// <summary>The background alone. Only videos whose layout changes need it.</summary>
        Surface Plain(Scene scene)
        {
            if (HasPlain(scene)) return plain;
            if (plain != null) plain.Dispose();
            plain = null;
            plain = Background(scene);
            plainKey = new object[] { scene.Width, scene.Height, Json.Copy(scene.Project.Style.Background) };
            return plain;
        }

        Surface Background(Scene scene)
        {
            BackgroundStyle background = scene.Project.Style.Background;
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
                Surface rough = gpu.CreateCanvas(scene.Width, scene.Height);
                gpu.Begin(rough.Target, scene.Width, scene.Height);
                Grain(scene, grain, result);
                result.Dispose();
                result = rough;
            }
            gpu.End();
            return result;
        }

        /// <summary>A background with film grain, onto a target of the canvas's size.</summary>
        void Grain(Scene scene, double amount, Surface background)
        {
            Constants c = NewConstants(scene);
            c.Quad = new Float4(0, 0, scene.Width, scene.Height);
            c.A = new Float4(Math.Max(1, scene.Unit * 1.3), 0.06 + amount * 0.5, 0, 0);
            gpu.Draw("Grain", ref c, false, background.View);
        }

        /// <summary>A wide, soft shadow slightly below the screen, and a tight one that defines its edge.</summary>
        /// <param name="scale">That of the whole canvas</param>
        /// <param name="strength">0 ... 1</param>
        void ScreenShadow(Scene scene, Area frame, double radius, double scale, double strength)
        {
            StyleSettings style = scene.Project.Style;
            double opacity = Maths.Sane(style.ShadowOpacity, 0, 1, 0) * strength, reach = Maths.Sane(style.ShadowRadius, 0, 300, 0) * scene.Unit;
            if (opacity <= 0.001 || frame.Width < 1 || frame.Height < 1) return;
            if (reach > 0.5) DrawShadow(scene, frame.Offset(0, reach * 0.3 * scale), radius, reach * 0.5 * scale, opacity);
            DrawShadow(scene, frame.Offset(0, scene.Unit * scale), radius, Math.Max(1, 2.5 * scene.Unit) * scale, opacity * 0.45);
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
                resampler.Rows(r, source, ScreenRows);
                photo = gpu.CreateCanvas(width, height);
                gpu.Begin(photo.Target, width, height);
                Constants c = new Constants();
                c.SetCanvas(width, height);
                resampler.Columns(ref c, r, ScreenRows, 0);
            }
            return photo;
        }

        /// <summary>Large blurs work on a smaller copy: nobody sees the difference, and slow cards stay alive.</summary>
        Surface Blurred(Surface picture, double sigma)
        {
            double shrink = Math.Max(1, sigma / 5);
            int w = (int)Math.Max(1, Math.Round(picture.Width / shrink)), h = (int)Math.Max(1, Math.Round(picture.Height / shrink));
            Resampling r = new Resampling(new Area(0, 0, picture.Width, picture.Height), new Area(0, 0, w, h), false, w, h);
            resampler.Rows(r, picture, ScreenRows);
            // Reading stops at the border of the surface: these two have to have exactly the size of the copy.
            Surface from = resampler.Exactly(BlurFrom, w, h), to = resampler.Exactly(BlurTo, w, h);
            gpu.Begin(from.Target, w, h);
            Constants c = new Constants();
            c.SetCanvas(w, h);
            resampler.Columns(ref c, r, ScreenRows, 0);
            return Blur(from, to, sigma * w / picture.Width);
        }

        /// <param name="sigma">In pixels of these surfaces, which have the same size</param>
        /// <returns>The one that holds the result</returns>
        Surface Blur(Surface from, Surface to, double sigma)
        {
            int w = from.Width, h = from.Height;
            Constants c = new Constants();
            c.SetCanvas(w, h);
            c.Quad = new Float4(0, 0, w, h);
            for (int pass = 0; pass < 2; pass++)
            {
                gpu.Begin(to.Target, w, h);
                c.A = new Float4(pass == 0 ? 1.0 / w : 0, pass == 0 ? 0 : 1.0 / h, sigma, Math.Ceiling(sigma * 3));
                gpu.Draw("Blur", ref c, false, from.View);
                Surface swap = from;
                from = to;
                to = swap;
            }
            return from;
        }

        /// <summary>How much of its light the recording keeps as a background: it has to stand out against itself.</summary>
        const double Dimmed = 0.6;

        /// <summary>
        /// The recording itself, filling the canvas, blurred and a little darker. The result is small and is enlarged when
        /// it is drawn. What is masked is so here too, and before the blur.
        /// </summary>
        /// <param name="rows">Brings the picture to its new width</param>
        /// <param name="source">The shown part of the picture, and its width / height as one sees it</param>
        /// <param name="shown">Where that part lies on the canvas: the masks are there</param>
        Surface Filling(Scene scene, Action<Resampling> rows, Area source, double aspect, Area shown, List<MaskLayer> masks)
        {
            BackgroundStyle style = scene.Project.Style.Background;
            double sigma = Maths.Sane(style.VideoBlur ?? BackgroundStyle.UsualVideoBlur, 10, 60, BackgroundStyle.UsualVideoBlur) * scene.Unit, shrink = Math.Max(1, sigma / 5);
            int w = (int)Math.Max(1, Math.Round(scene.Width / shrink)), h = (int)Math.Max(1, Math.Round(scene.Height / shrink));
            double width = Math.Max(w, h * aspect), height = Math.Max(h, w / aspect);
            Area all = new Area((w - width) / 2, (h - height) / 2, (w + width) / 2, (h + height) / 2);
            Resampling r = new Resampling(source, all, false, w, h);
            rows(r);
            Surface from = resampler.Exactly(BlurFrom, w, h), to = resampler.Exactly(BlurTo, w, h);
            gpu.Begin(from.Target, w, h);
            Constants c = new Constants();
            c.SetCanvas(w, h);
            resampler.Columns(ref c, r, ScreenRows, 0);
            if (masks != null)
                foreach (MaskLayer m in masks)
                {
                    Vec a = all.Point(shown.Fraction(new Vec(m.Place.Left, m.Place.Top))), b = all.Point(shown.Fraction(new Vec(m.Place.Right, m.Place.Bottom)));
                    // Two pixels more on each side: those are mixed from both.
                    DrawMask(m, new Area(a.X - 2, a.Y - 2, b.X + 2, b.Y + 2), new Area(0, 0, w, h), 0, w, h);
                }
            Surface result = Blur(from, to, sigma * w / scene.Width);
            c = new Constants();
            c.SetCanvas(w, h);
            c.Quad = new Float4(0, 0, w, h);
            c.C = new Float4(0, 0, 0, 1 - Dimmed);
            gpu.Begin(result.Target, w, h);
            gpu.Draw("Solid", ref c, true);

            double grain = Maths.Sane(style.Grain ?? 0, 0, 1, 0);
            if (grain <= 0.004) return result;
            if (grained == null || grained.Width != scene.Width || grained.Height != scene.Height)
            {
                if (grained != null) grained.Dispose();
                grained = null;
                grained = gpu.CreateCanvas(scene.Width, scene.Height);
            }
            gpu.Begin(grained.Target, scene.Width, scene.Height);
            Grain(scene, grain, result);
            return grained;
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
        /// <param name="crop">The part of the film that is shown, in fractions of it</param>
        /// <param name="shown">Where that part lies on the canvas</param>
        /// <param name="slot">The first free intermediate surface</param>
        List<MaskLayer> Masks(Scene scene, VideoPicture screen, Area crop, Area shown, double time, int slot)
        {
            List<MaskLayer> layers = null;
            foreach (Mask mask in scene.Project.Masks)
            {
                if (time < mask.Start || time >= mask.End || !Maths.IsFinite(mask.X + mask.Y + mask.Width + mask.Height)) continue;
                Area area = new Area(mask.X, mask.Y, mask.X + mask.Width, mask.Y + mask.Height).Intersect(crop);
                if (area.IsEmpty) continue;
                Area source = new Area(area.Left * screen.VisibleWidth, area.Top * screen.VisibleHeight,
                    area.Right * screen.VisibleWidth, area.Bottom * screen.VisibleHeight);
                // Cells are square where the picture is shown.
                double aspect = screen.Looks.PixelAspect, cell = Math.Min(screen.VisibleWidth * aspect, screen.VisibleHeight) * (0.012 + 0.033 * Maths.Sane(mask.Strength, 0, 1, 0.5));
                MaskLayer layer = new MaskLayer();
                layer.Mask = mask;
                // One cell is the average of everything: a plain colour that fits the surroundings.
                int most = mask.Kind == MaskKind.Cover ? 1 : 200;
                layer.Columns = (int)Maths.Clamp(Maths.Round(source.Width * aspect / cell), 1, most);
                layer.Rows = (int)Maths.Clamp(Maths.Round(source.Height / cell), 1, most);
                Vec p0 = shown.Point(crop.Fraction(new Vec(area.Left, area.Top))), p1 = shown.Point(crop.Fraction(new Vec(area.Right, area.Bottom)));
                layer.Place = new Area(p0.X, p0.Y, p1.X, p1.Y);
                if (layers == null) layers = new List<MaskLayer>();
                layer.Slot = slot + layers.Count;

                resampler.Average(new Resampling(source, new Area(0, 0, layer.Columns, layer.Rows), false, layer.Columns, layer.Rows), screen, MaskRows, layer.Slot);
                layers.Add(layer);
            }
            return layers;
        }

        /// <param name="place">Of the masked area on the current target, which has this width and height</param>
        void DrawMask(MaskLayer layer, Area place, Area frame, double radius, int width, int height)
        {
            Constants c = new Constants();
            c.SetCanvas(width, height);
            Area visible = place.Outward().Intersect(new Area(0, 0, width, height));
            if (visible.IsEmpty) return;
            c.Quad = visible.ToFloat4();
            c.A = new Float4(layer.Columns / place.Width, layer.Rows / place.Height,
                -place.Left * layer.Columns / place.Width, -place.Top * layer.Rows / place.Height);
            c.B = new Float4(layer.Columns - 1, layer.Rows - 1, layer.Mask.Kind == MaskKind.Blur ? 1 : 0, 0);
            c.C = place.ToFloat4();
            c.D = frame.ToFloat4();
            c.E = new Float4(radius > 0.5 ? radius : 0, 0, 0, 0);
            gpu.Draw("Cells", ref c, true, resampler[layer.Slot].View);
        }

        /// <summary>Sets the rectangle to draw; false if it lies outside of the canvas.</summary>
        static bool Cover(Scene scene, ref Constants c, Area area)
        {
            Area visible = area.Outward().Intersect(new Area(0, 0, scene.Width, scene.Height));
            c.Quad = visible.ToFloat4();
            return !visible.IsEmpty;
        }

        // ------------------------------------------------------------------ Cursor

        void Pointer(Scene scene, Pose pose, Area frame, double radius, double time)
        {
            CursorStyle style = scene.Project.CursorStyle;
            if (!style.Visible || !(scene.HasCursor || style.ShowClicks)) return;
            CursorState state = scene.Cursor.StateAt(time);
            // Beside a camera the cursor does not leave its frame, as on a real screen.
            double size = scene.CursorScale * pose.Picture.Width;
            Area limit = pose.Cut > 0 ? frame.Inset(-3 * size * (1 - pose.Cut)) : new Area(-100000, -100000, 100000, 100000);
            if (pose.Cut <= 0) radius = 0;
            foreach (Ripple r in state.Ripples)
            {
                // Clicks beside the shown part are no part of the picture.
                Vec p = r.Position;
                if (p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1) DrawRipple(scene, pose.Picture.Point(p), r.Progress, Math.Max(6 * pose.Scale, size * 0.95), limit, radius);
            }
            if (!scene.HasCursor || state.Opacity <= 0.004) return;

            Vec tip = pose.Picture.Point(state.Position);
            double height = Math.Max(4, size * state.PressScale), around = height * 0.3 + 4;
            Constants c = NewConstants(scene);
            if (!Cover(scene, ref c, new Area(tip.X - around, tip.Y - around, tip.X + height * 0.6 + around, tip.Y + height + around).Intersect(limit))) return;
            c.A = new Float4(tip.X, tip.Y, height, state.Opacity);
            c.E = limit.ToFloat4();
            c.F = new Float4(radius, 0, 0, 0);
            gpu.Draw("Cursor", ref c, true);
        }

        void DrawRipple(Scene scene, Vec center, double progress, double largest, Area limit, double radius)
        {
            double u = Maths.Clamp(progress, 0, 1), rest = 1 - u;
            double r = largest * (0.28 + 0.72 * (1 - rest * rest * rest));
            Rgba color = scene.Project.CursorStyle.ClickColor;
            double alpha = Maths.Sane(color.A, 0, 1, 0.55);
            Constants c = NewConstants(scene);
            if (!Cover(scene, ref c, new Area(center.X, center.Y, center.X, center.Y).Inset(-r - 2).Intersect(limit))) return;
            c.A = new Float4(center.X, center.Y, r, Math.Max(1.5, largest * 0.085));
            c.B = new Float4(alpha * 0.6 * Math.Pow(rest, 1.6), Math.Min(1, alpha * 1.35) * Math.Pow(rest, 1.15), 0, 0);
            c.C = Linear(color);
            c.E = limit.ToFloat4();
            c.F = new Float4(radius, 0, 0, 0);
            gpu.Draw("Ripple", ref c, true);
        }

        // ------------------------------------------------------------------ Camera

        static double RadiusOf(Pose pose)
        {
            return Math.Min(pose.CameraRadius, Math.Min(pose.Camera.Width, pose.Camera.Height) / 2);
        }

        /// <summary>
        /// The camera and what covers parts of it, on a canvas of their own and as if it did not fade. They have to fade as
        /// one picture: a mask that is half there would show what it hides.
        /// </summary>
        Surface Covered(Scene scene, Pose pose, Resampling picture, List<MaskLayer> masks)
        {
            Surface whole = resampler.Exactly(WholeCamera, scene.Width, scene.Height);
            gpu.Begin(whole.Target, scene.Width, scene.Height);
            Constants c = NewConstants(scene);
            c.Quad = new Float4(0, 0, scene.Width, scene.Height);
            gpu.Draw("Solid", ref c, false);
            double radius = RadiusOf(pose);
            resampler.Columns(ref c, picture, CameraRows, radius);
            foreach (MaskLayer m in masks) DrawMask(m, m.Place, pose.Camera, radius, scene.Width, scene.Height);
            return whole;
        }

        /// <param name="fading">See Covered; null while it does not fade, or has no masks</param>
        void CameraPicture(Scene scene, Pose pose, Resampling picture, List<MaskLayer> masks, Surface fading)
        {
            // Without a picture a bubble is left out, but a place of its own beside the screen must not stay empty.
            if (!picture.IsVisible && pose.Framing == 0) return;
            Area place = pose.Camera;
            double radius = RadiusOf(pose), opacity = pose.CameraOpacity;
            BubbleShadow(scene, pose);
            Constants c = NewConstants(scene);
            if (fading != null)
            {
                Cover(scene, ref c, place);
                c.A = new Float4(1.0 / scene.Width, 1.0 / scene.Height, 0, 0);
                c.B = new Float4(opacity, 0, 0, 0);
                gpu.Draw("Copy", ref c, true, fading.View);
                masks = null;
            }
            else if (picture.IsVisible) resampler.Columns(ref c, picture, CameraRows, radius, opacity);
            else
            {
                Cover(scene, ref c, place);
                c.A = place.ToFloat4();
                c.B = new Float4(radius, 0, 0, 0);
                c.C = new Float4(0.01, 0.01, 0.012, opacity);
                gpu.Draw("Fill", ref c, true);
            }
            if (masks != null) foreach (MaskLayer m in masks) DrawMask(m, m.Place, place, radius, scene.Width, scene.Height);

            CameraBorder(scene, pose, opacity);
        }

        /// <summary>Over the screen the camera has a shadow of its own.</summary>
        void BubbleShadow(Scene scene, Pose pose)
        {
            double own = pose.Framing < 0 ? 0 : (1 - pose.Framing) * pose.CameraOpacity * CardOf(scene, pose), width = pose.Camera.Width;
            if (scene.Project.CameraStyle.Shadow && own > 0) DrawShadow(scene, pose.Camera.Offset(0, width * 0.022), RadiusOf(pose), Math.Max(2, width * 0.045), 0.42 * own);
        }

        /// <summary>In pixels; 0: there is none</summary>
        static double BorderOf(Scene scene, Pose pose)
        {
            double border = Maths.Sane(scene.Project.CameraStyle.BorderWidth, 0, 60, 0) * scene.Unit * pose.Border;
            return border < 0.5 ? 0 : border;
        }

        void CameraBorder(Scene scene, Pose pose, double opacity)
        {
            double border = BorderOf(scene, pose);
            Area place = pose.Camera;
            Constants c = NewConstants(scene);
            if (border == 0 || !Cover(scene, ref c, place)) return;
            c.A = place.ToFloat4();
            c.B = new Float4(RadiusOf(pose), Math.Min(place.Width, place.Height) - 2 * border > 1 ? border : 0, 0, 0);
            c.C = Linear(scene.Project.CameraStyle.BorderColor);
            c.C.W *= (float)opacity;
            gpu.Draw("Fill", ref c, true);
        }

        // ------------------------------------------------------------------ A character in place of the camera

        /// <summary>
        /// Waits until a character is ready to be drawn. Otherwise only its card is seen until then, and somebody else has to get
        /// it ready.
        /// </summary>
        public bool IsPatient = true;

        /// <summary>How much of a card is behind it. One that has none gets it where a camera would have a place of its own.</summary>
        static double CardOf(Scene scene, Pose pose)
        {
            return scene.Project.IsCutOut ? pose.Ground : 1;
        }

        /// <summary>What it does at this moment, on a surface of its own.</summary>
        /// <param name="stage">Where that belongs on the canvas</param>
        Surface Character(Scene scene, Pose pose, double time, out Area stage)
        {
            // The mouse may point at something beside the shown part: this is where all of the recording would lie.
            Area? whole = null;
            if (pose.HasScreen)
            {
                double w = pose.Picture.Width / scene.Crop.Width, h = pose.Picture.Height / scene.Crop.Height, x = pose.Picture.Left - scene.Crop.Left * w, y = pose.Picture.Top - scene.Crop.Top * h;
                whole = new Area(x, y, x + w, y + h);
            }
            // The body ends at the border. Ears and paws reach over it.
            double backing = CardOf(scene, pose), border = BorderOf(scene, pose) * backing;
            Area card = pose.Camera.Inset(border);
            CharacterStyle style = scene.Project.Character;
            Figure figure = Cast.Of(style, scene.Motion.Folder);
            if (!IsPatient && !figure.IsReady)
            {
                stage = new Area();
                return null;
            }
            if (characters == null) characters = new CharacterPainter(gpu);
            return characters.Draw(figure, Cast.LookOf(style), scene.Motion.At(time).Seen(whole, card), card, Math.Max(0, RadiusOf(pose) - border), scene.Width, scene.Height, out stage, backing);
        }

        /// <summary>Its card, the border and the character itself</summary>
        void Card(Scene scene, Pose pose, Surface character, Area stage)
        {
            double card = CardOf(scene, pose);
            Constants c = NewConstants(scene);
            if (card > 0 && Cover(scene, ref c, pose.Camera))
            {
                CharacterPainter.DrawCard(gpu, ref c, Cast.LookOf(scene.Project.Character), pose.Camera, RadiusOf(pose), card);
                CameraBorder(scene, pose, card);
            }
            if (character == null) return;
            if (card < 1) Halo(scene, pose, stage, 1 - card);
            c = NewConstants(scene);
            CharacterPainter.DrawPicture(gpu, ref c, character, stage);
        }

        /// <summary>What a card has around it, for somebody without one: the shadow, and the border as a line along the outline.</summary>
        void Halo(Scene scene, Pose pose, Area stage, double much)
        {
            CameraStyle style = scene.Project.CameraStyle;
            double side = pose.Camera.Width, line = BorderOf(scene, pose) * much, soft = Math.Max(1.5, side * 0.035), fall = side * 0.02, shadow = style.Shadow ? 0.5 * much : 0;
            Constants c = NewConstants(scene);
            if (line == 0 && shadow == 0 || !Cover(scene, ref c, stage.Inset(-line - fall - 2.5 * soft))) return;
            CharacterPainter.DrawHalo(gpu, ref c, characters.Outline, stage, scene.Width, scene.Height, line, Linear(style.BorderColor), soft, fall, shadow);
        }

        /// <summary>The same as one picture, which can fade: otherwise the card would be seen through the character.</summary>
        Surface Together(Scene scene, Pose pose, Surface character, Area stage)
        {
            Surface whole = resampler.Exactly(WholeCamera, scene.Width, scene.Height);
            gpu.Begin(whole.Target, scene.Width, scene.Height);
            Constants c = NewConstants(scene);
            c.Quad = new Float4(0, 0, scene.Width, scene.Height);
            c.C = new Float4();
            gpu.Draw("Solid", ref c, false);
            Card(scene, pose, character, stage);
            return whole;
        }

        /// <param name="fading">See Together; null while it does not fade</param>
        void CharacterPicture(Scene scene, Pose pose, Surface character, Area stage, Surface fading)
        {
            BubbleShadow(scene, pose);
            if (fading == null)
            {
                Card(scene, pose, character, stage);
                return;
            }
            Constants c = NewConstants(scene);
            c.Quad = new Float4(0, 0, scene.Width, scene.Height);
            c.A = new Float4(1.0 / scene.Width, 1.0 / scene.Height, 0, 0);
            c.B = new Float4(pose.CameraOpacity, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, fading.View);
        }
    }
}
