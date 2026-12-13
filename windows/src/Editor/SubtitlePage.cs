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
    /// <summary>Two words that look like the subtitles of a style.</summary>
    sealed class SubtitleSample : FrameworkElement
    {
        static readonly Brush behind = Theme.Gradient(0xFF5B6CFF, 0xFFB05CE6);

        readonly SubtitleStyle style;

        public SubtitleSample(SubtitleStyle style)
        {
            this.style = style;
            Height = 52;
        }

        protected override void OnRender(DrawingContext d)
        {
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            d.DrawRoundedRectangle(behind, null, all, 7, 7);
            bool isBox = style.Look == SubtitleLook.Box, isBrief = style.Length == SubtitleLength.FewWords;
            string first = Text.Get("Merhaba"), second = Text.Get("dünya"), text = first + " " + second;
            Typeface face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, isBox ? FontWeights.SemiBold : FontWeights.Bold, FontStretches.Normal);
            double size = isBrief ? 19 : 13.5;
            FormattedText line = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Theme.Text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (style.HighlightsWord) line.SetForegroundBrush(new SolidColorBrush(ColorWell.ToColor(style.HighlightColor)), first.Length + 1, second.Length);
            line.SetFontSize(Math.Min(size, size * (all.Width - 22) / line.Width));
            Point at = new Point((all.Width - line.Width) / 2, (all.Height - line.Height) / 2);
            if (isBox) d.DrawRoundedRectangle(Theme.Brush(0xEB0E0E12), null, new Rect(at.X - 7, at.Y - 2.5, line.Width + 14, line.Height + 5), 5, 5);
            else d.DrawGeometry(null, new Pen(Theme.Brush(0xF00A0A0E), 3) { LineJoin = PenLineJoin.Round }, line.BuildGeometry(at));
            d.DrawText(line, at);
        }
    }

    /// <summary>How the subtitles look in the video, and the file for YouTube and players.</summary>
    sealed class SubtitlePage : InspectorPage
    {
        sealed class Look
        {
            public string Name;
            public SubtitleStyle Style;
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

        public SubtitlePage(EditorModel model) : base(model)
        {
            Func<bool> isShown = () => Project.Subtitles.Visible;
            string highlight = Text.Get("Söylenen sözü vurgula");
            Add(
                Card(Text.Get("Altyazı"), Glyph.Edit,
                    Switch(Text.Get("Videoda göster"), Text.Get("Altyazıyı göster"), p => p.Subtitles.Visible, SetVisible, Text.Get("Altyazı videonun üstüne yazılır; izleyen kapatamaz.")),
                    Looks()),
                ShownWhile(isShown, Card(Text.Get("Görünüm"), Glyph.Sliders,
                    Choice(Text.Get("Altyazı görünümü"), new[] { Text.Get("Zeminli"), Text.Get("Konturlu") }, p => (int)p.Subtitles.Look, (p, i) => p.Subtitles.Look = (SubtitleLook)i),
                    Ui.Column(6, Caption(Text.Get("Aynı anda")), Choice(Text.Get("Altyazı uzunluğu"), new[] { Text.Get("İki satır"), Text.Get("Tek satır"), Text.Get("Birkaç söz") }, p => (int)p.Subtitles.Length, (p, i) => p.Subtitles.Length = (SubtitleLength)i)),
                    Ui.Column(6, Caption(Text.Get("Konum")), Choice(Text.Get("Altyazı konumu"), new[] { Text.Get("Altta"), Text.Get("Ortada"), Text.Get("Üstte") }, p => (int)p.Subtitles.Position, (p, i) => p.Subtitles.Position = (SubtitlePosition)i)),
                    Slider(Text.Get("Boyut"), Text.Get("Altyazı boyutu"), 0.5, 2, 0.05, Percent, p => p.Subtitles.Size, (p, v) => p.Subtitles.Size = v, 1),
                    Colour(Text.Get("Yazı rengi"), Text.Get("Altyazı yazı rengi"), false, p => p.Subtitles.TextColor, (p, c) => p.Subtitles.TextColor = c),
                    Divider(),
                    Switch(highlight, highlight, p => p.Subtitles.HighlightsWord, (p, v) => p.Subtitles.HighlightsWord = v),
                    ShownWhile(() => Project.Subtitles.HighlightsWord, Colour(Text.Get("Vurgu rengi"), Text.Get("Altyazı vurgu rengi"), false, p => p.Subtitles.HighlightColor, (p, c) => p.Subtitles.HighlightColor = c)))),
                Card(Text.Get("Altyazı Dosyası"), Glyph.Save,
                    Small(Text.Get("YouTube'a videoyla birlikte yükleyebileceğin .srt dosyası. Orada izleyen altyazıyı açıp kapatabilir.")),
                    Wide(Text.Get("Altyazıyı Kaydet…"), Glyph.Save, Save),
                    Switch(Text.Get("Dışa aktarırken de kaydet"), Text.Get("Altyazı dosyası"), p => p.Export.SubtitleFile, (p, v) => p.Export.SubtitleFile = v, Text.Get("Videonun yanına aynı adla konur"))));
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
            UniformGrid grid = new UniformGrid { Columns = 2, Margin = new Thickness(-3) };
            foreach (Look each in looks)
            {
                Look look = each;
                TextBlock name = Ui.Text(look.Name, 11.5);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                look.Tile = new Tile(Ui.Column(4, new SubtitleSample(look.Style), name), look.Name, 8, () => Change(Text.Get("Altyazı stili"), delegate(Project p)
                {
                    look.ApplyTo(p.Subtitles);
                    SetVisible(p, true);
                }, false));
                grid.Children.Add(look.Tile);
            }
            OnUpdate(delegate { foreach (Look l in looks) l.Tile.IsChosen = Project.Subtitles.Visible && l.Matches(Project.Subtitles); });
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
