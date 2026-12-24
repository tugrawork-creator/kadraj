using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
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
            // What was written comes first; whoever does not like it finds below it how to have it written again.
            Add(ShownWhile(() => Texts != null && Texts.Titles.Count > 0, Titles()),
                ShownWhile(() => Texts != null && FullText.Length > 0, Description()),
                ShownWhile(() => Texts != null, AiNote.Below(Text.Get("YouTube Metinleri"))),
                ShownWhile(() => Texts == null || IsConnected || job != null, Section(() => Texts == null ? Text.Get("YouTube Metinleri") : Text.Get("Beğenmedin mi?"),
                    ShownWhile(() => Texts == null, Ui.Note(Text.Get("Videoda anlattıklarından başlık, açıklama ve bölüm önerileri çıkarır."), 14)),
                    Trouble(() => job == null && used == WiroAccount.Key ? problem : null, () => cause), Notice(() => job == null),
                    ShownWhile(() => job == null && IsConnected, Order()), ShownWhile(() => job != null, Running()))),
                ShownWhile(() => !IsConnected && job == null, Beginning()));
            Unloaded += delegate { Cancel(); };
        }

        VideoTexts Texts { get { return Project.VideoTexts; } }
        string FullText { get { return Texts.FullDescription(Model.Map); } }

        UIElement Order()
        {
            TextBlock note = Small("");
            Button ask = Ui.Button("", Ask);
            Look.SetRadius(ask, new CornerRadius(14));
            OnUpdate(delegate
            {
                // Once there is something, copying it matters more.
                ask.Style = Theme.Style(Texts == null ? "AccentButton" : "Button");
                ask.Height = Texts == null ? 44 : 38;
                Ui.SetContent(ask, Texts == null ? Text.Get("Öneri Yaz") : Text.Get("Yeniden Yaz"), Glyph.Wand);
                if (Model.Speech.Spoken == null) return;
                List<Suggestions.Line> lines = Suggestions.LinesOf(Project, Model.Speech.Spoken);
                ask.IsEnabled = lines.Count > 0;
                string cost = Format.Dollars(Suggestions.CostOf(lines));
                Ui.Emphasize(note, lines.Count == 0 ? Text.Get("Videoda söz kalmadı.")
                    : Text.Format("Önerileri Wiro üzerinden bir OpenAI modeli yazar. Bunun için videonun metni Wiro'ya gider ve oradaki iş kaydında kalır. En yüksek tutarı: %@, kendi Wiro hesabından.", cost), cost);
            });
            return Ui.Column(12, ask, note);
        }

        UIElement Running()
        {
            return Ui.Column(14, Ui.Row(12, Ui.Middle(new Spinner(18)), Caption(Text.Get("Yazılıyor…"))), Small(Text.Get("Bu sırada düzenlemeye devam edebilirsin.")), Wide(Text.Get("Vazgeç"), Glyph.Close, Cancel));
        }

        // ------------------------------------------------------------------ What was written

        /// <summary>Texts that can be marked and copied, but belong to the suggestion: whoever changes them does so at YouTube.</summary>
        static TextBox ReadOnly(string name, double size, double line)
        {
            TextBox t = new TextBox
            {
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = double.NaN, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = size,
                // A field leaves two points beside its letters.
                Template = Bare, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-2, 0, -2, 0)
            };
            TextBlock.SetLineHeight(t, line);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            AutomationProperties.SetName(t, name);
            return t;
        }

        /// <summary>A surface for something that somebody else has written.</summary>
        static Border Sheet(params UIElement[] rows)
        {
            Border b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 13), Child = Ui.Column(11, rows) };
            return Theme.Paint(b, Border.BackgroundProperty, Theme.Fill);
        }

        /// <summary>Says for a moment that it was copied.</summary>
        Button CopyButton(Func<string> text)
        {
            Button b = null;
            b = Ui.Button(Text.Get("Kopyala"), delegate { Copy(b, text()); }, "Button", Glyph.Copy);
            b.Height = 32;
            b.FontSize = 13.5;
            b.Padding = new Thickness(13, 0, 14, 0);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            Look.SetRadius(b, new CornerRadius(16));
            return b;
        }

        async void Copy(Button button, string text)
        {
            if (!Ui.Copy(text)) return;
            Ui.SetContent(button, Text.Get("Kopyalandı"), Glyph.Check);
            await Task.Delay(1800);
            Ui.SetContent(button, Text.Get("Kopyala"), Glyph.Copy);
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
            Stack rows = Ui.Column(8);
            for (int i = 0; i < Suggestions.MostTitles; i++)
            {
                int n = i;
                Func<string> title = () => Texts != null && Texts.Titles.Count > n ? Texts.Titles[n] : "";
                TextBox text = ReadOnly(Text.Get("Başlık"), 15, 21);
                text.FontWeight = FontWeights.Bold;
                OnUpdate(delegate { text.Text = title(); });
                rows.Children.Add(ShownWhile(() => title().Length > 0, Sheet(text, CopyButton(title))));
            }
            return Section(Text.Get("Başlık Önerileri"), rows);
        }

        UIElement Description()
        {
            TextBox text = ReadOnly(Text.Get("Açıklama"), 14, 21);
            OnUpdate(delegate { text.Text = Texts == null ? "" : FullText; });
            return Section(Text.Get("Açıklama"), Sheet(text, CopyButton(() => FullText)), ShownWhile(() => Texts != null && Texts.ChaptersIn(Model.Map).Count > 0,
                Small(Text.Get("Bölüm süreleri kurgunun şimdiki hâline göredir. Bir yeri kesersen kendiliğinden güncellenir."))));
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
            WiroAccount.Begins();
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
                problem = refusal != null ? refusal.Message + WiroAccount.Spent(refusal.Cost) : UserException.Describe(e, Text.Get("Öneri yazılamadı."));
            }
            else Change(Text.Get("YouTube Metinleri"), p => p.VideoTexts = made, false);
            Expire();
        }

        /// <summary>For pictures of the page (tests): something that is written until it is cancelled. Wiro hears nothing of it.</summary>
        internal void Pretend()
        {
            job = new Job<VideoTexts>("Suggestions", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                cancel.WaitHandle.WaitOne();
                return null;
            }, Finish);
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
