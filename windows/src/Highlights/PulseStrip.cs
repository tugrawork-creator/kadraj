using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Highlights
{
    /// <summary>
    /// The pulse of the whole recording: how much was going on from beginning to end, a bar for each bit of it, and above them
    /// the numbers of the best moments. A click on a number goes there, and a click anywhere else shows what was going on there.
    /// Whoever comes here with the Tab key goes from bar to bar, and Enter does what a click does.
    /// </summary>
    sealed class PulseStrip : MarkedStrip
    {
        /// <summary>Room for half a number at both ends; from above the numbers, then the bars, and below them the times</summary>
        const double Side = 16, PinTop = 12, Above = 46, Below = 34;
        /// <summary>From one bar to the next, how wide it is, and how high where nothing was going on</summary>
        const double Step = 4.6, BarWidth = 2.9, Lowest = 3;
        /// <summary>How high all of it is. In a low window the clip needs some of that.</summary>
        public const double Tall = 146, Low = 124;
        /// <summary>Two numbers are not closer to each other than this, from middle to middle.</summary>
        const double Apart = NumberSign.Wide + 4;

        /// <summary>
        /// What is looked at is white, the other moments are bright, and the rest is quiet, but still bright enough for finding
        /// something in it that Kadraj has missed.
        /// </summary>
        static readonly Brush Shown = Theme.Knob, Moment = Theme.Brush(0xFFB4B4B4), Rest = Theme.Brush(0xFF6E6E6E), Ahead = Theme.Brush(0xFF343434), Pointed = Theme.Brush(0x8CFFFFFF),
            Gone = Theme.Brush(0xB81F1F1F), Times = (Brush)Theme.Studio["Text3"];
        static readonly Pen Stem = Line(0x66FFFFFF, 1.5);

        readonly HighlightModel model;
        readonly ClipPlayer player;
        float[] curve;
        double progress = 1;
        /// <summary>How high each bar is; none as long as nobody knows</summary>
        double[] heights = new double[0];
        /// <summary>The middle of the number of each moment</summary>
        double[] pins = new double[0];
        Project mapped;
        TimeMap map;
        Point? pointed;
        /// <summary>The bar at which the keyboard is, and whether it is the keyboard that points to a place</summary>
        int bar;
        bool isByKeys;

        /// <summary>The user wants to see this one.</summary>
        public event Action<Highlight> Chosen;
        /// <summary>The user wants to see what was going on there (seconds of the recording).</summary>
        public event Action<double> Asked;

        public PulseStrip(HighlightModel model, ClipPlayer player)
        {
            this.model = model;
            this.player = player;
            Height = Tall;
            Cursor = Cursors.Hand;
            Focusable = true;
            FocusVisualStyle = Theme.Style("PanelFocus");
            AutomationProperties.SetName(this, Text.Get("Kaydın nabzı: hareketli yerler yüksek, en iyi anlar numaralı"));
            AutomationProperties.SetHelpText(this, Text.Get("← ve → ile gezinirsin, Enter orayı oynatır. Page Up ve Page Down anlara götürür."));
            model.Changed += Follow;
            player.Moved += PlaceMarker;
        }

        void Follow()
        {
            pins = Spread(model.Moments.Select(h => PlaceOf(h.Best)).ToArray(), Apart, Side - 2 + NumberSign.Wide / 2, Side + Long + 2 - NumberSign.Wide / 2);
            InvalidateVisual();
            InvalidateTop();
            PlaceMarker();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            SetMarker(4, Above - 6, Bottom + 3);
            Build();
            Follow();
        }

        /// <summary>See HighlightReport.Curve; null = nobody knows (yet).</summary>
        public float[] Curve
        {
            set
            {
                curve = value;
                Build();
                Follow();
            }
        }

        /// <summary>So much of the recording has been listened to (0 ... 1).</summary>
        public double Progress
        {
            set
            {
                if (progress == value) return;
                progress = value;
                InvalidateVisual();
            }
        }

        double Long { get { return Math.Max(1, ActualWidth - 2 * Side); } }
        double Bottom { get { return ActualHeight - Below; } }
        double Duration { get { return Math.Max(0.001, model.Recording.Duration); } }
        int Count { get { return Math.Max(1, (int)((Long + Step - BarWidth) / Step)); } }

        public double PlaceOf(double time)
        {
            return Side + Long * Math.Max(0, Math.Min(1, time / Duration));
        }

        double At(double x)
        {
            return Duration * Math.Max(0, Math.Min(1, (x - Side) / Long));
        }

        // ------------------------------------------------------------------ The bars

        /// <summary>The middle of a bar</summary>
        double PlaceOf(int bar)
        {
            return Side + Long * (bar + 0.5) / Count;
        }

        int BarAt(double time)
        {
            return Math.Max(0, Math.Min(Count - 1, (int)(time / Duration * Count)));
        }

        void Build()
        {
            heights = new double[0];
            if (curve == null || curve.Length == 0 || ActualWidth <= 2 * Side) return;
            // Each bar stands for a bit of the recording. Its peak counts as much as all the rest of it.
            double[] values = new double[Count];
            for (int n = 0; n < values.Length; n++)
            {
                double from = (double)n * curve.Length / values.Length, until = (double)(n + 1) * curve.Length / values.Length;
                if (until - from <= 1)
                {
                    // There are more bars than values: from one to the next in a straight line.
                    double at = Math.Max(0, Math.Min(curve.Length - 1, (from + until) / 2 - 0.5));
                    int before = (int)at, behind = Math.Min(curve.Length - 1, before + 1);
                    values[n] = curve[before] + (curve[behind] - curve[before]) * (at - before);
                    continue;
                }
                double sum = 0, highest = 0;
                int first = (int)from, next = Math.Min(curve.Length, (int)Math.Ceiling(until));
                for (int i = first; i < next; i++)
                {
                    sum += curve[i];
                    highest = Math.Max(highest, curve[i]);
                }
                values[n] = (sum / (next - first) + highest) / 2;
            }
            double top = Math.Max(0.35, values.Max()), high = Bottom - Above;
            heights = values.Select(v => Math.Max(Lowest, high * Math.Pow(Math.Max(0, v) / top, 1.25))).ToArray();
        }

        /// <summary>How high it is there</summary>
        double HeightAt(double x)
        {
            return heights.Length == 0 ? Lowest : heights[Math.Max(0, Math.Min(heights.Length - 1, (int)((x - Side) / Long * heights.Length)))];
        }

        /// <summary>
        /// Everything as near as possible to where it wants to be, but never closer together than that. Those that are too close
        /// stand side by side around the middle of their places.
        /// </summary>
        /// <param name="wanted">In any order; the answer is in the same one.</param>
        public static double[] Spread(double[] wanted, double apart, double first, double last)
        {
            int[] order = Enumerable.Range(0, wanted.Length).OrderBy(i => wanted[i]).ToArray();
            if (wanted.Length > 1) apart = Math.Min(apart, Math.Max(0, last - first) / (wanted.Length - 1));
            // Groups that stand together: how many, and the sum of where their first one would like to be
            List<int> counts = new List<int>();
            List<double> sums = new List<double>();
            Func<int, double> beginning = g => Math.Max(first, Math.Min(last - (counts[g] - 1) * apart, sums[g] / counts[g]));
            foreach (int i in order)
            {
                counts.Add(1);
                sums.Add(wanted[i]);
                for (int g = counts.Count - 1; g > 0 && beginning(g) < beginning(g - 1) + counts[g - 1] * apart - 0.001; g--)
                {
                    sums[g - 1] += sums[g] - counts[g] * counts[g - 1] * apart;
                    counts[g - 1] += counts[g];
                    counts.RemoveAt(g);
                    sums.RemoveAt(g);
                }
            }
            double[] places = new double[wanted.Length];
            int n = 0;
            for (int g = 0; g < counts.Count; g++) for (int k = 0; k < counts[g]; k++) places[order[n++]] = beginning(g) + k * apart;
            return places;
        }

        // ------------------------------------------------------------------ Drawing

        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));       // so that the mouse is heard everywhere
            IList<Highlight> shown = model.Shown, all = model.Moments;
            int count = Count;
            for (int n = 0; n < count; n++)
            {
                double x = PlaceOf(n), high = n < heights.Length ? heights[n] : Lowest;
                double from = Duration * n / count, until = Duration * (n + 1) / count;
                Func<Highlight, bool> isIn = h => h.From < until && h.Until > from;
                Brush color = heights.Length == 0 ? ((n + 1.0) / count <= progress && progress < 1 ? Moment : Ahead) : shown.Any(isIn) ? Shown : all.Count == 0 || all.Any(isIn) ? Moment : Rest;
                d.DrawRoundedRectangle(color, null, new Rect(x - BarWidth / 2, Bottom - high, BarWidth, high), BarWidth / 2, BarWidth / 2);
            }
            // What the user has cut out in the editor is no moment, however much was going on there.
            foreach (Highlight cut in model.CutBetween(0, Duration))
            {
                Rect place = new Rect(new Point(PlaceOf(cut.From), Above - 6), new Point(PlaceOf(cut.Until), Bottom + 3));
                d.DrawRoundedRectangle(Gone, null, place, 6, 6);
                d.DrawRoundedRectangle(Hatch, null, place, 6, 6);
            }
        }

        /// <summary>The numbers, the times, and where the mouse is</summary>
        protected override void OnRenderTop(DrawingContext d)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Highlight near = pointed == null ? null : PinAt(pointed.Value);
            IList<Highlight> shown = model.Shown, all = model.Moments;
            int count = Math.Min(all.Count, pins.Length);
            for (int i = 0; i < count; i++)
            {
                double x = PlaceOf(all[i].Best), end = Math.Max(Above - 6, Bottom - HeightAt(x) - 4);
                d.DrawLine(Stem, new Point(pins[i], PinTop + NumberSign.High), new Point(x, Math.Max(PinTop + NumberSign.High + 4, end)));
            }
            // Where there is no room for all of them, the best one lies above the others, and what is seen above all.
            foreach (int i in Enumerable.Range(0, count).OrderBy(i => shown.Contains(all[i])).ThenByDescending(i => i))
                NumberSign.Draw(d, PlateOf(i), model.NumberOf(all[i]), shown.Contains(all[i]), model.IsTicked(all[i]), all[i] == near, dpi);
            DrawTimes(d, pointed != null && near == null ? DrawPointed(d, Math.Max(Side, Math.Min(Side + Long, pointed.Value.X)), dpi) : Rect.Empty, dpi);
        }

        Rect PlateOf(int moment)
        {
            return new Rect(pins[moment] - NumberSign.Wide / 2, PinTop, NumberSign.Wide, NumberSign.High);
        }

        /// <param name="taken">Nothing is written there.</param>
        void DrawTimes(DrawingContext d, Rect taken, double dpi)
        {
            double[] steps = { 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400 };
            double step = steps.FirstOrDefault(s => Long * s / Duration >= 96);
            if (step == 0) step = steps[steps.Length - 1];
            for (double t = 0; t <= Duration; t += step)
            {
                FormattedText f = Paint.Label(Format.Clock(t), 12.5, false, Times, dpi);
                Rect place = new Rect(Math.Max(Side, Math.Min(Side + Long - f.Width, PlaceOf(t) - f.Width / 2)), Bottom + 9, f.Width, f.Height), around = place;
                around.Inflate(6, 0);
                if (!around.IntersectsWith(taken)) d.DrawText(f, place.TopLeft);
            }
        }

        void PlaceMarker()
        {
            if (player.Clip != mapped)
            {
                mapped = player.Clip;
                map = mapped == null ? null : mapped.TimeMap;
            }
            Marker = map == null ? (double?)null : PlaceOf(map.SourceTime(player.Time));
        }

        /// <summary>A line, and its time on a plate among the times below. The answer is where the plate lies.</summary>
        Rect DrawPointed(DrawingContext d, double x, double dpi)
        {
            d.DrawRectangle(Pointed, null, new Rect(x - 0.75, Above - 6, 1.5, Bottom - Above + 9));
            double at = At(x);
            FormattedText f = Paint.Label(Format.Clock(at) + " · " + (IsCut(at) ? Text.Get("kesilmiş") : isByKeys ? Text.Get("Enter ile izle") : Text.Get("tıkla, izle")), 13, true, Theme.Knob, dpi);
            const double high = 24;
            Rect plate = new Rect(Math.Max(4, Math.Min(ActualWidth - f.Width - 24, x - f.Width / 2 - 10)), Bottom + 6, f.Width + 20, high), edge = plate;
            edge.Inflate(-0.5, -0.5);
            d.DrawRoundedRectangle(Theme.Well, Finder.Rim, edge, high / 2, high / 2);
            d.DrawText(f, new Point(plate.Left + 10, plate.Top + (high - f.Height) / 2));
            return plate;
        }

        // ------------------------------------------------------------------ Mouse

        bool IsCut(double at)
        {
            return model.CutBetween(at, at).Count > 0;
        }

        /// <summary>
        /// The moment that lies there. Two of them may lie over each other: at its best each one comes first. In a long recording
        /// a bar is longer than a moment, and then all of the bar belongs to it.
        /// </summary>
        Highlight MomentAt(double at)
        {
            return model.Moments.FirstOrDefault(m => BarAt(m.Best) == BarAt(at)) ?? model.Moments.FirstOrDefault(m => at >= m.From && at <= m.Until);
        }

        /// <summary>The moment whose number lies there; the best one if there are several.</summary>
        Highlight PinAt(Point p)
        {
            for (int i = 0; i < Math.Min(model.Moments.Count, pins.Length); i++)
            {
                Rect plate = PlateOf(i);
                plate.Inflate(2, 8);
                if (plate.Contains(p)) return model.Moments[i];
            }
            return null;
        }

        /// <summary>The middle of the number of each moment. For the automatic tests</summary>
        public IList<double> Pins { get { return pins; } }

        /// <summary>The mouse is there, or nowhere.</summary>
        public void Hover(Point? place)
        {
            isByKeys = false;
            pointed = place;
            InvalidateTop();
        }

        /// <summary>What a click there does</summary>
        public void Click(Point p)
        {
            double at = At(p.X);
            Highlight h = PinAt(p) ?? MomentAt(at);
            if (h != null && Chosen != null) Chosen(h);
            if (h == null && Asked != null) Asked(at);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            Click(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Hover(e.GetPosition(this));
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            Hover(null);
        }

        // ------------------------------------------------------------------ Keyboard

        /// <summary>The keyboard points to this bar now.</summary>
        void Go(int to)
        {
            string before = Words;
            bar = Math.Max(0, Math.Min(Count - 1, to));
            isByKeys = true;
            pointed = new Point(PlaceOf(bar), Bottom);
            InvalidateTop();
            AutomationPeer p = UIElementAutomationPeer.FromElement(this);
            if (p != null) p.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before, Words);
        }

        /// <summary>From bar to bar, with Shift by ten of them. True if the key means something here.</summary>
        public bool React(Key key, ModifierKeys modifiers)
        {
            if (modifiers != ModifierKeys.None && modifiers != ModifierKeys.Shift) return false;
            int step = modifiers == ModifierKeys.Shift ? 10 : 1;
            switch (key)
            {
                case Key.Left: Go(bar - step); break;
                case Key.Right: Go(bar + step); break;
                case Key.Home: Go(0); break;
                case Key.End: Go(Count - 1); break;
                case Key.PageUp:
                case Key.PageDown:
                    // From one moment to the next, as in the editor from mark to mark
                    int[] others = model.Moments.Select(h => BarAt(h.Best)).Where(b => key == Key.PageUp ? b < bar : b > bar).ToArray();
                    if (others.Length > 0) Go(key == Key.PageUp ? others.Max() : others.Min());
                    break;
                case Key.Enter: Click(new Point(PlaceOf(bar), Bottom)); break;
                default: return false;
            }
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Handled) e.Handled = e.Key == Key.Enter && KadrajWindow.IsHeld(e) || React(e.Key, Keyboard.Modifiers);
        }

        /// <summary>It begins at what is seen now.</summary>
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            Go(map == null ? 0 : BarAt(map.SourceTime(player.Time)));
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            if (isByKeys) Hover(null);
        }

        /// <summary>What there is to say about the place to which the keyboard points</summary>
        public string Words
        {
            get
            {
                double at = At(PlaceOf(bar));
                Highlight h = MomentAt(at);
                int number = h == null ? 0 : model.NumberOf(h);
                return Format.Clock(at) + (h == null ? IsCut(at) ? ", " + Text.Get("kesilmiş") : "" : ", " + (number > 0 ? Text.Format("%lld. an", number) : Text.Get("Sen buldun")));
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }

        sealed class Peer : FrameworkElementAutomationPeer, IValueProvider, IInvokeProvider
        {
            public Peer(PulseStrip owner) : base(owner) { }

            PulseStrip Strip { get { return (PulseStrip)Owner; } }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Slider; }

            public override object GetPattern(PatternInterface pattern)
            {
                return pattern == PatternInterface.Value || pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
            }

            public bool IsReadOnly { get { return true; } }
            public string Value { get { return Strip.Words; } }

            public void SetValue(string value)
            {
                throw new InvalidOperationException();
            }

            public void Invoke()
            {
                PulseStrip strip = Strip;
                strip.Dispatcher.BeginInvoke((Action)delegate { strip.React(Key.Enter, ModifierKeys.None); });
            }
        }
    }
}
