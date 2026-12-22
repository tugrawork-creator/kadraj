using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Shots
{
    /// <summary>
    /// The seconds before a screenshot, for whoever pressed too late: small pictures in a row, as on a film, and on the moment
    /// that is shown the marker that the timeline of a video has as well. Its plate says how long before that was.
    /// </summary>
    sealed class ShotMoments : Border
    {
        const double Side = 22, Target = 40, PlateHeight = 28;

        readonly ShotModel model;
        readonly TextBlock when = Ui.Text("", 14, FontWeights.ExtraBold, Theme.Ink);
        readonly Border plate;
        readonly Button previous, next;

        public readonly Strip Film;

        public ShotMoments(ShotModel model)
        {
            this.model = model;
            Film = new Strip(model);
            Ui.Explain(Film, Text.Get("Sürükle ya da farenin tekerleğini çevir. ← ve → tuşları kare kare gider."));
            Typography.SetNumeralAlignment(when, FontNumeralAlignment.Tabular);
            plate = new Border
            {
                Height = PlateHeight, MinWidth = 104, Padding = new Thickness(10, 0, 10, 1), CornerRadius = new CornerRadius(9.5), Child = Ui.Centered(when),
                Background = Theme.Knob, BorderBrush = Theme.Ink, BorderThickness = new Thickness(1.5)
            };
            // Between the picture and the film: there is air around the picture anyway.
            Canvas above = new Canvas { IsHitTestVisible = false };
            Canvas.SetTop(plate, Strip.Rim - PlateHeight);
            above.Children.Add(plate);
            Grid film = new Grid { MinWidth = 200 };
            film.Children.Add(Film);
            film.Children.Add(above);

            previous = Step(Glyph.ChevronLeft, Text.Get("Önceki kare (←)"), -1);
            next = Step(Glyph.ChevronRight, Text.Get("Sonraki kare (→)"), 1);
            Stack words = Ui.Column(1, Ui.Text(Text.Get("Geç mi bastın?"), 14, FontWeights.Bold), Ui.Text(Text.Get("Geri gidip doğru kareyi seç"), 13, null, Theme.Text2));
            Child = Ui.Row(4, Ui.GivesWay(Ui.Margin(Ui.Middle(words), 0, 0, 12, 0), 1), previous, Ui.Stretch(film), next);
            Margin = new Thickness(Side, 8, Side - 8, 0);
            model.Changed += Update;
            Film.SizeChanged += delegate { PlacePlate(); };
            Update();
            Look();
        }

        Button Step(string glyph, string tip, int pictures)
        {
            Button b = Ui.IconButton(glyph, tip, delegate { model.MoveBy(pictures); }, "IconButton", 16);
            b.Width = b.Height = Target;
            Kadraj.Design.Look.SetRadius(b, new CornerRadius(Target / 2));
            return Ui.Middle(b);
        }

        /// <summary>From picture to picture, with Shift by ten of them. True if the key means something here.</summary>
        public bool React(Key key, ModifierKeys modifiers, bool isHeld)
        {
            if (modifiers != ModifierKeys.None && modifiers != ModifierKeys.Shift) return false;
            int step = modifiers == ModifierKeys.Shift ? 10 : 1;
            switch (key)
            {
                case Key.Left: model.MoveBy(-step, isHeld); break;
                case Key.Right: model.MoveBy(step, isHeld); break;
                case Key.Home: model.GoBack(model.Before.Length); break;
                case Key.End: model.GoBack(0); break;
                default: return false;
            }
            return true;
        }

        /// <summary>For whoever came here with the Tab key. Otherwise the window has seen the key before.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Handled) e.Handled = React(e.Key, Keyboard.Modifiers, KadrajWindow.IsHeld(e));
        }

        void Update()
        {
            double back = model.Edit.Back;
            when.Text = back > 0 ? Text.Format("%@ sn önce", back.ToString("0.00", Text.Culture)) : Text.Get("Çekildiği an");
            double[] stops = model.Before.Stops;
            previous.IsEnabled = stops != null && back < stops[0];
            next.IsEnabled = back > 0;
            Film.InvalidateVisual();
            PlacePlate();
        }

        /// <summary>Over the marker, but never beyond the ends of the film.</summary>
        void PlacePlate()
        {
            plate.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = plate.DesiredSize.Width;
            Canvas.SetLeft(plate, Math.Max(0, Math.Min(Film.ActualWidth - width, Math.Round(Film.PlaceOf(model.Edit.Back) - width / 2))));
        }

        /// <summary>Has a look at all of it. It can be used before that is done, though not yet from picture to picture.</summary>
        async void Look()
        {
            try
            {
                double k = Math.Max(Strip.SlotWidth / (double)model.Taken.Width, Strip.SlotHeight / (double)model.Taken.Height);
                k = Math.Min(1, Math.Min(k, Strip.Largest / (double)Math.Max(model.Taken.Width, model.Taken.Height)));
                int width = Math.Max(1, (int)Math.Round(model.Taken.Width * k)), height = Math.Max(1, (int)Math.Round(model.Taken.Height * k));
                await Task.Run(delegate { model.Before.Scan(Strip.Slots, width, height, (i, b) => Dispatcher.BeginInvoke(new Action(delegate { Film.Add(i, b); }))); });
            }
            catch (Exception e)
            {
                // Told as soon as somebody wants one of its pictures.
                if (!(e is UserException)) CrashLog.Write(e);
            }
            Update();
        }

        /// <summary>The film itself. A click does not take the focus: the keys go on working for the picture.</summary>
        public sealed class Strip : FrameworkElement
        {
            /// <summary>So many small pictures, and how large they may be on a fine display</summary>
            public const int Slots = 12, SlotWidth = 200, SlotHeight = 100, Largest = 480;
            /// <summary>Room for the marker at both ends, and above and below</summary>
            public const double Rim = 5;
            const double Side = 5, FilmHeight = 48, Round = 9;
            /// <summary>So close to the right end it is the screenshot itself.</summary>
            const double Catch = 6;
            static readonly Brush Pointed = Theme.Brush(0x8CFFFFFF);
            static readonly Pen Gap = Make(Theme.Well, 2);

            readonly ShotModel model;
            readonly BitmapSource[] pictures = new BitmapSource[Slots];
            bool isDragging;
            double? pointed;
            DateTime turned;

            public Strip(ShotModel model)
            {
                this.model = model;
                Height = FilmHeight + 2 * Rim;
                Cursor = Cursors.Hand;
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
                AutomationProperties.SetName(this, Text.Get("Çekilmeden önceki saniyeler"));
            }

            static Pen Make(Brush color, double width)
            {
                Pen p = new Pen(color, width);
                p.Freeze();
                return p;
            }

            public void Add(int slot, BitmapSource picture)
            {
                pictures[slot] = picture;
                InvalidateVisual();
            }

            /// <summary>For the automatic tests: how many small pictures are there</summary>
            public int Count { get { return Array.FindAll(pictures, p => p != null).Length; } }

            double Long { get { return Math.Max(1, ActualWidth - 2 * Side); } }

            /// <summary>Where a moment lies, in seconds before the screenshot</summary>
            public double PlaceOf(double back)
            {
                return Side + Long * (1 - Math.Min(1, back / model.Before.Length));
            }

            double At(double x)
            {
                if (x >= ActualWidth - Side - Catch) return 0;
                double back = model.Before.Length * (1 - Math.Max(0, (x - Side) / Long));
                double[] stops = model.Before.Stops;
                return stops != null ? stops[model.Before.IndexOf(back)] : back;
            }

            protected override void OnRender(DrawingContext d)
            {
                Rect all = new Rect(Side, Rim, Long, Math.Max(1, ActualHeight - 2 * Rim));
                d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));       // so that the mouse is heard everywhere
                d.PushClip(new RectangleGeometry(all, Round, Round));
                d.DrawRectangle(Theme.Lane, null, all);
                double w = all.Width / Slots;
                for (int i = 0; i < Slots; i++)
                {
                    Rect slot = new Rect(all.Left + i * w, all.Top, w, all.Height);
                    BitmapSource b = pictures[i];
                    if (b != null)
                    {
                        double k = Math.Max(slot.Width / b.PixelWidth, slot.Height / b.PixelHeight), wide = b.PixelWidth * k, high = b.PixelHeight * k;
                        d.PushClip(new RectangleGeometry(slot));
                        d.DrawImage(b, new Rect(slot.Left + (slot.Width - wide) / 2, slot.Top + (slot.Height - high) / 2, wide, high));
                        d.Pop();
                    }
                    if (i > 0) d.DrawLine(Gap, slot.TopLeft, slot.BottomLeft);
                }
                d.Pop();
                Rect edge = all;
                edge.Inflate(-0.5, -0.5);
                d.DrawRoundedRectangle(null, Finder.Rim, edge, Round - 0.5, Round - 0.5);       // a dark picture would have no end
                if (pointed != null && !isDragging) d.DrawRectangle(Pointed, null, new Rect(Math.Max(all.Left, Math.Min(all.Right, pointed.Value)) - 0.75, all.Top, 1.5, all.Height));
                Rect line = new Rect(PlaceOf(model.Edit.Back) - 2.5, 0, 5, ActualHeight - 1.5), rim = line;
                rim.Inflate(1.5, 1.5);
                d.DrawRoundedRectangle(Theme.Ink, null, rim, 3.5, 3.5);
                d.DrawRoundedRectangle(Theme.Knob, null, line, 2, 2);
            }

            // ------------------------------------------------------------------ Mouse

            public void Press(double x)
            {
                isDragging = true;
                model.BeginDrag();
                Move(x);
            }

            public void Move(double x)
            {
                pointed = x;
                if (isDragging) model.GoBack(At(x));
                else InvalidateVisual();
            }

            public void Release()
            {
                if (!isDragging) return;
                isDragging = false;
                model.EndDrag();
                InvalidateVisual();
            }

            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (!model.IsDragging && CaptureMouse()) Press(e.GetPosition(this).X);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                Move(e.GetPosition(this).X);
            }

            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
            {
                e.Handled = isDragging;
                ReleaseMouseCapture();
            }

            protected override void OnLostMouseCapture(MouseEventArgs e)
            {
                Release();
            }

            protected override void OnMouseLeave(MouseEventArgs e)
            {
                pointed = null;
                InvalidateVisual();
            }

            /// <summary>From picture to picture. What is turned in one go is one step.</summary>
            protected override void OnMouseWheel(MouseWheelEventArgs e)
            {
                e.Handled = true;
                if (model.IsDragging || e.Delta == 0) return;
                DateTime now = DateTime.UtcNow;
                model.MoveBy(e.Delta > 0 ? -1 : 1, (now - turned).TotalSeconds < 0.7);
                turned = now;
            }
        }
    }
}
