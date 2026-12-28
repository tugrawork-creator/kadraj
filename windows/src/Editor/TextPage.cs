using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>
    /// The tab for everything that comes from what is said: cutting by the text, subtitles, texts for YouTube. Until there
    /// is a text, it is the page where it can be had.
    /// </summary>
    sealed class TextPage : Grid
    {
        readonly EditorModel model;
        readonly Segments sections;
        readonly Border head;
        readonly TranscribePage start;
        readonly SpokenPane text;
        readonly SubtitlePage subtitles;
        readonly VideoTextsPage videoTexts;
        /// <summary>The page for the beginning, although there is a text.</summary>
        bool isAgain, wasRunning;
        SpokenText seen;

        /// <param name="connect">Goes where an account can be connected</param>
        public TextPage(EditorModel model, Thumbnails thumbnails, Action connect)
        {
            this.model = model;
            seen = model.Speech.Spoken;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sections = new Segments(new[] { Text.Get("Metin"), Text.Get("Altyazı"), "YouTube" }, 0);
            AutomationProperties.SetName(sections, Text.Get("Yazı"));
            sections.Changed += delegate { Show(); };
            Button more = null;
            more = Ui.Button("", delegate { OpenMenu(more); }, "IconButton");
            TextBlock name = Ui.Text(Text.Get("Diğer"), 13.5), arrow = Ui.Icon(Glyph.ChevronDown, 9);
            foreach (TextBlock t in new[] { name, arrow }) t.ClearValue(TextBlock.ForegroundProperty);
            more.Content = Ui.Row(7, name, arrow);
            AutomationProperties.SetName(more, Text.Get("Diğer"));
            Theme.Paint(more, Control.ForegroundProperty, Theme.Text2);
            Look.SetRadius(more, new CornerRadius(10));
            more.Width = double.NaN;
            more.Height = 30;
            more.Padding = new Thickness(10, 0, 10, 0);
            // Its words end where everything else on the page does.
            more.Margin = new Thickness(0, -4, -10, -4);
            head = new Border { Padding = new Thickness(16, 16, 15, 14), BorderThickness = new Thickness(0, 0, 0, 1), Child = Ui.Column(12, Ui.Row(8, InspectorPage.Heading(Text.Get("Yazı")), Ui.Spacer(), more), sections) };
            Theme.Paint(head, Border.BorderBrushProperty, Theme.Line);
            Children.Add(head);

            start = new TranscribePage(model);
            text = new SpokenPane(model);
            subtitles = new SubtitlePage(model, thumbnails);
            videoTexts = new VideoTextsPage(model, connect);
            foreach (FrameworkElement page in new FrameworkElement[] { start, text, subtitles, videoTexts })
            {
                SetRow(page, 1);
                Children.Add(page);
            }
            SetRow(start.Below, 2);
            Children.Add(start.Below);
            start.Left += delegate
            {
                isAgain = false;
                if (!model.Speech.IsRunning) start.IsCompleting = false;
                Show();
            };
            text.Completing += Complete;
            model.Speech.Changed += OnSpeech;
            Show();
        }

        /// <summary>0 = the text, 1 = subtitles, 2 = YouTube</summary>
        public int Section
        {
            get { return sections.Selected; }
            set
            {
                sections.Selected = value;
                Show();
            }
        }

        bool IsBeginning { get { return isAgain || model.Speech.Spoken == null; } }

        void Show()
        {
            bool isBeginning = IsBeginning;
            Ui.Show(head, !isBeginning);
            Ui.Show(start, isBeginning);
            Ui.Show(start.Below, isBeginning);
            Ui.Show(text, !isBeginning && sections.Selected == 0);
            Ui.Show(subtitles, !isBeginning && sections.Selected == 1);
            Ui.Show(videoTexts, !isBeginning && sections.Selected == 2);
        }

        void OnSpeech()
        {
            if (model.Speech.Spoken != seen)
            {
                seen = model.Speech.Spoken;
                isAgain = start.IsCompleting = false;
                sections.Selected = 0;
                text.Announce(model.Speech.News);
            }
            // Whoever went back to the text meanwhile shall hear why nothing has come.
            else if (wasRunning && !model.Speech.IsRunning && model.Speech.Problem != null) isAgain = true;
            wasRunning = model.Speech.IsRunning;
            Show();
        }

        /// <summary>In the language of the text that is there: two languages would not become one text. If it does not say which one that is, the user is asked first.</summary>
        void Complete()
        {
            // Nobody can write down the rest any more. Where the whole text can be replaced it also says what that costs.
            if (start.IsForeign)
            {
                BeginAgain();
                return;
            }
            isAgain = start.IsCompleting = true;
            if (!start.AsksLanguage) start.Begin();
            Show();
        }

        /// <summary>The page for the beginning, where another text can be had.</summary>
        public void BeginAgain()
        {
            isAgain = true;
            if (!model.Speech.IsRunning) start.IsCompleting = false;
            start.OfferLanguage();
            Show();
        }

        void OpenMenu(Button button)
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            menu.Items.Add(Ui.MenuItem(Text.Get("Tüm Metni Kopyala"), text.CopyAll, Glyph.Copy));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Yazıya Dök…"), BeginAgain, Glyph.Microphone));
            menu.IsOpen = true;
        }

        public void Commit()
        {
            text.Commit();
        }

        /// <summary>The window closes: "Unloaded" would come too late if Kadraj quits together with it.</summary>
        public void Stop()
        {
            videoTexts.Cancel();
        }

        /// <summary>Ctrl+C: true if words are marked.</summary>
        public bool CopyMarked()
        {
            return text.IsVisible && text.CopyMarked();
        }
    }
}
