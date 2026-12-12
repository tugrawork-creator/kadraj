using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>A look in small, with a made-up window and somebody in front of the camera.</summary>
    sealed class StylePicture : FrameworkElement
    {
        static readonly Brush Paper = Theme.Brush(0xFFF1F3F7), Bar = Theme.Brush(0xFFD9DEE7), Line = Theme.Brush(0xFFC3CAD6), Person = Theme.Brush(0xB3FFFFFF),
            Room = Theme.Gradient(0xFF6E7BFF, 0xFFB65CF2);

        readonly SavedStyle look;
        ImageBrush photo;

        public StylePicture(SavedStyle look)
        {
            this.look = look;
            Height = 48;
            BackgroundStyle b = look.Style.Background;
            if (b.Kind == BackgroundKind.Gradient || b.Kind == BackgroundKind.Image) Swatches.WhenReady(InvalidateVisual);
            if (b.Kind == BackgroundKind.Image) OpenPhoto(b.ImagePath);
        }

        async void OpenPhoto(string path)
        {
            BitmapSource s = await Task.Run(() => Pictures.Open(path, 160));
            if (s == null) return;
            photo = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
            InvalidateVisual();
        }

        Brush Behind()
        {
            BackgroundStyle b = look.Style.Background;
            if (b.Kind == BackgroundKind.None) return Brushes.Black;
            if (b.Kind == BackgroundKind.Solid) return Theme.Brush(ColorWell.ToColor(b.Solid));
            if (photo != null) return photo;
            BitmapSource s = Swatches.At(Backgrounds.At(b.GradientIndex).Index);
            return s == null ? (Brush)Theme.Fill : new ImageBrush(s) { Stretch = Stretch.UniformToFill };
        }

        static Rect Within(Rect r, double ratio)
        {
            double w = Math.Min(r.Width, r.Height * ratio), h = Math.Min(r.Height, r.Width / ratio);
            return new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }

        protected override void OnRender(DrawingContext d)
        {
            const double own = 16.0 / 10;
            Rect all = new Rect(0, 0, ActualWidth, ActualHeight);
            if (all.Width < 8 || all.Height < 8) return;
            StyleSettings s = look.Style;
            d.DrawRoundedRectangle(Theme.Fill, null, all, 7, 7);
            double? ratio = Scene.Ratio(s.Aspect);
            Rect video = ratio.HasValue ? Within(all, ratio.Value) : all;
            double unit = Math.Min(video.Width, video.Height), round = ratio.HasValue ? 4 : 7;
            d.PushClip(new RectangleGeometry(video, round, round));
            d.DrawRectangle(Behind(), null, video);

            // The numbers are for a picture twenty times as large: corners and shadows would not be seen.
            const double exaggeration = 2.4;
            Rect room = video;
            room.Inflate(-s.Padding * unit, -s.Padding * unit);
            Rect window = s.Padding < 0.005 && !ratio.HasValue ? room : Within(room, own);
            double corner = s.CornerRadius / 1080 * unit * exaggeration;
            for (int i = 4; i >= 1 && s.ShadowOpacity > 0.01; i--)
            {
                Rect shade = window;
                double grow = i * (0.3 + s.ShadowRadius / 60);
                shade.Inflate(grow, grow);
                shade.Offset(0, 1);
                d.DrawRoundedRectangle(Theme.Brush((uint)(s.ShadowOpacity * 46) << 24), null, shade, corner + grow, corner + grow);
            }
            d.PushClip(new RectangleGeometry(window, corner, corner));
            d.DrawRectangle(Paper, null, window);
            d.DrawRectangle(Bar, null, new Rect(window.X, window.Y, window.Width, window.Height * 0.17));
            double x = window.X + window.Width * 0.1, y = window.Y + window.Height * 0.32, line = Math.Max(1, window.Height * 0.07);
            foreach (double length in new[] { 0.5, 0.36, 0.43 })
            {
                d.DrawRectangle(Line, null, new Rect(x, y, window.Width * length, line));
                y += line * 2.2;
            }
            d.Pop();
            if (look.CameraStyle.Visible) DrawCamera(d, video, unit);
            d.Pop();
        }

        void DrawCamera(DrawingContext d, Rect video, double unit)
        {
            CameraStyle c = look.CameraStyle;
            double side = c.Size * unit * 1.25, gap = c.Margin * unit;
            bool isLeft = c.Corner == ScreenCorner.TopLeft || c.Corner == ScreenCorner.BottomLeft, isTop = c.Corner == ScreenCorner.TopLeft || c.Corner == ScreenCorner.TopRight;
            Rect r = new Rect(isLeft ? video.Left + gap : video.Right - gap - side, isTop ? video.Top + gap : video.Bottom - gap - side, side, side);
            double corner = c.Shape == CameraShape.Circle ? side / 2 : c.Shape == CameraShape.RoundedRect ? c.Roundness * side : 0;
            if (c.BorderWidth > 0.1)
            {
                Rect edge = r;
                double width = Math.Max(0.8, c.BorderWidth / 1080 * unit * 2.4);
                edge.Inflate(width, width);
                d.DrawRoundedRectangle(Theme.Brush(ColorWell.ToColor(c.BorderColor)), null, edge, corner + width, corner + width);
            }
            d.PushClip(new RectangleGeometry(r, corner, corner));
            d.DrawRectangle(Room, null, r);
            Point middle = new Point(r.X + side / 2, r.Y + side / 2);
            d.DrawEllipse(Person, null, new Point(middle.X, middle.Y - side * 0.08), side * 0.17, side * 0.19);
            d.DrawEllipse(Person, null, new Point(middle.X, middle.Y + side * 0.5), side * 0.34, side * 0.32);
            d.Pop();
        }
    }

    sealed partial class BackgroundPage
    {
        /// <summary>The looks that come with Kadraj and those of the user.</summary>
        Border Styles()
        {
            UniformGrid grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3) };
            List<KeyValuePair<SavedStyle, Tile>> tiles = new List<KeyValuePair<SavedStyle, Tile>>();
            Action mark = delegate
            {
                bool isFound = false;
                foreach (KeyValuePair<SavedStyle, Tile> t in tiles)
                {
                    t.Value.IsChosen = !isFound && t.Key.Matches(Project);
                    isFound |= t.Value.IsChosen;
                }
            };
            Action build = delegate
            {
                grid.Children.Clear();
                tiles.Clear();
                foreach (SavedStyle s in SavedStyles.Shared.All.Reverse().Concat(SavedStyle.BuiltIn))
                {
                    Tile t = TileOf(s);
                    tiles.Add(new KeyValuePair<SavedStyle, Tile>(s, t));
                    grid.Children.Add(t);
                }
                mark();
            };
            build();
            OnUpdate(mark);
            // Other windows may change them. The list outlives this one, which must not hold on to it.
            Loaded += delegate
            {
                SavedStyles.Shared.Changed -= build;
                SavedStyles.Shared.Changed += build;
                build();
            };
            Unloaded += delegate { SavedStyles.Shared.Changed -= build; };
            Button save = Wide(Text.Get("Görünümü Stil Olarak Kaydet…"), Glyph.Add, SaveStyle);
            Ui.Explain(save, Text.Get("Arka planı, yerleşimi, gölgeyi, kamerayı, imleci ve zoom ayarlarını bir arada saklar"));
            return Card(Text.Get("Stiller"), Glyph.Wand, grid, save, Small(Text.Get("Adını değiştirmek, silmek ya da yeni kayıtlarda kullanmak için bir stile sağ tıkla.")));
        }

        Tile TileOf(SavedStyle s)
        {
            bool isStandard = SavedStyles.Shared.IsStandard(s);
            TextBlock name = Ui.Text(s.Name, 11.5);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            Grid picture = new Grid();
            picture.Children.Add(new StylePicture(s));
            if (isStandard) picture.Children.Add(new Border
            {
                Background = Theme.Brush(0xB3000000), CornerRadius = new CornerRadius(8), Width = 16, Height = 16, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Child = Ui.Centered(Ui.Icon(Glyph.Pin, 8.5))
            });
            Tile tile = new Tile(Ui.Column(4, picture, name), s.Name + (isStandard ? " · " + Text.Get("yeni kayıtlar böyle başlar") : ""), 8, () => Model.Apply(s));
            tile.ContextMenu = MenuFor(s);
            return tile;
        }

        public ContextMenu MenuFor(SavedStyle s)
        {
            ContextMenu menu = new ContextMenu();
            MenuItem standard = Ui.MenuItem(Text.Get("Yeni Kayıtlarda Kullan"), () => Keep(() => SavedStyles.Shared.SetStandard(s)), Glyph.Pin);
            standard.IsChecked = SavedStyles.Shared.IsStandard(s);
            menu.Items.Add(standard);
            if (SavedStyle.BuiltIn.Contains(s)) return menu;
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Text.Get("Yeniden Adlandır…"), delegate
            {
                string name = Dialog.Input(Window.GetWindow(this), Text.Get("Stili Yeniden Adlandır"), s.Name, Text.Get("Kaydet"));
                if (!string.IsNullOrEmpty(name)) Keep(() => SavedStyles.Shared.Rename(s.Id, name));
            }, Glyph.Edit));
            menu.Items.Add(Ui.MenuItem(Text.Get("Şimdiki Görünümle Güncelle"), () => Keep(() => SavedStyles.Shared.Replace(s.Id, Project)), Glyph.Refresh));
            menu.Items.Add(new Separator());
            MenuItem delete = Ui.MenuItem(Text.Get("Sil…"), delegate
            {
                string[] answers = { Text.Get("Sil"), Text.Get("Vazgeç") };
                if (Dialog.Ask(Window.GetWindow(this), Text.Format("“%@” silinsin mi?", s.Name), Text.Get("Bu stille hazırlanmış videolar değişmez."), answers, 1, 0) == 0)
                    Keep(() => SavedStyles.Shared.Delete(s.Id));
            }, Glyph.Delete);
            Look.SetIsDangerous(delete, true);
            menu.Items.Add(delete);
            return menu;
        }

        void SaveStyle()
        {
            int number = 1;
            while (SavedStyles.Shared.All.Any(s => s.Name == Text.Format("Stil %lld", number))) number++;
            string name = Dialog.Input(Window.GetWindow(this), Text.Get("Stilin Adı"), Text.Format("Stil %lld", number), Text.Get("Kaydet"));
            if (!string.IsNullOrEmpty(name)) Keep(() => SavedStyles.Shared.Add(SavedStyle.Of(Project, name)));
        }

        void Keep(Action change)
        {
            try
            {
                change();
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                Dialog.Tell(Window.GetWindow(this), Text.Get("Stiller kaydedilemedi"), e.Message);
            }
        }
    }
}
