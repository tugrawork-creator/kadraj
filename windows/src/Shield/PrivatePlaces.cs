using System;
using System.Collections.Generic;
using System.Linq;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Rendering;

namespace Kadraj.Shield
{
    /// <summary>
    /// Finds everything private in a picture of a screen: reads it, reads again what was left out, and takes for private
    /// what still nobody can read. For one thread.
    /// </summary>
    sealed class PrivatePlaces
    {
        /// <summary>Letters of the size that is usual on a screen are read better when they are larger.</summary>
        const double Enlarged = 1.5, EnlargedAgain = 3, LeastEnlarged = 0.75;
        /// <summary>Unread text is worth a second look from this width on, in heights of its letters; and is hidden from this one on.</summary>
        const double WorthReading = 4, WorthHiding = 6;
        /// <summary>A smaller hole is an icon as a rule. In the middle of a number it is a piece of that.</summary>
        const double WorthKnowing = 1.8;
        /// <summary>Text that is lower than this many pixels is the text in small pictures of something, not that of a program.</summary>
        const double Smallest = 7.5;
        /// <summary>
        /// A page takes a few milliseconds. One that has been made to take longer than this (ms) is hidden from there on. Only the
        /// time in which this thread works counts: a game that needs all of the processor is no reason to hide a whole page.
        /// </summary>
        const int Longest = 1000;

        readonly ScreenReader reader;
        readonly InkFinder ink = new InkFinder();
        byte[] large = new byte[0], again = new byte[0];
        List<Area> runs = new List<Area>();
        readonly List<Area> crumbs = new List<Area>();

        /// <summary>What the user never wants to be seen</summary>
        public IList<string> Own;
        /// <summary>Hides text that cannot be read as well. Otherwise only what stands behind a label ("Telefon:") or belongs to a number.</summary>
        public bool HidesUnread = true;
        /// <summary>So much larger than usual is everything on this display (1.5 = 150 %).</summary>
        public double Letters = 1;

        PrivatePlaces(ScreenReader reader)
        {
            this.reader = reader;
        }

        /// <summary>For the user, if this Windows cannot read.</summary>
        public static string CannotRead
        {
            get { return Text.Get("Bu Windows'ta yazı tanıma yok. Ayarlar > Zaman ve dil > Dil bölümünden bir dilin “Optik karakter tanıma” özelliğini ekleyince çalışır."); }
        }

        /// <summary>Null: this Windows cannot read. The reason: CannotRead</summary>
        public static PrivatePlaces Create()
        {
            ScreenReader r = ScreenReader.Create();
            return r == null ? null : new PrivatePlaces(r);
        }

        /// <summary>What was read in the last picture, and the text in it that could not be.</summary>
        public List<ReadLine> Lines { get; private set; }
        public List<Area> Unread { get; private set; }

