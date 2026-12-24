using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Live;
using Kadraj.Media;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    /// <summary>
    /// All that Kadraj shows while a game is recorded: a small sign in the upper right corner. Clicks go through it, and it
    /// is not in the picture.
    /// </summary>
    sealed class RecordingSignWindow : OverlayWindow
    {
        readonly RecordingCoordinator coordinator;
        readonly Ellipse dot = Ui.Middle(Theme.Paint(new Ellipse { Width = 9, Height = 9 }, Shape.FillProperty, Theme.Record));
        readonly TextBlock clock = Ui.Text("00:00", 13.5, FontWeights.Bold), markCount = Ui.Text("", 13.5, FontWeights.Bold);
        readonly Stack marks;
        readonly LiveBadge live = new LiveBadge(10.5, 18);
        /// <summary>The viewers do not hear the user. It stays: nobody shall talk to them for minutes without knowing.</summary>
        readonly TextBlock unheard = Ui.Middle(Ui.Icon(Glyph.MicrophoneOff, 13, Theme.Warning));
        /// <summary>What the sign says for a moment instead of the time, and until when.</summary>
        string news, told;
        long newsUntil;
        int clips;
        bool wasSaving, hasFailed, wasUnheard, hadStopped, wasFine = true;
        readonly ShieldQuestion question = new ShieldQuestion();

        public RecordingSignWindow(RecordingCoordinator coordinator, CaptureSource source) : base(480, 44, source)
        {
            marks = Ui.Row(4, Ui.Icon(coordinator.IsKeeping ? Glyph.Film : Glyph.Flag, 12, Theme.Orange), markCount);
            this.coordinator = coordinator;
            // Nobody can look it up in the middle of a game.
            RecordingOptions o = coordinator.LastOptions;
            if (coordinator.IsKeeping && HotKeys.CanMark) Say(Text.Format(o != null && o.Reactions && o.MicrophoneId != null ? "Klip: bağır ya da %@" : "Klip: %@", HotKeys.MarkName), 6);
            else if (!coordinator.IsKeeping && HotKeys.IsAvailable) Say(Text.Format("Durdurmak için %@", HotKeys.RecordName), 6);
            IsHitTestVisible = false;
            IsOnlySeen = Returns = true;
            Corner = 10;
            System.Windows.Documents.Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular);
            Border sign = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 0, 11, 1), Height = 28, Background = Theme.Brush(0xE009080B),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = Ui.Row(8, dot, clock, unheard, live, marks)
            };
            Content = sign;
            coordinator.StatusChanged += Update;
            ChatCopy.Ended += OnCopied;
            Closed += delegate
            {
                coordinator.StatusChanged -= Update;
                ChatCopy.Ended -= OnCopied;
            };
            Update();
        }

        protected override Desktop.PointI Position(int width, int height)
        {
            int edge = (int)(10 * Scale);
            return new Desktop.PointI(Area.Right - width - edge, Area.Top + edge);
        }

        void Say(string text, double seconds)
        {
            news = text;
            newsUntil = RecordingClock.Now + (long)(seconds * RecordingClock.Second);
        }

        /// <summary>A clip was to go to the clipboard at once: from now on it can be pasted, without leaving the game for Kadraj.</summary>
        void OnCopied()
        {
            ChatCopy chat = ChatCopy.Shared;
            // What is wrong with the clip matters more than where it is.
            if (coordinator.Status.Health == ClipHealth.Broken || coordinator.Status.Health == ClipHealth.Black) return;
            Say(chat.Ready == null ? Text.Get("Klip panoya hazırlanamadı") : chat.IsCopied ? Text.Get("Klip panoda: Ctrl+V")
                : chat.WasLeft ? Text.Get("Klip hazır, kütüphanede") : Text.Get("Pano meşgul, klip kütüphanede"), 4);
            Update();
        }

        void Update()
        {
            RecordingStatus s = coordinator.Status;
            if (s.Clips != clips)
            {
                bool isGood = s.Health == ClipHealth.Fine;
                Say(ClipGuard.Describe(s.Health), isGood ? 2.5 : 6);
                // A game that fills the whole screen covers this sign.
                if (!isGood) Chime.Bad();
                else if (Settings.Shared.ClipSound) Chime.Good();
            }
            else if (s.ClipFailed && !hasFailed)
            {
                Say(Text.Get("Klip kaydedilemedi"), 5);
                Chime.Bad();
            }
            else if (s.IsSaving && !wasSaving) news = null;     // the shortcut gets its answer at once
            else
            {
                // Nothing else is there to say what is wrong. The stream has its own sign, and a clip was dealt with above.
                string problem = s.ClipFailed || s.WarnsOfLiveOnly ? null : s.Warning;
                if (problem != null && problem != told)
                {
                    Say(problem, 5);
                    if (s.IsUrgent) Chime.Bad();
                }
                told = problem;
                // In a game there is no button to press. Whoever wants to change it finds the list in the menu beside the clock.
                if (s.IsUnheard && !wasUnheard && problem == null) Say(Text.Get("İzleyicin seni duymuyor"), 5);
                string hidden = question.About(s.Shield, RecordingClock.Now);
                if (hidden != null && problem == null)
                {
                    Say(Text.Format("Yayında gizli: %@", Programs.NameOf(hidden)), 5);
                    question.Answer(hidden);
                }
            }
            bool hasStopped = s.Live == LiveState.Failed;
            if (hasStopped && !hadStopped) Chime.Bad();
            hadStopped = hasStopped;
            clips = s.Clips;
            wasUnheard = s.IsUnheard;
            wasSaving = s.IsSaving;
            hasFailed = s.ClipFailed;
            string time = coordinator.IsKeeping ? Format.Last(s.Kept) : Format.Clock(s.Elapsed);
            // How long the clip gets if nothing more is pressed: with every press the number grows.
            string text = s.Growing > 0 ? Text.Format("Klip: %@", Format.Last(s.Growing).ToLower(Text.Culture)) : news != null && RecordingClock.Now < newsUntil ? news : s.IsSaving ? Text.Get("Klip kaydediliyor…") : s.IsPaused ? Text.Get("Duraklatıldı") + "  " + time : time;
            if (clock.Text != text) clock.Text = text;
            // It waits, or something is wrong: the colour says so without a word.
            bool isFine = !s.IsPaused && s.Warning == null;
            if (isFine != wasFine) Theme.Paint(dot, Shape.FillProperty, isFine ? Theme.Record : Theme.Warning);
            wasFine = isFine;
            live.Show(s);
            Ui.Show(unheard, s.IsUnheard);
            // The only answer to the shortcut that marks a moment or makes a clip.
            int count = Math.Max(s.Marks, s.Clips);
            Ui.Show(marks, count > 0);
            if (markCount.Text != count.ToString()) markCount.Text = count.ToString();
        }
    }
}
