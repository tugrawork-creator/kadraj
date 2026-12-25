using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Kadraj.App;
using Kadraj.Design;

namespace Kadraj.Editor
{
    enum InspectorTab { Assistant, Background, Camera, Cursor, Zoom, Mask, Clip, Sound, Text }

    /// <summary>
    /// The panel on the right: everything that can be set. The names of its pages stand at the side, all of them in sight.
    /// What is selected in the timeline brings its page along.
    /// </summary>
    sealed class Inspector : Grid
    {
        const double ButtonHeight = 66, Between = 6;
        static readonly string[] Signs = { Glyph.Wand, Glyph.Picture, Glyph.Video, Glyph.Mouse, Glyph.ZoomIn, Glyph.Hide, Glyph.Film, Glyph.Speaker, Glyph.Letters };

        readonly EditorModel model;
        readonly RadioButton[] buttons = new RadioButton[Signs.Length];
        readonly FrameworkElement[] pages;
        Part? followed;

        public Inspector(EditorModel model, Thumbnails thumbnails)
        {
            this.model = model;
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            string[] names = { Text.Get("Yapay Zekâ"), Text.Get("Arka Plan"), Text.Get("Kamera"), Text.Get("İmleç"), Text.Get("Zoom"), Text.Get("Maske"), Text.Get("Klip"), Text.Get("Ses"), Text.Get("Yazı") };
            // What a camera has seen has no second picture, and neither that nor a film nor a game have a pointer: the pages
            // would have nothing to set.
            bool[] isLeftOut = new bool[names.Length];
            isLeftOut[(int)InspectorTab.Camera] = model.Project.Screen.IsCamera;
            isLeftOut[(int)InspectorTab.Cursor] = !model.Project.Screen.HasPointer;
            UniformGrid rail = Ui.OneStop(new UniformGrid { Columns = 1, Margin = new Thickness(6, 3, 6, 3) });
            for (int i = 0; i < names.Length; i++)
            {
                InspectorTab tab = (InspectorTab)i;
                TextBlock sign = Ui.Icon(Signs[i], 20), name = new TextBlock { Text = names[i], HorizontalAlignment = HorizontalAlignment.Center };
                sign.ClearValue(TextBlock.ForegroundProperty);
                RadioButton b = buttons[i] = new RadioButton { Style = Theme.Style("Tab"), Content = Ui.Column(5, sign, name), GroupName = "tabs", Margin = new Thickness(0, Between / 2, 0, Between / 2) };
                AutomationProperties.SetName(b, names[i]);
                KeyboardNavigation.SetAcceptsReturn(b, true);
                b.Checked += delegate { Show(tab); };
                Ui.Show(b, !isLeftOut[i]);
                rail.Children.Add(b);
            }
            // In a low window the buttons move together; a high one leaves room below them.
            Grid side = new Grid();
            double all = rail.Margin.Top + rail.Margin.Bottom + Array.FindAll(isLeftOut, isOut => !isOut).Length * (ButtonHeight + Between);
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1000, GridUnitType.Star), MaxHeight = all });
            side.RowDefinitions.Add(new RowDefinition());
            side.Children.Add(rail);
            Border edge = Theme.Paint(new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left }, Border.BackgroundProperty, Theme.Line);
            SetRowSpan(edge, 2);
            side.Children.Add(edge);
            SetColumn(side, 1);
            Children.Add(side);

            TextPage = new TextPage(model, thumbnails, delegate
            {
                Tab = InspectorTab.Assistant;
                Assistant.Connect();
            });
            Glimpse own = new Glimpse(model, thumbnails);
            Assistant = new AssistantPage(model, thumbnails, tab => Tab = tab, delegate(int section)
            {
                Tab = InspectorTab.Text;
                TextPage.Section = section;
            });
            pages = new FrameworkElement[]
            {
                Assistant, new BackgroundPage(model, own), new CameraPage(model, own), new CursorPage(model), new ZoomPage(model, thumbnails), new MaskPage(model, own), new ClipPage(model), new SoundPage(model), TextPage
            };
            foreach (FrameworkElement p in pages)
            {
                p.Visibility = Visibility.Collapsed;
                Children.Add(p);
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
        public AssistantPage Assistant { get; private set; }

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
