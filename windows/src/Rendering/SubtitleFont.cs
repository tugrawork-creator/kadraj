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
    /// The letters of the subtitles. Those that Kadraj brings along (windows/res/fonts) look the same on every computer and
    /// have all letters of Turkish; others are taken from this computer by their name. The lines are divided as if a letter
    /// were half as wide as it is high (Subtitles.LineLength), whatever the font: so a wide one is made smaller here and a
    /// narrow one larger, until about as much fits into a line as was thought.
    /// </summary>
    sealed class SubtitleFont
    {
        /// <summary>A family inside of Kadraj, and the weights it has.</summary>
        sealed class Own
        {
            public string Name;
            public int[] Weights;
        }

        static readonly Own[] own = { new Own { Name = "Manrope", Weights = new[] { 500, 700, 800 } } };

        /// <summary>Said in every language of ours, with wide and narrow letters.</summary>
        const string Sample = "Kayıt bitince video kendiliğinden hazır oluyor";
        /// <summary>How wide a letter of Segoe UI Bold is there, for each pixel that it is high.</summary>
        const double Usual = 0.55;

        static readonly Dictionary<string, SubtitleFont> known = new Dictionary<string, SubtitleFont>();

        public readonly Typeface Face;
        /// <summary>How much larger these letters are made than those of Windows.</summary>
        public readonly double Scale;

        SubtitleFont(Typeface face, double scale)
        {
            Face = face;
            Scale = scale;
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
            foreach (Own o in own) if (o.Name == name) return Theme.Embedded("./fonts/#" + name + ", Segoe UI");
            // A name with a comma would be a list of names, one with # a place on the disk.
            string safe = (name ?? "").Replace(',', ' ').Replace('#', ' ').Replace('/', ' ').Replace('\\', ' ').Trim();
            return new FontFamily(safe.Length == 0 || safe.Length > 100 ? "Segoe UI" : safe + ", Segoe UI");
        }

        public static SubtitleFont Of(SubtitleStyle style)
        {
            bool isBox = style.Look == SubtitleLook.Box, isCapital = style.Capitals ?? false;
            int weight = style.Weight.HasValue ? (int)Maths.Clamp(style.Weight.Value, 100, 900) : isBox ? 600 : 700;
            bool isItalic = style.Italic ?? false;
            // Not without the "": .NET Framework joins nothing at all if the first one is null.
            string key = string.Join("|", style.Font ?? "", weight, isItalic, isCapital);
            lock (known)
            {
                SubtitleFont font;
                if (known.TryGetValue(key, out font)) return font;
                Typeface face = new Typeface(style.Font == null ? new FontFamily("Segoe UI") : Family(style.Font), isItalic ? FontStyles.Italic : FontStyles.Normal,
                    FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
                font = new SubtitleFont(face, style.Font == null && !isCapital ? 1 : Fitting(face, isCapital));
                // Somebody may go through all fonts of the computer.
                if (known.Count > 400) known.Clear();
                return known[key] = font;
            }
        }

        static double Fitting(Typeface face, bool isCapital)
        {
            string text = isCapital ? Letters.Capitals(Sample, "tr") : Sample;
            double width = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 100, Brushes.Black, 1).Width / 100 / text.Length;
            return width > 0 ? Maths.Clamp(Usual / width, 0.72, 1.45) : 1;
        }
    }
}
