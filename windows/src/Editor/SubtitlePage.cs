using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Models;
using Kadraj.Rendering;
using Text = Kadraj.App.Text;

namespace Kadraj.Editor
{
    /// <summary>
    /// How the subtitles of a style look on this very video: below them is a picture of it, and they have the colours and the
    /// place that are set. Drawn like in the video (SubtitleOverlay), only larger.
    /// </summary>
    sealed class SubtitleSample : FrameworkElement
    {
        const double Radius = 9;
        static readonly Pen edge = Paint.Line(0x1AFFFFFF, 1);

        readonly SubtitleStyle style;
        ImageSource ground;
        SubtitleStyle now = new SubtitleStyle();

        public SubtitleSample(SubtitleStyle style)
        {
            this.style = style;
            Height = 72;
        }

        /// <param name="ground">Null: there is no picture (yet).</param>
        public void Show(SubtitleStyle now, ImageSource ground)
        {
            if (this.ground == ground && Json.Same(this.now, now)) return;
            this.ground = ground;
            this.now = Json.Copy(now);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            d.PushClip(new RectangleGeometry(all, Radius, Radius));
            d.DrawRectangle(Theme.Lane, null, all);
            if (ground != null)
            {
                double k = Math.Max(all.Width / ground.Width, all.Height / ground.Height), w = ground.Width * k, h = ground.Height * k;
                d.DrawImage(ground, new Rect((all.Width - w) / 2, (all.Height - h) / 2, w, h));
            }
            d.Pop();
            d.DrawRoundedRectangle(null, edge, new Rect(0.5, 0.5, all.Width - 1, all.Height - 1), Radius - 0.5, Radius - 0.5);

            bool isBox = style.Look == SubtitleLook.Box;
            string[] text = Text.Get("Altyazın videoda\nböyle görünür").Split('\n');
            if (style.Length != SubtitleLength.TwoLines) text = new[] { text[1] };
            Typeface face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, isBox ? FontWeights.SemiBold : FontWeights.Bold, FontStretches.Normal);
            double size = style.Length == SubtitleLength.FewWords ? 15 : 11, beside = (isBox ? 0.5 : 0.2) * size, above = (isBox ? 0.2 : 0.12) * size, widest = 0;
            Brush color = new SolidColorBrush(ColorWell.ToColor(now.TextColor));
            List<FormattedText> lines = new List<FormattedText>();
            foreach (string line in text)
            {
                lines.Add(new FormattedText(line, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip));
                widest = Math.Max(widest, lines[lines.Count - 1].Width);
            }
            int last = text[text.Length - 1].LastIndexOf(' ') + 1;
            if (style.HighlightsWord) lines[lines.Count - 1].SetForegroundBrush(new SolidColorBrush(ColorWell.ToColor(now.HighlightColor)), last, text[text.Length - 1].Length - last);
            double height = lines.Count * 1.25 * size + 2 * above, top = Subtitles.Top(now.Position, 16.0 / 9, all.Height, height);
            // The video mixes light, not numbers: there more shines through the box than its colour says.
            if (isBox) d.DrawRoundedRectangle(Theme.Brush(0xC00E0E12), null, new Rect((all.Width - widest) / 2 - beside, top, widest + 2 * beside, height), size * 0.35, size * 0.35);
            for (int pass = isBox ? 1 : 0; pass < 2; pass++)
                for (int n = 0; n < lines.Count; n++)
                {
                    Point at = new Point((all.Width - lines[n].Width) / 2, top + above + (n + 0.5) * 1.25 * size - lines[n].Height / 2);
                    if (pass == 1)
                    {
                        d.DrawText(lines[n], at);
                        continue;
                    }
                    Geometry letters = lines[n].BuildGeometry(at);
                    d.DrawGeometry(null, Edge(0x400A0A0E, 0.36 * size), letters);
                    d.DrawGeometry(null, Edge(0xF00A0A0E, 0.2 * size), letters);
                }
        }

