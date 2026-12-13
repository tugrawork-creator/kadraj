using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>Title, description and chapters for YouTube, made from the text when the user asks for them.</summary>
    sealed class VideoTextsPage : WiroPage
    {
        Job<VideoTexts> job;
        string problem;
        WiroProblem cause;
        WiroKey used;

        public VideoTextsPage(EditorModel model) : base(model)
        {
            Add(Card(Text.Get("YouTube Metinleri"), Glyph.Wand,
                    Ui.Note(Text.Get("Videoda anlattıklarından başlık, açıklama ve bölüm önerileri çıkarır."), 12),
                    ShownWhile(() => job == null, Ui.Column(10, Trouble(() => used == WiroAccount.Key ? problem : null, () => cause), ShownWhile(() => IsConnected, Order()))),
                    ShownWhile(() => job != null, Ui.Column(10, Ui.Row(10, Ui.Middle(new Spinner(18)), Ui.Text(Text.Get("Yazılıyor…"), 13, FontWeights.SemiBold)), Wide(Text.Get("Vazgeç"), Glyph.Close, Cancel)))),
                ShownWhile(() => !IsConnected && job == null, Account()),
                ShownWhile(() => Texts != null && Texts.Titles.Count > 0, Titles()),
                ShownWhile(() => Texts != null && FullText.Length > 0, Description()));
            Unloaded += delegate { Cancel(); };
        }

        VideoTexts Texts { get { return Project.VideoTexts; } }
        string FullText { get { return Texts.FullDescription(Model.Map); } }

        UIElement Order()
        {
            TextBlock note = Small("");
            Button ask = Ui.Button("", Ask, "AccentButton");
            ask.Height = 32;
            OnUpdate(delegate
            {
                Ui.SetContent(ask, Texts == null ? Text.Get("Öneri Yaz") : Text.Get("Yeniden Yaz"), Glyph.Wand);
                if (Model.Speech.Spoken == null) return;
                List<Suggestions.Line> lines = Suggestions.LinesOf(Project, Model.Speech.Spoken);
                ask.IsEnabled = lines.Count > 0;
                note.Text = lines.Count == 0 ? Text.Get("Videoda söz kalmadı.") : Text.Format("Önerileri Wiro üzerinden bir OpenAI modeli yazar. Bunun için videonun metni Wiro'ya gider ve oradaki iş kaydında kalır. En yüksek tutarı: %@, kendi Wiro hesabından.",
                    Format.Dollars(Suggestions.CostOf(lines)));
            });
            return Ui.Column(9, ask, note);
        }

        // ------------------------------------------------------------------ What was written

        /// <summary>Texts that can be marked and copied, but belong to the suggestion: whoever changes them does so at YouTube.</summary>
        static TextBox ReadOnly(string name)
        {
            TextBox t = new TextBox
            {
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = double.NaN, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 12.5,
                Template = Bare, VerticalAlignment = VerticalAlignment.Top
            };
            AutomationProperties.SetName(t, name);
            return t;
        }

        /// <summary>Nothing around the text.</summary>
        static readonly ControlTemplate Bare = MakeBare();

        static ControlTemplate MakeBare()
        {
            FrameworkElementFactory host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            host.SetValue(FocusableProperty, false);
            host.SetValue(HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            host.SetValue(VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            ControlTemplate t = new ControlTemplate(typeof(TextBox)) { VisualTree = host };
            t.Seal();
            return t;
        }

        UIElement Titles()
        {
            Stack rows = Ui.Column(9);
            for (int i = 0; i < Suggestions.MostTitles; i++)
            {
                int n = i;
                Func<string> title = () => Texts != null && Texts.Titles.Count > n ? Texts.Titles[n] : "";
                TextBox text = ReadOnly(Text.Get("Başlık"));
                OnUpdate(delegate { text.Text = title(); });
                Button copy = null;
                copy = Ui.IconButton(Glyph.Copy, Text.Get("Kopyala"), delegate { Copy(copy, title(), delegate(bool done) { ((TextBlock)copy.Content).Text = done ? Glyph.Check : Glyph.Copy; }); }, "IconButton", 12);
                copy.Width = copy.Height = 26;
                copy.VerticalAlignment = VerticalAlignment.Top;
                text.Margin = new Thickness(0, 3, 0, 3);
                rows.Children.Add(ShownWhile(() => title().Length > 0, Ui.Row(6, Ui.Stretch(text), copy)));
            }
            return Card(Text.Get("Başlık Önerileri"), Glyph.Edit, rows);
        }

        UIElement Description()
        {
            TextBox text = ReadOnly(Text.Get("Açıklama"));
            OnUpdate(delegate { text.Text = Texts == null ? "" : FullText; });
            Button copy = null;
            copy = Wide(Text.Get("Kopyala"), Glyph.Copy, delegate
            {
                Copy(copy, FullText, delegate(bool done) { Ui.SetContent(copy, done ? Text.Get("Kopyalandı") : Text.Get("Kopyala"), done ? Glyph.Check : Glyph.Copy); });
            });
            return Card(Text.Get("Açıklama"), Glyph.Edit, text, copy, ShownWhile(() => Texts != null && Texts.ChaptersIn(Model.Map).Count > 0,
                Small(Text.Get("Bölüm süreleri kurgunun şimdiki hâline göredir. Bir yeri kesersen kendiliğinden güncellenir."))));
        }

        async void Copy(Button button, string text, Action<bool> show)
        {
            if (!Ui.Copy(text)) return;
            show(true);
            await Task.Delay(1800);
            show(false);
        }

        // ------------------------------------------------------------------ Writing it

        void Ask()
        {
            SpokenText text = Model.Speech.Spoken;
            WiroKey key = WiroAccount.Key;
            if (job != null || text == null || key == null) return;
            List<Suggestions.Line> lines = Suggestions.LinesOf(Project, text);
            double duration = Model.Duration;
            string language = text.Transcript.Language;
            problem = null;
            used = key;
            job = new Job<VideoTexts>("Suggestions", (cancel, progress) => Suggestions.Run(lines, duration, language, key, cancel), Finish);
            Expire();
        }

        void Finish(VideoTexts made, Exception e)
        {
            job = null;
            WiroAccount.WasUsed();
            if (e != null)
            {
                WiroException refusal = e as WiroException;
                if (refusal == null) CrashLog.Write(e);
                cause = refusal == null ? WiroProblem.Other : refusal.Problem;
                problem = refusal != null ? refusal.Message + (refusal.Cost > 0 ? " " + Text.Format("Wiro hesabından giden: %@.", Format.Dollars(refusal.Cost)) : "") : UserException.Describe(e, Text.Get("Öneri yazılamadı."));
            }
            else Change(Text.Get("YouTube Metinleri"), p => p.VideoTexts = made, false);
            Expire();
        }

        /// <summary>Wiro is told to stop, too.</summary>
        public void Cancel()
        {
            if (job == null) return;
            job.Cancel();
            job = null;
            Expire();
        }
    }
}
