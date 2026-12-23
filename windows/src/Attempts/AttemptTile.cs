using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Highlights;

namespace Kadraj.Attempts
{
    /// <summary>
    /// One of the tries in the list: a picture of how far it got, its number, and how long it took. A click plays it, and the
    /// circle takes it out of the film or back into it.
    /// </summary>
    sealed class AttemptTile : Grid
    {
        public const double PictureWidth = 144, PictureHeight = 81, Round = 10;
        /// <summary>Around the picture: in it lie the corners of the one that is looked at.</summary>
        public const double Room = 7;

        readonly NumberSign sign = new NumberSign { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5) };
        readonly ImageBrush image = new ImageBrush { Stretch = Stretch.UniformToFill };
        readonly Marking corners = new Marking(Round + 4.5, 3, Round + 9) { Margin = new Thickness(-6) };
        readonly TextBlock length = Ui.Text("", 12.5, FontWeights.Bold, Theme.Knob);
        readonly Border picture, plate, veil;
        readonly ToggleButton tick;
        string words = "";

        public Beginning Beginning { get; private set; }
        /// <summary>Of which moment its picture is (seconds of the recording)</summary>
        public double At { get; private set; }

        /// <summary>It shall be seen.</summary>
        public event Action Chosen;
        /// <summary>It shall get into the film, or not.</summary>
        public event Action<bool> Ticked;
        /// <summary>None begins here.</summary>
        public event Action Removed;

        public AttemptTile()
        {
            Width = PictureWidth;
            Height = PictureHeight;
            Margin = new Thickness(Room);
            Cursor = Cursors.Hand;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            picture = new Border { CornerRadius = new CornerRadius(Round), Background = image };
            veil = new Border { CornerRadius = new CornerRadius(Round), Background = Theme.Brush(0xB80B0B0B), IsHitTestVisible = false };
            Typography.SetNumeralAlignment(length, FontNumeralAlignment.Tabular);
            plate = new Border
            {
                Background = Theme.Brush(0xE00B0B0B), CornerRadius = new CornerRadius(8), Height = 21, Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(5), Child = length,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false
            };
            tick = new SwitchButton
            {
                Style = HighlightCard.TickStyle, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, -6, 0)
            };
            Ui.Explain(tick, Text.Get("Filme girsin mi?"));
            // Space changes it, as with every such button. Enter and Delete are for the attempt itself, see OnKeyDown.
            KeyboardNavigation.SetAcceptsReturn(tick, false);
            KadrajWindow.SetDeletes(tick, true);
            tick.Click += delegate { if (Ticked != null) Ticked(tick.IsChecked == true); };
            Border rim = new Border { CornerRadius = new CornerRadius(Round), BorderBrush = Finder.GlassEdge, BorderThickness = new Thickness(1), IsHitTestVisible = false };
            foreach (UIElement e in new UIElement[] { new Border { CornerRadius = new CornerRadius(Round), Background = Theme.Lane }, picture, veil, rim, sign, plate, tick, corners }) Children.Add(e);
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Choose();
            };
        }

        void Choose()
        {
            if (Chosen != null) Chosen();
        }

        /// <summary>For whoever came to the circle with the keys: Enter does what a click on the picture does.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Key != Key.Enter && e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (KadrajWindow.IsHeld(e)) return;
            if (e.Key == Key.Enter) Choose();
            else if (Removed != null) Removed();
        }

        /// <param name="attempt">Null: it does not get into the film.</param>
        /// <param name="until">Where it is over (seconds of the recording)</param>
        public void Show(Beginning b, Attempt attempt, double until, bool isShown)
        {
            Beginning = b;
            // Near its end one sees how far it got, but not yet the dark or the message that follows in many games.
            At = b.At + (until - b.At) * 0.75;
            Ui.Show(sign, attempt != null);
            if (attempt != null) sign.Show(attempt.Number, isShown);
            Ui.Show(veil, attempt == null);
            length.Text = Format.Length(attempt == null ? until - b.At : attempt.Length);
            bool isIn = !b.IsOut;
            if (tick.IsChecked != isIn) tick.IsChecked = isIn;
            corners.Color = isShown ? Theme.Knob : null;
            words = (attempt == null ? Text.Get("Filmde değil") : Text.Format("%lld. deneme", attempt.Number)) + ", " + Format.Clock(b.At) + ", " + length.Text;
            AutomationProperties.SetName(tick, words);
            AutomationProperties.SetItemStatus(this, isShown ? Text.Get("Seçili") : "");
        }

        /// <summary>There may be a picture now.</summary>
        public void Renew(HighlightPictures pictures)
        {
            image.ImageSource = pictures.At(At) ?? image.ImageSource;
        }

        /// <summary>For the automatic tests</summary>
        public ToggleButton Circle { get { return tick; } }
        public bool HasPicture { get { return image.ImageSource != null; } }
        public string Words { get { return words; } }

        // For screen readers: an item that can be chosen.
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }

        sealed class Peer : FrameworkElementAutomationPeer, System.Windows.Automation.Provider.IInvokeProvider
        {
            public Peer(AttemptTile tile) : base(tile) { }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.ListItem; }
            protected override bool IsControlElementCore() { return true; }
            public override object GetPattern(PatternInterface pattern) { return pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern); }

            protected override string GetNameCore()
            {
                return ((AttemptTile)Owner).words;
            }

            public void Invoke()
            {
                AttemptTile tile = (AttemptTile)Owner;
                tile.Dispatcher.BeginInvoke((Action)tile.Choose);
            }
        }
    }
}
