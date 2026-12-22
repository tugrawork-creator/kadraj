using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Shots
{
    /// <summary>
    /// The bar with the seconds before a screenshot: small pictures in a row, as on a film, and a marker on the moment that is
    /// shown. Whoever pressed too late goes back here.
    /// </summary>
    sealed class ShotMoments : Border
    {
        readonly ShotModel model;
        readonly TextBlock when = Ui.Text("", 12.5, FontWeights.SemiBold);
        readonly Button previous, next;
        /// <summary>Until then it says what it is good for.</summary>
        bool wasUsed;

        public readonly Strip Film;

        public ShotMoments(ShotModel model)
        {
            this.model = model;
            Film = new Strip(model);
            Ui.Tip(Film, Text.Get("Geri gidip doğru kareyi seç"));
            when.Width = 98;
            previous = Ui.IconButton(Glyph.ChevronLeft, Text.Get("Önceki kare (←)"), delegate { model.MoveBy(-1); });
            next = Ui.IconButton(Glyph.ChevronRight, Text.Get("Sonraki kare (→)"), delegate { model.MoveBy(1); });
            Stack row = Ui.Row(6, Ui.Margin(Ui.Middle(Ui.Icon(Glyph.History, 14, Theme.Text2)), 8, 0, 2, 0), Ui.Middle(when), Ui.Middle(previous), Ui.Stretch(Film), Ui.Middle(next));
            Child = Ui.Glass(row, 14, 6);
            MaxWidth = 980;
            Margin = new Thickness(0, 0, 0, 8);
            model.Changed += Update;
            Update();
            Look();
        }

        void Update()
        {
            double back = model.Edit.Back;
            wasUsed |= back > 0;
            when.Text = back > 0 ? Text.Format("%@ sn önce", back.ToString("0.00", Text.Culture)) : wasUsed ? Text.Get("Çekildiği an") : Text.Get("Geç mi bastın?");
            double[] stops = model.Before.Stops;
            previous.IsEnabled = stops != null && back < stops[0];
            next.IsEnabled = back > 0;
            Film.InvalidateVisual();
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
            public const int Slots = 12, SlotWidth = 160, SlotHeight = 80, Largest = 480;
            /// <summary>Room for the marker at both ends, and above and below</summary>
            const double Side = 5, Rim = 3;
            /// <summary>So close to the right end it is the screenshot itself.</summary>
            const double Catch = 6;
            static readonly Brush Shade = Theme.Brush(0x8C000000), White = Theme.Brush(0xFFF6F7FC), Pointed = Theme.Brush(0x8CFFFFFF);
            static readonly Pen Gap = Make(0x66000000, 1), Edge = Make(0x2EFFFFFF, 1);

            readonly ShotModel model;
            readonly BitmapSource[] pictures = new BitmapSource[Slots];
            bool isDragging;
            double? pointed;
            DateTime turned;

            public Strip(ShotModel model)
            {
                this.model = model;
                Height = 44;
                MinWidth = 120;
                Cursor = Cursors.Hand;
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
                System.Windows.Automation.AutomationProperties.SetName(this, Text.Get("Çekilmeden önceki saniyeler"));
            }

            static Pen Make(uint color, double width)
            {
                Pen p = new Pen(Theme.Brush(color), width);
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
                d.PushClip(new RectangleGeometry(all, 7, 7));
                d.DrawRectangle(Theme.Fill, null, all);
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
                d.DrawRoundedRectangle(null, Edge, all, 7, 7);
                if (pointed != null && !isDragging) d.DrawRectangle(Pointed, null, new Rect(Math.Max(all.Left, Math.Min(all.Right, pointed.Value)) - 0.75, all.Top, 1.5, all.Height));
                double x = PlaceOf(model.Edit.Back);
                d.DrawRoundedRectangle(Shade, null, new Rect(x - 3.5, 0, 7, ActualHeight), 3.5, 3.5);
                d.DrawRoundedRectangle(White, null, new Rect(x - 2, 1.5, 4, ActualHeight - 3), 2, 2);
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
