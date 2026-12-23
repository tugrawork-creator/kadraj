using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Shots
{
    /// <summary>
    /// The screenshot that is edited, as large as there is room for it, and all that the mouse does on it. One sees what one
    /// gets: the background comes from the painter that also makes the finished picture, and the marks are drawn by the same
    /// lines.
    /// </summary>
    sealed class ShotStage : Grid
    {
        /// <summary>Draws one of the layers. The picture has one of its own: it is not drawn again with every move of the mouse.</summary>
        sealed class Layer : FrameworkElement
        {
            readonly Action<DrawingContext> draw;

            public Layer(Action<DrawingContext> draw)
            {
                this.draw = draw;
                IsHitTestVisible = false;
            }

            protected override void OnRender(DrawingContext d)
            {
                if (ActualWidth > 1 && ActualHeight > 1) draw(d);
            }
        }

        /// <summary>What stands in for a hidden area, as long as neither the area nor its size on the display changes</summary>
        sealed class Cover
        {
            public ShotMark Mark;
            public int Width, Height;
            public RectI Area;
            public BitmapSource Picture;
        }

        enum Holding { Nothing, New, Body, Knob, Crop, NewCrop }

        /// <summary>Room around the picture; how far beside a line, and beside something that can be pulled, the pointer still counts; how far it may slip during a click</summary>
        const double Edge = 26, Reach = 8, Hold = 11, Slip = 4;
        /// <summary>From something to the line that holds it from outside</summary>
        const double Beside = 5;
        /// <summary>Screenshots smaller than this cannot be cut out.</summary>
        const int Smallest = 8;

        readonly ShotModel model;
        /// <summary>The picture of the model</summary>
        BitmapSource whole;
        readonly Layer picture, marks;
        readonly TextBox field = new TextBox();
        readonly Border hint, problem;
        readonly TextBlock hintText = Ui.Text("", 14, FontWeights.Bold), problemText = Ui.Text("", 14, FontWeights.Bold, Theme.Warning);
        readonly Dictionary<Guid, Cover> covers = new Dictionary<Guid, Cover>();

        // What lies below the marks if there is a background
        readonly ShotPainter painter = new ShotPainter();
        ShotPainter.Painting painting;
        ShotEdit painted, wanted;
        Shot wantedShot;
        double paintedScale, wantedScale;
        bool isPainting, isFetching, isClosed;
        /// <summary>Runs out when nobody has been looking for another moment for a while.</summary>
        readonly DispatcherTimer rest = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        // Where the finished picture lies here
        ShotLayout layout;
        double scale = 1;
        Point origin;

        // What the mouse holds
        Holding holding;
        bool hasMoved, isNewText;
        /// <summary>Nobody has written anything here yet: how one gets a second line is told meanwhile.</summary>
        bool isFirstText;
        Point pressed;
        Vec start;
        Grip grip;
        ShotMark before;
        RectI cropBefore;

        /// <summary>The letters of a text are being typed.</summary>
        public bool IsWriting { get; private set; }
        /// <summary>IsWriting is another one.</summary>
        public event Action WritingChanged;
        /// <summary>The button of the mouse is down, and something hangs on it.</summary>
        public bool IsHolding { get { return holding != Holding.Nothing; } }
        public TextBox Field { get { return field; } }
        public ShotPainter Painter { get { return painter; } }

        public ShotStage(ShotModel model)
        {
            this.model = model;
            whole = Pictures.FromPixels(model.Shot.Pixels, model.Shot.Width, model.Shot.Height);
            Background = Brushes.Transparent;       // so that the mouse is heard everywhere
            ClipToBounds = true;
            Focusable = false;
            picture = new Layer(DrawPicture);
            marks = new Layer(DrawMarks);
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            Children.Add(picture);
            Children.Add(marks);

            // Nothing but letters and a caret: what is behind them is drawn like every other text.
            field.Style = null;
            field.Template = new ControlTemplate(typeof(TextBox)) { VisualTree = new FrameworkElementFactory(typeof(Border), "PART_ContentHost") };
            field.Background = Brushes.Transparent;
            field.BorderThickness = field.Padding = new Thickness();
            field.AcceptsReturn = true;
            field.FontFamily = Theme.Font;
            field.FontWeight = ShotMarks.Weight;
            field.FocusVisualStyle = null;
            field.Visibility = Visibility.Collapsed;
            TextOptions.SetTextFormattingMode(field, TextFormattingMode.Ideal);
            System.Windows.Automation.AutomationProperties.SetName(field, Text.Get("Yazı"));
            field.TextChanged += delegate { if (IsWriting) model.UpdateSelected(m => m.Text = field.Text); };
            field.LostFocus += delegate { EndWriting(); };
            field.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape && (e.Key != Key.Enter || Keyboard.Modifiers == ModifierKeys.Shift)) return;
                e.Handled = true;
                EndWriting();
            };
            Canvas board = new Canvas();
            board.Children.Add(field);
            Children.Add(board);

            hint = Finder.Hint(hintText, new Thickness(18, 0, 18, 0));
            hint.VerticalAlignment = VerticalAlignment.Top;
            problemText.TextWrapping = TextWrapping.Wrap;
            problem = Finder.Pill(Ui.Row(10, Ui.Icon(Glyph.Warning, 16, Theme.Warning), problemText), new Thickness(16, 9, 18, 9));
            problem.VerticalAlignment = VerticalAlignment.Bottom;
            problem.Margin = new Thickness(Edge, 0, Edge, Finder.HintAir);
            foreach (Border b in new[] { hint, problem })
            {
                b.IsHitTestVisible = false;
                Ui.Show(b, false);
                Children.Add(b);
            }

            rest.Tick += delegate
            {
                rest.Stop();
                Task.Run(() => CleanUp());
            };
            model.Changed += Follow;
            SizeChanged += delegate { Follow(); };
        }

        /// <summary>Gives back what the graphics card holds.</summary>
        public void Close()
        {
            isClosed = true;
            wanted = null;
            rest.Stop();
            Task.Run(delegate
            {
                painter.Dispose();
                if (model.Before != null) model.Before.Dispose();
            });
            Task.Delay(1000).ContinueWith(delegate { CleanUp(); });
        }

        /// <summary>
        /// Every picture that was looked at takes 15 MB in 2560 x 1440, and .NET lets them lie until it needs memory itself.
        /// That is what the game would like to have.
        /// </summary>
        static void CleanUp()
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
        }

        // ------------------------------------------------------------------ What is shown

        /// <summary>Pixels of the display for each unit of the interface</summary>
        double Density
        {
            get
            {
                PresentationSource s = PresentationSource.FromVisual(this);
                return s == null || s.CompositionTarget == null ? 1 : s.CompositionTarget.TransformToDevice.M11;
            }
        }

        /// <summary>
        /// The painting shows this part of the screenshot, though perhaps not the latest colours yet. Until there is one the
        /// screenshot already lies where it will be, on nothing.
        /// </summary>
        public bool IsPainted
        {
            get
            {
                if (!model.Edit.HasBackground || model.IsCropping || painting == null) return false;
                RectI shown = painting.Layout.Part, part = model.Edit.PartOf(model.Shot.Width, model.Shot.Height);
                return shown.Left == part.Left && shown.Top == part.Top && shown.Right == part.Right && shown.Bottom == part.Bottom;
            }
        }

        /// <summary>On a display with another scale the picture has other pixels to lie on.</summary>
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            Dispatcher.BeginInvoke(new Action(Follow));
        }

        ShotLayout Wished()
        {
            if (model.IsCropping) return new ShotLayout(new ShotEdit(), model.Shot.Width, model.Shot.Height);
            return IsPainted ? painting.Layout : model.Layout;
        }

        /// <summary>As large as there is room, but no pixel is shown larger than two by two.</summary>
        double ScaleOf(ShotLayout l)
        {
            return Math.Max(0.01, Math.Min(2 / Density, Math.Min((ActualWidth - 2 * Edge) / l.Width, (ActualHeight - 2 * Edge) / l.Height)));
        }

        /// <summary>After every change of the model or of the size.</summary>
        void Follow()
        {
            if (isClosed) return;
            if (model.ShownBack != model.Edit.Back && !isFetching) FetchOn();
            if (ActualWidth < 2) return;
            if (!model.Edit.HasBackground) Say(null);
            Place();
            WantPainting();
            Hover(Mouse.GetPosition(this));
        }

        /// <summary>What the tool is there for, until something has been made with it. Whoever holds something knows it already.</summary>
        void Explain()
        {
            ShotTool tool = model.Tool;
            Ui.Show(hint, IsWriting ? isFirstText : !model.IsKnown(tool) && holding == Holding.Nothing && model.Selected == null);
            hintText.Text = IsWriting ? Text.Get("Enter bitirir, Shift+Enter yeni satır açar")
                : tool == ShotTool.Arrow ? Text.Get("Göstermek istediğin yere doğru sürükle")
                : tool == ShotTool.Frame ? Text.Get("Öne çıkarmak istediğin yerin üstünde sürükle")
                : tool == ShotTool.Text ? Text.Get("Yazmak istediğin yere tıkla")
                : tool == ShotTool.Hide ? Text.Get("Görünmesini istemediğin yerin üstünde sürükle")
                : Text.Get("Köşelerden çek ya da kalacak yeri çiz");
            // Above the picture if there is room for it, otherwise on its upper edge, or on the lower one if somebody writes just there.
            double free = origin.Y - Finder.HintHeight, top = origin.Y + Finder.HintAir;
            if (free >= 12) top = Math.Round(free / 2);
            else if (IsWriting && System.Windows.Controls.Canvas.GetTop(field) < top + Finder.HintHeight + Finder.HintAir)
                top = origin.Y + layout.Height * scale - Finder.HintAir - Finder.HintHeight;
            hint.Margin = new Thickness(0, top, 0, 0);
        }

        /// <summary>For the automatic tests: what is explained right now; null: nothing</summary>
        public string Hint { get { return hint.Visibility == Visibility.Visible ? hintText.Text : null; } }

        void Place()
        {
            layout = Wished();
            scale = ScaleOf(layout);
            double density = Density;
            origin = new Point(Math.Round((ActualWidth - layout.Width * scale) / 2 * density) / density, Math.Round((ActualHeight - layout.Height * scale) / 2 * density) / density);
            // Two by two pixels for each one stay sharp.
            RenderOptions.SetBitmapScalingMode(picture, scale * density > 1.999 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            picture.InvalidateVisual();
            marks.InvalidateVisual();
            PlaceField();
            Explain();
        }

        Point ToView(double x, double y)
        {
            Vec v = layout.FromShot(x, y);
            return new Point(origin.X + v.X * scale, origin.Y + v.Y * scale);
        }

        Rect ToView(double left, double top, double right, double bottom)
        {
            return new Rect(ToView(left, top), ToView(right, bottom));
        }

        Vec FromView(Point p)
        {
            return layout.ToShot((p.X - origin.X) / scale, (p.Y - origin.Y) / scale);
        }

        /// <summary>For the automatic tests: where a pixel of the screenshot is seen</summary>
        public Point Seen(double x, double y)
        {
            return ToView(x, y);
        }

        /// <summary>The whole finished picture, in pixels of the screenshot; larger than that if there is a background</summary>
        Area Canvas
        {
            get
            {
                Vec a = layout.ToShot(0, 0), b = layout.ToShot(layout.Width, layout.Height);
                return new Area(a.X, a.Y, b.X, b.Y);
            }
        }

        Area Part { get { return new Area(layout.Part.Left, layout.Part.Top, layout.Part.Right, layout.Part.Bottom); } }

        void DrawPicture(DrawingContext d)
        {
            Rect all = new Rect(origin, new Size(layout.Width * scale, layout.Height * scale));
            if (IsPainted)
            {
                // Pixel for pixel if it was painted for this size; otherwise that is a matter of a moment.
                double density = Density;
                if (Math.Abs(paintedScale - scale * density) < 0.0001) all.Size = new Size(painting.Picture.PixelWidth / density, painting.Picture.PixelHeight / density);
                d.DrawImage(painting.Picture, all);
            }
            else
            {
                d.PushClip(new RectangleGeometry(ToView(layout.Part.Left, layout.Part.Top, layout.Part.Right, layout.Part.Bottom)));
                d.DrawImage(whole, ToView(0, 0, whole.PixelWidth, whole.PixelHeight));
                d.Pop();
            }
            Rect rim = all;
            rim.Inflate(0.5, 0.5);
            d.DrawRectangle(null, Finder.Rim, rim);
        }

        // ------------------------------------------------------------------ The seconds before

        /// <summary>Fetches the picture of another moment. Of those that were wished for meanwhile only the last one.</summary>
        async void FetchOn()
        {
            isFetching = true;
            rest.Stop();
            while (model.ShownBack != model.Edit.Back && !isClosed)
            {
                double back = model.Edit.Back;
                Shot next = null;
                string trouble = null;
                try
                {
                    next = await Task.Run(() => Under(back));
                }
                catch (Exception e)
                {
                    if (!(e is UserException)) CrashLog.Write(e);
                    trouble = UserException.Describe(e, Text.Get("Görüntü hazırlanamadı."));
                }
                if (isClosed) break;
                if (trouble != null)
                {
                    // The screenshot is always there.
                    Dialog.Tell(Window.GetWindow(this), Text.Get("Geçmişteki kare açılamadı"), trouble);
                    model.GoBack(0);
                    continue;
                }
                // Always the same one: a new one for every moment would soon be hundreds of megabytes of which .NET knows nothing.
                WriteableBitmap again = whole as WriteableBitmap;
                if (again == null) whole = again = new WriteableBitmap(next.Width, next.Height, 96, 96, PixelFormats.Bgr32, null);
                again.WritePixels(new Int32Rect(0, 0, next.Width, next.Height), next.Pixels, next.Width * 4, 0);
                covers.Clear();         // made of the other picture
                model.Show(next, back);
            }
            isFetching = false;
            if (!isClosed) rest.Start();
        }

        /// <summary>The picture of a moment, in seconds before the screenshot. Not on the thread of the interface.</summary>
        public Shot Under(double back)
        {
            return back > 0 && model.Before != null ? model.Before.At(back) : model.Taken;
        }

        // ------------------------------------------------------------------ The background

        void WantPainting()
        {
            // Another picture comes in a moment.
            if (!model.Edit.HasBackground || model.IsCropping || model.ShownBack != model.Edit.Back) return;
            ShotEdit below = ShotPainter.Below(model.Edit);
            double s = ScaleOf(model.Layout) * Density;
            if (!isPainting && painted != null && Json.Same(below, painted) && Math.Abs(s - paintedScale) < 0.0001) return;
            wanted = below;
            wantedShot = model.Shot;
            wantedScale = s;
            if (!isPainting) PaintOn();
        }

        /// <summary>One painting after the other; of those that were wished for meanwhile only the last one.</summary>
        async void PaintOn()
        {
            isPainting = true;
            while (wanted != null && !isClosed)
            {
                ShotEdit edit = wanted;
                Shot shot = wantedShot;
                double s = wantedScale;
                wanted = null;
                ShotPainter.Painting next = null;
                string trouble = null;
                try
                {
                    next = await Task.Run(() => painter.Preview(shot, edit, s));
                }
                catch (Exception e)
                {
                    if (!(e is UserException)) CrashLog.Write(e);
                    trouble = UserException.Describe(e, Text.Get("Arka plan çizilemedi."));
                }
                if (isClosed) break;
                Say(model.Edit.HasBackground ? trouble : null);
                painted = edit;
                paintedScale = s;
                if (next == null) continue;
                painting = next;
                Place();
                Hover(Mouse.GetPosition(this));
            }
            isPainting = false;
        }

        void Say(string trouble)
        {
            problemText.Text = trouble ?? "";
            Ui.Show(problem, trouble != null);
        }

        // ------------------------------------------------------------------ Marks

        void DrawMarks(DrawingContext d)
        {
            if (model.IsCropping)
            {
                DrawCrop(d);
                return;
            }
            Rect shown = ToView(layout.Part.Left, layout.Part.Top, layout.Part.Right, layout.Part.Bottom);
            double round = IsPainted ? layout.Radius * scale : 0;
            d.PushClip(new RectangleGeometry(shown, round, round));
            foreach (ShotMark m in model.Edit.Marks) if (m.Kind == MarkKind.Hide) DrawCover(d, m);
            d.Pop();
            foreach (Guid gone in covers.Keys.Where(id => model.Edit.Marks.All(m => m.Id != id)).ToArray()) covers.Remove(gone);

            Point zero = ToView(0, 0);
            d.PushClip(new RectangleGeometry(new Rect(origin, new Size(layout.Width * scale, layout.Height * scale))));
            d.PushTransform(new MatrixTransform(scale, 0, 0, scale, zero.X, zero.Y));
            for (int i = 0; i < model.Edit.Marks.Count; i++) ShotMarks.Draw(d, model.Edit.Marks[i], model.Unit, IsWriting && i == model.SelectedIndex);
            d.Pop();
            d.Pop();
            if (model.Selected != null) DrawSelection(d, model.Selected);
        }

        void DrawCover(DrawingContext d, ShotMark m)
        {
            Cover c;
            covers.TryGetValue(m.Id, out c);
            if (c == null || !Json.Same(c.Mark, m)) c = new Cover { Mark = m };
            ShotHiding hiding = null;
            if (c.Picture == null)
            {
                hiding = ShotHiding.Of(model.Shot, m, model.Unit);
                if (hiding == null) return;
                c.Area = hiding.Area;
            }
            double density = Density;
            Rect r = ToView(c.Area.Left, c.Area.Top, c.Area.Right, c.Area.Bottom);
            Rect whole = new Rect(new Point(Math.Floor(r.Left * density) / density, Math.Floor(r.Top * density) / density), new Point(Math.Ceiling(r.Right * density) / density, Math.Ceiling(r.Bottom * density) / density));
            int width = Math.Max(1, (int)Math.Round(whole.Width * density)), height = Math.Max(1, (int)Math.Round(whole.Height * density));
            if (c.Picture == null || c.Width != width || c.Height != height)
            {
                c.Picture = (hiding ?? ShotHiding.Of(model.Shot, m, model.Unit)).Picture(width, height);
                c.Width = width;
                c.Height = height;
                covers[m.Id] = c;
            }
            d.DrawImage(c.Picture, whole);
        }

        /// <summary>White corners hold what can be pulled, as everywhere in Kadraj.</summary>
        void DrawSelection(DrawingContext d, ShotMark m)
        {
            if (m.Kind == MarkKind.Arrow)
            {
                foreach (Vec v in new[] { m.From, m.To }) Finder.DrawKnob(d, ToView(v.X, v.Y));
                return;
            }
            Rect r = Around(m);
            if (m.Kind == MarkKind.Text)
            {
                double round = ShotMarks.LetterHeight(m, model.Unit) * 0.34 * scale + Beside;
                d.DrawRoundedRectangle(null, Finder.InkLine, r, round, round);
                d.DrawRoundedRectangle(null, Finder.WhiteLine, r, round, round);
                return;
            }
            d.DrawRectangle(null, Finder.ThinShade, r);
            d.DrawRectangle(null, Finder.ThinLine, r);
            Finder.DrawCorners(d, r, 16, true);
        }

        /// <summary>Where one sees that it is selected, and can pull it. Texts and frames are held from outside, so that their own colour can be seen.</summary>
        Rect Around(ShotMark m)
        {
            Rect r = ShotMarks.PlaceOf(m, model.Unit), seen = ToView(r.Left, r.Top, r.Right, r.Bottom);
            double beside = m.Kind == MarkKind.Text ? Beside : m.Kind == MarkKind.Frame ? ShotMarks.LineOf(m, model.Unit) * scale / 2 + Beside : 0;
            seen.Inflate(beside, beside);
            return seen;
        }

        // ------------------------------------------------------------------ Cutting

        void DrawCrop(DrawingContext d)
        {
            RectI c = model.Cropping;
            Rect all = ToView(0, 0, model.Shot.Width, model.Shot.Height), r = ToView(c.Left, c.Top, c.Right, c.Bottom);
            Finder.DrawCrop(d, all, r, holding == Holding.Crop || holding == Holding.NewCrop);
            Finder.DrawSize(d, marks.RenderSize, c.Width, c.Height, r, Density);
        }

        /// <summary>Nothing is cut away yet: then the first stroke draws the part, and there is nothing that could be moved.</summary>
        bool IsWholeCrop { get { return model.Cropping.Width == model.Shot.Width && model.Cropping.Height == model.Shot.Height; } }

        Grip CropGrip(Point p)
        {
            RectI c = model.Cropping;
            return Grip.Find(ToView(c.Left, c.Top, c.Right, c.Bottom), p, Hold + 3);
        }

        // ------------------------------------------------------------------ Mouse

        /// <summary>What one holds of the selected mark at this point: an end of an arrow (X = -1 or 1), or a side or corner of an area</summary>
        Grip KnobAt(ShotMark m, Point p)
        {
            Grip g = new Grip();
            if (m == null || m.Kind == MarkKind.Text) return g;
            if (m.Kind == MarkKind.Arrow)
            {
                if ((p - ToView(m.X2, m.Y2)).Length <= Hold) g.X = 1;
                else if ((p - ToView(m.X1, m.Y1)).Length <= Hold) g.X = -1;
                return g;
            }
            g = Grip.Find(Around(m), p, Hold);
            g.IsBody = false;
            return g;
        }

        /// <summary>The uppermost mark at this point; -1 = none. One that is selected can be held everywhere, and what is hidden only while one is hiding.</summary>
        int MarkAt(Point p)
        {
            Vec v = FromView(p);
            for (int i = model.Edit.Marks.Count - 1; i >= 0; i--)
            {
                ShotMark m = model.Edit.Marks[i];
                if (m.Kind != MarkKind.Hide && ShotMarks.IsAt(m, model.Unit, v, Reach / scale, i == model.SelectedIndex)) return i;
            }
            for (int i = model.Edit.Marks.Count - 1; i >= 0; i--)
            {
                ShotMark m = model.Edit.Marks[i];
                if (m.Kind != MarkKind.Hide || ShotMarks.Bounds(m, model.Unit).Intersect(Part).IsEmpty) continue;      // cut away for now
                if (ShotMarks.IsAt(m, model.Unit, v, 0, i == model.SelectedIndex || model.Tool == ShotTool.Hide)) return i;
            }
            return -1;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            Press(e.GetPosition(this), e.ClickCount);
            if (holding != Holding.Nothing && !CaptureMouse()) LetGo();
            Explain();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Move(e.GetPosition(this), Keyboard.Modifiers == ModifierKeys.Shift);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (holding == Holding.Nothing) return;
            e.Handled = true;
            Release();
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            LetGo();        // nothing is held any more if the button came up
        }

        public void Press(Point p, int clicks = 1)
        {
            if (holding != Holding.Nothing) return;
            pressed = p;
            hasMoved = false;
            if (model.IsCropping)
            {
                grip = CropGrip(p);
                cropBefore = model.Cropping;
                start = FromView(p);
                if (clicks == 2 && grip.IsBody) model.ApplyCrop();
                else holding = grip.IsNone || grip.IsBody && IsWholeCrop ? Holding.NewCrop : Holding.Crop;
                return;
            }
            bool wasWriting = IsWriting;
            EndWriting();
            start = FromView(p);
            grip = KnobAt(model.Selected, p);
            if (!grip.IsNone)
            {
                before = model.Selected;
                holding = Holding.Knob;
                return;
            }
            int at = MarkAt(p);
            if (at >= 0)
            {
                model.SelectedIndex = at;
                before = model.Selected;
                if (clicks == 2 && before.Kind == MarkKind.Text) Write(false);
                else holding = Holding.Body;
                return;
            }
            model.SelectedIndex = -1;
            if (model.Tool != ShotTool.Text)
            {
                holding = Holding.New;
                return;
            }
            // Whoever clicks beside a text has finished it, and does not want another one yet.
            if (wasWriting || !Canvas.Contains(start.X, start.Y)) return;
            isFirstText |= !model.IsKnown(ShotTool.Text);
            ShotMark text = model.NewMark(MarkKind.Text);
            Rect place = ShotMarks.PlaceOf(text, model.Unit);
            text.X1 = Math.Round(start.X - ShotMarks.Inset(text, model.Unit).X);
            text.Y1 = Math.Round(start.Y - place.Height / 2);
            model.BeginDrag();
            model.Add(text);
            Write(true);
        }

        /// <param name="isStraight">Arrows only go in eight directions, and areas are squares.</param>
        public void Move(Point p, bool isStraight = false)
        {
            if (holding == Holding.Nothing)
            {
                Hover(p);
                return;
            }
            if (!hasMoved)
            {
                if ((p - pressed).Length < Slip) return;
                hasMoved = true;
                if (holding != Holding.Crop && holding != Holding.NewCrop) model.BeginDrag();
                if (holding == Holding.New)
                {
                    ShotMark m = model.NewMark((MarkKind)(int)model.Tool);
                    start = Limited(start, m);
                    m.X1 = m.X2 = start.X;
                    m.Y1 = m.Y2 = start.Y;
                    before = m;
                    grip = new Grip { X = 1, Y = 1 };
                    model.Add(m);
                }
            }
            Vec now = FromView(p);
            if (holding == Holding.Crop) MoveCrop(now);
            else if (holding == Holding.NewCrop) DrawCrop(now);
            else if (holding == Holding.Body) MoveBody(now);
            else MoveKnob(now, isStraight);
        }

        public void Release()
        {
            Holding held = holding;
            holding = Holding.Nothing;
            Explain();
            if (held == Holding.Crop || held == Holding.NewCrop) marks.InvalidateVisual();
            // Whoever writes texts and clicks on one wants to go on writing in it.
            if (held == Holding.Body && !hasMoved && model.Tool == ShotTool.Text && model.Selected != null && model.Selected.Kind == MarkKind.Text) Write(false);
            if (held == Holding.Nothing || held == Holding.Crop || held == Holding.NewCrop || !hasMoved) return;
            ShotMark m = model.Selected;
            // Something that nobody would see was not meant.
            if (held == Holding.New && m != null && Math.Max(Math.Abs(m.X2 - m.X1), Math.Abs(m.Y2 - m.Y1)) * scale < Slip) model.CancelDrag();
            else model.EndDrag();
        }

        /// <summary>The mouse was taken away in the middle of it.</summary>
        void LetGo()
        {
            if (holding != Holding.Nothing) Release();
        }

        /// <summary>Esc while the button is down: as if nothing had been.</summary>
        public bool Cancel()
        {
            if (holding == Holding.Nothing) return false;
            Holding held = holding;
            holding = Holding.Nothing;
            if (held == Holding.Crop || held == Holding.NewCrop) model.Cropping = cropBefore;
            else if (hasMoved) model.CancelDrag();
            ReleaseMouseCapture();
            Explain();
            return true;
        }

        /// <summary>A point that a mark of this kind can reach: on the finished picture; what is hidden only on the screenshot.</summary>
        Vec Limited(Vec v, ShotMark m)
        {
            Area a = m.Kind == MarkKind.Hide ? Part : Canvas;
            return new Vec(Math.Round(Maths.Clamp(v.X, a.Left, a.Right)), Math.Round(Maths.Clamp(v.Y, a.Top, a.Bottom)));
        }

        void MoveBody(Vec now, bool isSameStep = false)
        {
            // Its middle stays on the picture, so that it can always be held.
            Rect r = ShotMarks.PlaceOf(before, model.Unit);
            Vec middle = new Vec(r.Left + r.Width / 2, r.Top + r.Height / 2), to = Limited(new Vec(middle.X + now.X - start.X, middle.Y + now.Y - start.Y), before);
            double dx = Math.Round(to.X - middle.X), dy = Math.Round(to.Y - middle.Y);
            ShotMark from = before;
            model.UpdateSelected(m =>
            {
                m.X1 = from.X1 + dx;
                m.X2 = from.X2 + dx;
                m.Y1 = from.Y1 + dy;
                m.Y2 = from.Y2 + dy;
            }, isSameStep);
        }

        void MoveKnob(Vec now, bool isStraight)
        {
            ShotMark from = before;
            if (from.Kind == MarkKind.Arrow)
            {
                bool isEnd = grip.X > 0;
                Vec other = isEnd ? from.From : from.To, to = Limited(now, from);
                if (isStraight) to = Straight(other, to);
                model.UpdateSelected(m =>
                {
                    if (isEnd)
                    {
                        m.X2 = to.X;
                        m.Y2 = to.Y;
                    }
                    else
                    {
                        m.X1 = to.X;
                        m.Y1 = to.Y;
                    }
                });
                return;
            }
            // From the corner or side that stays. An area may be turned over.
            double left = from.X1, top = from.Y1, right = from.X2, bottom = from.Y2;
            Vec at = Limited(new Vec(now.X + (holding == Holding.New ? 0 : (grip.X < 0 ? left : right) - start.X), now.Y + (holding == Holding.New ? 0 : (grip.Y < 0 ? top : bottom) - start.Y)), from);
            double fixedX = grip.X < 0 ? right : left, fixedY = grip.Y < 0 ? bottom : top;
            if (isStraight && grip.X != 0 && grip.Y != 0)
            {
                double side = Math.Max(Math.Abs(at.X - fixedX), Math.Abs(at.Y - fixedY));
                at = Limited(new Vec(fixedX + (at.X < fixedX ? -side : side), fixedY + (at.Y < fixedY ? -side : side)), from);
                side = Math.Min(Math.Abs(at.X - fixedX), Math.Abs(at.Y - fixedY));
                at = new Vec(fixedX + (at.X < fixedX ? -side : side), fixedY + (at.Y < fixedY ? -side : side));
            }
            model.UpdateSelected(m =>
            {
                if (grip.X != 0)
                {
                    m.X1 = Math.Min(fixedX, at.X);
                    m.X2 = Math.Max(fixedX, at.X);
                }
                if (grip.Y != 0)
                {
                    m.Y1 = Math.Min(fixedY, at.Y);
                    m.Y2 = Math.Max(fixedY, at.Y);
                }
            });
        }

        /// <summary>The closest point in one of eight directions</summary>
        static Vec Straight(Vec from, Vec to)
        {
            double x = to.X - from.X, y = to.Y - from.Y, angle = Math.Round(Math.Atan2(y, x) / (Math.PI / 4)) * (Math.PI / 4), length = x * Math.Cos(angle) + y * Math.Sin(angle);
            return new Vec(Math.Round(from.X + Math.Cos(angle) * length), Math.Round(from.Y + Math.Sin(angle) * length));
        }

        void MoveCrop(Vec now)
        {
            double w = model.Shot.Width, h = model.Shot.Height;
            Area from = new Area(cropBefore.Left / w, cropBefore.Top / h, cropBefore.Right / w, cropBefore.Bottom / h);
            Area to = grip.Drag(from, (now.X - start.X) / w, (now.Y - start.Y) / h, Math.Min(1, Smallest / w), Math.Min(1, Smallest / h));
            int left = (int)Math.Round(to.Left * w), top = (int)Math.Round(to.Top * h);
            // While it is moved its size stays the same to the pixel.
            model.Cropping = grip.IsBody ? new RectI(left, top, left + cropBefore.Width, top + cropBefore.Height) : new RectI(left, top, (int)Math.Round(to.Right * w), (int)Math.Round(to.Bottom * h));
        }

        /// <summary>From where the button went down to here. At least as large as it has to be, in the direction of the stroke.</summary>
        void DrawCrop(Vec now)
        {
            int w = model.Shot.Width, h = model.Shot.Height;
            int x1 = (int)Math.Round(Maths.Clamp(start.X, 0, w)), y1 = (int)Math.Round(Maths.Clamp(start.Y, 0, h)), x2 = (int)Math.Round(Maths.Clamp(now.X, 0, w)), y2 = (int)Math.Round(Maths.Clamp(now.Y, 0, h));
            int left = Math.Min(x1, x2), top = Math.Min(y1, y2), width = Math.Min(w, Math.Max(Smallest, Math.Abs(x2 - x1))), height = Math.Min(h, Math.Max(Smallest, Math.Abs(y2 - y1)));
            left = Math.Min(left, w - width);
            top = Math.Min(top, h - height);
            model.Cropping = new RectI(left, top, left + width, top + height);
        }

        /// <summary>The arrow keys: by whole pixels.</summary>
        /// <param name="isHeld">The key is still down: all of it is one step.</param>
        public bool Nudge(double x, double y, bool isHeld = false)
        {
            if (model.IsCropping || model.Selected == null || holding != Holding.Nothing) return false;
            before = model.Selected;
            start = new Vec();
            MoveBody(new Vec(x, y), isHeld);
            return true;
        }

        void Hover(Point p)
        {
            if (holding != Holding.Nothing) return;
            if (model.IsCropping)
            {
                Grip c = CropGrip(p);
                Cursor = c.IsNone || c.IsBody && IsWholeCrop ? Cursors.Cross : c.Cursor;
                return;
            }
            Grip g = KnobAt(model.Selected, p);
            if (!g.IsNone) Cursor = model.Selected.Kind == MarkKind.Arrow ? Cursors.Hand : g.Cursor;
            else if (MarkAt(p) >= 0) Cursor = Cursors.SizeAll;
            else Cursor = model.Tool == ShotTool.Text ? Cursors.IBeam : Cursors.Cross;
        }

        // ------------------------------------------------------------------ Writing

        /// <summary>The letters of the selected text can be typed. All of it is one step.</summary>
        void Write(bool isNew)
        {
            isNewText = isNew;
            if (!model.IsDragging) model.BeginDrag();
            field.Text = model.Selected.Text;
            field.IsUndoEnabled = false;            // the letters of another text are not to come back
            field.IsUndoEnabled = true;
            IsWriting = true;
            field.Visibility = Visibility.Visible;
            PlaceField();
            marks.InvalidateVisual();
            field.CaretIndex = field.Text.Length;
            field.Focus();
            Explain();
            if (WritingChanged != null) WritingChanged();
        }

        public void EndWriting()
        {
            if (!IsWriting) return;
            IsWriting = false;
            string text = field.Text.TrimEnd();
            Window window = Window.GetWindow(this);
            if (field.IsKeyboardFocused && window != null)
            {
                // A window gives the focus back to whoever had it last, so it has to forget that first.
                FocusManager.SetFocusedElement(window, null);
                window.Focus();
            }
            field.Visibility = Visibility.Collapsed;
            if (text.Length > 0)
            {
                isFirstText = false;
                model.UpdateSelected(m => m.Text = text);
                model.EndDrag();
            }
            else if (isNewText) model.CancelDrag();
            else
            {
                model.RemoveSelected();
                model.EndDrag();
            }
            marks.InvalidateVisual();
            Explain();
            if (WritingChanged != null) WritingChanged();
        }

        /// <summary>The letters lie where they will be drawn.</summary>
        void PlaceField()
        {
            ShotMark m = model.Selected;
            if (!IsWriting || m == null) return;
            field.FontSize = Math.Max(1, ShotMarks.LetterHeight(m, model.Unit) * scale);
            field.Foreground = field.CaretBrush = ShotMarks.LetterColor(m);
            field.SelectionBrush = field.Foreground;
            field.MinWidth = field.FontSize;
            Point inset = ShotMarks.Inset(m, model.Unit), at = ToView(m.X1 + inset.X, m.Y1 + inset.Y);
            // The field keeps a little room for its caret.
            field.UpdateLayout();
            Rect first = field.GetRectFromCharacterIndex(0);
            if (first.IsEmpty) first = new Rect(2, 0, 0, 0);
            System.Windows.Controls.Canvas.SetLeft(field, at.X - first.X);
            System.Windows.Controls.Canvas.SetTop(field, at.Y - first.Y);
        }
    }
}
