using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Editor
{
    enum InspectorTab { Background, Camera, Cursor, Zoom, Mask, Clip, Sound, Text }

    /// <summary>The panel on the right: everything that can be set. What is selected in the timeline brings its tab along.</summary>
    sealed class Inspector : Grid
    {
        static readonly string[] Signs = { Glyph.Picture, Glyph.Video, Glyph.Mouse, Glyph.ZoomIn, Glyph.Hide, Glyph.Film, Glyph.Speaker, Glyph.Letters };

        readonly EditorModel model;
        readonly RadioButton[] buttons = new RadioButton[Signs.Length];
        readonly FrameworkElement[] pages;
        Part? followed;

        public Inspector(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            // The tabs share the width by the length of their names.
            string[] names = { Text.Get("Arka Plan"), Text.Get("Kamera"), Text.Get("İmleç"), Text.Get("Zoom"), Text.Get("Maske"), Text.Get("Klip"), Text.Get("Ses"), Text.Get("Yazı") };
            Grid bar = new Grid { Margin = new Thickness(7, 7, 7, 6) };
            for (int i = 0; i < names.Length; i++)
            {
                InspectorTab tab = (InspectorTab)i;
                TextBlock sign = Ui.Icon(Signs[i], 15), name = new TextBlock { Text = names[i], FontFamily = Theme.Font, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center };
                sign.ClearValue(TextBlock.ForegroundProperty);
                RadioButton b = buttons[i] = new RadioButton { Style = Theme.Style("Tab"), Content = Ui.Column(4, sign, name), GroupName = "tabs" };
                AutomationProperties.SetName(b, names[i]);
                name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(name.DesiredSize.Width + 13, GridUnitType.Star) });
                b.Checked += delegate { Show(tab); };
                SetColumn(b, i);
                bar.Children.Add(b);
            }
            Children.Add(bar);
            Border line = new Border { Height = 1, Background = Theme.Brush(0x17FFFFFF), VerticalAlignment = VerticalAlignment.Bottom };
            Children.Add(line);

            TextPage = new TextPage(model);
            pages = new FrameworkElement[]
            {
                new BackgroundPage(model), new CameraPage(model), new CursorPage(model), new ZoomPage(model, thumbnails), new MaskPage(model), new ClipPage(model), new SoundPage(model), TextPage
            };
            foreach (FrameworkElement p in pages)
            {
                p.Visibility = Visibility.Collapsed;
                SetRow(p, 1);
                Children.Add(p);
            }
            // What a camera has seen and a film have no second picture, and neither those nor a game have a pointer: the pages
            // would have nothing to set.
            bool[] isLeftOut = new bool[buttons.Length];
            isLeftOut[(int)InspectorTab.Camera] = model.Project.Screen.IsAlone;
            isLeftOut[(int)InspectorTab.Cursor] = !model.Project.Screen.HasPointer;
            for (int n = 0; n < isLeftOut.Length; n++)
            {
                if (!isLeftOut[n]) continue;
                Ui.Show(buttons[n], false);
                bar.ColumnDefinitions[n].Width = new GridLength(0);
            }
            Tab = InspectorTab.Background;
            model.StateChanged += Follow;
        }

        public InspectorTab Tab
        {
            get { return (InspectorTab)Array.FindIndex(buttons, b => b.IsChecked == true); }
            set { buttons[(int)value].IsChecked = true; }
        }

        public FrameworkElement Page { get { return pages[(int)Tab]; } }
        public TextPage TextPage { get; private set; }

        void Show(InspectorTab tab)
        {
            for (int i = 0; i < pages.Length; i++) Ui.Show(pages[i], i == (int)tab);
        }

        void Follow()
        {
            Part? now = model.Selection;
            bool isSame = now.HasValue == followed.HasValue && (!now.HasValue || now.Value.Is(followed.Value.Kind, followed.Value.Id));
            followed = now;
            if (isSame || !now.HasValue) return;
            switch (now.Value.Kind)
            {
                case PartKind.Clip: Tab = InspectorTab.Clip; break;
                case PartKind.Zoom: Tab = InspectorTab.Zoom; break;
                case PartKind.Mask: Tab = InspectorTab.Mask; break;
                default: Tab = InspectorTab.Camera; break;
            }
        }
    }
}
