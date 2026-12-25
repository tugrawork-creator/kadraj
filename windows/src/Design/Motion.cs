using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace Kadraj.Design
{
    /// <summary>
    /// Short movements that show what has become of what. None for those who have switched them off in Windows, and none in
    /// tests: there everything is at once where it goes.
    /// </summary>
    static class Motion
    {
        /// <summary>For the test of the movements themselves.</summary>
        public static bool IsTried;

        public static bool IsOn { get { return IsTried || !KadrajWindow.IsTest && SystemParameters.ClientAreaAnimation; } }

        /// <summary>Not while the element is still being put together, either: windows open as they are.</summary>
        static bool Moves(DependencyObject target)
        {
            FrameworkElement e = target as FrameworkElement;
            return IsOn && (e == null || e.IsLoaded);
        }

        public static void To<T>(T target, DependencyProperty property, double value, double seconds, Action done = null) where T : DependencyObject, IAnimatable
        {
            if (!Moves(target))
            {
                target.BeginAnimation(property, null);
                target.SetValue(property, value);
                if (done != null) done();
                return;
            }
            DoubleAnimation a = Way(null, value, seconds);
            if (done != null) a.Completed += Once(done);
            target.BeginAnimation(property, a);
        }

        /// <summary>From a value to what the element has. Also right after it was put in: it takes the place of something then.</summary>
        public static void From<T>(T target, DependencyProperty property, double from, double seconds, Action done = null) where T : DependencyObject, IAnimatable
        {
            if (!IsOn)
            {
                if (done != null) done();
                return;
            }
            DoubleAnimation a = Way(from, (double)target.GetValue(property), seconds);
            a.FillBehavior = FillBehavior.Stop;
            if (done != null) a.Completed += Once(done);
            target.BeginAnimation(property, a);
        }

        /// <summary>A movement stays with what it has moved. It must not hold what was to be done after it any longer than needed.</summary>
        static EventHandler Once(Action done)
        {
            return delegate
            {
                Action now = done;
                done = null;
                if (now != null) now();
            };
        }

        /// <summary>
        /// Something new appears over what is in a panel and then takes its place. It knows nothing of what was there before:
        /// its movement stays with it, and so each picture would hold the one before it for as long as the window is open.
        /// </summary>
        public static void Over(Panel panel, UIElement one, double seconds)
        {
            // A movement does not always say that it is over. Two below the new one are enough: the lowest covers the ground.
            while (panel.Children.Count > 2) panel.Children.RemoveAt(1);
            panel.Children.Add(one);
            From(one, UIElement.OpacityProperty, 0, seconds, delegate
            {
                for (int below = panel.Children.IndexOf(one); below > 0; below--) panel.Children.RemoveAt(0);
            });
        }

        /// <summary>From 0 to 1, again each time.</summary>
        public static void Run<T>(T target, DependencyProperty property, double seconds) where T : DependencyObject, IAnimatable
        {
            if (Moves(target)) target.BeginAnimation(property, Way(0, 1, seconds));
            else
            {
                target.BeginAnimation(property, null);
                target.SetValue(property, 1.0);
            }
        }

        /// <summary>
        /// Again and again, as long as an element is seen. An animation that is only taken away runs on until the memory is
        /// tidied up and keeps the window drawing for nothing: its clock has to be stopped. Half the pictures are enough, and
        /// leave the window time for what is not urgent, such as saving.
        /// </summary>
        public static void Repeat(UIElement element, IAnimatable target, DependencyProperty property, double from, double to, double seconds)
        {
            AnimationClock clock = null;
            element.IsVisibleChanged += delegate
            {
                if (clock != null)
                {
                    clock.Controller.Stop();
                    target.ApplyAnimationClock(property, null);
                    clock = null;
                }
                if (!element.IsVisible) return;
                DoubleAnimation way = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(way, 30);
                clock = way.CreateClock();
                target.ApplyAnimationClock(property, clock);
            };
        }

        static DoubleAnimation Way(double? from, double to, double seconds)
        {
            return new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromSeconds(seconds), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        public static double Between(double a, double b, double k)
        {
            return a + (b - a) * k;
        }

        public static Rect Between(Rect a, Rect b, double k)
        {
            return new Rect(Between(a.X, b.X, k), Between(a.Y, b.Y, k), Between(a.Width, b.Width, k), Between(a.Height, b.Height, k));
        }
    }

    /// <summary>Opens and closes what is in it, downwards.</summary>
    sealed class Fold : Decorator
    {
        static readonly DependencyProperty OpenProperty = DependencyProperty.Register("Open", typeof(double), typeof(Fold), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
        bool isOpen;

        public Fold(UIElement content)
        {
            Child = content;
            ClipToBounds = true;
            // What is closed cannot be reached with the keyboard, either.
            Ui.Show(content, false);
        }

        public bool IsOpen
        {
            get { return isOpen; }
            set
            {
                if (isOpen == value) return;
                isOpen = value;
                if (value) Ui.Show(Child, true);
                Motion.To(this, OpenProperty, value ? 1 : 0, 0.2, delegate { if (!isOpen) Ui.Show(Child, false); });
            }
        }

        protected override Size MeasureOverride(Size available)
        {
            Child.Measure(new Size(available.Width, double.PositiveInfinity));
            return new Size(Child.DesiredSize.Width, Child.DesiredSize.Height * (double)GetValue(OpenProperty));
        }

        protected override Size ArrangeOverride(Size final)
        {
            Child.Arrange(new Rect(0, 0, final.Width, Child.DesiredSize.Height));
            return final;
        }
    }
}
