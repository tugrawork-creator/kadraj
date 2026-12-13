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
        bool isAgain;
        SpokenText seen;

        public TextPage(EditorModel model)
        {
            this.model = model;
            seen = model.Speech.Spoken;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            sections = new Segments(new[] { Text.Get("Metin"), Text.Get("Altyazı"), "YouTube" }, 0);
            AutomationProperties.SetName(sections, Text.Get("Yazı"));
            sections.Changed += delegate { Show(); };
            Button more = null;
            more = Ui.IconButton(Glyph.More, Text.Get("Diğer"), delegate { OpenMenu(more); });
            head = new Border { Padding = new Thickness(12, 11, 8, 0), Child = Ui.Row(5, Ui.Stretch(sections), more) };
            Children.Add(head);

            start = new TranscribePage(model);
            text = new SpokenPane(model);
            subtitles = new SubtitlePage(model);
            videoTexts = new VideoTextsPage(model);
            foreach (FrameworkElement page in new FrameworkElement[] { start, text, subtitles, videoTexts })
            {
                SetRow(page, 1);
                Children.Add(page);
            }
            start.Left += delegate
            {
                isAgain = false;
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
            Ui.Show(text, !isBeginning && sections.Selected == 0);
            Ui.Show(subtitles, !isBeginning && sections.Selected == 1);
            Ui.Show(videoTexts, !isBeginning && sections.Selected == 2);
        }

        void OnSpeech()
        {
            if (model.Speech.Spoken != seen)
            {
                seen = model.Speech.Spoken;
                isAgain = false;
                sections.Selected = 0;
                text.Announce(model.Speech.Cost);
            }
            Show();
        }

        /// <summary>In the language of the text that is there: two languages would not become one text.</summary>
        void Complete()
        {
            isAgain = true;
            if (WiroAccount.Key != null) start.Begin(model.Speech.Missing, model.Speech.Spoken.Transcript.Language);
            Show();
        }

        /// <summary>The page for the beginning, where another text can be had.</summary>
        public void BeginAgain()
        {
            isAgain = true;
            Show();
        }

        void OpenMenu(Button button)
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            menu.Items.Add(Ui.MenuItem(Text.Get("Tüm Metni Kopyala"), text.CopyAll, Glyph.Copy));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Yazıya Dök…"), BeginAgain, Glyph.Microphone));
            if (WiroAccount.Key != null) menu.Items.Add(Ui.MenuItem(Text.Get("Wiro Bağlantısını Kaldır"), WiroAccount.Disconnect, Glyph.Exit));
            menu.IsOpen = true;
        }

        /// <summary>Ctrl+C: true if words are marked.</summary>
        public bool CopyMarked()
        {
            return text.IsVisible && text.CopyMarked();
        }
    }
}
