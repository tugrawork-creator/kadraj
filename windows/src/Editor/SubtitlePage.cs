using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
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
    /// place that are set. Drawn like in the video. With the mouse over it, it moves as it does there.
    /// </summary>
    sealed class SubtitleSample : FrameworkElement
    {
        const double Radius = 9;
        /// <summary>Seconds: from one word to the next, how long the last one stays, and then nothing moves any more.</summary>
        const double Word = 0.45, Rest = 0.9;
        static readonly Pen edge = Paint.Line(0x1AFFFFFF, 1);

        readonly SubtitleDesign design;
        ImageSource ground;
        SubtitleStyle now = new SubtitleStyle();
        /// <summary>As it is drawn: the design, with what is set</summary>
        SubtitleStyle shown;
        /// <summary>When it has begun to move</summary>
        DateTime? begun;

        public SubtitleSample(SubtitleDesign design)
        {
            this.design = design;
            Height = 72;
            Unloaded += delegate { Stop(); };
        }

        /// <param name="ground">Null: there is no picture (yet).</param>
        public void Show(SubtitleStyle now, ImageSource ground)
        {
            if (this.ground == ground && shown != null && Json.Same(this.now, now)) return;
            this.ground = ground;
            this.now = Json.Copy(now);
            shown = Json.Copy(now);
            design.ApplyTo(shown);
            // The video mixes light, not numbers: there more shines through the box than its colour says.
            if (shown.Look == SubtitleLook.Box && !shown.BoxColor.HasValue) shown.BoxColor = Rgba.Hex(0x0E0E12, 0.75);
            InvalidateVisual();
        }

        /// <summary>Shows how it moves, again and again until Stop.</summary>
        public void Play()
        {
            if (begun != null || !Motion.IsOn) return;
            begun = DateTime.UtcNow;
            CompositionTarget.Rendering += OnRendering;
        }

        public void Stop()
        {
            if (begun == null) return;
            begun = null;
            CompositionTarget.Rendering -= OnRendering;
            InvalidateVisual();
        }

        void OnRendering(object sender, EventArgs e)
        {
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
            if (shown != null) DrawWords(d, all, begun == null ? double.MaxValue : (DateTime.UtcNow - begun.Value).TotalSeconds);
            d.Pop();
            d.DrawRoundedRectangle(null, edge, new Rect(0.5, 0.5, all.Width - 1, all.Height - 1), Radius - 0.5, Radius - 0.5);
        }

        void DrawWords(DrawingContext d, Rect all, double time)
        {
            List<string> texts = new List<string>(Text.Get("Altyazın videoda\nböyle görünür").Split('\n'));
            if (shown.Length != SubtitleLength.TwoLines) texts.RemoveAt(0);
            bool isAlone = shown.Spoken == SpokenLook.Alone;
            int count = 0;
            List<int[]> places = new List<int[]>();
            foreach (string text in texts)
            {
                List<int> begin = new List<int> { 0 };
                for (int i = 0; i < text.Length; i++) if (text[i] == ' ') begin.Add(i + 1);
                count += begin.Count;
                begin.Add(text.Length);
                places.Add(begin.ToArray());
            }
            double round = count * Word + Rest, t = time == double.MaxValue ? round : time % round;
            int spoken = Math.Min(count - 1, (int)(t / Word));
            double since = time == double.MaxValue ? 60 : t - spoken * Word;
            if (isAlone)
            {
                string[] words = string.Join(" ", texts).Split(' ');
                texts = new List<string> { words[spoken] };
                places = new List<int[]> { new[] { 0, words[spoken].Length } };
            }
            double size = isAlone ? 21 : shown.Length == SubtitleLength.FewWords ? 16 : 11.5;
            SubtitlePainter painter = new SubtitlePainter(shown, texts, places, Text.IsTurkish ? "tr" : "en", false, size, all.Width * 0.94);
            d.PushTransform(new TranslateTransform((all.Width - painter.Width) / 2, Subtitles.Top(shown.Position, 16.0 / 9, all.Height, painter.Height)));
            // At rest one sees best what it does while a word is half full.
            painter.DrawMoment(d, isAlone ? 0 : spoken, time == double.MaxValue ? 0.5 : since / Word, SubtitleMovement.At(shown, painter.Size, isAlone ? since : time == double.MaxValue ? 60 : t, since));
            d.Pop();
        }
    }

    /// <summary>How the subtitles look in the video, and the file for YouTube and players.</summary>
    sealed class SubtitlePage : InspectorPage
    {
        sealed class Look
        {
            public SubtitleDesign Design;
            public SubtitleSample Sample;
            public Tile Tile;
        }

        /// <summary>One line of the list of fonts</summary>
        sealed class FontLine
        {
            /// <summary>Null: that of Windows</summary>
            public string Name;
            public string Title { get; set; }
            public FontFamily Family { get; set; }

            public override string ToString()
            {
                return Title;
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
                ShownWhile(() => Project.Subtitles.Visible, LettersCard()),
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
            List<Look> looks = SubtitleDesign.All.ConvertAll(d => new Look { Design = d, Sample = new SubtitleSample(d) });
            UniformGrid grid = Tile.Table(2, true);
            foreach (Look each in looks)
            {
                Look look = each;
                look.Tile = new Tile(look.Sample, look.Design.Name, 9, () => Change(Text.Get("Altyazı stili"), delegate(Project p)
                {
                    look.Design.ApplyTo(p.Subtitles);
                    SetVisible(p, true);
                }, false), look.Design.Name);
                look.Tile.MouseEnter += delegate { look.Sample.Play(); };
                look.Tile.MouseLeave += delegate { look.Sample.Stop(); };
                grid.Children.Add(look.Tile);
            }
            OnUpdate(delegate
            {
                ImageSource ground = thumbnails.At(Model.ShownSource);
                foreach (Look l in looks)
                {
                    l.Tile.IsChosen = Project.Subtitles.Visible && l.Design.Matches(Project.Subtitles);
                    l.Sample.Show(Project.Subtitles, ground);
                }
            });
            thumbnails.Added += Expire;
            return grid;
        }

        // ------------------------------------------------------------------ Letters

        /// <summary>Everything about the letters. Whoever only wants a look never needs it.</summary>
        UIElement LettersCard()
        {
            string thick = Text.Get("Kenar kalınlığı");
            return Section(Text.Get("Yazı Tipi"),
                FontList(),
                // A font of ours may have but one of these.
                ShownWhile(() => SubtitleFont.HasWeights(Project.Subtitles.Font), Named(Text.Get("Harf kalınlığı"), Choice(Text.Get("Harf kalınlığı"), new[] { Text.Get("Normal"), Text.Get("Kalın harf"), Text.Get("En kalın") },
                    delegate(Project p) { int w = p.Subtitles.Weight ?? (p.Subtitles.Look == SubtitleLook.Box ? 600 : 700); return w < 550 ? 0 : w < 750 ? 1 : 2; }, (p, i) => p.Subtitles.Weight = i == 0 ? 400 : i == 1 ? 700 : 800))),
                ShownWhile(() => SubtitleFont.HasSmallLetters(Project.Subtitles.Font), Switch(Text.Get("Büyük harf"), Text.Get("Büyük harf"), p => p.Subtitles.Capitals ?? false, (p, v) => p.Subtitles.Capitals = v ? true : (bool?)null)),
                ShownWhile(() => SubtitleFont.StandsUpright(Project.Subtitles.Font), Switch(Text.Get("Eğik"), Text.Get("Eğik"), p => p.Subtitles.Italic ?? false, (p, v) => p.Subtitles.Italic = v ? true : (bool?)null)),
                Divider(),
                Listed(Text.Get("Söylenen söz"), Text.Get("Söylenen sözün görünüşü"), new[] { Text.Get("Renk değiştirir"), Text.Get("Kutu içinde"), Text.Get("Renk dolar"), Text.Get("Tek başına"), Text.Get("Yazıldıkça gelir") },
                    p => (int)(p.Subtitles.Spoken ?? SpokenLook.Colour), delegate(Project p, int i)
                    {
                        p.Subtitles.Spoken = i == 0 ? (SpokenLook?)null : (SpokenLook)i;
                        // Without the other colour there is nothing to be seen of these.
                        if (i == (int)SpokenLook.Box || i == (int)SpokenLook.Fill) p.Subtitles.HighlightsWord = true;
                    }),
                Listed(Text.Get("Hareket"), Text.Get("Altyazı hareketi"), new[] { Text.Get("Yok"), Text.Get("Patlar"), Text.Get("Zıplar"), Text.Get("Belirir"), Text.Get("Kayarak gelir") },
                    p => (int)(p.Subtitles.Motion ?? SubtitleMotion.None), (p, i) => p.Subtitles.Motion = i == 0 ? (SubtitleMotion?)null : (SubtitleMotion)i),
                Divider(),
                ShownWhile(() => Project.Subtitles.Look == SubtitleLook.Outline, Ui.Column(12,
                    Slider(thick, thick, 0, 0.4, 0.02, v => Text.Percent(v / 0.4), p => p.Subtitles.Edge ?? 0.15, (p, v) => p.Subtitles.Edge = v, 0.15),
                    Colour(Text.Get("Kenar rengi"), Text.Get("Kenar rengi"), false, p => p.Subtitles.EdgeColor ?? Rgba.Hex(0x0A0A0E), (p, c) => p.Subtitles.EdgeColor = c),
                    Switch(Text.Get("Sert gölge"), Text.Get("Sert gölge"), p => (p.Subtitles.Shadow ?? 0) > 0, (p, v) => p.Subtitles.Shadow = v ? 0.08 : (double?)null),
                    ShownWhile(() => (Project.Subtitles.Shadow ?? 0) > 0, Colour(Text.Get("Gölge rengi"), Text.Get("Gölge rengi"), false, p => p.Subtitles.ShadowColor ?? Rgba.Hex(0x0A0A0E), (p, c) => p.Subtitles.ShadowColor = c)))),
                ShownWhile(() => Project.Subtitles.Look == SubtitleLook.Box, Colour(Text.Get("Zemin rengi"), Text.Get("Zemin rengi"), true, p => p.Subtitles.BoxColor ?? Rgba.Hex(0x0E0E12, 0.92), (p, c) => p.Subtitles.BoxColor = c)));
        }

        /// <summary>A name, and beside it a list that opens.</summary>
        UIElement Listed(string title, string action, string[] names, Func<Project, int> get, Action<Project, int> set)
        {
            Picker list = new Picker(true) { HorizontalAlignment = HorizontalAlignment.Right, ItemsSource = names };
            AutomationProperties.SetName(list, action);
            bool isShowing = false;
            list.SelectionChanged += delegate { if (!isShowing && list.SelectedIndex >= 0) Change(action, p => set(p, list.SelectedIndex), false); };
            OnUpdate(delegate
            {
                isShowing = true;
                list.SelectedIndex = get(Project);
                isShowing = false;
            });
            return Ui.Row(8, Caption(title), Ui.Spacer(), list);
        }

        /// <summary>
        /// Ours first, then those of this computer, each in its own letters. A project knows only the name: on a computer
        /// without that font the subtitles have the letters of Windows.
        /// </summary>
        UIElement FontList()
        {
            Picker list = new Picker { MaxDropDownHeight = 420 };
            string action = Text.Get("Altyazı yazı tipi");
            AutomationProperties.SetName(list, action);
            ScrollViewer.SetCanContentScroll(list, true);
            list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            FrameworkElementFactory line = new FrameworkElementFactory(typeof(TextBlock));
            line.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title"));
            line.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding("Family"));
            line.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            list.ItemTemplate = new DataTemplate { VisualTree = line };
            List<FontLine> all = new List<FontLine> { new FontLine { Title = Text.Get("Windows yazısı"), Family = new FontFamily("Segoe UI") } };
            Action<string> add = name => all.Add(new FontLine { Name = name, Title = name, Family = SubtitleFont.Family(name) });
            foreach (string name in SubtitleFont.Names) add(name);
            bool isShowing = false;
            Action show = delegate
            {
                isShowing = true;
                string name = Project.Subtitles.Font;
                // Of a style, of another computer, or this list has not been filled yet.
                if (!all.Exists(f => f.Name == name))
                {
                    add(name);
                    list.ItemsSource = null;
                }
                if (list.ItemsSource == null) list.ItemsSource = all.ToArray();
                list.SelectedIndex = all.FindIndex(f => f.Name == name);
                isShowing = false;
            };
            list.SelectionChanged += delegate
            {
                FontLine chosen = list.SelectedItem as FontLine;
                if (!isShowing && chosen != null && chosen.Name != Project.Subtitles.Font) Change(action, p => p.Subtitles.Font = chosen.Name, false);
            };
            bool isFilled = false;
            list.DropDownOpened += async delegate
            {
                if (isFilled) return;
                isFilled = true;
                List<string> names = await System.Threading.Tasks.Task.Run(() => SubtitleFont.Installed(Text.IsTurkish));
                foreach (string name in names) if (!all.Exists(f => f.Name == name)) add(name);
                list.ItemsSource = null;
                show();
            };
            OnUpdate(show);
            return list;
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