        /// <param name="brightness">One byte for each pixel</param>
        public List<PrivatePlace> Find(byte[] brightness, int width, int height)
        {
            List<PrivatePlace> found = new List<PrivatePlace>();
            double scale = Math.Min(Maths.Clamp(Enlarged / Maths.Sane(Letters, 0.5, 8, 1), LeastEnlarged, Enlarged), ScreenReader.Largest / (double)Math.Max(width, height));
            int w = (int)(width * scale), h = (int)(height * scale);
            Enlarge(brightness, width, new Area(0, 0, width, height), ref large, w, h, 0, 0, w, h);
            List<ReadLine> lines = reader.Read(Exactly(large, w * h), w, h);
            for (int i = 0; i < lines.Count; i++) lines[i] = PrivateText.Straight(Moved(lines[i], 0, 0, 1 / scale));

            List<Area> gaps = Gaps(brightness, width, height, lines);
            List<ReadLine> second = ReadAgain(brightness, width, height, gaps);
            Unread = new List<Area>();
            for (int i = 0; i < gaps.Count; i++)
                if (second[i] != null) Join(lines, Filling(second[i], gaps[i]));
                else Unread.Add(gaps[i]);
            JoinNeighbours(lines, runs);
            FindBroken(brightness, width, height, lines, found);
            List<Area>[] legible = Unread.ConvertAll(gap => Legible(brightness, width, gap)).ToArray();
            // Only where there is a lot of it: a letter or two with as many strokes prove nothing.
            int foreign = 0;
            for (int i = 0; i < legible.Length; i++) if (Unread[i].Width >= Unread[i].Height * WorthHiding && legible[i].Count == 0) foreign++;
            for (int i = 0; i < legible.Length; i++)
            {
                Area gap = Unread[i];
                string before = Before(gap, lines);
                PrivateKind? kind = PrivateText.KindBehind(before);
                // Behind a date stands a time: every line of a protocol begins like that.
                if (gap.Width < gap.Height * 9 && PrivateText.IsTime(before.Substring(before.LastIndexOf(' ') + 1))) continue;
                // "Kimden: deniz" and a hole behind it: the name goes on there.
                int cut = before.LastIndexOf(' ');
                bool isName = kind == null && cut > 0 && PrivateText.KindBehind(before.Substring(0, cut)) == PrivateKind.Mail;
                if (kind != null || isName) found.Add(new PrivatePlace { Place = WithRest(gap, lines, isName), Kind = kind ?? PrivateKind.Mail });
                else if (!HidesUnread || gap.Height < Smallest || IsRowOfIcons(brightness, width, gap)) continue;
                else if (foreign >= Foreign) foreach (Area part in legible[i]) found.Add(new PrivatePlace { Place = part, Kind = PrivateKind.Unread });
                else if (gap.Width >= gap.Height * WorthHiding) found.Add(new PrivatePlace { Place = WithRest(gap, lines), Kind = PrivateKind.Unread });
            }
            for (int i = 0; i < lines.Count; i++) lines[i] = WithUnderscores(lines[i], brightness, width, height);
            Lines = lines;
            int first = found.Count;
            PrivateText.Prepare();
            TimeSpan begin = ThreadTime.Own;
            foreach (ReadLine line in lines)
                if ((ThreadTime.Own - begin).TotalMilliseconds < Longest) PrivateText.Find(line, Own, found, HidesUnread);
                else found.Add(new PrivatePlace { Place = line.Words.Select(word => word.Place).Aggregate(PrivateText.Around), Kind = PrivateKind.Unread });
            for (int i = 0; i < found.Count; i++)
            {
                PrivatePlace p = found[i];
                if (i >= first) p.Place = WithNeighbours(p.Place, lines);
                // The boxes of the words end where the ink does; a little more has to go.
                double more = Math.Max(2, p.Place.Height * 0.2);
                p.Place = new Area(p.Place.Left - more, p.Place.Top - more, p.Place.Right + more, p.Place.Bottom + more).Intersect(new Area(0, 0, width, height));
                found[i] = p;
            }
            return found;
        }

        /// <summary>What stands right beside something private and was not read probably belongs to it: up to the next words, as far as there is ink.</summary>
        Area WithNeighbours(Area place, List<ReadLine> lines)
        {
            foreach (Area run in runs)
            {
                if (Math.Min(run.Bottom, place.Bottom) - Math.Max(run.Top, place.Top) < Math.Min(run.Height, place.Height) * 0.5) continue;
                if (run.Right < place.Left - run.Height * InkFinder.Space || run.Left > place.Right + run.Height * InkFinder.Space) continue;
                double left = Math.Min(run.Left, place.Left), right = Math.Max(run.Right, place.Right);
                foreach (ReadLine line in lines)
                    foreach (ReadWord word in line.Words)
                    {
                        Area w = word.Place;
                        if (Math.Min(w.Bottom, place.Bottom) - Math.Max(w.Top, place.Top) < Math.Min(w.Height, place.Height) * 0.4) continue;
                        double middle = (w.Left + w.Right) / 2;
                        if (middle < place.Left) left = Math.Max(left, w.Right + 1);
                        else if (middle > place.Right) right = Math.Min(right, w.Left - 1);
                    }
                place = new Area(Math.Min(left, place.Left), place.Top, Math.Max(right, place.Right), place.Bottom);
            }
            return place;
        }

        // ------------------------------------------------------------------ What was not read

        /// <summary>Pieces of ink that no word lies on.</summary>
        List<Area> Gaps(byte[] brightness, int width, int height, List<ReadLine> lines)
        {
            List<Area> gaps = new List<Area>();
            crumbs.Clear();
            List<ReadWord> words = new List<ReadWord>();
            foreach (ReadLine l in lines) words.AddRange(l.Words);
            runs = ink.Find(brightness, width, height, 24, Letters);
            foreach (Area run in runs)
            {
                List<Area> on = new List<Area>();
                foreach (ReadWord word in words)
                {
                    Area p = word.Place;
                    if (p.Right > run.Left && p.Left < run.Right && Math.Min(p.Bottom, run.Bottom) - Math.Max(p.Top, run.Top) > Math.Min(p.Height, run.Height) * 0.55) on.Add(p);
                }
                on.Sort((a, b) => a.Left.CompareTo(b.Left));
                double from = run.Left, near = run.Height * 0.35;
                foreach (Area p in on)
                {
                    if (p.Left - near > from) Add(gaps, brightness, width, run, from, p.Left - near);
                    from = Math.Max(from, p.Right + near);
                }
                Add(gaps, brightness, width, run, from, run.Right);
            }
            return gaps;
        }

