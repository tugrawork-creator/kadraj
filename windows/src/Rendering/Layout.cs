using System;
using System.Collections.Generic;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>
    /// Where screen and camera lie on a canvas while nothing is zoomed: from the style, or from a part of the video that
    /// has a layout of its own. The numbers match Sources/Kadraj/Rendering/Layout.swift.
    /// </summary>
    sealed class Arrangement
    {
        /// <summary>Between these the camera's part can be chosen.</summary>
        public const double SmallestShare = 0.2, LargestShare = 0.6;

        public readonly LayoutKind Kind;
        /// <summary>Null: only the camera is seen, or only the screen.</summary>
        public readonly Area? Screen, Camera;
        public readonly double ScreenRadius, CameraRadius;
        /// <summary>The bubble was put somewhere else than into a corner.</summary>
        public readonly bool IsFree;

        public Arrangement(Project project, IPlacement p, double width, double height)
        {
            Kind = project.HasCameraVideo ? p.Kind : LayoutKind.Screen;
            if (Kind == LayoutKind.Split)
            {
                Area screen, camera;
                Split(project, p, width, height, out screen, out camera);
                Screen = screen;
                Camera = camera;
                CameraRadius = FrameRadius(project, camera, width, height);
            }
            else if (Kind == LayoutKind.Camera) Camera = new Area(0, 0, width, height);
            else
            {
                Screen = Scene.ScreenArea(project, width, height);
                if (Kind == LayoutKind.Bubble)
                {
                    Camera = Bubble(project, p, width, height);
                    // Without a card there is no shape. This one is seen while it is moved, and while it gets a card.
                    CameraRadius = project.IsCutOut ? Camera.Value.Width * 0.1 : BubbleRadius(project.CameraStyle, Camera.Value.Width);
                    IsFree = p.Place != null;
                }
            }
            if (Screen.HasValue) ScreenRadius = FrameRadius(project, Screen.Value, width, height);
        }

        public bool IsSame(Arrangement o)
        {
            return Kind == o.Kind && IsFree == o.IsFree && ScreenRadius == o.ScreenRadius && CameraRadius == o.CameraRadius && Screen.Equals(o.Screen) && Camera.Equals(o.Camera);
        }

        /// <summary>The corners of the recording, and of a camera beside it.</summary>
        static double FrameRadius(Project project, Area frame, double width, double height)
        {
            return Math.Min(Maths.Sane(project.Style.CornerRadius, 0, 1000, 0) * (Math.Min(width, height) / 1080), Math.Min(frame.Width, frame.Height) / 2);
        }

        // ------------------------------------------------------------------ Bubble

        static double Side(double size, double shortSide)
        {
            return Math.Max(2, Maths.Round(Maths.Sane(size, 0.05, 0.9, 0.24) * shortSide));
        }

        static double Margin(double margin, double shortSide)
        {
            return Maths.Round(Maths.Sane(margin, 0, 0.3, 0.04) * shortSide);
        }

        /// <summary>
        /// Where the upper left corner of a bubble can be. Somebody without a card has no distance from the lower edge: they
        /// stand on it, otherwise they would float.
        /// </summary>
        static Area Room(Project project, IPlacement p, double width, double height, out double side)
        {
            double shortSide = Math.Min(width, height), margin = Margin(project.CameraStyle.Margin, shortSide);
            side = Side(p.Size, shortSide);
            return new Area(margin, margin, width - margin - side, height - (project.IsCutOut ? 0 : margin) - side);
        }

        static Area Bubble(Project project, IPlacement p, double width, double height)
        {
            double side;
            Area room = Room(project, p, width, height, out side);
            Vec place = PlaceOf(p);
            double x = Maths.Round(room.Left + place.X * (room.Right - room.Left)), y = Maths.Round(room.Top + place.Y * (room.Bottom - room.Top));
            return new Area(x, y, x + side, y + side);
        }

        /// <summary>The place of a bubble in the room that the margin leaves, 0 ... 1 from the left and from the top.</summary>
        public static Vec PlaceOf(IPlacement p)
        {
            if (p.Place != null) return new Vec(Maths.Sane(p.Place.X, 0, 1, 0.5), Maths.Sane(p.Place.Y, 0, 1, 0.5));
            return new Vec(p.Corner == ScreenCorner.TopRight || p.Corner == ScreenCorner.BottomRight ? 1 : 0,
                p.Corner == ScreenCorner.BottomLeft || p.Corner == ScreenCorner.BottomRight ? 1 : 0);
        }

        /// <summary>Puts the bubble there. Corners stay corners, which older versions know, too.</summary>
        public static void SetPlace(IPlacement p, Vec place)
        {
            place = place.Clamp01();
            BubblePlace there = new BubblePlace { X = place.X, Y = place.Y };
            p.Corner = there.NearestCorner;
            p.Place = (there.X == 0 || there.X == 1) && (there.Y == 0 || there.Y == 1) ? null : there;
        }

        /// <summary>
        /// The place for a bubble whose middle shall be there (canvas pixels). It sticks to the edges and to the middle of
        /// its room as soon as it is closer to them than reach.
        /// </summary>
        public static Vec PlaceAt(Project project, IPlacement p, Vec middle, double width, double height, double reach)
        {
            double side;
            Area room = Room(project, p, width, height, out side);
            return new Vec(Stuck(middle.X - side / 2 - room.Left, room.Right - room.Left, reach), Stuck(middle.Y - side / 2 - room.Top, room.Bottom - room.Top, reach));
        }

        static double Stuck(double x, double room, double reach)
        {
            if (!(room > 0)) return 0.5;
            double best = Maths.Clamp(x / room, 0, 1), distance = reach;
            foreach (double place in new[] { 0, 0.5, 1 })
            {
                double d = Math.Abs(x - place * room);
                if (d > distance) continue;
                distance = d;
                best = place;
            }
            return best;
        }

        static double BubbleRadius(CameraStyle style, double side)
        {
            switch (style.Shape)
            {
                case CameraShape.Circle: return side / 2;
                case CameraShape.RoundedRect: return Maths.Sane(style.Roundness, 0, 0.5, 0.22) * side;
                default: return 0;
            }
        }

        // ------------------------------------------------------------------ Side by side

        /// <summary>
        /// The camera gets its share of the length, and what the screen cannot use of it. It is as high as the screen
        /// beside it (or as wide as the one above), unless that made a strip of it.
        /// </summary>
        static void Split(Project project, IPlacement p, double width, double height, out Area screen, out Area camera)
        {
            bool isBeside = p.Side == CameraSide.Left || p.Side == CameraSide.Right, isFirst = p.Side == CameraSide.Left || p.Side == CameraSide.Top;
            double padding, rest, most, slope;
            Measure(project, p.Side, width, height, out padding, out rest, out most, out slope);
            double cameraLength = Math.Max(Maths.Sane(p.Share, SmallestShare, LargestShare, 0.3) * rest, rest - most);
            double screenLength = rest - cameraLength, depth = screenLength * slope;
            double w = isBeside ? cameraLength : depth, h = isBeside ? depth : cameraLength;
            w = Math.Min(w, h * 16 / 9);
            h = Math.Min(h, w * 2);

            double cameraWidth = Math.Max(2, Maths.Round(w)), cameraHeight = Math.Max(2, Maths.Round(h));
            double screenWidth = Math.Max(2, Maths.Round(isBeside ? screenLength : depth)), screenHeight = Math.Max(2, Maths.Round(isBeside ? depth : screenLength));
            if (isBeside)
            {
                cameraHeight = Filled(cameraHeight, height, padding);
                screenHeight = Filled(screenHeight, height, padding);
            }
            else
            {
                cameraWidth = Filled(cameraWidth, width, padding);
                screenWidth = Filled(screenWidth, width, padding);
            }
            double gap = Maths.Round(padding * Gap);
            double x = Maths.Round((width - screenWidth) / 2), y = Maths.Round((height - screenHeight) / 2);
            double cameraX = Maths.Round((width - cameraWidth) / 2), cameraY = Maths.Round((height - cameraHeight) / 2);
            if (isBeside)
            {
                double begin = Maths.Round((width - cameraWidth - gap - screenWidth) / 2);
                cameraX = isFirst ? begin : begin + screenWidth + gap;
                x = isFirst ? begin + cameraWidth + gap : begin;
            }
            else
            {
                double begin = Maths.Round((height - cameraHeight - gap - screenHeight) / 2);
                cameraY = isFirst ? begin : begin + screenHeight + gap;
                y = isFirst ? begin + cameraHeight + gap : begin;
            }
            screen = new Area(x, y, x + screenWidth, y + screenHeight);
            camera = new Area(cameraX, cameraY, cameraX + cameraWidth, cameraY + cameraHeight);
        }

        /// <summary>
        /// Both the canvas and what lies on it have whole pixels. If there is nothing around a recording that has the shape of its
        /// place, one or two of them could be left over, and a line of the background would be seen there: it is made wider by them.
        /// </summary>
        public static double Filled(double size, double room, double padding)
        {
            return padding == 0 && room - size <= 2 ? room : size;
        }

        /// <summary>Between camera and screen, in parts of the padding around them.</summary>
        const double Gap = 0.6;

        /// <param name="rest">The length that the two share</param>
        /// <param name="most">The length of a screen that fills the other direction completely</param>
        /// <param name="slope">The screen's size in the other direction for each pixel of its length</param>
        static void Measure(Project project, CameraSide side, double width, double height, out double padding, out double rest, out double most, out double slope)
        {
            bool isBeside = side == CameraSide.Left || side == CameraSide.Right;
            padding = Maths.Sane(project.Style.Padding, 0, 0.45, 0.08) * Math.Min(width, height);
            double aspect = Scene.ShownAspect(project, 16.0 / 10);
            slope = isBeside ? 1 / aspect : aspect;
            rest = Math.Max(0, (isBeside ? width : height) - 2 * padding - padding * Gap);
            most = Math.Max(0, (isBeside ? height : width) - 2 * padding) / slope;
        }

        /// <summary>The share that the camera gets in any case: below it, choosing one changes nothing.</summary>
        public static double LeastShare(Project project, CameraSide side, double width, double height)
        {
            double padding, rest, most, slope;
            Measure(project, side, width, height, out padding, out rest, out most, out slope);
            return rest > 0 ? Maths.Clamp((rest - most) / rest, 0, 1) : 1;
        }

        // ------------------------------------------------------------------ Choosing one

        /// <summary>The picture has room for a camera beside the screen. Otherwise it belongs above or below it.</summary>
        public static bool IsWide(Project project)
        {
            int width, height;
            Scene.CanvasSize(project, 1000, out width, out height);
            return width > height * 1.2;
        }

        /// <summary>To the side where there is room for the camera.</summary>
        public static void Turn(IPlacement p, bool isWide)
        {
            if (isWide && p.Side == CameraSide.Top) p.Side = CameraSide.Left;
            else if (isWide && p.Side == CameraSide.Bottom) p.Side = CameraSide.Right;
            else if (!isWide && p.Side == CameraSide.Left) p.Side = CameraSide.Top;
            else if (!isWide && p.Side == CameraSide.Right) p.Side = CameraSide.Bottom;
        }

        /// <summary>The picture has got another shape: cameras beside the screen go above or below it, or the other way round.</summary>
        public static void Follow(Project project, bool wasWide)
        {
            bool isWide = IsWide(project);
            if (isWide == wasWide) return;
            Turn(project.CameraStyle, isWide);
            foreach (LayoutPart p in project.Layouts) Turn(p, isWide);
        }

        public static void SetAspect(Project project, AspectRatio aspect)
        {
            bool wasWide = IsWide(project);
            project.Style.Aspect = aspect;
            Follow(project, wasWide);
        }

        /// <summary>With the aspect ratio "Auto", what is left of the recording makes the shape of the picture.</summary>
        public static void SetCrop(Project project, Crop crop)
        {
            bool wasWide = IsWide(project);
            project.Crop = crop;
            Follow(project, wasWide);
        }

        // ------------------------------------------------------------------ Filling the place of the screen

        /// <summary>
        /// Width / height of the place that the screen gets: the canvas, or what a camera beside it leaves. Null: the canvas
        /// takes its shape from the recording, so there is nothing to be filled.
        /// </summary>
        public static double? PlaceAspect(Project project)
        {
            double? canvas = Scene.Ratio(project.Style.Aspect);
            IPlacement main = project.CameraStyle;
            if (canvas == null || !project.HasCameraVideo || main.Kind != LayoutKind.Split) return canvas;
            // The size doesn't matter, only the shape.
            double height = 1000, width = canvas.Value * height, padding, rest, most, slope;
            Measure(project, main.Side, width, height, out padding, out rest, out most, out slope);
            bool isBeside = main.Side == CameraSide.Left || main.Side == CameraSide.Right;
            double length = rest * (1 - Maths.Sane(main.Share, SmallestShare, LargestShare, 0.3)), depth = (isBeside ? height : width) - 2 * padding;
            if (!(length > 0 && depth > 0)) return canvas;
            return isBeside ? length / depth : depth / length;
        }

        /// <summary>Width / height of a part of the recording. 0: nobody knows how large it is.</summary>
        static double AspectOf(Project project, Area part)
        {
            double width = project.Screen.PixelWidth * part.Width, height = project.Screen.PixelHeight * part.Height;
            return width > 0 && height > 0 ? width / height : 0;
        }

        /// <summary>The largest piece of a part of the recording that has this shape, around its middle.</summary>
        public static Area Largest(Project project, Area part, double aspect)
        {
            double own = AspectOf(project, part);
            if (!(own > 0)) return part;
            // Narrower than the part, or lower.
            double w = own > aspect ? part.Width * aspect / own : part.Width, h = own > aspect ? part.Height : part.Height * own / aspect;
            double x = part.Left + (part.Width - w) / 2, y = part.Top + (part.Height - h) / 2;
            return new Area(x, y, x + w, y + h);
        }

        static bool HasShape(Project project, Area part, double aspect)
        {
            return Math.Abs(AspectOf(project, part) - aspect) < aspect * 0.01;
        }

        /// <summary>
        /// The largest part of what is shown now that fills the place of the screen, around its middle. Null: the canvas takes
        /// its shape from the recording, or what is shown has that shape already.
        /// </summary>
        public static Crop CropToCanvas(Project project)
        {
            double? place = PlaceAspect(project);
            Area shown = Scene.CropOf(project);
            if (place == null || !(AspectOf(project, shown) > 0) || HasShape(project, shown, place.Value)) return null;
            return Largest(project, shown, place.Value).ToCrop();
        }

        /// <summary>The recording was cut to the shape of its place, so that nothing is left free beside it.</summary>
        public static bool IsFilled(Project project)
        {
            double? place = PlaceAspect(project);
            return project.Crop != null && place != null && HasShape(project, Scene.CropOf(project), place.Value);
        }

        /// <summary>
        /// What fills a place of another shape instead of this part of the recording: its middle stays where it was, unless
        /// there is an edge, and how much is enlarged, too.
        /// </summary>
        /// <param name="was">The shape of the place that the part fills now</param>
        public static Area Reshaped(Project project, Area part, double was, double place)
        {
            Area next = Largest(project, Area.Unit, place);
            double much = Math.Min(1, part.Width / Largest(project, Area.Unit, was).Width), w = next.Width * much, h = next.Height * much;
            double x = Maths.Clamp(part.CenterX - w / 2, 0, 1 - w), y = Maths.Clamp(part.CenterY - h / 2, 0, 1 - h);
            return new Area(x, y, x + w, y + h);
        }

        /// <summary>
        /// A recording that filled its place goes on doing so when that gets another shape: because the camera gets more of
        /// it, or the canvas is turned.
        /// </summary>
        /// <param name="before">The project before the change</param>
        /// <param name="chosen">
        /// The one in which somebody chose what is shown, if that of "before" was only made from it for another place. Going on
        /// from there, the middle would move away from an edge with every step, and once everything is shown it is forgotten.
        /// </param>
        public static void KeepFilled(Project project, Project before, Project chosen = null)
        {
            if (chosen == null) chosen = before;
            double? was = PlaceAspect(before), place = PlaceAspect(project);
            if (place == null || was != null && Math.Abs(was.Value - place.Value) < 1e-9 || !Json.Same(project.Crop, before.Crop) || !IsFilled(chosen)) return;
            Crop crop = Reshaped(project, Scene.CropOf(chosen), PlaceAspect(chosen).Value, place.Value).ToCrop();
            crop.Extra = chosen.Crop.Extra;
            project.Crop = crop;
        }

        // ------------------------------------------------------------------ The face above, the game below

        /// <summary>
        /// An upright video for phones: above it the camera, below it the game or whatever else was recorded, and nothing
        /// around them.
        /// </summary>
        public static void Stack(Project project)
        {
            Project before = Json.Copy(project);
            // The director only moves a camera that lies over the screen (DirectorRules.CanDirect).
            project.Layouts.RemoveAll(l => l.IsAuto);
            SetAspect(project, AspectRatio.Portrait9x16);
            project.Style.Padding = project.Style.CornerRadius = 0;
            IPlacement camera = project.CameraStyle;
            camera.Kind = LayoutKind.Split;
            camera.Side = CameraSide.Top;
            // As high as the camera's picture is when it is as wide as the video, but within what suits both.
            camera.Share = Maths.Clamp(Scene.Ratio(AspectRatio.Portrait9x16).Value / Scene.CameraAspect(project), 0.35, 0.45);
            KeepFilled(project, before);
            project.Crop = CropToCanvas(project) ?? project.Crop;
        }

        /// <summary>It looks like that already. How much of it the camera gets is a matter of taste.</summary>
        public static bool IsStacked(Project project)
        {
            IPlacement camera = project.CameraStyle;
            return project.HasCameraVideo && project.Style.Aspect == AspectRatio.Portrait9x16 && project.Style.Padding == 0
                && camera.Kind == LayoutKind.Split && camera.Side == CameraSide.Top && CropToCanvas(project) == null;
        }

        // ------------------------------------------------------------------ One layout becomes another

        /// <summary>Another layout. Beside the screen, the camera begins where there is room for it.</summary>
        public static void Become(IPlacement p, LayoutKind kind, bool isWide)
        {
            if (kind == LayoutKind.Split && p.Kind != LayoutKind.Split) Turn(p, isWide);
            p.Kind = kind;
        }

        /// <summary>What it would be as this kind.</summary>
        public static LayoutPart Like(IPlacement p, LayoutKind kind, bool isWide)
        {
            LayoutPart like = new LayoutPart { Layout = p.Kind, Side = p.Side, Share = p.Share, Size = p.Size, Corner = p.Corner };
            if (p.Place != null) like.Place = new BubblePlace { X = p.Place.X, Y = p.Place.Y };
            Become(like, kind, isWide);
            return like;
        }
    }

    /// <summary>Which arrangement there is at each moment of the recording, and how one becomes the next.</summary>
    sealed class LayoutTimeline
    {
        /// <summary>From here until the next one begins.</summary>
        struct Section
        {
            public double Start;
            /// <summary>Whose layout is seen; null: none's, but the look of all the rest.</summary>
            public LayoutPart Part;
        }

        struct Stretch
        {
            public double Start;
            /// <summary>How long it takes until the picture has become this one, SOURCE seconds.</summary>
            public double Change;
            public Arrangement Arrangement;
        }

        /// <summary>Clips that are closer together go on without a cut.</summary>
        const double Tolerance = 0.02;
        /// <summary>One step of the playhead and a little more, seconds of the video.</summary>
        const double Picture = 0.034;

        readonly List<Stretch> stretches = new List<Stretch>();

        public LayoutTimeline(Project project, double width, double height)
        {
            foreach (Section s in Sections(project))
            {
                Arrangement a = new Arrangement(project, (IPlacement)s.Part ?? project.CameraStyle, width, height);
                // From one to another that is just the same nothing changes.
                if (stretches.Count == 0 || !a.IsSame(stretches[stretches.Count - 1].Arrangement)) stretches.Add(new Stretch { Start = s.Start, Arrangement = a });
            }

            double transition = Maths.Sane(project.CameraStyle.Transition, 0, 5, 0.6);
            for (int i = 1; i < stretches.Count; i++)
            {
                Stretch s = stretches[i];
                s.Change = Seen(project.Clips, s.Start, transition);
                // Each one is complete before the next begins.
                if (i + 1 < stretches.Count) s.Change = Math.Min(s.Change, stretches[i + 1].Start - s.Start);
                stretches[i] = s;
            }
        }

        /// <summary>
        /// Whose layout is seen from when on: where parts overlap, that of the uppermost. What is shorter than a picture
        /// was not meant, as between two parts that were to follow each other; it would only flash.
        /// </summary>
        static List<Section> Sections(Project project)
        {
            List<Section> sections = new List<Section> { new Section { Start = double.NegativeInfinity } };
            if (!project.HasCameraVideo) return sections;
            List<LayoutPart> parts = new List<LayoutPart>();
            List<double> starts = new List<double>(), ends = new List<double>(), edges = new List<double>();
            foreach (LayoutPart p in InOrder(project.Layouts))
            {
                double start = Edge(project.Clips, p.Start), end = Edge(project.Clips, p.End);
                if (!(start < end)) continue;
                parts.Add(p);
                starts.Add(start);
                ends.Add(end);
                edges.Add(start);
                edges.Add(end);
            }
            edges.Sort();
            foreach (double edge in edges)
            {
                int i = parts.Count - 1;
                while (i >= 0 && !(starts[i] <= edge && edge < ends[i])) i--;
                LayoutPart seen = i < 0 ? null : parts[i];
                Section last = sections[sections.Count - 1];
                if (seen != last.Part && sections.Count > 1 && edge - last.Start < PictureAt(project.Clips, last.Start))
                {
                    sections.RemoveAt(sections.Count - 1);
                    last = sections[sections.Count - 1];
                }
                if (seen != last.Part) sections.Add(new Section { Start = edge, Part = seen });
            }
            return sections;
        }

        /// <summary>
        /// The parts as they lie above each other, the uppermost last: the one that begins last, and of those that begin
        /// together the one that ends first. Otherwise nobody would ever see it.
        /// </summary>
        public static List<LayoutPart> InOrder(List<LayoutPart> parts)
        {
            List<LayoutPart> order = new List<LayoutPart>();
            foreach (LayoutPart p in parts)
            {
                int at = order.Count;
                while (at > 0 && IsAbove(order[at - 1], p)) at--;
                order.Insert(at, p);
            }
            return order;
        }

        static bool IsAbove(LayoutPart a, LayoutPart b)
        {
            return Math.Abs(a.Start - b.Start) < Picture ? a.End < b.End : a.Start > b.Start;
        }

        /// <summary>The part whose layout is seen at a moment (SOURCE seconds), or null.</summary>
        public static LayoutPart PartAt(Project project, double time)
        {
            return Sections(project).FindLast(delegate(Section s) { return s.Start <= time; }).Part;
        }

        /// <summary>The piece of the recording around a moment in which nothing was cut out. False: the moment itself was.</summary>
        /// <param name="speed">At this moment</param>
        static bool PieceAt(List<Clip> clips, double at, out double start, out double end, out double speed)
        {
            start = speed = 0;
            end = double.NegativeInfinity;
            foreach (Clip c in clips)
            {
                if (!(c.SourceDuration > 0)) continue;
                bool goesOn = Math.Abs(c.SourceStart - end) <= Tolerance;
                if (speed > 0 && !goesOn) break;
                if (!goesOn) start = c.SourceStart;
                end = c.SourceEnd;
                if (speed == 0 && at < end) speed = Maths.Sane(c.Speed, 0.05, 100, 1);
            }
            return speed > 0 && at >= start;
        }

        /// <summary>An edge that is less than a picture away from a cut, or from an end of the video, was meant to be there.</summary>
        static double Edge(List<Clip> clips, double at)
        {
            double start, end, speed;
            if (!PieceAt(clips, at, out start, out end, out speed)) return at;
            double cut = at - start <= end - at ? start : end;
            return Math.Abs(at - cut) < Picture * speed ? cut : at;
        }

        /// <summary>How much of the recording a picture lasts at this moment; 0 where it was cut out.</summary>
        static double PictureAt(List<Clip> clips, double at)
        {
            double start, end, speed;
            return PieceAt(clips, at, out start, out end, out speed) ? Picture * speed : 0;
        }

        /// <summary>
        /// How long a change that begins at this moment may take. It goes at the speed of the clip, so that it always
        /// looks the same. Where something was cut out the picture jumps anyway: there it changes at once, as it does at
        /// the beginning of the video.
        /// </summary>
        static double Seen(List<Clip> clips, double at, double transition)
        {
            double start, end, speed;
            return PieceAt(clips, at, out start, out end, out speed) && at > start ? Math.Min(transition * speed, end - at) : 0;
        }

        /// <summary>The arrangement at a moment (SOURCE seconds).</summary>
        /// <param name="before">The one that is just turning into it; null: it is complete.</param>
        /// <param name="progress">0 ... 1, eased</param>
        public Arrangement At(double time, out Arrangement before, out double progress)
        {
            int i = IndexAt(time);
            Stretch s = stretches[i];
            double x = s.Change > 0 ? Math.Max(0, (time - s.Start) / s.Change) : 1;
            before = x < 1 ? stretches[i - 1].Arrangement : null;
            progress = x < 1 ? x * x * x * (x * (x * 6 - 15) + 10) : 1;
            return s.Arrangement;
        }

        public Arrangement At(double time)
        {
            return stretches[IndexAt(time)].Arrangement;
        }

        int IndexAt(double time)
        {
            int i = stretches.Count - 1;
            while (i > 0 && !(stretches[i].Start <= time)) i--;
            return i;
        }

        /// <summary>True if one of them is like this.</summary>
        public bool Any(Func<Arrangement, bool> condition)
        {
            foreach (Stretch s in stretches) if (condition(s.Arrangement)) return true;
            return false;
        }

        /// <summary>Whether the camera is seen at this moment or within the time that follows.</summary>
        public bool ShowsCamera(double time, double ahead = 0)
        {
            int i = IndexAt(time);
            if (i > 0 && time < stretches[i].Start + stretches[i].Change && stretches[i - 1].Arrangement.Camera.HasValue) return true;
            for (; i < stretches.Count && (stretches[i].Start <= time + ahead); i++) if (stretches[i].Arrangement.Camera.HasValue) return true;
            return false;
        }
    }

    /// <summary>Where everything is at one moment: an arrangement with its zoom, or something between two of them.</summary>
    struct Pose
    {
        /// <summary>Null while one arrangement turns into another.</summary>
        public Arrangement Still;
        /// <summary>What has become of the background.</summary>
        public ZoomTransform Zoom;
        public bool HasScreen, HasCamera;
        /// <summary>
        /// The recording (its shown part) lies at Picture and is seen inside of Frame. Over the whole canvas both are the
        /// same; beside a camera the zoom stays in its frame.
        /// </summary>
        public Area Frame, Picture;
        public double Radius;
        /// <summary>How much the recording is enlarged by the zoom.</summary>
        public double Scale;
        /// <summary>1: the cursor ends at the frame. 0: it may hang over its edge.</summary>
        public double Cut;
        public Area Camera;
        public double CameraRadius, CameraOpacity;
        /// <summary>0: the camera has the shadow of a bubble, 1: that of the screen. Below 0: none, it fills the picture.</summary>
        public double Framing;
        /// <summary>How much of the camera's border is there, 0 ... 1.</summary>
        public double Border;
        /// <summary>0: the camera is a bubble over the recording, 1: it has a place of its own.</summary>
        public double Ground;

        /// <param name="zoom">That of the whole canvas</param>
        /// <param name="inside">The zoom inside of the frame</param>
        public static Pose Of(Arrangement a, ZoomTransform zoom, ZoomState inside)
        {
            Pose p = new Pose { Still = a, Zoom = ZoomTransform.Identity, Scale = 1 };
            if (a.Screen.HasValue)
            {
                p.HasScreen = true;
                if (a.Kind == LayoutKind.Split)
                {
                    p.Frame = p.Picture = a.Screen.Value;
                    p.Radius = a.ScreenRadius;
                    p.Cut = 1;
                    double s = Maths.Clamp(inside.Scale, 1, 20), w = p.Frame.Width, h = p.Frame.Height;
                    if (s > 1.0001)
                    {
                        double left = p.Frame.Left - Maths.Clamp(inside.Center.X * w * s - w / 2, 0, w * s - w);
                        double top = p.Frame.Top - Maths.Clamp(inside.Center.Y * h * s - h / 2, 0, h * s - h);
                        p.Picture = new Area(left, top, left + w * s, top + h * s);
                        p.Scale = s;
                    }
                }
                else
                {
                    p.Zoom = zoom;
                    p.Scale = zoom.Scale;
                    p.Frame = p.Picture = zoom.Apply(a.Screen.Value);
                    p.Radius = a.ScreenRadius * zoom.Scale;
                }
            }
            if (a.Camera.HasValue)
            {
                p.HasCamera = true;
                p.Camera = a.Camera.Value;
                p.CameraRadius = a.CameraRadius;
                p.CameraOpacity = 1;
                p.Framing = a.Kind == LayoutKind.Split ? 1 : a.Kind == LayoutKind.Camera ? -1 : 0;
                p.Border = a.Kind == LayoutKind.Camera ? 0 : 1;
                p.Ground = a.Kind == LayoutKind.Bubble ? 0 : 1;
            }
            return p;
        }

        /// <summary>What only one of the two shows stays where it is there: the other covers or uncovers it.</summary>
        public static Pose Between(Pose a, Pose b, double u)
        {
            Pose p = new Pose { Scale = 1, Zoom = ZoomTransform.Identity };
            if (a.HasScreen || b.HasScreen)
            {
                Pose from = a.HasScreen ? a : b, to = b.HasScreen ? b : a;
                p.HasScreen = true;
                p.Zoom = new ZoomTransform { Scale = Mix(from.Zoom.Scale, to.Zoom.Scale, u), X = Mix(from.Zoom.X, to.Zoom.X, u), Y = Mix(from.Zoom.Y, to.Zoom.Y, u) };
                p.Frame = Area.Lerp(from.Frame, to.Frame, u);
                p.Picture = Area.Lerp(from.Picture, to.Picture, u);
                p.Radius = Mix(from.Radius, to.Radius, u);
                p.Scale = Mix(from.Scale, to.Scale, u);
                p.Cut = Mix(from.Cut, to.Cut, u);
            }
            if (a.HasCamera || b.HasCamera)
            {
                Pose from = a.HasCamera ? a : b, to = b.HasCamera ? b : a;
                p.HasCamera = true;
                p.Camera = Area.Lerp(from.Camera, to.Camera, u);
                p.CameraRadius = Mix(from.CameraRadius, to.CameraRadius, u);
                p.CameraOpacity = Mix(a.CameraOpacity, b.CameraOpacity, u);
                p.Framing = from.Framing < 0 ? to.Framing : to.Framing < 0 ? from.Framing : Mix(from.Framing, to.Framing, u);
                p.Border = Mix(from.Border, to.Border, u);
                p.Ground = Mix(from.Ground, to.Ground, u);
            }
            return p;
        }

        static double Mix(double a, double b, double u)
        {
            return a + (b - a) * u;
        }
    }
}
