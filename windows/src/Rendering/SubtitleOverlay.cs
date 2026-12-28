using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>
    /// What is being said, on top of everything else in the video. Zooms leave it alone. What moves depends on nothing but
    /// the time in the edited video, so the preview and the exported file show the same.
    /// </summary>
    sealed class SubtitleOverlay : IDisposable
    {
        /// <summary>One picture on the graphics card, kept as long as it stays the same.</summary>
        sealed class Layer : IDisposable
        {
            public Surface Picture;
            string key;

            public Surface Get(Gpu gpu, string wanted, double width, double height, Action<DrawingContext> draw)
            {
                if (Picture != null && key == wanted) return Picture;
                Dispose();
                DrawingVisual visual = new DrawingVisual();
                using (DrawingContext d = visual.RenderOpen()) draw(d);
                Picture = KeyOverlay.ToSurface(gpu, visual, width, height);
                key = wanted;
                return Picture;
            }

            public void Dispose()
            {
                if (Picture != null) Picture.Dispose();
                Picture = null;
                key = null;
            }
        }

        readonly Gpu gpu;
        readonly Layer ground = new Layer(), plate = new Layer(), letters = new Layer(), word = new Layer();
        SubtitlePainter painter;
        string painterKey;

        public SubtitleOverlay(Gpu gpu)
        {
            this.gpu = gpu;
        }

        public void Dispose()
        {
            foreach (Layer l in new[] { ground, plate, letters, word }) l.Dispose();
            painter = null;
            painterKey = null;
        }

        /// <summary>Draws onto the current target of the graphics card.</summary>
        public void Draw(Scene scene, double time)
        {
            Subtitles s = scene.Subtitles;
            if (s == null) return;
            double at = s.VideoTime(time);
            Cue cue = s.At(at);
            if (cue == null) return;
            SubtitleStyle style = scene.Project.Subtitles;
            SpokenLook look = style.Spoken ?? SpokenLook.Colour;
            SubtitleMotion motion = style.Motion ?? SubtitleMotion.None;
            int said = s.SpokenAt(cue, at);
            bool isAlone = look == SpokenLook.Alone, isLit = style.HighlightsWord;
            string key = Lay(scene, s, cue, style, isAlone ? said : -1);
            // Where the word is among those that are drawn.
            int spoken = isAlone ? 0 : said;
            SubtitleWord now = s.Words[cue.First + said];
            double sinceWord = Math.Max(0, at - now.Start / 1000.0), sinceCue = isAlone ? sinceWord : Math.Max(0, at - cue.Start / 1000.0);

            Point corner = new Point(Maths.Round((scene.Width - Whole(painter.Width)) / 2.0),
                Maths.Round(Subtitles.Top(style.Position, (double)scene.Width / scene.Height, scene.Height, Whole(painter.Height))));
            SubtitleMovement m = SubtitleMovement.At(style, painter.Size, sinceCue, sinceWord);
            corner.X += m.Aside;
            if (isAlone) corner.Y -= m.WordUp;
            Point middle = new Point(painter.Width / 2, painter.Height / 2);
            Action<Surface, Rect?> stay = (picture, part) => Put(scene, picture, corner, new Rect(0, 0, picture.Width, picture.Height), part, middle, m.Grown, m.Opacity);

            // The word that is being said: it moves by itself, and with all of it.
            Point its = painter.Middle(spoken), moved = new Point(corner.X + (middle.X - its.X) * (1 - m.Grown), corner.Y + (middle.Y - its.Y) * (1 - m.Grown) - m.WordUp * m.Grown);
            Action<Surface, Rect?> stayWithWord = (picture, part) => Put(scene, picture, moved, new Rect(0, 0, picture.Width, picture.Height), part, its, m.WordGrown * m.Grown, m.Opacity);

            bool isTyped = look == SpokenLook.Typed, isFilled = look == SpokenLook.Fill && isLit, hasPlate = look == SpokenLook.Box && isLit;
            bool isApart = !isAlone && !isFilled && (motion == SubtitleMotion.Pop || motion == SubtitleMotion.Jump || hasPlate);
            if (style.Look == SubtitleLook.Box && (isApart || hasPlate)) stay(ground.Get(gpu, key, painter.Width, painter.Height, d => painter.DrawGround(d)), null);
            if (hasPlate)
            {
                Rect to = painter.Plate(spoken);
                Surface of = plate.Get(gpu, key + "|" + spoken, to.Width, to.Height, d => painter.DrawPlate(d, new Rect(0, 0, to.Width, to.Height)));
                Put(scene, of, corner, painter.PlateOnItsWay(spoken, m.Glide), null, middle, m.Grown, m.Opacity);
            }

            Predicate<int> shown = null, lit = null;
            if (isTyped || isApart || isFilled) shown = i => (!isTyped || i <= spoken) && (!isApart && !isFilled || i != spoken);
            if (isFilled) lit = i => i < spoken;                // said already
            else if (isLit && !isApart) lit = i => i == spoken;
            stay(letters.Get(gpu, key + "|" + (isLit || isTyped || isApart ? spoken : -1), painter.Width, painter.Height, delegate(DrawingContext d)
            {
                if (style.Look == SubtitleLook.Box && !isApart && !hasPlate) painter.DrawGround(d);
                painter.DrawWords(d, shown, lit, false);
            }), null);

            if (isFilled)
            {
                // The word twice, in both colours: of one the part that has been said, of the other the rest.
                Surface before = plate.Get(gpu, key + "|" + spoken, painter.Width, painter.Height, d => painter.DrawWords(d, i => i == spoken, null, false)),
                    after = word.Get(gpu, key + "|" + spoken, painter.Width, painter.Height, d => painter.DrawWords(d, i => i == spoken, i => true, false));
                Rect cell = painter.Cell(spoken);
                double wide = cell.Width * Math.Min(1, sinceWord / Math.Max(0.06, (now.End - now.Start) / 1000.0)), rest = cell.Width - wide;
                if (wide > 0) stayWithWord(after, new Rect(s.IsFromRight ? cell.Right - wide : cell.X, cell.Y, wide, cell.Height));
                if (rest > 0) stayWithWord(before, new Rect(s.IsFromRight ? cell.X : cell.X + wide, cell.Y, rest, cell.Height));
                return;
            }
            if (!isApart) return;
            Surface own = word.Get(gpu, key + "|" + spoken, painter.Width, painter.Height, d => painter.DrawWords(d, i => i == spoken, i => isLit && !hasPlate, hasPlate));
            stayWithWord(own, null);
        }

        static int Whole(double length)
        {
            return Math.Max(1, (int)Math.Ceiling(length));
        }

        /// <summary>Lays out the words of a cue, if that has not been done yet.</summary>
        /// <param name="only">The only word that is shown; -1 = all of them</param>
        string Lay(Scene scene, Subtitles s, Cue cue, SubtitleStyle style, int only)
        {
            List<string> texts = new List<string>();
            List<int[]> places = new List<int[]>();
            for (int n = 0, first = 0; first < cue.Count; n++)
            {
                int[] of;
                string text = s.Line(cue, n, out of);
                if (only < 0)
                {
                    texts.Add(text);
                    places.Add(of);
                }
                else if (only >= first && only < first + of.Length - 1)
                {
                    text = text.Substring(of[only - first], of[only - first + 1] - of[only - first]).TrimEnd();
                    texts.Add(text);
                    places.Add(new[] { 0, text.Length });
                }
                first += of.Length - 1;
            }
            double size = Subtitles.FontSize(style) * scene.Unit * (only < 0 ? 1 : AloneScale);
            string key = string.Join("|", string.Join("\n", texts), Json.Write(Json.From(style)), s.Language, size.ToString("R", CultureInfo.InvariantCulture), scene.Width);
            if (painter != null && painterKey == key) return key;
            // A picture of the last words must not be kept for the next ones with the same key.
            painter = new SubtitlePainter(style, texts, places, s.Language, s.IsFromRight, size, scene.Width * 0.94);
            painterKey = key;
            return key;
        }

        /// <summary>A single word may be larger than those that have to share a line.</summary>
        public const double AloneScale = 1.5;

        /// <param name="corner">Where the drawing of the whole lines is in the video</param>
        /// <param name="place">Where this picture is in that drawing</param>
        /// <param name="part">Only this part of the drawing; null: all of the picture</param>
        /// <param name="middle">The point of the drawing around which it grows</param>
        void Put(Scene scene, Surface picture, Point corner, Rect place, Rect? part, Point middle, double grown, double opacity)
        {
            double left = corner.X + middle.X + (place.X - middle.X) * grown, top = corner.Y + middle.Y + (place.Y - middle.Y) * grown, width = place.Width * grown, height = place.Height * grown;
            Constants c = new Constants();
            c.SetCanvas(scene.Width, scene.Height);
            Rect p = part ?? place;
            double x = corner.X + middle.X + (p.X - middle.X) * grown, y = corner.Y + middle.Y + (p.Y - middle.Y) * grown;
            c.Quad = new Float4(x, y, x + p.Width * grown, y + p.Height * grown);
            c.A = new Float4(1 / width, 1 / height, -left / width, -top / height);
            c.B = new Float4(opacity, 0, 0, 0);
            gpu.Draw("Copy", ref c, true, picture.View);
        }
    }
}
