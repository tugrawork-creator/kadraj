using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace Kadraj.Design
{
    /// <summary>
    /// A line with a knob for one value. Clicking it does not take the focus, so that the keys of the editor go on
    /// working; whoever comes with the Tab key can change it with the arrow keys.
    /// </summary>
    sealed class ValueSlider : FrameworkElement
    {
        const double Knob = 7;
        static readonly Brush Empty = Theme.Brush(0x2EFFFFFF), Shade = Theme.Brush(0x59000000), White = Theme.Brush(0xFFF6F7FC);
        static readonly Pen Outline = FocusPen();

        readonly double low, high, step;
        double value;
        bool isDragging, isOver;

        /// <summary>A double click goes back to this value.</summary>
        public double? Standard;
        /// <summary>Changed is only raised when the button of the mouse is let go.</summary>
        public bool WaitsForRelease;

        public event Action DragBegan, DragEnded;
        /// <summary>By the user, not by setting Value.</summary>
        public event Action<double> Changed;
        /// <summary>The knob is somewhere else, for whatever reason.</summary>
        public event Action Moved;

        public ValueSlider(double low, double high, double step)
        {
            this.low = value = low;
            this.high = high;
            this.step = step;
            Height = 20;
            MinWidth = 40;
            Focusable = true;
            FocusVisualStyle = null;
        }

        static Pen FocusPen()
        {
            Pen p = new Pen(Theme.Brush(0xCC7DB4FF), 2);
            p.Freeze();
            return p;
        }

        public double Low { get { return low; } }
        public double High { get { return high; } }
        public double Step { get { return step; } }

        public double Value
        {
            get { return value; }
            set
            {
                if (isDragging && WaitsForRelease) return;
                Move(value);
            }
        }

        void Move(double v)
        {
            v = double.IsNaN(v) ? low : Math.Max(low, Math.Min(high, v));
            if (v == value) return;
            value = v;
            InvalidateVisual();
            if (Moved != null) Moved();
        }

        /// <summary>A change by the user.</summary>
        public void Choose(double v, bool isFinal = true)
        {
            v = low + Math.Round((Math.Max(low, Math.Min(high, v)) - low) / step) * step;
            double old = value;
            Move(Math.Round(v, 6));
            if (value != old && (isFinal || !WaitsForRelease) && Changed != null) Changed(value);
        }

        // ------------------------------------------------------------------ Mouse

        double At(Point p)
        {
            return low + (high - low) * Math.Max(0, Math.Min(1, (p.X - Knob) / Math.Max(1, ActualWidth - 2 * Knob)));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (e.ClickCount == 2 && Standard.HasValue)
            {
                Choose(Standard.Value);
                return;
            }
            if (!CaptureMouse()) return;
            isDragging = true;
            before = value;
            if (DragBegan != null) DragBegan();
            Choose(At(e.GetPosition(this)), false);
        }

        double before;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (isDragging) Choose(At(e.GetPosition(this)), false);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!isDragging) return;
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (!isDragging) return;
            isDragging = false;
            if (WaitsForRelease && value != before && Changed != null) Changed(value);
            if (DragEnded != null) DragEnded();
            InvalidateVisual();
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            isOver = true;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            isOver = false;
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ Keyboard

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double small = Math.Max(step, (high - low) / 100);
            switch (e.Key)
            {
                case Key.Left:
                case Key.Down: Choose(value - small); break;
                case Key.Right:
                case Key.Up: Choose(value + small); break;
                case Key.PageDown: Choose(value - small * 10); break;
                case Key.PageUp: Choose(value + small * 10); break;
                case Key.Home: Choose(low); break;
                case Key.End: Choose(high); break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            InvalidateVisual();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ Looks

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, y = ActualHeight / 2, x = Knob + (w - 2 * Knob) * (high > low ? (value - low) / (high - low) : 0);
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));
            if (!IsEnabled) d.PushOpacity(0.4);
            d.DrawRoundedRectangle(Empty, null, new Rect(Knob - 2, y - 2, Math.Max(0, w - 2 * Knob + 4), 4), 2, 2);
            if (x > Knob) d.DrawRoundedRectangle(Theme.Accent, null, new Rect(Knob - 2, y - 2, x - Knob + 4, 4), 2, 2);
            double r = isDragging || isOver ? Knob : Knob - 0.75;
            d.DrawEllipse(Shade, null, new Point(x, y + 1), r + 0.75, r + 0.75);
            d.DrawEllipse(White, IsKeyboardFocused ? Outline : null, new Point(x, y), r, r);
            if (!IsEnabled) d.Pop();
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsEnabledProperty) InvalidateVisual();
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }

        sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
        {
            public Peer(ValueSlider owner) : base(owner) { }

            ValueSlider Slider { get { return (ValueSlider)Owner; } }

            public override object GetPattern(PatternInterface pattern)
            {
                return pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
            }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Slider; }
            protected override string GetClassNameCore() { return "Slider"; }

            public bool IsReadOnly { get { return !Slider.IsEnabled; } }
            public double Value { get { return Slider.value; } }
            public double Minimum { get { return Slider.low; } }
            public double Maximum { get { return Slider.high; } }
            public double SmallChange { get { return Slider.step; } }
            public double LargeChange { get { return Slider.step * 10; } }
            public void SetValue(double value) { Slider.Choose(value); }
        }
    }
}
