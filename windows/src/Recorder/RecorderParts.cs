using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>Above the viewfinder: what it shows, and how large that is. Where there are several it opens the list of them.</summary>
    sealed class SourceButton : Button
    {
        /// <summary>The name, the size and the arrow. The size is left out when a name needs the room.</summary>
        sealed class Line : Panel
        {
            const double Gap = 9;
            public readonly TextBlock Title = Ui.Text("", 14, FontWeights.Bold), Size = Ui.Text("", 14, null, Theme.Text2), Arrow = Ui.Icon(Glyph.ChevronDown, 9);

            public Line()
            {
                foreach (UIElement e in new UIElement[] { Title, Size, Arrow }) Children.Add(e);
            }

            static double Take(UIElement e)
            {
                return e.DesiredSize.Width > 0 ? e.DesiredSize.Width + Gap : 0;
            }

            double RoomForTitle(double width, out bool hasSize)
            {
                double room = width - Take(Arrow);
                hasSize = Title.DesiredSize.Width + Take(Size) <= room;
                return Math.Max(0, hasSize ? room - Take(Size) : room);
            }

            protected override Size MeasureOverride(Size available)
            {
                foreach (UIElement e in Children) e.Measure(new Size(double.PositiveInfinity, available.Height));
                bool hasSize;
                double room = RoomForTitle(available.Width, out hasSize), title = Math.Min(Title.DesiredSize.Width, room);
                double width = title + Take(Arrow) + (hasSize ? Take(Size) : 0), height = Title.DesiredSize.Height;
                if (title < Title.DesiredSize.Width) Title.Measure(new Size(title, available.Height));
                return new Size(width, height);
            }

            protected override Size ArrangeOverride(Size final)
            {
                bool hasSize;
                double title = Math.Min(Title.DesiredSize.Width, RoomForTitle(final.Width + 0.01, out hasSize)), x = title + Gap;
                Title.Arrange(new Rect(0, 0, title, final.Height));
                Size.Opacity = hasSize ? 1 : 0;
                Size.Arrange(new Rect(hasSize ? x : 0, 0, hasSize ? Size.DesiredSize.Width : 0, final.Height));
                if (hasSize) x += Take(Size);
                Arrow.Arrange(new Rect(x, 0, Arrow.DesiredSize.Width, final.Height));
                return final;
            }
        }

        readonly Line line = new Line();

        public SourceButton()
        {
            Style = Theme.Style("PlainButton");
            Height = 40;
            Padding = new Thickness(12, 0, 12, 0);
            Look.SetRadius(this, new CornerRadius(12));
            Content = line;
        }

        /// <param name="size">"2560 × 1600", or null</param>
        /// <param name="opens">Whether there is something to choose from</param>
        public void Show(string title, string size, bool opens)
        {
            line.Title.Text = title;
            line.Size.Text = size ?? "";
            Ui.Show(line.Arrow, opens);
            IsHitTestVisible = Focusable = opens;
            ToolTip = title;
            AutomationProperties.SetName(this, title);
            Ui.Show(this, title.Length > 0);
            line.InvalidateMeasure();
        }
    }

    /// <summary>Leads to the library, and shows the newest recording in it.</summary>
    sealed class LibraryButton : Button
    {
        const double PictureWidth = 56, PictureHeight = 35;
        readonly FadingPicture picture = new FadingPicture(7);
        readonly TextBlock sign = Ui.Icon(Glyph.Library, 17);
        string loaded;
        DateTime drawn;

        public LibraryButton(Window window)
        {
            Style = Theme.Style("PlainButton");
            Height = 48;
            Padding = new Thickness(10, 0, 12, 0);
            Look.SetRadius(this, new CornerRadius(14));
            Grid frame = new Grid { Width = PictureWidth, Height = PictureHeight, VerticalAlignment = VerticalAlignment.Center };
            frame.Children.Add(Theme.Paint(new Border { CornerRadius = new CornerRadius(7) }, Border.BackgroundProperty, Theme.Fill));
            frame.Children.Add(sign);
            frame.Children.Add(picture);
            Border ring = new Border { CornerRadius = new CornerRadius(8.5), BorderThickness = new Thickness(1.5), Margin = new Thickness(-1.5) };
            frame.Children.Add(Theme.Paint(ring, Border.BorderBrushProperty, Theme.Line));
            Content = Ui.Row(11, frame, Ui.Text(Text.Get("Kütüphane"), 15, FontWeights.Bold));
            AutomationProperties.SetName(this, Text.Get("Kütüphane"));
            Ui.Explain(this, Text.Get("Bütün kayıtların burada. Resim, en son kaydındır."));
            Click += delegate { KadrajApp.OpenLibrary(); };
            Action changed = Refresh;
            ProjectStore.Shared.Changed += changed;
            window.Closed += delegate { ProjectStore.Shared.Changed -= changed; };
            Refresh();
        }

        async void Refresh()
        {
            List<Project> all = ProjectStore.Shared.Projects;
            string file = all.Count > 0 ? System.IO.Path.Combine(ProjectStore.Shared.FolderOf(all[0]), Project.ThumbnailFileName) : null;
            DateTime at = LibraryCard.TimeOf(file);
            if (file == loaded && at == drawn) return;
            loaded = file;
            drawn = at;
            BitmapSource b = file == null ? null : await Task.Run(delegate { return LibraryCard.Thumbnail(file, 168); });
            if (file != loaded) return;
            picture.Source = b;
            Ui.Show(sign, b == null);
        }
    }

    /// <summary>The round picture of the camera on its card, or of who stands in for it; when there is none, the sign of a camera.</summary>
    sealed class CameraFace : Grid
    {
        readonly CameraView view;
        readonly CharacterView character = new CharacterView();

        public CameraFace(CameraWatch camera)
        {
            view = new CameraView(camera.Picture);
            Children.Add(Theme.Paint(new Ellipse(), Shape.FillProperty, Theme.Fill));
            Children.Add(Ui.Icon(Glyph.Video, 21));
            Children.Add(view);
            Children.Add(character);
            IsHitTestVisible = false;
        }

        public bool IsShown { set { Ui.Show(view, value); } }

        /// <summary>Null: nobody stands in for the camera. This is a round picture, so everybody has a card here.</summary>
        public CharacterStyle Character { set { character.Character = Cast.OnCard(value); } }

        /// <summary>See CharacterView.Hear</summary>
        public void Hear(double loudest)
        {
            character.Hear(loudest);
        }
    }
}
