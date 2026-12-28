using System.Collections.Generic;
using Kadraj.App;

namespace Kadraj.Models
{
    /// <summary>
    /// The looks of subtitles that Kadraj brings along. Choosing one sets the letters, their edge and what moves; the place
    /// and the size stay as they are, and so do colours that the user has chosen.
    /// </summary>
    sealed class SubtitleDesign
    {
        public string Name;
        /// <summary>The same in all languages</summary>
        public string Key;
        /// <summary>What Claude and ChatGPT call it (EditPlan)</summary>
        public string Id;
        public SubtitleStyle Style;

        static List<SubtitleDesign> known;

        public static List<SubtitleDesign> All
        {
            get
            {
                if (known != null) return known;
                List<SubtitleDesign> all = new List<SubtitleDesign>();
                // The four of before 3.0 need nothing that an older Kadraj does not know.
                Add(all, "Klasik", "classic", new SubtitleStyle { HighlightsWord = false });
                Add(all, "Sade", "plain", new SubtitleStyle { Look = SubtitleLook.Outline, HighlightsWord = false });
                Add(all, "Vurgulu", "highlighted", new SubtitleStyle { Length = SubtitleLength.OneLine });
                Add(all, "Canlı", "lively", new SubtitleStyle { Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords });
                // A weight that a font of ours does not have is that of the next font the user chooses for this look.
                Add(all, "Patlayan", "pop", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords, Font = "Anton", Weight = 800, Capitals = true, Edge = 0.2, Motion = SubtitleMotion.Pop
                });
                Add(all, "Karaoke", "karaoke", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.OneLine, Font = "Barlow Condensed", Weight = 800, Edge = 0.18, Spoken = SpokenLook.Fill, HighlightColor = Rgba.Hex(0x39FF88)
                });
                Add(all, "Kutulu", "boxed", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords, Font = "Poppins", Weight = 700, Edge = 0.14, Spoken = SpokenLook.Box, HighlightColor = Rgba.Hex(0x7C4DFF)
                });
                Add(all, "Tek Söz", "one word", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords, HighlightsWord = false, Font = "Bebas Neue", Weight = 800, Capitals = true, Edge = 0.16,
                    Spoken = SpokenLook.Alone, Motion = SubtitleMotion.Pop
                });
                Add(all, "Espor", "esports", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords, Font = "Kanit", Weight = 900, Italic = true, Capitals = true, Edge = 0.12,
                    Shadow = 0.08, ShadowColor = Rgba.Hex(0xE0243C), Motion = SubtitleMotion.Slide, HighlightColor = Rgba.Hex(0x29E6FF)
                });
                Add(all, "Çizgi Roman", "comic", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords, Font = "Luckiest Guy", Weight = 800, Capitals = true, Edge = 0.24, Motion = SubtitleMotion.Jump
                });
                Add(all, "Daktilo", "typewriter", new SubtitleStyle
                {
                    Look = SubtitleLook.Outline, Length = SubtitleLength.OneLine, Font = "Consolas", Weight = 700, Edge = 0.12, Spoken = SpokenLook.Typed, HighlightColor = Rgba.Hex(0x39FF88)
                });
                // Dark letters: SubtitlePainter makes them so on a light plate.
                Add(all, "Manşet", "headline", new SubtitleStyle
                {
                    Length = SubtitleLength.OneLine, HighlightsWord = false, Font = "Montserrat", Weight = 800, Capitals = true, BoxColor = Rgba.Hex(0xFFD60A),
                    Motion = SubtitleMotion.Appear
                });
                return known = all;
            }
        }

        static void Add(List<SubtitleDesign> all, string name, string id, SubtitleStyle style)
        {
            all.Add(new SubtitleDesign { Name = Text.Get(name), Key = name, Id = id, Style = style });
        }

        public void ApplyTo(SubtitleStyle s)
        {
            // A colour that one of these has brought along goes with it; any other was chosen by the user.
            bool isTheirText = !All.Exists(d => Json.Same(d.Style.TextColor, s.TextColor)), isTheirOther = !All.Exists(d => Json.Same(d.Style.HighlightColor, s.HighlightColor));
            Rgba text = s.TextColor, other = s.HighlightColor;
            Copy(Style, s);
            // On a plate of another colour the letters are what they have to be.
            if (isTheirText && !Style.BoxColor.HasValue) s.TextColor = text;
            if (isTheirOther) s.HighlightColor = other;
        }

        /// <summary>Whether it looks like this, apart from the colours of the letters.</summary>
        public bool Matches(SubtitleStyle s)
        {
            SubtitleStyle same = new SubtitleStyle { Visible = s.Visible, Position = s.Position, Size = s.Size, Extra = s.Extra };
            Copy(Style, same);
            same.TextColor = s.TextColor;
            same.HighlightColor = s.HighlightColor;
            return Json.Same(same, s);
        }

        /// <summary>Everything but whether and where they are shown, and how large.</summary>
        static void Copy(SubtitleStyle from, SubtitleStyle to)
        {
            to.Look = from.Look;
            to.Length = from.Length;
            to.HighlightsWord = from.HighlightsWord;
            to.TextColor = from.TextColor;
            to.HighlightColor = from.HighlightColor;
            to.Font = from.Font;
            to.Weight = from.Weight;
            to.Italic = from.Italic;
            to.Capitals = from.Capitals;
            to.Edge = from.Edge;
            to.EdgeColor = from.EdgeColor;
            to.Shadow = from.Shadow;
            to.ShadowColor = from.ShadowColor;
            to.BoxColor = from.BoxColor;
            to.Spoken = from.Spoken;
            to.Motion = from.Motion;
        }
    }
}
