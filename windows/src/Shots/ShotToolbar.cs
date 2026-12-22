using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;

namespace Kadraj.Shots
{
    /// <summary>
    /// The row below the picture: how that looks what the mouse makes. It shows what belongs to the selected mark, or to the
    /// tool if there is none: a text has sizes of letters, a line is thick or thin, and what is hidden has neither.
    /// </summary>
    sealed class ShotToolbar : Border
    {
        public const double Room = 66;
        const double Side = 22, ButtonHeight = 40;
        static readonly double[] Strokes = { 2, 4, 7, 11 }, Letters = { 12, 15, 19, 24 };

        readonly ShotModel model;
        readonly ShotStage stage;
        readonly List<Tile> colors = new List<Tile>(), sizes = new List<Tile>();
        readonly List<UIElement> strokes = new List<UIElement>(), letters = new List<UIElement>();
        readonly Segments kinds;
        readonly FrameworkElement[] looks, hiding, crop;
        readonly TextBlock sizeTitle, whole;
        readonly Button reset;
        readonly ToolButton delete, find;
        readonly ShotPrivacy privacy;
        /// <summary>What the search has found stands on its button for a moment.</summary>
        readonly DispatcherTimer told = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        string news;
        readonly string[] strokeNames = { Text.Get("İnce"), Text.Get("Normal"), Text.Get("Kalın"), Text.Get("Çok kalın") }, letterNames = { Text.Get("Küçük"), Text.Get("Normal"), Text.Get("Büyük"), Text.Get("Çok büyük") };

        public ShotToolbar(ShotModel model, ShotStage stage)
        {
            this.model = model;
            this.stage = stage;
            string[] colorNames = { Text.Get("Kırmızı"), Text.Get("Sarı"), Text.Get("Yeşil"), Text.Get("Mavi"), Text.Get("Beyaz"), Text.Get("Siyah") };
            Stack dots = Ui.OneStop(Ui.Row(0)), widths = Ui.OneStop(Ui.Row(0));
            for (int i = 0; i < ShotMark.Colors.Length; i++)
            {
                Rgba color = ShotMark.Colors[i];
                Border dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Theme.Brush(ColorWell.ToColor(color)), BorderBrush = Theme.Brush(0x47FFFFFF), BorderThickness = new Thickness(1) };
                Tile t = new Tile(dot, colorNames[i], 11, () => model.Color = color);
                colors.Add(t);
                dots.Children.Add(t);
            }
            for (int i = 0; i < ShotMark.Sizes.Length; i++)
            {
                double size = ShotMark.Sizes[i];
                Rectangle stroke = Theme.Paint(new Rectangle { Width = 22, Height = Strokes[i], RadiusX = Strokes[i] / 2, RadiusY = Strokes[i] / 2, VerticalAlignment = VerticalAlignment.Center }, Shape.FillProperty, Theme.Text);
                TextBlock letter = Ui.Text("A", Letters[i], FontWeights.Bold);
                letter.HorizontalAlignment = HorizontalAlignment.Center;
                letter.VerticalAlignment = VerticalAlignment.Center;
                letter.Margin = new Thickness(0, -10, 0, -10);          // its line is higher than the tile
                strokes.Add(stroke);
                letters.Add(letter);
                Grid sign = new Grid { Width = 26, Height = 22 };
                sign.Children.Add(stroke);
                sign.Children.Add(letter);
                Tile t = new Tile(sign, strokeNames[i], 7, () => model.Size = size);
                sizes.Add(t);
                widths.Children.Add(t);
            }
            sizeTitle = Label("");
            looks = new FrameworkElement[] { Ui.GivesWay(Label(Text.Get("Renk")), 2), dots, Ui.Margin(Ui.VerticalLine(24), 6, 0, 6, 0), Ui.GivesWay(sizeTitle, 2), widths };

            kinds = new Segments(Titles.Names<MaskKind>(Titles.Of), 0) { Width = 270, Height = 38 };
            AutomationProperties.SetName(kinds, Text.Get("Nasıl gizlensin"));
            kinds.Changed += i => model.Hiding = (MaskKind)i;
            privacy = new ShotPrivacy(model);
            privacy.Changed += Update;
            find = new ToolButton(Text.Get("Özel Yerleri Bul"), Glyph.Shield, Find, Theme.Mask);
            find.Height = kinds.Height;
            Ui.Explain(find, Text.Get("E-posta, telefon, IBAN, kart ve anahtar gibi yazıları bulup gizler. Bunun için hiçbir şey internete gitmez. Gözden kaçan olabilir; paylaşmadan önce sen de bir bak."));
            told.Tick += delegate { Say(null); };
            Unloaded += delegate { told.Stop(); };
            hiding = new FrameworkElement[] { Ui.GivesWay(Label(Text.Get("Nasıl gizlensin")), 2), kinds, Ui.Margin(find, 4, 0, 0, 0) };