        void Add(List<Area> gaps, byte[] brightness, int width, Area run, double left, double right)
        {
            if (right - left < 8) return;
            // The run may be higher here than its letters are: two lines of neighbours, a little askew, make one.
            Area gap = Tight(brightness, width, new Area(left, run.Top, right, run.Bottom));
            if (gap.Width >= gap.Height * WorthReading) gaps.Add(gap);
            else if (gap.Width >= gap.Height * WorthKnowing) crumbs.Add(gap);
        }

        /// <summary>Without the rows above and below that have nothing in them</summary>
        static Area Tight(byte[] brightness, int width, Area a)
        {
            const int step = 36;
            int top = (int)a.Top, bottom = (int)a.Bottom, left = Math.Max(0, (int)a.Left - 1), right = Math.Min(width - 1, (int)a.Right + 1);
            Func<int, bool> isEmpty = delegate(int y)
            {
                for (int x = left, i = y * width + left; x < right; x++, i++) if (Math.Abs(brightness[i + 1] - brightness[i]) > step) return false;
                return true;
            };
            while (bottom - top > 6 && isEmpty(top)) top++;
            while (bottom - top > 6 && isEmpty(bottom - 1)) bottom--;
            return new Area(a.Left, top, a.Right, bottom);
        }

        /// <summary>
        /// Numbers of which a piece could not be read, though it stands right there: they do not look like what they are any
        /// more. A few digits and a hole beside them are hidden.
        /// </summary>
        void FindBroken(byte[] brightness, int width, int height, List<ReadLine> lines, List<PrivatePlace> found)
        {
            List<Area> holes = new List<Area>(crumbs);
            foreach (Area gap in Unread) if (gap.Width < gap.Height * WorthHiding) holes.Add(gap);
            foreach (Area hole in holes)
            {
                Area all = hole;
                int digits = 0;
                bool isTime = false, isAmount = false;
                HashSet<int> isIn = new HashSet<int>();
                for (bool isMore = true; isMore; )
                {
                    isMore = false;
                    int id = 0;
                    foreach (ReadLine line in lines)
                        foreach (ReadWord word in line.Words)
                        {
                            id++;
                            Area p = word.Place;
                            if (isIn.Contains(id) || Math.Min(p.Bottom, all.Bottom) - Math.Max(p.Top, all.Top) < Math.Min(p.Height, all.Height) * 0.5) continue;
                            double away = Math.Max(p.Left - all.Right, all.Left - p.Right);
                            if (away > Math.Max(p.Height, hole.Height) * 1.2 || !PrivateText.IsLikeNumber(word.Text)) continue;
                            isIn.Add(id);
                            digits += PrivateText.DigitsIn(word.Text);
                            // Its time stands beside a date.
                            isTime |= PrivateText.IsTime(word.Text);
                            // 1.250.000 of something: only what stands right beside the number could be a piece of it, as in an address of the internet.
                            isAmount = isIn.Count == 1 && PrivateText.IsAmount(word.Text) && IsApart(brightness, width, height, p, hole);
                            all = new Area(Math.Min(all.Left, p.Left), Math.Min(all.Top, p.Top), Math.Max(all.Right, p.Right), Math.Max(all.Bottom, p.Bottom));
                            isMore = true;
                        }
                }
                if (digits >= 4 && !isTime && !isAmount && all.Width >= all.Height * WorthHiding) found.Add(new PrivatePlace { Place = all, Kind = PrivateKind.Unread });
            }
        }

        /// <summary>Whether there is a space between a word and what stands beside it, not only the little room between two letters</summary>
        static bool IsApart(byte[] brightness, int width, int height, Area word, Area other)
        {
            const int step = 24, unsure = 2;
            bool isBehind = other.CenterX > word.CenterX;
            int top = Math.Max(0, (int)word.Top), bottom = Math.Min(height, (int)Math.Ceiling(word.Bottom)), far = (int)Math.Ceiling(word.Height), empty = 0;
            // The boxes of the words are not exact to the point.
            for (int n = -unsure; n <= far; n++)
            {
                int x = isBehind ? (int)Math.Round(word.Right) + n : (int)Math.Round(word.Left) - 1 - n;
                bool hasInk = false;
                for (int y = top; y < bottom && x > 0 && x < width && !hasInk; y++) hasInk = Math.Abs(brightness[y * width + x] - brightness[y * width + x - 1]) > step;
                if (!hasInk) empty++;
                else if (n <= unsure) empty = 0;
                else break;
            }
            return empty > word.Height * 0.33;
        }

