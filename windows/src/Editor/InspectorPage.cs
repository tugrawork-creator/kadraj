using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>A small picture, colour or sign that can be chosen; the chosen one has a ring.</summary>
    sealed class Tile : Button
    {
        readonly Border ring;

        public Tile(UIElement content, string name, double radius, Action action)
        {
            Style = Theme.Style("PlainButton");
            Look.SetRadius(this, new CornerRadius(radius + 3));
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            ring = new Border
            {
                BorderBrush = Theme.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(radius + 3), Visibility = Visibility.Hidden, IsHitTestVisible = false
            };
            Grid all = new Grid();
            all.Children.Add(new Border { Padding = new Thickness(3), Child = content });
            all.Children.Add(ring);
            Content = all;
            Ui.Tip(this, name);
            Click += delegate { action(); };
        }

        public bool IsChosen
        {
            get { return ring.Visibility == Visibility.Visible; }
            set
            {
                ring.Visibility = value ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetItemStatus(this, value ? Text.Get("Seçili") : "");
            }
        }
    }

    /// <summary>
    /// One tab of the inspector, and the rows that all of them are made of. Every control shows what the project says
    /// after each change and writes through the model; dragging a slider is one step of undo, however long it takes.
    /// </summary>
    abstract class InspectorPage : ScrollViewer
    {
        protected readonly EditorModel Model;
        readonly List<Action> updates = new List<Action>();
        readonly Stack cards = new Stack(true, 10) { Margin = new Thickness(12, 12, 12, 16) };
        bool isStale = true;

        protected InspectorPage(EditorModel model)
        {
            Model = model;
            Style = (Style)Theme.Styles[typeof(ScrollViewer)];      // a class of its own does not get it by itself
            Focusable = false;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Content = cards;
            model.Changed += Expire;
            model.StateChanged += Expire;
            IsVisibleChanged += delegate { if (IsVisible) Refresh(); };
        }

        /// <summary>Something that this page shows is another one.</summary>
        protected void Expire()
        {
            isStale = true;
            if (IsVisible) Refresh();
        }

        /// <summary>Pages that nobody sees wait until somebody does.</summary>
        void Refresh()
        {
            if (!isStale) return;
            isStale = false;
            foreach (Action a in updates) a();
        }

        protected Project Project { get { return Model.Project; } }

        protected void OnUpdate(Action action)
        {
            updates.Add(action);
        }

        protected void Add(params UIElement[] elements)
        {
            foreach (UIElement e in elements) cards.Children.Add(e);
        }

        // ------------------------------------------------------------------ Surfaces and words

        internal static Border Card(string title, string glyph, params UIElement[] rows)
        {
            return Card(Ui.Text(title, 12, FontWeights.SemiBold, Theme.Text2), glyph, rows);
        }

        /// <summary>A card whose title depends on something.</summary>
        protected Border Card(Func<string> title, string glyph, params UIElement[] rows)
        {
            TextBlock name = Ui.Text("", 12, FontWeights.SemiBold, Theme.Text2);
            OnUpdate(delegate { name.Text = title(); });
            return Card(name, glyph, rows);
        }

        static Border Card(TextBlock title, string glyph, UIElement[] rows)
        {
            Stack all = Ui.Column(12, Ui.Row(7, Ui.Icon(glyph, 12.5, Theme.Text2), title));
            foreach (UIElement e in rows) if (e != null) all.Children.Add(e);
            return new Border
            {
                Background = Theme.Brush(0x0DFFFFFF), BorderBrush = Theme.Brush(0x12FFFFFF), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 11, 12, 13), Child = all
            };
        }

        internal static TextBlock Small(string text)
        {
            return Ui.Note(text, 11.5);
        }

        /// <summary>A remark with a sign, on a surface of its own.</summary>
        internal static Border Hint(string text, string glyph, bool isWarning = false)
        {
            TextBlock icon = Ui.Icon(glyph, 14, isWarning ? Theme.Orange : Theme.Text2);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(0, 2, 0, 0);
            return new Border
            {
                Background = Theme.Brush(isWarning ? 0x1FFFA94D : 0x0DFFFFFFu), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 11),
                Child = Ui.Row(9, icon, Ui.Stretch(Ui.Note(text, 12)))
            };
        }

        internal static TextBlock Caption(string text)
        {
            return Ui.Text(text, 12.5);
        }

        internal static Rectangle Divider()
        {
            return new Rectangle { Height = 1, Fill = Theme.Brush(0x14FFFFFF) };
        }

        /// <summary>A name and what it is right now.</summary>
        protected UIElement Info(string title, Func<string> value)
        {
            TextBlock v = Ui.Text("", 12.5);
            OnUpdate(delegate { v.Text = value(); });
            return Ui.Row(8, Ui.Text(title, 12.5, null, Theme.Text2), Ui.Spacer(), v);
        }

        internal static Button Wide(string title, string glyph, Action action, bool isDangerous = false)
        {
            Button b = Ui.Button(title, action, "Button", glyph);
            b.FontWeight = FontWeights.Normal;
            b.FontSize = 12.5;
            Look.SetRadius(b, new CornerRadius(8));
            if (isDangerous) b.Foreground = Theme.Brush(0xFFFF8086);
            return b;
        }

        // ------------------------------------------------------------------ Controls

        protected void Change(string action, Action<Project> change, bool together = true)
        {
            Model.Update(action, change, together);
        }

        protected Stack Slider(string title, double low, double high, double step, Func<double, string> format, Func<double> get, Action<double> set,
            double? standard = null, string lowName = null, string highName = null, bool waitsForRelease = false)
        {
            TextBlock value = Ui.Text("", 12.5, null, Theme.Text2);
            ValueSlider slider = new ValueSlider(low, high, step) { Standard = standard, WaitsForRelease = waitsForRelease };
            AutomationProperties.SetName(slider, title);
            slider.DragBegan += Model.BeginDrag;
            slider.DragEnded += Model.EndDrag;
            slider.Changed += delegate(double v)
            {
                set(v);
                // What was asked for is not always what there is, and the project may be the same as before.
                slider.Value = get();
            };
            slider.Moved += delegate { value.Text = format(slider.Value); };
            OnUpdate(delegate
            {
                slider.Value = get();
                value.Text = format(slider.Value);
            });
            Stack all = Ui.Column(1, Ui.Row(8, Caption(title), Ui.Spacer(), value), Ui.Margin(slider, -5, 0, -5, 0));
            if (lowName != null) all.Children.Add(Ui.Row(0, Ui.Text(lowName, 11, null, Theme.Text3), Ui.Spacer(), Ui.Text(highName, 11, null, Theme.Text3)));
            return all;
        }

        protected Stack Slider(string title, string action, double low, double high, double step, Func<double, string> format, Func<Project, double> get, Action<Project, double> set,
            double? standard = null, string lowName = null, string highName = null)
        {
            return Slider(title, low, high, step, format, () => get(Project), v => Change(action, p => set(p, v)), standard, lowName, highName);
        }

        protected UIElement Switch(string title, string action, Func<Project, bool> get, Action<Project, bool> set, string note = null)
        {
            ToggleButton b = Ui.Switch(title, false, on => Change(action, p => set(p, on), false));
            b.FontSize = 12.5;
            OnUpdate(delegate { b.IsChecked = get(Project); });
            return note == null ? (UIElement)b : Ui.Column(3, b, Small(note));
        }

        protected Segments Choice(string action, string[] names, Func<Project, int> get, Action<Project, int> set)
        {
            Segments s = new Segments(names, -1);
            AutomationProperties.SetName(s, action);
            s.Changed += i => Change(action, p => set(p, i), false);
            OnUpdate(delegate { s.Selected = get(Project); });
            return s;
        }

        protected UIElement Colour(string title, string action, bool hasOpacity, Func<Project, Rgba> get, Action<Project, Rgba> set)
        {
            ColorWell well = new ColorWell(title, hasOpacity);
            well.DragBegan += Model.BeginDrag;
            well.DragEnded += Model.EndDrag;
            well.Changed += c => Change(action, p => set(p, c));
            OnUpdate(delegate { well.Color = get(Project); });
            return Ui.Row(8, Caption(title), Ui.Spacer(), well);
        }

        /// <summary>Shows something only while it makes sense.</summary>
        protected T ShownWhile<T>(Func<bool> condition, T element) where T : UIElement
        {
            OnUpdate(delegate { Ui.Show(element, condition()); });
            return element;
        }

        protected T UsableWhile<T>(Func<bool> condition, T element) where T : UIElement
        {
            OnUpdate(delegate
            {
                element.IsEnabled = condition();
                // Buttons, sliders and switches fade by themselves; whole groups do not.
                if (!(element is Control)) element.Opacity = element.IsEnabled ? 1 : 0.55;
            });
            return element;
        }

        protected static string Percent(double v)
        {
            return Text.Percent(v);
        }

        protected static string Whole(double v)
        {
            return Maths.Round(v).ToString("0", Text.Culture);
        }

        protected static string TwoDigits(double seconds)
        {
            return Format.Seconds(seconds, 2);
        }

        protected static string OneDigit(double seconds)
        {
            return Format.Seconds(seconds, 1);
        }
    }
}
