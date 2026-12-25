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
using Kadraj.Assistant;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>Title, description and chapters for YouTube, made from the text when the user asks for them.</summary>
    sealed class VideoTextsPage : InspectorPage
    {
        readonly Action connect;
        Job<VideoTexts> job;
        Trouble trouble;
        /// <summary>What the last one has cost (US dollars)</summary>
        double paid;

        /// <param name="connect">Goes where an account can be connected</param>
        public VideoTextsPage(EditorModel model, Action connect) : base(model)
        {
            this.connect = connect;
            // What was written comes first; whoever does not like it finds below it how to have it written again.
            Add(ShownWhile(() => Texts != null && Texts.Titles.Count > 0, Titles()),
                ShownWhile(() => Texts != null && FullText.Length > 0, Description()),
                ShownWhile(() => Texts != null, AiNote.Below(Text.Get("YouTube Metinleri"))),
                Section(() => Texts == null ? Text.Get("YouTube Metinleri") : Text.Get("Beğenmedin mi?"),
                    ShownWhile(() => Texts == null, Ui.Note(Text.Get("Videoda anlattıklarından başlık, açıklama ve bölüm önerileri çıkarır."), 14)),
                    ShownWhile(() => job == null && trouble != null, Failed()), ShownWhile(() => job == null && IsConnected, Order()),
                    ShownWhile(() => job == null && !IsConnected, Invitation()), ShownWhile(() => job != null, Running())));
            // The accounts belong to all windows, and outlive this one.
            Loaded += delegate
            {
                Accounts.Changed -= OnAccounts;
                Accounts.Changed += OnAccounts;
                Expire();
            };
            Unloaded += delegate
            {
                Accounts.Changed -= OnAccounts;
                Cancel();
            };
        }

        static bool IsConnected { get { return Accounts.Current != Way.None; } }

        void OnAccounts()
        {
            // Another account or another key: what was wrong with the last one says nothing about this one.
            trouble = null;
            Expire();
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
                Way way = Accounts.Current;
                if (way == Way.None) return;
                double cost = Suggestions.CostOf(lines, Accounts.MindOf(way));
                note.Text = lines.Count == 0 ? Text.Get("Videoda söz kalmadı.")
                    : Text.Format("Önerileri %@ yazar. Bunun için yalnızca videonun metni %@ şirketine gider; görüntü ve ses gitmez.", Accounts.NameOf(way), Accounts.CompanyOf(way)) + " "
                    + (cost > 0 ? Text.Format("Yaklaşık %@, kendi hesabından.", Format.Dollars(cost)) : Text.Get("ChatGPT planından kullanılır, ayrıca ücreti yok."));
            });
            TextBlock spent = Small("");
            OnUpdate(delegate { spent.Text = paid > 0 ? Text.Format("Son öneri yaklaşık %@ tuttu.", Format.Dollars(paid)) : ""; });
            return Ui.Column(12, ask, note, ShownWhile(() => paid > 0, spent));
        }

        /// <summary>For somebody who has not connected anybody</summary>
        UIElement Invitation()
        {
            Button b = Wide(Text.Get("Hesap Bağla"), Glyph.Outside, connect);
            return Ui.Column(12, Small(Text.Get("Bunları ChatGPT ya da Claude yazar. Kendi hesabını bağlaman gerekir.")), b);
        }

        UIElement Failed()
        {
            TextBlock text = Ui.Note("");
            Button way = Wide("", Glyph.Globe, delegate { if (trouble != null && trouble.Page != null) Browse(trouble.Page); });
            OnUpdate(delegate
            {
                if (trouble == null) return;
                text.Text = trouble.Words;
                Ui.Show(way, trouble.Page != null);
                if (trouble.Page != null) Ui.SetContent(way, trouble.Button, Glyph.Globe);
            });
            return Hint(text, Ui.Icon(Glyph.Warning, 18, Theme.Warning), null, way);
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
            if (job != null || text == null) return;
            Way way = Accounts.Current;
            Talk talk = Suggestions.Begin(way, text.Transcript.Language);
            if (talk == null)
            {
                Expire();
                return;
            }
            List<Suggestions.Line> lines = Suggestions.LinesOf(Project, text);
            double duration = Model.Duration;
            trouble = null;
            job = new Job<VideoTexts>("Suggestions", (cancel, progress) => Suggestions.Run(lines, duration, talk, cancel), (made, e) => Finish(made, e, way, talk));
            Expire();
        }

        void Finish(VideoTexts made, Exception e, Way way, Talk talk)
        {
            job = null;
            paid = talk.Cost;
            if (e == null) Change(Text.Get("YouTube Metinleri"), p => p.VideoTexts = made, false);
            else
            {
                if (!(e is UserException || e is RefusedException || e is NoAnswerException || e is SignedOutException)) CrashLog.Write(e);
                if (e is SignedOutException) Accounts.Tell();
                trouble = Trouble.Of(e, way);
            }
            Expire();
        }

        /// <summary>For pictures of the page (tests): something that is written until it is cancelled.</summary>
        internal void Pretend()
        {
            job = new Job<VideoTexts>("Suggestions", delegate(CancellationToken cancel, Action<int, double> progress)
            {
                cancel.WaitHandle.WaitOne();
                return null;
            }, delegate { });
            Expire();
        }

        public void Cancel()
        {
            if (job == null) return;
            job.Cancel();
            job = null;
            Expire();
        }
    }
}