        /// <summary>From so many lines on it is a page in another script.</summary>
        const int Foreign = 4;

        /// <summary>Several pieces about as wide as they are high, all with more room between them than letters have, those of a typewriter too</summary>
        static bool IsRowOfIcons(byte[] brightness, int width, Area gap)
        {
            int left = (int)gap.Left, right = Math.Min(width, (int)Math.Ceiling(gap.Right)), top = (int)gap.Top, bottom = (int)gap.Bottom, high = bottom - top;
            byte paper = Paper(brightness, width, left, top, right, bottom);
            int count = 0, from = -1, last = -1;
            for (int x = left; x <= right; x++)
            {
                bool isInk = false;
                for (int y = top; x < right && y < bottom && !isInk; y++) isInk = Math.Abs(brightness[y * width + x] - paper) > 36;
                if (isInk)
                {
                    if (from < 0) from = x;
                    last = x;
                }
                if (from < 0 || x < right && x - last < high * 0.45) continue;
                int wide = last + 1 - from;
                if (wide < high * 0.8 || wide > high * 1.8) return false;
                count++;
                from = -1;
            }
            return count >= 3;
        }

        /// <summary>The brightness that most of it has</summary>
        static byte Paper(byte[] brightness, int width, int left, int top, int right, int bottom)
        {
            int[] counts = new int[256];
            for (int y = top; y < bottom; y++) for (int x = left; x < right; x++) counts[brightness[y * width + x]]++;
            int paper = 0;
            for (int i = 1; i < 256; i++) if (counts[i] > counts[paper]) paper = i;
            return (byte)paper;
        }

        /// <summary>A gap and what looks like a piece of the same word right beside it</summary>
        /// <param name="isName">What stands right before it is a piece of it, whatever it looks like.</param>
        static Area WithRest(Area gap, List<ReadLine> lines, bool isName = false)
        {
            double left = gap.Left, right = gap.Right, near = gap.Height * 0.7;
            foreach (ReadLine line in lines)
                foreach (ReadWord word in line.Words)
                {
                    Area p = word.Place;
                    if (Math.Min(p.Bottom, gap.Bottom) - Math.Max(p.Top, gap.Top) < Math.Min(p.Height, gap.Height) * 0.4 || word.Text.EndsWith(":") || !PrivateText.IsRest(word.Text) && !(isName && p.Right <= left + near)) continue;
                    if (p.Left >= right - near && p.Left - right < near) right = Math.Max(right, p.Right);
                    else if (p.Right <= left + near && left - p.Right < near) left = Math.Min(left, p.Left);
                }
            return new Area(left, gap.Top, right, gap.Bottom);
        }

        /// <summary>What was read shortly before a gap, in the same line</summary>
        static string Before(Area gap, List<ReadLine> lines)
        {
            const double far = 3;
            foreach (ReadLine line in lines)
            {
                string text = "";
                double end = double.MinValue;
                foreach (ReadWord word in line.Words)
                {
                    Area p = word.Place;
                    if (p.Right > gap.Left + gap.Height * 0.5 || Math.Min(p.Bottom, gap.Bottom) - Math.Max(p.Top, gap.Top) < Math.Min(p.Height, gap.Height) * 0.4) continue;
                    text += (text.Length > 0 ? " " : "") + word.Text;
                    end = Math.Max(end, p.Right);
                }
                if (text.Length > 0 && gap.Left - end < gap.Height * far) return text;
            }
            return "";
        }