            reset = CropButton(Text.Get("Sıfırla"), delegate { model.Cropping = new Interop.RectI(0, 0, model.Shot.Width, model.Shot.Height); }, "Button", Text.Get("Çerçeveyi baştaki yerine koyar"));
            crop = new FrameworkElement[]
            {
                Ui.GivesWay(Label(Text.Get("Çerçevenin içi kalır")), 1), reset,
                CropButton(Text.Get("Tamam"), model.ApplyCrop, "AccentButton", Text.Get("Çerçevenin içindekini tutar (Enter)")),
                CropButton(Text.Get("Vazgeç"), model.CancelCrop, "Button", Text.Get("Hiçbir şeyi değiştirmeden kapatır (Esc)"))
            };

            delete = new ToolButton(Text.Get("Sil"), Glyph.Delete, model.RemoveSelected);
            Ui.Explain(delete, Text.Get("Seçili işareti siler (Delete)"));
            whole = Ui.GivesWay(Ui.Text("", 14, null, Theme.Text2), 1);
            Typography.SetNumeralAlignment(whole, FontNumeralAlignment.Tabular);
            whole.ToolTip = Text.Get("Bitmiş görüntünün boyutu");

            Stack row = Ui.Row(8);
            foreach (FrameworkElement[] group in new[] { looks, hiding, crop })
                foreach (FrameworkElement e in group)
                {
                    row.Children.Add(Ui.Middle(e));
                    // What is said about the frame stands at the left, and its buttons at the right.
                    if (e == crop[0]) row.Children.Add(Ui.Spacer());
                }
            row.Children.Add(Ui.Middle(delete));
            row.Children.Add(Ui.Middle(Ui.Margin(whole, 6, 0, 0, 0)));
            Child = row;
            Padding = new Thickness(Side - 4, 0, Side, 0);
            Height = Room;
            model.Changed += Update;
            stage.WritingChanged += Update;
            Update();
        }

        async void Find()
        {
            if (privacy.IsSearching) return;
            Say(null);
            try
            {
                int count = await privacy.Hide();
                if (count >= 0) Say(count == 0 ? Text.Get("Yeni bir yer yok") : Text.Format("%lld yer gizlendi", count));
            }
            catch (Exception e)
            {
                if (!(e is UserException)) CrashLog.Write(e);
                Dialog.Tell(Window.GetWindow(this), Text.Get("Özel yerler aranamadı"), e.Message);
            }
        }

        void Say(string words)
        {
            told.Stop();
            news = words;
            if (words != null) told.Start();
            Update();
        }

        static TextBlock Label(string title)
        {
            return Ui.Margin(Ui.Text(title, 14, FontWeights.Bold, Theme.Text2), 4, 0, 2, 0);
        }

        static Button CropButton(string title, Action action, string style, string tip)
        {
            Button b = Ui.Explain(Ui.Button(title, action, style), tip);
            b.Height = ButtonHeight;
            Look.SetRadius(b, new CornerRadius(ButtonHeight / 2));
            return b;
        }

        // For the automatic tests
        public Tile ColorTile(int index) { return colors[index]; }
        public Tile SizeTile(int index) { return sizes[index]; }

        void Update()
        {
            MarkKind kind = model.Selected != null ? model.Selected.Kind : (MarkKind)(int)model.Tool;
            bool isHiding = !model.IsCropping && kind == MarkKind.Hide, isLook = !model.IsCropping && !isHiding, isText = kind == MarkKind.Text;
            foreach (FrameworkElement e in looks) Ui.Show(e, isLook);
            foreach (FrameworkElement e in hiding) Ui.Show(e, isHiding);
            foreach (FrameworkElement e in crop) Ui.Show(e, model.IsCropping);
            // While the picture is cropped its size stands on the frame.
            Ui.Show(whole, !model.IsCropping);
            Ui.Show(delete, !model.IsCropping);
            delete.IsEnabled = model.Selected != null;
            ShotLayout finished = model.Layout;
            whole.Text = finished.Width + " × " + finished.Height;
            reset.IsEnabled = model.Cropping.Width < model.Shot.Width || model.Cropping.Height < model.Shot.Height;
            string says = privacy.IsSearching ? Text.Get("Aranıyor…") : news ?? Text.Get("Özel Yerleri Bul");
            if (!Equals(find.Tag, says)) find.SetTitle(says, null);
            find.Tag = says;
            find.IsEnabled = !privacy.IsSearching;
            if (kinds.Selected != (int)model.Hiding) kinds.Selected = (int)model.Hiding;
            sizeTitle.Text = isText ? Text.Get("Boyut") : Text.Get("Kalınlık");
            // While a text is typed the letters keep the focus.
            for (int i = 0; i < colors.Count; i++)
            {
                colors[i].IsChosen = Json.Same(model.Color, ShotMark.Colors[i]);
                colors[i].Focusable = !stage.IsWriting;
            }
            for (int i = 0; i < sizes.Count; i++)
            {
                Ui.Show(strokes[i], !isText);
                Ui.Show(letters[i], isText);
                Ui.Tip(sizes[i], isText ? letterNames[i] : strokeNames[i]);
                sizes[i].IsChosen = Math.Abs(model.Size - ShotMark.Sizes[i]) < 0.01;
                sizes[i].Focusable = !stage.IsWriting;
            }
        }
    }
}
