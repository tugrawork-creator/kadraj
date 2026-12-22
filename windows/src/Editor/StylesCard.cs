using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>What the recording would look like with a style, and somebody in front of the camera.</summary>
    sealed class StylePicture : SmallPicture
    {
        readonly SavedStyle look;
        readonly SmallPhoto photo;

        public StylePicture(SavedStyle look, Glimpse own) : base(own, 48)
        {
            this.look = look;
            BackgroundStyle b = look.Style.Background;
            if (b.Kind == BackgroundKind.Gradient || b.Kind == BackgroundKind.Image) Swatches.WhenReady(InvalidateVisual);
            photo = new SmallPhoto(InvalidateVisual);
            photo.Open(b);
        }

        protected override void Draw(DrawingContext d, Rect all)
        {
            StyleSettings s = look.Style;
            double? ratio = Scene.Ratio(s.Aspect);
            Rect video = Miniature.Video(d, all, ratio);
            double unit = Math.Min(video.Width, video.Height);
            d.DrawRectangle(Miniature.Behind(s.Background, photo.Brush, Own), null, video);

            IPlacement placement = look.CameraStyle;
            if (placement.Kind == LayoutKind.Split || placement.Kind == LayoutKind.Camera)
            {
                Project p = new Project { Style = s, CameraStyle = look.CameraStyle, Camera = new CameraSource { HasVideo = true } };
                p.Screen.PixelWidth = (int)(1000 * Own.Ratio);
                p.Screen.PixelHeight = 1000;
                Miniature.Draw(d, p, placement, video, Own.Picture);
                d.Pop();
                return;
            }
            Rect room = video;
            room.Inflate(-s.Padding * unit, -s.Padding * unit);
            Rect window = s.Padding < 0.005 && !ratio.HasValue ? room : Miniature.Within(room, Own.Ratio);
            double corner = s.CornerRadius / 1080 * unit * Miniature.Exaggeration;
            Miniature.Shadow(d, s, window, corner);
            Miniature.Screen(d, window, corner, Own.Picture);
            if (placement.Kind == LayoutKind.Bubble) DrawBubble(d, video, unit);
            d.Pop();
        }

        /// <summary>A little larger than it is, like everything here.</summary>
        void DrawBubble(DrawingContext d, Rect video, double unit)
        {
            CameraStyle c = look.CameraStyle;
            double side = c.Size * unit * 1.25, gap = c.Margin * unit;
            Vec place = Arrangement.PlaceOf(c);
            Rect r = new Rect(video.Left + gap + place.X * Math.Max(0, video.Width - 2 * gap - side), video.Top + gap + place.Y * Math.Max(0, video.Height - 2 * gap - side), side, side);
            double corner = c.Shape == CameraShape.Circle ? side / 2 : c.Shape == CameraShape.RoundedRect ? c.Roundness * side : 0;
            Miniature.Border(d, c, r, corner, unit);
            Miniature.Camera(d, r, corner);
        }
    }

    sealed partial class BackgroundPage
    {
        /// <summary>The looks that come with Kadraj and those of the user. The last tile keeps the present one.</summary>
        Stack Styles()
        {
            UniformGrid grid = Tile.Table(3, true);
            Picker standard = new Picker(true) { HorizontalAlignment = HorizontalAlignment.Right };
            TextBlock note = Small(Text.Get("Kendi stilini değiştirmek ya da silmek için üstüne sağ tıkla."));
            List<SavedStyle> all = new List<SavedStyle>();
            List<Tile> tiles = new List<Tile>();
            List<string> names = new List<string>();
            bool isBuilding = false;
            Action mark = delegate
            {
                int chosen = all.FindIndex(s => s.Matches(Project));
                for (int i = 0; i < tiles.Count; i++) tiles[i].IsChosen = i == chosen;
            };
            Action build = delegate
            {
                isBuilding = true;
                all.Clear();
                all.AddRange(SavedStyles.Shared.All.Reverse().Concat(SavedStyle.BuiltIn));
                tiles.Clear();
                grid.Children.Clear();
                foreach (SavedStyle s in all)
                {
                    Tile t = TileOf(s);
                    tiles.Add(t);
                    grid.Children.Add(t);
                }
                grid.Children.Add(NewStyle());
                List<string> now = all.ConvertAll(s => s.Name);
                if (!now.SequenceEqual(names)) standard.ItemsSource = names = now;
                standard.SelectedIndex = all.FindIndex(SavedStyles.Shared.IsStandard);
                Ui.Show(note, SavedStyles.Shared.All.Any());
                isBuilding = false;
                mark();
            };
            build();
            OnUpdate(mark);
            standard.SelectionChanged += delegate
            {
                if (isBuilding || standard.SelectedIndex < 0) return;
                SavedStyle s = all[standard.SelectedIndex];
                Keep(() => SavedStyles.Shared.SetStandard(s));
                // It may not have been possible to keep that.
                if (!SavedStyles.Shared.IsStandard(s)) build();
            };
            Ui.Tip(standard, Text.Get("Yeni kayıtlar bu stille başlar"));
            // Other windows may change them. The list outlives this one, which must not hold on to it.
            Loaded += delegate
            {
                SavedStyles.Shared.Changed -= build;
                SavedStyles.Shared.Changed += build;
                build();
            };
            Unloaded += delegate { SavedStyles.Shared.Changed -= build; };
            return Section(Text.Get("Stiller"), grid, Ui.Row(8, Ui.Text(Text.Get("Yeni kayıtlarda"), 14, null, Theme.Text2), Ui.Stretch(standard)), note);
        }

        Tile TileOf(SavedStyle s)
        {
            string tip = s.Name + (SavedStyles.Shared.IsStandard(s) ? " · " + Text.Get("yeni kayıtlar böyle başlar") : "");
            Tile tile = new Tile(new StylePicture(s, own), tip, 9, () => Model.Apply(s), s.Name);
            tile.ContextMenu = MenuFor(s);
            return tile;
        }

        Tile NewStyle()
        {
            Border plus = new Border { Height = 48, CornerRadius = new CornerRadius(9), Child = Ui.Icon(Glyph.Add, 18) };
            Theme.Paint(plus, Border.BackgroundProperty, Theme.Fill);
            Tile tile = new Tile(plus, Text.Get("Stil Olarak Kaydet…"), 9, SaveStyle, Text.Get("Yeni Stil"));
            return Ui.Explain(tile, Text.Get("Videonun şimdiki görünümünü saklar: arka plan, kenarlar, gölge, kamera, imleç ve zoom ayarları"));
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
