using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>How loud something is, in twenty steps. They light up at once and go out one by one.</summary>
    sealed class LevelSteps : FrameworkElement
    {
        static readonly DependencyProperty OnProperty = Register("On"), OffProperty = Register("Off");
        const int Count = 20;
        const double Gap = 3;
        int lit;

        public LevelSteps()
        {
            Height = 7;
            IsHitTestVisible = false;
            Theme.Paint(this, OnProperty, Theme.Good);
            Theme.Paint(this, OffProperty, Theme.Silent);
        }

        static DependencyProperty Register(string name)
        {
            return DependencyProperty.Register(name, typeof(Brush), typeof(LevelSteps), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        /// <param name="peak">0 ... 1; negative: nobody listens</param>
        public void Feed(float peak)
        {
            // From -60 dB, which is a quiet room, to the loudest there is.
            int now = peak <= 0.001f ? 0 : Math.Min(Count, (int)Math.Ceiling((60 + 20 * Math.Log10(peak)) / 60 * Count));
            // When nobody listens any more, none of them stays lit.
            if (peak >= 0) now = Math.Max(now, lit - 1);
            if (now == lit) return;
            lit = now;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            double width = (ActualWidth - Gap * (Count - 1)) / Count;
            if (width <= 0) return;
            for (int i = 0; i < Count; i++)
                d.DrawRoundedRectangle((Brush)GetValue(i < lit ? OnProperty : OffProperty), null, new Rect(i * (width + Gap), 0, width, ActualHeight), 2, 2);
        }
    }

    /// <summary>
    /// A device below the viewfinder: what it is, which one of several, whether it works, and the switch. Off is off: then
    /// nothing of it is opened.
    /// </summary>
    sealed class DeviceCard : Grid
    {
        public const double High = 80;

        /// <summary>How it is with the device. Hint: there is none, and only something to know.</summary>
        public enum Condition { Works, Waits, Fails, IsForbidden, Hint }

        /// <summary>One line of the list that opens: a device, or somebody who stands in for it.</summary>
        sealed class Option
        {
            public string Id, Tip;
            public CharacterStyle Who;
            // The list asks for these by their names. In the closed one the card shows already which of its looks it is.
            public string Name { get; set; }
            public string Called { get { return Who != null ? Cast.NameOf(Who.Kind) : Name; } }
            public FrameworkElement Picture { get; set; }

            public override string ToString()
            {
                return Name;
            }
        }

        public readonly ToggleButton Power;
        public readonly LevelSteps Levels = new LevelSteps();
        readonly Picker picker = new Picker(true);
        readonly TextBlock word = Ui.Text("", 14, null, Theme.Text2), status = Ui.Text("", 13);
        readonly Ellipse dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock warning = Ui.Icon(Glyph.Warning, 13, Theme.Warning), alarm = Ui.Icon(Glyph.Warning, 13, Theme.Warning);
        readonly Button settings;
        readonly Stack report;
        readonly double left;
        bool isFilling;
        /// <summary>What stands in the second line in place of the list of devices, and what comes before both.</summary>
        string said, forbidden;

        /// <summary>The user has chosen another device.</summary>
        public event Action<string> Picked;
        /// <summary>The user has chosen somebody who stands in for it.</summary>
        public event Action<CharacterStyle> CharacterPicked;

        /// <param name="sign">At the left; it places itself</param>
        /// <param name="left">Where the text begins</param>
        /// <param name="name">What the switch does, for those who listen to the screen</param>
        public DeviceCard(FrameworkElement sign, double left, string title, string name, bool isMicrophone, Action<bool> switched)
        {
            this.left = left;
            Height = High;
            Border back = new Border { CornerRadius = new CornerRadius(Theme.CardRadius) };
            Theme.Paint(back, Border.BackgroundProperty, Theme.Card);

            Power = Ui.Switch("", false, switched);
            Power.Content = null;
            Power.HorizontalAlignment = HorizontalAlignment.Right;
            Power.VerticalAlignment = VerticalAlignment.Top;
            Power.Margin = new Thickness(0, 14, 14, 0);
            AutomationProperties.SetName(Power, name);

            TextBlock heading = Ui.Text(title, 15.5, FontWeights.Bold);
            AutomationProperties.SetName(picker, title);
            picker.ItemTemplate = (DataTemplate)Theme.Styles["Pictured"];
            picker.Closed = (DataTemplate)Theme.Styles["PicturedClosed"];
            picker.SelectionChanged += delegate
            {
                Option o = picker.SelectedItem as Option;
                if (o == null) return;
                picker.ToolTip = o.Tip ?? o.Name;
                if (isFilling) return;
                if (o.Who != null)
                {
                    if (CharacterPicked != null) CharacterPicked(o.Who);
                }
                else if (o.Id.Length > 0 && Picked != null) Picked(o.Id);
            };
            settings = Ui.Button(Text.Get("Windows Ayarları"), delegate { RecordingDevices.OpenSettings(isMicrophone); });
            settings.Height = 22;
            settings.FontSize = 12.5;
            settings.Padding = new Thickness(10, 0, 10, 0);
            Look.SetRadius(settings, new CornerRadius(11));
            report = Ui.Row(7, dot, warning, status, settings);

            foreach (UIElement e in new UIElement[] { back, sign, heading, alarm, word, picker, report, Levels, Power }) Children.Add(e);
            Ui.At(heading, left, 11);
            Ui.At(alarm, left, 35);
            Ui.At(word, left, 32, double.NaN, 20);
            Ui.At(picker, left, 22);
            Ui.At(report, left, 49, double.NaN, 24);
            Ui.At(Levels, left, 59, double.NaN, 7);
            SizeChanged += delegate { Fit(); };
            Rest(false);
        }

        /// <summary>The second line ends at the switch, what is below has all the room.</summary>
        void Fit()
        {
            double upper = Math.Max(0, ActualWidth - left - (Power.Visibility == Visibility.Visible ? 68 : 14)), lower = Math.Max(0, ActualWidth - left - 14);
            word.MaxWidth = picker.MaxWidth = upper;
            Levels.Width = report.MaxWidth = lower;
        }

        /// <summary>Whether it can be switched at all. Without a switch it is always on.</summary>
        public void ShowPower(bool visible)
        {
            Ui.Show(Power, visible);
            Fit();
        }

        /// <summary>A word instead of the list of devices.</summary>
        public void Say(string text)
        {
            said = text;
            ShowSecond();
        }

        /// <summary>The second line. While Windows forbids the device it says that: which one it is matters only afterwards.</summary>
        void ShowSecond()
        {
            word.Text = forbidden ?? said ?? "";
            word.FontWeight = forbidden != null ? FontWeights.Bold : FontWeights.Normal;
            word.Margin = new Thickness(forbidden != null ? left + 20 : left, 32, 0, 0);
            Theme.Paint(word, TextBlock.ForegroundProperty, forbidden != null ? Theme.Text : Theme.Text2);
            Ui.Show(alarm, forbidden != null);
            Ui.Show(word, forbidden != null || said != null);
            Ui.Show(picker, forbidden == null && said == null);
        }

        /// <summary>
        /// The list of devices. A chosen one that is not connected stays in it: it is only unplugged, not forgotten. While it is
        /// off a word for that stands above them, and whatever is chosen switches it on.
        /// </summary>
        /// <param name="id">Of the chosen one; empty: it is off</param>
        /// <param name="name">What the chosen one is called if it is not among the devices, or the word</param>
        /// <param name="cast">Who else can be chosen, below a line; null: nobody</param>
        /// <param name="who">One of these is chosen, and no device.</param>
        public void List(List<CaptureDevice> devices, string id, string name, List<CharacterStyle> cast = null, CharacterStyle who = null)
        {
            isFilling = true;
            picker.Items.Clear();
            if (who == null && !devices.Exists(delegate(CaptureDevice d) { return d.Id == id; }))
            {
                picker.Items.Add(new Option { Id = id, Name = name });
                picker.SelectedIndex = 0;
            }
            foreach (CaptureDevice d in devices)
            {
                picker.Items.Add(new Option { Id = d.Id, Name = Short(d.Name, devices) });
                if (who == null && d.Id == id) picker.SelectedIndex = picker.Items.Count - 1;
            }
            if (cast != null)
            {
                if (picker.Items.Count > 0) picker.Items.Add(new ComboBoxItem { Style = Theme.Style("ListLine"), IsEnabled = false });
                foreach (CharacterStyle c in cast)
                {
                    string called = Cast.NameOf(c.Kind) + " · " + Cast.LookOf(c).Name;
                    CharacterView face = new CharacterView { Width = 26, Height = 26, Margin = new Thickness(0, 7, 11, 2), IsStill = true, Character = c };
                    picker.Items.Add(new Option { Id = "", Who = c, Name = called, Picture = face, Tip = called + "\n" + Text.Get("Kameran kapalı kalır; ağzı senin sesinle oynar.") });
                    if (Json.Same(c, who)) picker.SelectedIndex = picker.Items.Count - 1;
                }
            }
            isFilling = false;
            said = null;
            ShowSecond();
        }

        /// <summary>"Mikrofon (USB Audio)" is "USB Audio": what it is stands above already. Unless two would have the same name.</summary>
        static string Short(string name, List<CaptureDevice> devices)
        {
            string inner = Inner(name);
            return devices.FindAll(delegate(CaptureDevice d) { return Inner(d.Name) == inner; }).Count > 1 ? name : inner;
        }

        static string Inner(string name)
        {
            Match m = Regex.Match(name, @"^(?:Mikrofon|Microphone)(?: Dizisi| Array)? \((?:\d+- ?)?(.+)\)$");
            return m.Success ? m.Groups[1].Value : name;
        }

        /// <summary>The third line says how it is with the device.</summary>
        public void Report(Condition condition, string text)
        {
            bool isProblem = condition == Condition.Fails || condition == Condition.IsForbidden;
            Ui.Show(report, true);
            Ui.Show(Levels, false);
            status.Text = text;
            status.FontWeight = isProblem ? FontWeights.Bold : FontWeights.Normal;
            Theme.Paint(status, TextBlock.ForegroundProperty, isProblem ? Theme.Text : Theme.Text2);
            Theme.Paint(dot, Shape.FillProperty, condition == Condition.Works ? Theme.Good : Theme.Text3);
            // Then the word stands in the second line, for below it is the button that helps.
            bool isForbidden = condition == Condition.IsForbidden;
            Ui.Show(warning, isProblem && !isForbidden);
            Ui.Show(dot, !isProblem && condition != Condition.Hint);
            Ui.Show(status, !isForbidden);
            Ui.Show(settings, isForbidden);
            report.Margin = new Thickness(left, isForbidden ? 50 : 49, 0, 0);
            forbidden = isForbidden ? text : null;
            ShowSecond();
        }

        /// <summary>Nothing to say about it: the third line shows how loud it is, or stays empty.</summary>
        public void Rest(bool showsLevels)
        {
            Ui.Show(report, false);
            Ui.Show(Levels, showsLevels);
            forbidden = null;
            ShowSecond();
        }
    }
}