        /// <summary>
        /// What of a gap could be read by everybody: no signs of a script that this Windows has not learned. Those have more
        /// strokes above each other than any letter or digit. Whole pages would be covered otherwise.
        /// </summary>
        static List<Area> Legible(byte[] brightness, int width, Area gap)
        {
            const int step = 30, many = 4;
            int left = (int)gap.Left, top = (int)gap.Top, w = (int)Math.Ceiling(gap.Right) - left, h = (int)Math.Ceiling(gap.Bottom) - top;
            int[] counts = new int[256];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) counts[brightness[(top + y) * width + left + x]]++;
            int paper = 0, darkest = 0, seen = 0;
            for (int i = 1; i < 256; i++) if (counts[i] > counts[paper]) paper = i;
            // As far from the paper as the strokes are, but for the few points that are farthest
            int[] away = new int[256];
            for (int i = 0; i < 256; i++) away[Math.Abs(i - paper)] += counts[i];
            for (int i = 255; i > 0 && darkest == 0; i--) if ((seen += away[i]) * 50 >= w * h) darkest = i;
            double ink = Math.Max(step, darkest * 0.4);
            // For each column whether there is something, and whether that are so many strokes
            int[] any = new int[w + 1], full = new int[w + 1];
            for (int x = 0; x < w; x++)
            {
                int strokes = 0;
                bool isOn = false;
                for (int y = 0; y < h; y++)
                {
                    bool now = Math.Abs(brightness[(top + y) * width + left + x] - paper) > ink;
                    if (now && !isOn) strokes++;
                    isOn = now;
                }
                any[x + 1] = any[x] + (strokes > 0 ? 1 : 0);
                full[x + 1] = full[x] + (strokes >= many ? 1 : 0);
            }
            List<Area> parts = new List<Area>();
            int around = (int)(gap.Height * 2.5), from = -1;
            for (int x = 0; x <= w; x++)
            {
                int a = Math.Max(0, x - around), b = Math.Min(w, x + around);
                bool isLegible = x < w && (full[b] - full[a]) * 100 < (any[b] - any[a]) * 6;
                if (isLegible && from < 0) from = x;
                if (isLegible || from < 0) continue;
                if (x - from >= gap.Height * WorthHiding) parts.Add(new Area(left + from, gap.Top, left + x, gap.Bottom));
                from = -1;
            }
            return parts;
        }

        /// <summary>Alone and larger, much of it can be read after all: all of them below each other in one picture.</summary>
        /// <returns>For each gap what stands there, null if it still cannot be read</returns>
        List<ReadLine> ReadAgain(byte[] brightness, int width, int height, List<Area> gaps)
        {
            List<ReadLine> read = new List<ReadLine>();
            foreach (Area g in gaps) read.Add(null);
            if (gaps.Count == 0) return read;
            const int margin = 24;
            int w = 0, h = margin;
            int[] tops = new int[gaps.Count];
            double[] scales = new double[gaps.Count];
            for (int i = 0; i < gaps.Count; i++)
            {
                Area g = Wider(gaps[i], width, height);
                // As if every text were about as high as a heading
                scales[i] = Math.Min(Maths.Clamp(42 / gaps[i].Height, 1.5, EnlargedAgain), 4000 / g.Width);
                tops[i] = h;
                w = Math.Max(w, (int)(g.Width * scales[i]) + 2 * margin);
                h += (int)(g.Height * scales[i]) + margin;
                if (h > ScreenReader.Largest - 200)
                {
                    // No room for this one any more: the picture ends where it would have begun.
                    h = tops[i];
                    tops[i] = -1;
                    break;
                }
            }
            w = Math.Max(64, w);
            h = Math.Max(64, h + margin);
            if (again.Length < w * h) again = new byte[w * h];
            for (int i = 0; i < gaps.Count && tops[i] >= 0; i++)
            {
                if (i > 0 && tops[i] == 0) break;
                Area g = Wider(gaps[i], width, height);
                int gh = (int)(g.Height * scales[i]), below = i + 1 < gaps.Count && tops[i + 1] > 0 ? tops[i + 1] : h;
                // Its own ground all around it
                byte paper = brightness[(int)g.Top * width + (int)g.Left];
                int first = i == 0 ? 0 : tops[i] - margin / 2, end = below == h ? h : below - margin / 2;
                for (int j = first * w; j < end * w; j++) again[j] = paper;
                Enlarge(brightness, width, g, ref again, w, h, margin, tops[i], (int)(g.Width * scales[i]), gh);
                WithoutLine(again, w, margin, tops[i], margin + (int)(g.Width * scales[i]), tops[i] + gh);
            }
            List<ReadLine> lines = reader.Read(Exactly(again, w * h), w, h);
            foreach (ReadLine line in lines)
            {
                double middle = (line.Words[0].Place.Top + line.Words[0].Place.Bottom) / 2;
                for (int i = 0; i < gaps.Count && tops[i] >= 0; i++)
                {
                    Area g = Wider(gaps[i], width, height);
                    if (middle < tops[i] || middle > tops[i] + g.Height * scales[i]) continue;
                    ReadLine own = PrivateText.Straight(Moved(line, g.Left * scales[i] - margin, g.Top * scales[i] - tops[i], 1 / scales[i]));
                    // Only a little of it: that does not say what the rest is.
                    double covered = 0;
                    foreach (ReadWord word in own.Words) covered += word.Place.Width;
                    if (read[i] != null) read[i] = Together(read[i], own);
                    else if (covered >= gaps[i].Width * 0.6) read[i] = own;
                    break;
                }
            }
            return read;
        }