        static Pen Edge(uint color, double width)
        {
            return new Pen(Theme.Brush(color), width) { LineJoin = PenLineJoin.Round };
        }
    }

    /// <summary>How the subtitles look in the video, and the file for YouTube and players.</summary>
    sealed class SubtitlePage : InspectorPage
    {
        sealed class Look
        {
            public string Name;
            public SubtitleStyle Style;
            public SubtitleSample Sample;
            public Tile Tile;

            /// <summary>The size and the colour of the letters are not part of it, they stay.</summary>
            public void ApplyTo(SubtitleStyle s)
            {
                s.Look = Style.Look;
                s.Length = Style.Length;
                s.HighlightsWord = Style.HighlightsWord;
            }

            public bool Matches(SubtitleStyle s)
            {
                return s.Look == Style.Look && s.Length == Style.Length && s.HighlightsWord == Style.HighlightsWord;
            }
        }

        readonly Thumbnails thumbnails;

        public SubtitlePage(EditorModel model, Thumbnails thumbnails) : base(model)
        {
            this.thumbnails = thumbnails;
            string highlight = Text.Get("Söylenen sözü vurgula");
            Add(
                Ui.Column(16, Switch(Text.Get("Videoda göster"), Text.Get("Altyazıyı göster"), p => p.Subtitles.Visible, SetVisible, Text.Get("Altyazı videonun üstüne yazılır; izleyen kapatamaz.")), Looks()),
                ShownWhile(() => Project.Subtitles.Visible, Section(Text.Get("Görünüm"),
                    Named(Text.Get("Aynı anda"), Choice(Text.Get("Altyazı uzunluğu"), new[] { Text.Get("İki satır"), Text.Get("Tek satır"), Text.Get("Birkaç söz") }, p => (int)p.Subtitles.Length, (p, i) => p.Subtitles.Length = (SubtitleLength)i)),
                    Named(Text.Get("Konum"), Choice(Text.Get("Altyazı konumu"), new[] { Text.Get("Altta"), Text.Get("Ortada"), Text.Get("Üstte") }, p => (int)p.Subtitles.Position, (p, i) => p.Subtitles.Position = (SubtitlePosition)i)),
                    Slider(Text.Get("Boyut"), Text.Get("Altyazı boyutu"), 0.5, 2, 0.05, Percent, p => p.Subtitles.Size, (p, v) => p.Subtitles.Size = v, 1),
                    Divider(),
                    Named(Text.Get("Harflerin çevresi"), Choice(Text.Get("Altyazı görünümü"), new[] { Text.Get("Zeminli"), Text.Get("Konturlu") }, p => (int)p.Subtitles.Look, (p, i) => p.Subtitles.Look = (SubtitleLook)i)),
                    Colour(Text.Get("Yazı rengi"), Text.Get("Altyazı yazı rengi"), false, p => p.Subtitles.TextColor, (p, c) => p.Subtitles.TextColor = c),
                    Switch(highlight, highlight, p => p.Subtitles.HighlightsWord, (p, v) => p.Subtitles.HighlightsWord = v),
                    ShownWhile(() => Project.Subtitles.HighlightsWord, Colour(Text.Get("Vurgu rengi"), Text.Get("Altyazı vurgu rengi"), false, p => p.Subtitles.HighlightColor, (p, c) => p.Subtitles.HighlightColor = c)))),
                Section(Text.Get("Altyazı Dosyası"),
                    Small(Text.Get("YouTube'a videoyla birlikte yükleyebileceğin .srt dosyası. Orada izleyen altyazıyı açıp kapatabilir.")),
                    Wide(Text.Get("Altyazıyı Kaydet…"), Glyph.Save, Save),
                    Switch(Text.Get("Dışa aktarırken de kaydet"), Text.Get("Altyazı dosyası"), p => p.Export.SubtitleFile, (p, v) => p.Export.SubtitleFile = v, Text.Get("Videonun yanına aynı adla konur"))));
        }

        static Stack Named(string name, UIElement choice)
        {
            return Ui.Column(8, Caption(name), choice);
        }

        /// <summary>
        /// In a square picture a bubble in a lower corner leaves no room beside it, and they would cover the face: there they
        /// begin at the top. An upright one has room above the bubble, where they are anyway.
        /// </summary>
        public static void SetVisible(Project p, bool isVisible)
        {
            IPlacement camera = p.CameraStyle;
            if (isVisible && !p.Subtitles.Visible && p.Subtitles.Position == SubtitlePosition.Bottom && p.HasCameraVideo && camera.Kind == LayoutKind.Bubble
                && Arrangement.PlaceOf(camera).Y > 0.5 && !Arrangement.IsWide(p) && !Subtitles.IsUpright(Scene.Aspect(p))) p.Subtitles.Position = SubtitlePosition.Top;
            p.Subtitles.Visible = isVisible;
        }

        /// <summary>Choosing one also shows the subtitles: nobody chooses a look for something that is not there.</summary>
        UIElement Looks()
        {
            List<Look> looks = new List<Look>
            {
                new Look { Name = Text.Get("Klasik"), Style = new SubtitleStyle { HighlightsWord = false } },
                new Look { Name = Text.Get("Sade"), Style = new SubtitleStyle { Look = SubtitleLook.Outline, HighlightsWord = false } },
                new Look { Name = Text.Get("Vurgulu"), Style = new SubtitleStyle { Length = SubtitleLength.OneLine } },
                new Look { Name = Text.Get("Canlı"), Style = new SubtitleStyle { Look = SubtitleLook.Outline, Length = SubtitleLength.FewWords } }
            };
            UniformGrid grid = Tile.Table(2, true);
            foreach (Look each in looks)
            {
                Look look = each;
                look.Sample = new SubtitleSample(look.Style);
                look.Tile = new Tile(look.Sample, look.Name, 9, () => Change(Text.Get("Altyazı stili"), delegate(Project p)
                {
                    look.ApplyTo(p.Subtitles);
                    SetVisible(p, true);
                }, false), look.Name);
                grid.Children.Add(look.Tile);
            }
            OnUpdate(delegate
            {
                ImageSource ground = thumbnails.At(Model.ShownSource);
                foreach (Look l in looks)
                {
                    l.Tile.IsChosen = Project.Subtitles.Visible && l.Matches(Project.Subtitles);
                    l.Sample.Show(Project.Subtitles, ground);
                }
            });
            thumbnails.Added += Expire;
            return grid;
        }

        void Save()
        {
            SpokenText text = Model.Speech.Spoken;
            if (text == null) return;
            if (!SubtitleFile.HasLines(Project, text))
            {
                Dialog.Tell(Window.GetWindow(this), Text.Get("Kaydedilecek altyazı yok"), Text.Get("Videodaki sözlerin hepsi kesilmiş ya da iki kattan hızlı oynatılıyor."));
                return;
            }
            Model.Pause();
            string path = Destination.Ask(Window.GetWindow(this), Text.Get("Altyazıyı Kaydet"), SubtitleFile.NameFor(ExportPanel.FileName(Project.Name), text), SubtitleFile.Extension, Text.Get("Altyazı dosyası"));
            if (path == null) return;
            try
            {
                SubtitleFile.Write(Project, text, path);
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                Dialog.Tell(Window.GetWindow(this), Text.Get("Altyazı dosyası kaydedilemedi"), e.Message);
            }
        }
    }
}
