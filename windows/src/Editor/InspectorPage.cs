using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>
    /// One page of the panel, and the rows that all of them are made of. Every control shows what the project says
    /// after each change and writes through the model; dragging a slider is one step of undo, however long it takes.
    /// </summary>
    abstract class InspectorPage : ScrollViewer
    {
        protected readonly EditorModel Model;
        readonly List<Action> updates = new List<Action>();
        readonly Sections sections = new Sections { Margin = new Thickness(16, 16, 15, 24) };
        bool isStale = true;

        protected InspectorPage(EditorModel model)
        {
            Model = model;
            Style = (Style)Theme.Styles[typeof(ScrollViewer)];      // a class of its own does not get it by itself
            Focusable = false;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Content = sections;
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
            foreach (UIElement e in elements) sections.Children.Add(e);
        }

        // ------------------------------------------------------------------ Surfaces and words

        /// <summary>What belongs together, below its name.</summary>
        internal static Stack Section(string title, params UIElement[] rows)
        {
            return Section(Heading(title), rows);
        }

        /// <summary>A section whose name depends on something.</summary>
        protected Stack Section(Func<string> title, params UIElement[] rows)
        {
            TextBlock name = Heading("");
            OnUpdate(delegate { name.Text = title(); });
            return Section(name, rows);
        }

        /// <summary>A section about what is selected in the timeline: beside its name a plate in the colour that it has there.</summary>
        /// <param name="color">Null: it is a picture there and has no colour</param>
        /// <param name="word">Which one it is, in the words of its bar. Null: nothing is selected, and there is no plate</param>
        protected Stack Section(Func<string> title, Brush color, Func<string> word, params UIElement[] rows)
        {
            TextBlock name = Heading(""), says = Ui.Text("", 13, FontWeights.Bold, color == null ? Theme.Text : Theme.Ink);
            Border plate = Ui.Middle(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 2, 9, 3), Child = says });
            Theme.Paint(plate, Border.BackgroundProperty, color ?? Theme.FillStrong);
            OnUpdate(delegate
            {
                name.Text = title();
                string now = word();
                says.Text = now ?? "";
                Ui.Show(plate, now != null);
            });
            return Section(Ui.Row(10, name, plate), rows);
        }

        internal static TextBlock Heading(string title)
        {
            return Ui.Text(title, 17, FontWeights.ExtraBold);
        }

        static Stack Section(UIElement title, UIElement[] rows)
        {
            Stack all = Ui.Column(14, title);
            foreach (UIElement e in rows) if (e != null) all.Children.Add(e);
            return all;
        }

        internal static TextBlock Small(string text)
        {
            return Ui.Note(text, 13);
        }

        /// <summary>What one can do here: the first sentence of a page on which nothing is selected.</summary>
        internal static TextBlock Lead(string text)
        {
            return Theme.Paint(Ui.Note(text, 14), TextBlock.ForegroundProperty, Theme.Text);
        }

        /// <summary>A sentence that depends on something.</summary>
        protected TextBlock Lead(Func<string> text)
        {
            TextBlock t = Lead("");
            OnUpdate(delegate { t.Text = text(); });
            return t;
        }

        /// <summary>A remark with a sign, on a surface of its own.</summary>
        internal static Border Hint(string text, string glyph, bool isWarning = false)
        {
            TextBlock icon = Ui.Icon(glyph, 18, isWarning ? Theme.Warning : Theme.Text);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(0, 1, 0, 0);
            Border b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 13, 14, 14), Child = Ui.Row(12, icon, Ui.Stretch(Ui.Note(text, 13.5))) };
            return Theme.Paint(b, Border.BackgroundProperty, Theme.Fill);
        }

        /// <summary>The same for words that change, with something beside them, and with something below for what can be done about it.</summary>
        internal static Border Hint(TextBlock text, TextBlock sign, UIElement beside, UIElement below)
        {
            sign.FontSize = 18;
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(0, 1, 0, 0);
            text.FontSize = 13.5;
            text.LineHeight = 19;
            Theme.Paint(text, TextBlock.ForegroundProperty, Theme.Text);
            Stack all = Ui.Column(13, Ui.Row(12, sign, Ui.Stretch(text), beside), below);
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 13, 14, 14), Child = all }, Border.BackgroundProperty, Theme.Fill);
        }

        internal static TextBlock Caption(string text)
        {
            return Ui.Text(text, 14, FontWeights.Bold);
        }

        internal static Rectangle Divider()
        {
            return Theme.Paint(new Rectangle { Height = 1 }, Shape.FillProperty, Theme.Line);
        }

        /// <summary>A name and what it is right now.</summary>
        protected UIElement Info(string title, Func<string> value)
        {
            TextBlock v = Value("");
            OnUpdate(delegate { v.Text = value(); });
            return Info(title, v);
        }

        internal static UIElement Info(string title, TextBlock value)
        {
            return Ui.Row(8, Ui.Text(title, 14, null, Theme.Text2), Ui.Spacer(), value);
        }

        /// <summary>From when to when something is seen in the video, and how long that is.</summary>
        /// <param name="start">In the recording</param>
        protected UIElement Times(Func<double> start, Func<double> end)
        {
            TextBlock span = Theme.Paint(Value(""), TextBlock.ForegroundProperty, Theme.Text2), length = Value("");
            OnUpdate(delegate
            {
                double from = Model.Map.NearestOutputTime(start()), to = Model.Map.NearestOutputTime(end());
                span.Text = Format.Timecode(from) + " – " + Format.Timecode(to);
                length.Text = Format.Length(to - from);
            });
            return Ui.Row(8, span, Ui.Spacer(), length);
        }

        internal static TextBlock Value(string text)
        {
            TextBlock t = Ui.Text(text, 14);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            return t;
        }

        internal static Button Wide(string title, string glyph, Action action, bool isDangerous = false)
        {
            Button b = Ui.Button(title, action, "Button", glyph);
            b.Height = 38;
            Look.SetRadius(b, new CornerRadius(12));
            if (isDangerous) Theme.Paint(b, ForegroundProperty, Theme.Danger);
            return b;
        }

        /// <summary>The button that adds something to the timeline: its sign has the colour that the new one will have there.</summary>
        internal static Button Adds(string title, string glyph, Brush color, Action action)
        {
            Button b = Wide(title, glyph, action);
            TextBlock sign = (TextBlock)((Stack)b.Content).Children[0];
            sign.FontSize = 16;
            sign.Foreground = color;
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
            TextBlock value = Theme.Paint(Value(""), TextBlock.ForegroundProperty, Theme.Text2);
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
            // The line of the slider is as long as the row above it; its knob reaches beyond.
            Stack all = Ui.Column(2, Ui.Row(8, Caption(title), Ui.Spacer(), value), Ui.Margin(slider, -ValueSlider.Reach, 0, -ValueSlider.Reach, 0));
            if (lowName != null) all.Children.Add(Ui.Row(0, Ui.Text(lowName, 12.5, null, Theme.Text2), Ui.Spacer(), Ui.Text(highName, 12.5, null, Theme.Text2)));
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
            ((TextBlock)b.Content).FontWeight = FontWeights.Bold;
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
            return Ui.Row(8, Caption(title), Ui.Spacer(), Well(title, action, hasOpacity, get, set));
        }

        /// <summary>Only the well of a colour, for places where its name stands elsewhere.</summary>
        protected ColorWell Well(string title, string action, bool hasOpacity, Func<Project, Rgba> get, Action<Project, Rgba> set)
        {
            ColorWell well = new ColorWell(title, hasOpacity);
            well.DragBegan += Model.BeginDrag;
            well.DragEnded += Model.EndDrag;
            well.Changed += c => Change(action, p => set(p, c));
            OnUpdate(delegate { well.Color = get(Project); });
            return well;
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