        /// <summary>The line below a link runs through its letters, and nothing of it is read then.</summary>
        static void WithoutLine(byte[] picture, int width, int left, int top, int right, int bottom)
        {
            byte paper = Paper(picture, width, left, top, right, bottom);
            int high = bottom - top, wide = right - left;
            int[] ink = new int[high];
            for (int y = high / 2; y < high; y++)
                for (int x = left; x < right; x++) if (Math.Abs(picture[(top + y) * width + x] - paper) > 30) ink[y]++;
            int first = Array.FindIndex(ink, n => n * 100 >= wide * 82), last = Array.FindLastIndex(ink, n => n * 100 >= wide * 82);
            if (first < 0 || last - first > high / 5) return;
            // Its edges are softer when it was made larger.
            while (first > high / 2 && ink[first - 1] * 100 >= wide * 60) first--;
            while (last + 1 < high && ink[last + 1] * 100 >= wide * 60) last++;
            for (int y = first; y <= last; y++) for (int x = left; x < right; x++) picture[(top + y) * width + x] = paper;
        }

        static Area Wider(Area a, int width, int height)
        {
            return new Area(a.Left - 5, a.Top - 3, a.Right + 5, a.Bottom + 3).Outward().Intersect(new Area(0, 0, width, height));
        }

        /// <summary>Its words reach as far as the ink does: a letter at the edge may have been left out again.</summary>
        static ReadLine Filling(ReadLine line, Area gap)
        {
            Area a = line.Words[0].Place, b;
            line.Words[0].Place = new Area(Math.Min(a.Left, gap.Left), a.Top, a.Right, a.Bottom);
            int last = line.Words.Length - 1;
            b = line.Words[last].Place;
            line.Words[last].Place = new Area(b.Left, b.Top, Math.Max(b.Right, gap.Right), b.Bottom);
            return line;
        }

        /// <summary>An underscore is often read as a space: the gap between two words has a stroke below then, which does not go on below the words.</summary>
        static ReadLine WithUnderscores(ReadLine line, byte[] brightness, int width, int height)
        {
            List<ReadWord> words = new List<ReadWord>();
            foreach (ReadWord word in line.Words)
            {
                if (words.Count > 0)
                {
                    ReadWord last = words[words.Count - 1];
                    if (IsUnderscore(last.Place, word.Place, brightness, width, height))
                    {
                        words[words.Count - 1] = new ReadWord
                        {
                            Text = last.Text + "_" + word.Text,
                            Place = new Area(last.Place.Left, Math.Min(last.Place.Top, word.Place.Top), word.Place.Right, Math.Max(last.Place.Bottom, word.Place.Bottom))
                        };
                        continue;
                    }
                }
                words.Add(word);
            }
            return words.Count == line.Words.Length ? line : new ReadLine(words.ToArray());
        }

        static bool IsUnderscore(Area a, Area b, byte[] brightness, int width, int height)
        {
            double high = Math.Max(a.Height, b.Height);
            int left = (int)Math.Ceiling(a.Right) + 1, right = (int)b.Left - 1, wide = right - left;
            if (wide < Math.Max(3, high * 0.25) || wide > high * 1.5 || left < 0 || right > width) return false;
            int top = Math.Max(0, (int)(a.Top + a.Height * 0.4)), bottom = Math.Min(height - 1, (int)(Math.Max(a.Bottom, b.Bottom) + high * 0.4));
            int[] counts = new int[256];
            for (int y = top; y <= bottom; y++) for (int x = left; x < right; x++) counts[brightness[y * width + x]]++;
            int paper = 0, before = Math.Max(0, left - 2 - (int)(high * 0.6)), above = 0;
            for (int i = 1; i < 256; i++) if (counts[i] > counts[paper]) paper = i;
            for (int y = top; y <= bottom; y++)
            {
                int ink = 0, beside = 0;
                for (int x = left; x < right; x++) if (Math.Abs(brightness[y * width + x] - paper) > 40) ink++;
                if (ink * 10 <= wide * 2) above++;
                if (ink * 10 < wide * 8) continue;
                for (int x = before; x < left - 2; x++) if (Math.Abs(brightness[y * width + x] - paper) > 40) beside++;
                // Nothing but paper between the words above it, and below it again: otherwise it is the head of a letter in the next line.
                int below = y + Math.Max(2, (int)(high * 0.2)), under = 0;
                if (below < height) for (int x = left; x < right; x++) if (Math.Abs(brightness[below * width + x] - paper) > 40) under++;
                return above >= 3 && above >= y - top - 1 && under == 0 && beside * 10 < (left - 2 - before) * 7;
            }
            return false;
        }

