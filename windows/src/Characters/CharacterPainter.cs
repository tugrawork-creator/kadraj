using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Kadraj.Interop;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Characters
{
    /// <summary>The numbers that Characters.hlsl gets, in the same order.</summary>
    [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    unsafe struct FigureNumbers
    {
        public fixed float Bones[96];
        public Float4 Lens, Eye, Size;
        public fixed float Colors[64];
        public Float4 Lamp, Edge, Lids, Look, Voice, EyePlace, EyeShape, MouthPlace, EarFrom, EarTo, Card, CardMore, HeadBall, LeftBall, RightBall;
    }

    /// <summary>The same for a picture that the user has drawn</summary>
    [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct DrawingNumbers
    {
        public Float4 Place, Way, Sway, Frame, FrameMore;
    }

    /// <summary>
    /// Draws characters. Their triangles are made once and stay on the graphics card; a picture is one call with some forty
    /// thousand of them, so it costs next to nothing beside a game. MTA threads only.
    /// </summary>
    sealed class CharacterPainter : IDisposable
    {
        sealed class Body : IDisposable
        {
            public IntPtr Points, Corners, VertexShader, Shader;
            public int Count, WithoutHairs;
            /// <summary>Of an OwnFigure: its pictures as far as they have been needed, all of them in the same size (see SizeFor).</summary>
            public Surface[] Pictures = new Surface[OwnPictures.Faces];
            public int Size;

            public void DropPictures()
            {
                for (int i = 0; i < Pictures.Length; i++)
                {
                    if (Pictures[i] != null) Pictures[i].Dispose();
                    Pictures[i] = null;
                }
            }

            public void Dispose()
            {
                DropPictures();
                D3D.Release(ref Points);
                D3D.Release(ref Corners);
                D3D.Release(ref VertexShader);
                D3D.Release(ref Shader);
            }
        }

        readonly Gpu gpu;
        readonly Dictionary<Figure, Body> bodies = new Dictionary<Figure, Body>();
        /// <summary>Those of the user, the last one that was needed at the end. They can be changed as often as one likes, so only some stay.</summary>
        readonly List<OwnFigure> own = new List<OwnFigure>();
        const int MostOwn = 3;
        IntPtr layout, numbers, drawing, depthState, blendState, rasterizer;
        /// <summary>So many samples for each pixel, if the picture is not too large for that.</summary>
        uint samples;
        const int LargeForSamples = 2000000, FewSamples = 4;

        // What is drawn into. It only grows with the picture, or a zoom would need a new one for every frame.
        IntPtr colors, colorsTarget, depth, depthView;
        bool isMixed;
        Surface result, hairless;

        public CharacterPainter(Gpu gpu)
        {
            this.gpu = gpu;
        }

        /// <summary>How long it took to get the last new figure ready (ms), and how many triangles it has: for the tests.</summary>
        public double BuildTime { get; private set; }
        public int Triangles { get; private set; }

        /// <summary>
        /// The last picture for DrawHalo, if there was no card, or not all of it: without hairs. They are so thin that a line
        /// around them would only fray.
        /// </summary>
        public Surface Outline { get; private set; }

        unsafe void Prepare()
        {
            if (numbers != IntPtr.Zero) return;
            DepthDesc d = new DepthDesc();
            d.Enable = 1;
            d.WriteMask = 1;
            d.Comparison = 2;   // nearer than what is there
            d.FrontFail = d.FrontDepthFail = d.FrontPass = d.BackFail = d.BackDepthFail = d.BackPass = 1;
            d.FrontComparison = d.BackComparison = 8;
            depthState = gpu.Device.CreateDepthStencilState(ref d);
            BlendDesc b = new BlendDesc();
            b.Enable = 1;
            b.Source = b.SourceAlpha = 2;
            b.Destination = b.DestinationAlpha = 6;
            b.Operation = b.OperationAlpha = 1;
            b.WriteMask = 15;
            blendState = gpu.Device.CreateBlendState(ref b);
            RasterizerDesc r = new RasterizerDesc();
            r.FillMode = 3;
            r.CullMode = 3;
            r.FrontCounterClockwise = 1;
            r.DepthClip = 1;
            r.Multisample = 1;
            rasterizer = gpu.Device.CreateRasterizerState(ref r);
            foreach (uint n in new uint[] { 8, FewSamples, 2, 1 })
            {
                uint levels, depths;
                samples = n;
                if (gpu.Device.CheckMultisampleQualityLevels(D3D.FormatBgra8Srgb, n, out levels) >= 0 && levels > 0
                    && gpu.Device.CheckMultisampleQualityLevels(D3D.FormatDepth32, n, out depths) >= 0 && depths > 0) break;
            }
            // By the processor eight of them cost twice as much as four, and nobody sees it.
            if (gpu.IsSoftware) samples = Math.Min(samples, FewSamples);
            BufferDesc c = new BufferDesc();
            c.ByteWidth = (uint)sizeof(DrawingNumbers);
            c.Usage = D3D.UsageDynamic;
            c.BindFlags = D3D.BindConstant;
            c.CpuAccess = D3D.CpuWrite;
            drawing = gpu.Device.CreateBuffer(ref c, IntPtr.Zero);
            c.ByteWidth = (uint)sizeof(FigureNumbers);
            numbers = gpu.Device.CreateBuffer(ref c, IntPtr.Zero);
        }

        Body BodyOf(Figure figure)
        {
            Body b;
            if (bodies.TryGetValue(figure, out b)) return b;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            figure.GetReady();
            BuildTime = watch.Elapsed.TotalMilliseconds;
            float[] points = figure.Points;
            int[] corners = figure.Corners;
            Triangles = corners.Length / 3;
            b = new Body { Count = corners.Length, WithoutHairs = figure.BodyCorners };
            b.Points = gpu.CreateBuffer(points, points.Length * 4, D3D.BindVertex);
            b.Corners = gpu.CreateBuffer(corners, corners.Length * 4, D3D.BindIndex);
            b.VertexShader = Gpu.Compile(Figure.ShaderFile, figure.VertexShader, "vs_4_0", (code, length) =>
            {
                // All of them take the same corners.
                if (layout == IntPtr.Zero)
                {
                    InputElement[] elements =
                    {
                        new InputElement { Name = "PLACE", Format = D3D.FormatRgba32Float },
                        new InputElement { Name = "NORMAL", Format = D3D.FormatRgba32Float, Offset = 16 },
                    };
                    layout = gpu.Device.CreateInputLayout(elements, (uint)elements.Length, code, length);
                }
                return gpu.Device.CreateVertexShader(code, length, IntPtr.Zero);
            });
            b.Shader = Gpu.Compile(Figure.ShaderFile, figure.Shader, "ps_4_0", (code, length) => gpu.Device.CreatePixelShader(code, length, IntPtr.Zero));
            return bodies[figure] = b;
        }

        /// <summary>The picture for this pose, large enough for so many pixels.</summary>
        Surface PictureOf(OwnFigure figure, Body body, CharacterPose pose, double drawn)
        {
            own.Remove(figure);
            own.Add(figure);
            if (own.Count > MostOwn)
            {
                bodies[own[0]].Dispose();
                bodies.Remove(own[0]);
                own.RemoveAt(0);
            }
            int face = (int)figure.FaceOf(pose), size = figure.SizeFor(drawn);
            // The lower the number, the larger it is. One that is too large stays: the camera may be growing and shrinking.
            if (size < body.Size) body.DropPictures();
            if (size < body.Size || body.Pictures.All(p => p == null)) body.Size = size;
            return body.Pictures[face] ?? (body.Pictures[face] = figure.Upload(gpu, (OwnFace)face, body.Size));
        }

        void Resize(int width, int height)
        {
            const int step = 128;
            int w = (width + step - 1) / step * step, h = (height + step - 1) / step * step;
            if (result != null && w <= result.Width && h <= result.Height && (long)result.Width * result.Height <= 4L * w * h) return;
            Release();
            uint n = (long)w * h > LargeForSamples ? Math.Min(samples, FewSamples) : samples;
            isMixed = n > 1;
            TextureDesc d = new TextureDesc(w, h, D3D.FormatBgra8Srgb, D3D.BindTarget) { SampleCount = n };
            colors = gpu.CreateTexture(ref d, IntPtr.Zero);
            TargetViewDesc t = new TargetViewDesc();
            t.Format = D3D.FormatBgra8Srgb;
            t.Dimension = isMixed ? D3D.TargetMultisampled : D3D.DimensionTexture2D;
            colorsTarget = gpu.Device.CreateRenderTargetView(colors, ref t);
            d = new TextureDesc(w, h, D3D.FormatDepth32, D3D.BindDepth) { SampleCount = n };
            depth = gpu.CreateTexture(ref d, IntPtr.Zero);
            depthView = gpu.Device.CreateDepthStencilView(depth, IntPtr.Zero);
            result = gpu.CreateCanvas(w, h, true);
        }

        void Release()
        {
            D3D.Release(ref colorsTarget);
            D3D.Release(ref colors);
            D3D.Release(ref depthView);
            D3D.Release(ref depth);
            if (result != null) result.Dispose();
            if (hairless != null) hairless.Dispose();
            result = hairless = Outline = null;
        }

        /// <summary>What has been drawn so far as a picture that can be looked at.</summary>
        void Copy(Surface to)
        {
            if (isMixed) gpu.Context.ResolveSubresource(to.Texture, 0, colors, 0, D3D.FormatBgra8Srgb);
            else
            {
                Box all = new Box { Right = (uint)to.Width, Bottom = (uint)to.Height, Back = 1 };
                gpu.Context.CopySubresourceRegion(to.Texture, 0, 0, 0, 0, colors, 0, ref all);
            }
        }

        /// <summary>The height of the paws. In rest they lie on the lower edge of the card.</summary>
        const double Floor = -1.335;
        /// <summary>From where one sees it: how far away, and how high</summary>
        const double Distance = 6.2, EyeHeight = -0.25;

        /// <summary>
        /// How large a character is on a card (pixels per unit), and how far above the lower edge it sits. The card shows it up
        /// to the middle of its ears; the rest looks out at the top. If there is no room for that, it gets smaller.
        /// </summary>
        static double Fit(Figure f, Area card, double radius, double above, double below, out double lift)
        {
            double unit = 0;
            lift = 0;
            for (int i = 0; i < 3; i++)
            {
                double high = card.Height - lift;
                unit = Math.Min(Math.Min(high / 1.86, (high + above) / (f.Height + 0.05 - Floor)), card.Width / 1.62);
                // Where the edge is round it is higher at the paws. And at the end of the picture they need room themselves.
                double beside = 0.42 * unit - (card.Width / 2 - radius);
                lift = Math.Max(Math.Max(beside > 0 ? radius - Math.Sqrt(Math.Max(0, radius * radius - beside * beside)) : 0, 0.15 * unit - below), 0);
            }
            return unit;
        }

        /// <summary>
        /// Draws a character, transparent where it is not. The surface belongs to the painter and may be larger than the picture,
        /// which is in its upper left corner.
        /// </summary>
        /// <param name="card">Where the card lies on the canvas that the character looks out of</param>
        /// <param name="place">Where the picture belongs on that canvas (whole pixels)</param>
        /// <param name="backing">1: the card is there and cuts the character off. 0: it is not, the character stands there by itself.</param>
        public unsafe Surface Draw(Figure figure, Colouring colours, CharacterPose pose, Area card, double radius, int canvasWidth, int canvasHeight, out Area place, double backing = 1)
        {
            if (figure is OwnFigure) return Draw((OwnFigure)figure, pose, card, radius, canvasWidth, canvasHeight, out place, backing);
            double above = Math.Max(0, card.Top), below = canvasHeight - card.Bottom, lift, unit = Fit(figure, card, radius * backing, above, below, out lift), floor = card.Bottom - lift;
            // It may jump, but it stays within the card's sides.
            double left = Math.Max(card.Left, card.CenterX - 1.1 * unit), right = Math.Min(card.Right, card.CenterX + 1.1 * unit), over = above + 4;
            if (backing < 1)
            {
                left = card.CenterX - 1.4 * unit;
                right = card.CenterX + 1.4 * unit;
                // Its body ends in an arc. The closer it comes to the lower edge of the picture, the less of one: there it stands behind that edge.
                double arc = Math.Min(1.15 * unit, 5 * Math.Max(0, below)), wide = 1.30 * unit;
                card = Area.Lerp(new Area(card.CenterX - wide, card.Top, card.CenterX + wide, card.Bottom), card, backing);
                radius = arc + (radius - arc) * backing;
                over += arc;
            }
            place = new Area(left, floor - (figure.Height + 0.20 - Floor) * unit, right, Math.Max(card.Bottom, floor + 0.18 * unit)).Outward().Intersect(new Area(0, 0, canvasWidth, canvasHeight));
            if (place.IsEmpty) return null;
            int width = (int)place.Width, height = (int)place.Height;
            lock (gpu.Sync)
            {
                Prepare();
                Body body = BodyOf(figure);
                Resize(width, height);
                FigureNumbers n = Numbers(figure, colours, pose);
                n.Eye = new Float4(0, EyeHeight, Distance, unit);
                n.Lens = new Float4(card.CenterX - place.Left, floor - place.Top + (Floor - EyeHeight) * unit, unit * Distance, 0);
                n.Size = new Float4(1.0 / width, 1.0 / height, Distance - 2, Distance + 2);
                n.Card = card.Offset(-place.Left, -place.Top).ToFloat4();
                n.CardMore = new Float4(radius, over, 0, 1);
                MappedSubresource m;
                MF.Check(gpu.Context.Map(numbers, 0, D3D.MapWriteDiscard, 0, out m));
                *(FigureNumbers*)m.Data = n;
                gpu.Context.Unmap(numbers, 0);

                ID3D11DeviceContext c = gpu.Context;
                Begin(body, width, height);
                c.VSSetConstantBuffers(1, 1, ref numbers);
                c.PSSetConstantBuffers(1, 1, ref numbers);
                int first = backing < 1 ? body.WithoutHairs : body.Count;
                c.DrawIndexed((uint)first, 0, 0);
                Outline = result;
                if (first < body.Count)
                {
                    if (hairless == null) hairless = gpu.CreateCanvas(result.Width, result.Height, true);
                    Copy(Outline = hairless);
                    c.DrawIndexed((uint)(body.Count - first), (uint)first, 0);
                }
                End();
                return result;
            }
        }

        /// <summary>Everything that is the same for all of them. Then only their numbers are missing.</summary>
        void Begin(Body body, int width, int height)
        {
            ID3D11DeviceContext c = gpu.Context;
            gpu.Begin(colorsTarget, width, height);
            c.ClearRenderTargetView(colorsTarget, new float[4]);
            c.ClearDepthStencilView(depthView, D3D.ClearDepth, 1, 0);
            c.OMSetRenderTargets(1, new[] { colorsTarget }, depthView);
            c.OMSetDepthStencilState(depthState, 0);
            c.OMSetBlendState(blendState, null, 0xFFFFFFFF);
            c.RSSetState(rasterizer);
            c.IASetPrimitiveTopology(D3D.TriangleList);
            c.IASetInputLayout(layout);
            uint stride = SolidMesh.Stride * 4, offset = 0;
            c.IASetVertexBuffers(0, 1, ref body.Points, ref stride, ref offset);
            c.IASetIndexBuffer(body.Corners, D3D.FormatIndex32, 0);
            c.VSSetShader(body.VertexShader, IntPtr.Zero, 0);
            c.PSSetShader(body.Shader, IntPtr.Zero, 0);
        }

        void End()
        {
            gpu.End();
            gpu.Context.IASetInputLayout(IntPtr.Zero);
            gpu.Context.OMSetDepthStencilState(IntPtr.Zero, 0);
            Copy(result);
        }

        /// <summary>
        /// The same for a picture that the user has drawn. It stands on the lower edge of the card, or of its place without one, and
        /// moves as if it were made of jelly: it leans to where it looks, gets taller with the voice, and hops at a shout.
        /// </summary>
        unsafe Surface Draw(OwnFigure figure, CharacterPose pose, Area card, double radius, int canvasWidth, int canvasHeight, out Area place, double backing)
        {
            place = new Area();
            figure.GetReady();
            if (figure.IsEmpty || card.IsEmpty) return null;
            double above = Math.Max(0, card.Top), below = Math.Max(0, canvasHeight - card.Bottom);
            Area rest = Area.Lerp(figure.Fit(card, radius, above, false), figure.Fit(card, radius, above, true), backing);
            // What was cut off below stays where it is, and stretches instead.
            // And a photo hardly moves: it would come away from the edges of the card.
            double calm = figure.IsPhoto ? 0.3 : 1, up = 1.5 * pose.Rise, bend = calm * (1.1 * pose.Tilt + 1.6 * pose.Lean + 0.16 * pose.Turn);
            double stretch = 1 + calm * (0.008 * pose.Breath + 0.045 * pose.Glow + 0.10 * pose.Nod + (figure.IsCutBelow ? up : 0));
            if (figure.IsCutBelow) up = 0;
            double over = above + 4, much = backing;
            Area frame = card;
            if (figure.IsPhoto) much = 1;
            else if (backing < 1 && figure.IsCutBelow)
            {
                // Where it was cut off it ends in an arc, but not at the lower edge of the video: there it stands behind that edge.
                Area seen = figure.SeenIn(rest);
                double arc = Math.Min(0.45 * seen.Width, 5 * below), wide = seen.Width / 2 + 0.06 * rest.Height;
                frame = Area.Lerp(new Area(card.CenterX - wide, card.Top, card.CenterX + wide, card.Bottom), card, backing);
                radius = arc + (radius - arc) * backing;
                over += arc;
                much = 1;
            }
            double beside = (0.55 * Math.Abs(bend) + 0.02) * rest.Height * stretch + 0.04 * rest.Width, over_ = (stretch - 1 + Math.Max(0, up) + 0.04) * rest.Height + 0.5 * Math.Abs(bend) * rest.Width;
            place = new Area(rest.Left - beside, rest.Top - over_, rest.Right + beside, rest.Bottom + 3);
            if (much == 1) place = place.Intersect(new Area(frame.Left, place.Top, frame.Right, frame.Bottom));
            place = place.Outward().Intersect(new Area(0, 0, canvasWidth, canvasHeight));
            if (place.IsEmpty) return null;
            int width = (int)place.Width, height = (int)place.Height;
            lock (gpu.Sync)
            {
                Prepare();
                Body body = BodyOf(figure);
                Surface picture = PictureOf(figure, body, pose, rest.Height * stretch);
                Resize(width, height);
                DrawingNumbers n = new DrawingNumbers();
                n.Place = rest.Offset(-place.Left, -place.Top).ToFloat4();
                n.Way = new Float4(1.0 / width, 1.0 / height, figure.IsCutBelow ? 3 : 0, up * rest.Height);
                n.Sway = new Float4(bend, figure.IsPhoto ? 0 : 0.35 * pose.Turn, 1 / Math.Sqrt(stretch), stretch);
                n.Frame = frame.Offset(-place.Left, -place.Top).ToFloat4();
                n.FrameMore = new Float4(radius, figure.IsPhoto ? 0 : over, much, 0);
                MappedSubresource m;
                MF.Check(gpu.Context.Map(drawing, 0, D3D.MapWriteDiscard, 0, out m));
                *(DrawingNumbers*)m.Data = n;
                gpu.Context.Unmap(drawing, 0);

                ID3D11DeviceContext c = gpu.Context;
                Begin(body, width, height);
                c.VSSetConstantBuffers(2, 1, ref drawing);
                c.PSSetConstantBuffers(2, 1, ref drawing);
                c.PSSetShaderResources(0, 1, new[] { picture.View });
                c.DrawIndexed((uint)body.Count, 0, 0);
                Outline = result;
                End();
                return result;
            }
        }

        /// <summary>The card behind a character. c says already where may be drawn.</summary>
        public static void DrawCard(Gpu gpu, ref Constants c, Colouring colours, Area card, double radius, double opacity = 1)
        {
            c.A = card.ToFloat4();
            c.B = new Float4(radius, opacity, 0, 0);
            c.C = Linear(colours.Top, 1);
            c.D = Linear(colours.Bottom, 1);
            gpu.Draw("Backdrop", ref c, true);
        }

        /// <summary>Puts a picture that Draw has made where it belongs.</summary>
        public static void DrawPicture(Gpu gpu, ref Constants c, Surface picture, Area place)
        {
            c.Quad = place.ToFloat4();
            c.A = new Float4(1.0 / picture.Width, 1.0 / picture.Height, -place.Left / picture.Width, -place.Top / picture.Height);
            c.B = new Float4(1, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, picture.View);
        }

        /// <summary>
        /// Behind a picture that Draw has made: a soft shadow, and a line along its Outline. c says already where may be drawn.
        /// </summary>
        /// <param name="line">How wide the line is, pixels; 0: none</param>
        /// <param name="soft">How soft the shadow is, pixels (sigma)</param>
        /// <param name="fall">How far below the picture the shadow lies</param>
        public static void DrawHalo(Gpu gpu, ref Constants c, Surface outline, Area place, int canvasWidth, int canvasHeight, double line, Float4 colour, double soft, double fall, double shadow)
        {
            c.A = new Float4(1.0 / outline.Width, 1.0 / outline.Height, -place.Left / outline.Width, -place.Top / outline.Height);
            // Where the edge of the video cuts it off, it goes on. Everywhere else there is nothing beyond it.
            const double never = 9;
            c.B = new Float4(place.Right < canvasWidth ? never : place.Width / outline.Width, place.Bottom < canvasHeight ? never : place.Height / outline.Height, line, soft);
            c.C = colour;
            c.D = new Float4(fall, shadow, 0, 0);
            gpu.Context.GenerateMips(outline.View);
            gpu.Draw("Halo", ref c, true, outline.View);
        }

        /// <summary>Everything that has nothing to do with where it is drawn</summary>
        static unsafe FigureNumbers Numbers(Figure f, Colouring look, CharacterPose p)
        {
            FigureNumbers n = new FigureNumbers();
            double breath = p.Breath;
            Placement whole = Placement.Around(new Vec3(0, -1.5, 0), 0, 0, p.Lean, new Vec3(0, p.Rise, 0), 1, 1);
            Placement chest = whole.After(Placement.Around(new Vec3(0, -1.5, -0.1), p.Turn * 0.18, 0, p.Tilt * 0.15, new Vec3(0, 0, 0), 1 + breath * 0.006, 1 + breath * 0.014));
            Placement head = whole.After(Placement.Around(f.Neck, p.Turn, -p.Nod, p.Tilt, new Vec3(0, breath * 0.012, 0)));
            Vec3 ear = f.EarRoot;
            Placement leftEar = head.After(Placement.Around(new Vec3(-ear.X, ear.Y, ear.Z), 0, 0.10 * p.LeftEar, -0.30 * p.LeftEar));
            Placement rightEar = head.After(Placement.Around(ear, 0, 0.10 * p.RightEar, 0.30 * p.RightEar));
            Placement leftArm = whole.After(Placement.Around(new Vec3(-f.Elbow.X, f.Elbow.Y, f.Elbow.Z), 0, -0.36 * p.LeftPaw, 0));
            Placement rightArm = whole.After(Placement.Around(f.Elbow, 0, -0.36 * p.RightPaw, 0));
            Placement jaw = head.After(Placement.Around(f.Hinge, 0, f.JawTurn * p.Open, 0));
            int at = 0;
            foreach (Placement b in new[] { chest, head, leftEar, rightEar, leftArm, rightArm, jaw })
            {
                Row(n.Bones, ref at, b.X, b.Move.X);
                Row(n.Bones, ref at, b.Y, b.Move.Y);
                Row(n.Bones, ref at, b.Z, b.Move.Z);
            }

            Color(n.Colors, Stuff.Skin, look.Skin, 0);
            Color(n.Colors, Stuff.Ear, look.Skin, 0);
            Color(n.Colors, Stuff.Paw, look.Skin, 0);
            Color(n.Colors, Stuff.Nose, look.Nose, 0.55);
            Color(n.Colors, Stuff.Cloth, look.Cloth, 0);
            Color(n.Colors, Stuff.Cord, look.Cord, 0);
            Color(n.Colors, Stuff.Shell, look.Shell, 0.72);
            Color(n.Colors, Stuff.Cushion, Rgba.Hex(0x23242C), 0);
            Color(n.Colors, Stuff.Light, Rgba.Hex(0x101014), 0.3);
            Color(n.Colors, Stuff.Teeth, Rgba.Hex(0xFBF7F0), 0);
            Color(n.Colors, Stuff.Iris, look.Iris, 0);
            Color(n.Colors, Stuff.Inside, Rgba.Hex(0x7A2436), 0);
            Color(n.Colors, Stuff.Tongue, Rgba.Hex(0xE8697A), 0);
            Color(n.Colors, Stuff.Pale, look.Pale, 0);
            Color(n.Colors, Stuff.Dark, look.Dark, 0);
            Color(n.Colors, Stuff.Print, look.Cord, 0);
            n.Lamp = Linear(look.Lamp, 1.1 + 2.4 * p.Glow);
            n.Edge = Linear(look.Edge, 1.0);

            n.Lids = new Float4(Lid(p.LeftLid), Lid(p.RightLid), p.Laugh, p.Wonder);
            n.Look = new Float4(p.GazeX, p.GazeY, 1 - 0.30 * p.Wonder, 0);
            n.Voice = new Float4(p.Open, p.Wide, p.Teeth, p.Smile);
            n.EyePlace = Four(f.EyePlace);
            n.EyeShape = Four(f.EyeShape);
            n.MouthPlace = Four(f.MouthPlace);
            n.EarFrom = Four(f.EarFrom);
            n.EarTo = Four(f.EarTo);
            Vec3 middle = head.Of(new Vec3(0, -0.02, 0));
            n.HeadBall = new Float4(middle.X, middle.Y, middle.Z, 0.50);
            Vec3 left = leftArm.Of(new Vec3(-0.38, -1.20, 0.60)), right = rightArm.Of(new Vec3(0.38, -1.20, 0.60));
            n.LeftBall = new Float4(left.X, left.Y, left.Z, 0.13);
            n.RightBall = new Float4(right.X, right.Y, right.Z, 0.13);
            return n;
        }

        static double Lid(double closed)
        {
            return 1 - Maths.Clamp(closed, 0, 1);
        }

        static Float4 Four(float[] f)
        {
            return new Float4(f[0], f[1], f[2], f[3]);
        }

        static unsafe void Row(float* to, ref int at, Vec3 v, double w)
        {
            to[at++] = (float)v.X;
            to[at++] = (float)v.Y;
            to[at++] = (float)v.Z;
            to[at++] = (float)w;
        }

        static unsafe void Color(float* to, Stuff stuff, Rgba c, double gloss)
        {
            Float4 l = Linear(c, gloss);
            int at = (int)stuff * 4;
            to[at] = l.X;
            to[at + 1] = l.Y;
            to[at + 2] = l.Z;
            to[at + 3] = l.W;
        }

        static Float4 Linear(Rgba c, double w)
        {
            return new Float4(Linear(c.R), Linear(c.G), Linear(c.B), w);
        }

        static double Linear(double c)
        {
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        public void Dispose()
        {
            lock (gpu.Sync)
            {
                Release();
                foreach (Body b in bodies.Values) b.Dispose();
                bodies.Clear();
                own.Clear();
                D3D.Release(ref layout);
                D3D.Release(ref numbers);
                D3D.Release(ref drawing);
                D3D.Release(ref depthState);
                D3D.Release(ref blendState);
                D3D.Release(ref rasterizer);
            }
        }
    }
}
