using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Rendering
{
    /// <summary>
    /// The letters of the subtitles. Those that Kadraj brings along (windows/res/letters) look the same on every computer
    /// and have all letters of Turkish; others are taken from this computer by their name. The lines are divided as if a letter
    /// were half as wide as it is high (Subtitles.LineLength), whatever the font: so a wide one is made smaller here and a
    /// narrow one larger, until about as much fits into a line as was thought.
    /// </summary>
    sealed class SubtitleFont
    {
        /// <summary>A family inside of Kadraj, and what it has. Windows would make up for the rest: fatten what has only one weight.</summary>
        sealed class Own
        {
            public string Name, Folder = "letters";
            public int[] Weights;
            /// <summary>
            /// Its small letters are capital ones, too, and those of Turkish are not among them: "i" would lose its dot.
            /// So the text itself is made of capital letters.
            /// </summary>
            public bool HasOnlyCapitals;
            /// <summary>It is slanted by itself.</summary>
            public bool IsItalic;
        }

        static readonly Own[] own =
        {
            new Own { Name = "Manrope", Folder = "fonts", Weights = new[] { 500, 700, 800 } },
            new Own { Name = "Montserrat", Weights = new[] { 800 } },
            new Own { Name = "Poppins", Weights = new[] { 700 } },
            new Own { Name = "Barlow Condensed", Weights = new[] { 800 } },
            new Own { Name = "Anton", Weights = new[] { 400 } },
            new Own { Name = "Bebas Neue", Weights = new[] { 400 }, HasOnlyCapitals = true },
            new Own { Name = "Russo One", Weights = new[] { 400 } },
            new Own { Name = "Kanit", Weights = new[] { 900 }, IsItalic = true },
            new Own { Name = "Luckiest Guy", Weights = new[] { 400 }, HasOnlyCapitals = true },
            new Own { Name = "Bangers", Weights = new[] { 400 }, HasOnlyCapitals = true },
            new Own { Name = "Pixelify Sans", Weights = new[] { 700 } }
        };

        /// <summary>Said in every language of ours, with wide and narrow letters.</summary>
        const string Sample = "Kayıt bitince video kendiliğinden hazır oluyor";
        /// <summary>How wide a letter of Segoe UI Bold is there, for each pixel that it is high.</summary>
        const double Usual = 0.55;

        static readonly Dictionary<string, SubtitleFont> known = new Dictionary<string, SubtitleFont>();

        public readonly Typeface Face;
        /// <summary>How much larger these letters are made than those of Windows.</summary>
        public readonly double Scale;
        /// <summary>The text has to be made of capital letters: because it was chosen, or as the font has no others.</summary>
        public readonly bool IsCapital;
        /// <summary>From one line to the next, for each pixel of the size</summary>
        public readonly double LineHeight;
        /// <summary>That of Windows needs no help with its letters; the looks of before 3.0 have it.</summary>
        readonly bool isOther;
        /// <summary>The letters that one of ours has; null for others.</summary>
        readonly IDictionary<int, ushort> letters;

        SubtitleFont(Typeface face, bool isCapital, bool isOther, bool isOwn)
        {
            Face = face;
            IsCapital = isCapital;
            this.isOther = isOther;
            Scale = isOther || isCapital ? Fitting(face, isCapital) : 1;
            LineHeight = isOther ? Spacing(face, isCapital) : Least;
            GlyphTypeface glyphs;
            if (isOwn && face.TryGetGlyphTypeface(out glyphs)) letters = glyphs.CharacterToGlyphMap;
        }

        static Own Find(string name)
        {
            foreach (Own o in own) if (o.Name == name) return o;
            return null;
        }

        /// <summary>Whether there is anything to choose. Of a font of this computer one does not know, and Windows makes up for what it lacks.</summary>
        public static bool HasWeights(string name)
        {
            Own o = Find(name);
            return o == null || o.Weights.Length > 1;
        }

        public static bool HasSmallLetters(string name)
        {
            Own o = Find(name);
            return o == null || !o.HasOnlyCapitals;
        }

        public static bool StandsUpright(string name)
        {
            Own o = Find(name);
            return o == null || !o.IsItalic;
        }

        /// <summary>The nearest one that the font has.</summary>
        static int Nearest(int[] weights, int wanted)
        {
            int best = weights[0];
            foreach (int w in weights) if (Math.Abs(w - wanted) <= Math.Abs(best - wanted)) best = w;
            return best;
        }

        /// <summary>The names of ours, for the list in the editor.</summary>
        public static List<string> Names
        {
            get
            {
                List<string> names = new List<string>();
                foreach (Own o in own) names.Add(o.Name);
                return names;
            }
        }

        /// <summary>What a font has to have, or a sentence has holes.</summary>
        const string Needed = "AaZz0189", NeededInTurkish = "ĞğİıŞşÇçÖöÜü";
        static List<string> installed;

        /// <summary>
        /// The fonts of this computer that have all letters of the user's language, by name. It opens each of them, which
        /// takes a moment: not for the thread of the interface.
        /// </summary>
        public static List<string> Installed(bool isTurkish)
        {
            if (installed != null) return installed;
            List<string> names = new List<string>();
            foreach (FontFamily f in Fonts.SystemFontFamilies)
            {
                try
                {
                    GlyphTypeface face;
                    if (f.Source.Length > 100 || !new Typeface(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out face) || face.Symbol) continue;
                    bool hasAll = true;
                    foreach (char c in Needed + (isTurkish ? NeededInTurkish : "")) hasAll &= face.CharacterToGlyphMap.ContainsKey(c);
                    if (hasAll && !Names.Contains(f.Source)) names.Add(f.Source);
                }
                // A file that is broken, or was taken away just now: then there is one font less.
                catch (Exception e)
                {
                    if (!(e is System.IO.IOException) && !(e is FormatException) && !(e is UnauthorizedAccessException) && !(e is ArgumentException) && !(e is NotSupportedException) && !(e is System.Runtime.InteropServices.COMException)) throw;
                }
            }
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return installed = names;
        }

        public static FontFamily Family(string name)
        {
            Own o = Find(name);
            if (o != null) return Theme.Embedded("./" + o.Folder + "/#" + name + ", Segoe UI");
            // A name with a comma would be a list of names, one with # a place on the disk.
            string safe = (name ?? "").Replace(',', ' ').Replace('#', ' ').Replace('/', ' ').Replace('\\', ' ').Trim();
            return new FontFamily(safe.Length == 0 || safe.Length > 100 ? "Segoe UI" : safe + ", Segoe UI");
        }

        public static SubtitleFont Of(SubtitleStyle style)
        {
            Own o = Find(style.Font);
            bool isBox = style.Look == SubtitleLook.Box, isCapital = (style.Capitals ?? false) || o != null && o.HasOnlyCapitals, isItalic = (style.Italic ?? false) || o != null && o.IsItalic;
            int weight = style.Weight.HasValue ? (int)Maths.Clamp(style.Weight.Value, 100, 900) : isBox ? 600 : 700;
            if (o != null) weight = Nearest(o.Weights, weight);
            // Not without the "": .NET Framework joins nothing at all if the first one is null.
            string key = string.Join("|", style.Font ?? "", weight, isItalic, isCapital);
            lock (known)
            {
                SubtitleFont font;
                if (known.TryGetValue(key, out font)) return font;
                Typeface face = new Typeface(style.Font == null ? new FontFamily("Segoe UI") : Family(style.Font), isItalic ? FontStyles.Italic : FontStyles.Normal,
                    FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
                font = new SubtitleFont(face, isCapital, style.Font != null, o != null);
                // Somebody may go through all fonts of the computer.
                if (known.Count > 400) known.Clear();
                return known[key] = font;
            }
        }

        /// <summary>As close as lines have always been.</summary>
        const double Least = 1.25;

        /// <summary>
        /// Some letters are so high that the dot of an "İ" would stand in the cedilla above it. A drawing is parted in the
        /// middle between two lines (SubtitlePainter.Measure), so nothing of a line may reach further than that.
        /// </summary>
        static double Spacing(Typeface face, bool isCapital)
        {
            const string highAndLow = "ĞİÖŞÇÂbğşçgjpqy";
            FormattedText text = new FormattedText(isCapital ? Letters.Capitals(highAndLow, "tr") : highAndLow, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 100, Brushes.Black, 1);
            Rect ink = text.BuildGeometry(new Point(0, 0)).Bounds;
            return ink.IsEmpty ? Least : Maths.Clamp(2 * Math.Max(text.Height / 2 - ink.Top, ink.Bottom - text.Height / 2) / 100, Least, 2);
        }

        /// <summary>A line of these letters, and what fonts get wrong is put right in it.</summary>
        public FormattedText Lay(string text, bool isFromRight, double size)
        {
            FormattedText line = new FormattedText(text, CultureInfo.InvariantCulture, isFromRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Face, size, Brushes.White, 1);
            if (!isOther) return line;
            // Many fonts draw "fi" as one sign without a dot, and then "film" is read as "fılm". Nothing is joined across a change of the language.
            bool isApart = false;
            for (int i = 1, from = 0; i <= text.Length; i++)
            {
                if (i < text.Length && !(text[i - 1] == 'f' && "fijltı".IndexOf(text[i]) >= 0)) continue;
                if (isApart) line.SetCulture(turkish, from, i - from);
                isApart = !isApart;
                from = i;
            }
            // What ours do not have comes from Windows, and there it has to be asked for the heavy letters: those of ours are heavy at any weight.
            for (int i = 0, from = -1; letters != null && i <= text.Length; i++)
            {
                bool isMissing = i < text.Length && !letters.ContainsKey(text[i]);
                if (isMissing && from < 0) from = i;
                if (isMissing || from < 0) continue;
                line.SetFontWeight(FontWeights.ExtraBold, from, i - from);
                from = -1;
            }
            return line;
        }

        static readonly CultureInfo turkish = CultureInfo.GetCultureInfo("tr-TR");

        static double Fitting(Typeface face, bool isCapital)
        {
            string text = isCapital ? Letters.Capitals(Sample, "tr") : Sample;
            double width = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 100, Brushes.Black, 1).Width / 100 / text.Length;
            return width > 0 ? Maths.Clamp(Usual / width, 0.72, 1.45) : 1;
        }
    }
}