        /// <summary>One line is sometimes read as two, though there is no more than a space between them.</summary>
        /// <param name="runs">Two that lie on the same run of ink belong together as well: what stands between them was not read.</param>
        static void JoinNeighbours(List<ReadLine> lines, List<Area> runs)
        {
            for (int i = 0; i < lines.Count; i++)
                for (int k = 0; k < lines.Count; k++)
                {
                    if (i == k) continue;
                    Area end = Edge(lines[i].Words, true), start = Edge(lines[k].Words, false);
                    double high = Math.Max(end.Height, start.Height), away = start.Left - end.Right;
                    if (away < high * -0.5)
                    {
                        if (!IsInside(lines[k], lines[i])) continue;
                        lines[i] = Together(lines[i], lines[k]);
                        lines.RemoveAt(k);
                        if (k < i) i--;
                        k = -1;
                        continue;
                    }
                    if (away > high * 12) continue;
                    if (Math.Min(end.Bottom, start.Bottom) - Math.Max(end.Top, start.Top) < Math.Min(end.Height, start.Height) * 0.6) continue;
                    if (away > high * (PrivateText.GoesOn(lines[i].ToString()) ? 4.5 : 2.2) &&
                        !runs.Exists(r => r.Left <= end.Right && r.Right >= start.Left && Math.Min(r.Bottom, end.Bottom) - Math.Max(r.Top, end.Top) > Math.Min(r.Height, end.Height) * 0.5)) continue;
                    lines[i] = Together(lines[i], lines[k]);
                    lines.RemoveAt(k);
                    if (k < i) i--;
                    k = -1;
                }
        }

        /// <summary>The last word of a line, or its first one, as high as those beside it: a comma is not where the line is.</summary>
        static Area Edge(ReadWord[] words, bool isLast)
        {
            Area a = words[isLast ? words.Length - 1 : 0].Place;
            double top = a.Top, bottom = a.Bottom;
            for (int i = 1; i < Math.Min(3, words.Length); i++)
            {
                Area p = words[isLast ? words.Length - 1 - i : i].Place;
                top = Math.Min(top, p.Top);
                bottom = Math.Max(bottom, p.Bottom);
            }
            return new Area(a.Left, top, a.Right, bottom);
        }

        /// <summary>Whether a few words stand in a hole of another line.</summary>
        static bool IsInside(ReadLine few, ReadLine line)
        {
            double left = few.Words[0].Place.Left, right = few.Words[few.Words.Length - 1].Place.Right;
            ReadWord[] words = line.Words;
            for (int i = 0; i + 1 < words.Length; i++)
            {
                Area a = words[i].Place, b = words[i + 1].Place, p = few.Words[0].Place;
                if (a.Right > left + 2 || b.Left < right - 2) continue;
                return Math.Min(a.Bottom, p.Bottom) - Math.Max(a.Top, p.Top) >= Math.Min(a.Height, p.Height) * 0.6 && Math.Min(b.Bottom, p.Bottom) - Math.Max(b.Top, p.Top) >= Math.Min(b.Height, p.Height) * 0.6;
            }
            return false;
        }

        /// <summary>Puts words into the line that they stand in: what is private is often seen only in what stands before it.</summary>
        static void Join(List<ReadLine> lines, ReadLine more)
        {
            Area place = more.Words[0].Place;
            for (int i = 0; i < lines.Count; i++)
            {
                Area p = lines[i].Words[0].Place, end = lines[i].Words[lines[i].Words.Length - 1].Place;
                if (Math.Min(p.Bottom, place.Bottom) - Math.Max(p.Top, place.Top) < Math.Min(p.Height, place.Height) * 0.5) continue;
                Area last = more.Words[more.Words.Length - 1].Place;
                if (place.Left > end.Right + place.Height * 3 || last.Right < p.Left - place.Height * 3) continue;
                lines[i] = Together(lines[i], more);
                return;
            }
            lines.Add(more);
        }

        static ReadLine Together(ReadLine a, ReadLine b)
        {
            List<ReadWord> all = new List<ReadWord>(a.Words);
            all.AddRange(b.Words);
            all.Sort((x, y) => x.Place.Left.CompareTo(y.Place.Left));
            return new ReadLine(all.ToArray());
        }

        static ReadLine Moved(ReadLine line, double x, double y, double scale)
        {
            ReadWord[] words = new ReadWord[line.Words.Length];
            for (int i = 0; i < words.Length; i++)
            {
                Area p = line.Words[i].Place;
                words[i] = new ReadWord { Text = line.Words[i].Text, Place = new Area((p.Left + x) * scale, (p.Top + y) * scale, (p.Right + x) * scale, (p.Bottom + y) * scale) };
            }
            return new ReadLine(words);
        }

        // ------------------------------------------------------------------ Pictures

        /// <summary>The reader takes all that it is given.</summary>
        static byte[] Exactly(byte[] a, int length)
        {
            if (a.Length == length) return a;
            byte[] b = new byte[length];
            Buffer.BlockCopy(a, 0, b, 0, length);
            return b;
        }

        /// <summary>A part of a picture, larger and without steps (cubic), at a place of another one.</summary>
        static unsafe void Enlarge(byte[] from, int stride, Area part, ref byte[] to, int toWidth, int toHeight, int left, int top, int width, int height)
        {
            // Below it is written without asking.
            if (left < 0 || top < 0 || left + width > toWidth || top + height > toHeight) throw new ArgumentOutOfRangeException("top");
            if (to.Length < toWidth * toHeight) to = new byte[toWidth * toHeight];
            int x0 = (int)part.Left, y0 = (int)part.Top, w = Math.Max(1, (int)part.Right - x0), h = Math.Max(1, (int)part.Bottom - y0);
            int[] at = new int[width * 4], weight = new int[width * 4];
            for (int x = 0; x < width; x++) Weights((x + 0.5) * w / width - 0.5, w, at, weight, x * 4);
            int[] rowAt = new int[4], rowWeight = new int[4];
            int[][] rows = { new int[width], new int[width], new int[width], new int[width] };
            int[] held = { -1, -1, -1, -1 };
            fixed (byte* source = from, target = to)
                for (int y = 0; y < height; y++)
                {
                    Weights((y + 0.5) * h / height - 0.5, h, rowAt, rowWeight, 0);
                    int* use = stackalloc int[4];
                    for (int k = 0; k < 4; k++)
                    {
                        int slot = rowAt[k] & 3;
                        if (held[slot] != rowAt[k])
                        {
                            byte* s = source + (long)(y0 + rowAt[k]) * stride + x0;
                            int[] row = rows[slot];
                            for (int x = 0, i = 0; x < width; x++, i += 4)
                                row[x] = s[at[i]] * weight[i] + s[at[i + 1]] * weight[i + 1] + s[at[i + 2]] * weight[i + 2] + s[at[i + 3]] * weight[i + 3];
                            held[slot] = rowAt[k];
                        }
                        use[k] = slot;
                    }
                    byte* t = target + (long)(top + y) * toWidth + left;
                    int[] a = rows[use[0]], b = rows[use[1]], c = rows[use[2]], d = rows[use[3]];
                    int wa = rowWeight[0], wb = rowWeight[1], wc = rowWeight[2], wd = rowWeight[3];
                    for (int x = 0; x < width; x++)
                    {
                        int v = (int)(((long)a[x] * wa + (long)b[x] * wb + (long)c[x] * wc + (long)d[x] * wd + (1 << 21)) >> 22);
                        t[x] = v < 0 ? (byte)0 : v > 255 ? (byte)255 : (byte)v;
                    }
                }
        }

        /// <summary>Catmull-Rom, in 2048ths; four neighbours, the ones at the edge again and again.</summary>
        static void Weights(double at, int count, int[] places, int[] weights, int first)
        {
            int i = (int)Math.Floor(at);
            double f = at - i;
            double[] w = { ((-0.5 * f + 1) * f - 0.5) * f, (1.5 * f - 2.5) * f * f + 1, ((-1.5 * f + 2) * f + 0.5) * f, (0.5 * f - 0.5) * f * f };
            int sum = 0;
            for (int k = 0; k < 4; k++)
            {
                places[first + k] = Math.Max(0, Math.Min(count - 1, i - 1 + k));
                weights[first + k] = (int)Math.Round(w[k] * 2048);
                sum += weights[first + k];
            }
            weights[first + 1] += 2048 - sum;
        }
    }
}
