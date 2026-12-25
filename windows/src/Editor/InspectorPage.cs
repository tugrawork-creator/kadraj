using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>One page of the panel in the editor: its controls show what the project says, and write through the model.</summary>
    abstract class InspectorPage : PanelPage
    {
        protected readonly EditorModel Model;

        protected InspectorPage(EditorModel model)
        {
            Model = model;
            model.Changed += Expire;
            model.StateChanged += Expire;
        }

        protected Project Project { get { return Model.Project; } }

        protected override void BeginDrag()
        {
            Model.BeginDrag();
        }

        protected override void EndDrag()
        {
            Model.EndDrag();
        }

        protected void Change(string action, Action<Project> change, bool together = true)
        {
            Model.Update(action, change, together);
        }

        /// <summary>Opens a page in the browser of the user.</summary>
        protected void Browse(string address)
        {
            try
            {
                Outside.Open(address);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(Window.GetWindow(this), Text.Get("Tarayıcı açılamadı"), e.Message + "\n\n" + address);
            }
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
            return Ui.Row(8, Caption(title), Ui.Spacer(), Well(title, hasOpacity, () => get(Project), c => Change(action, p => set(p, c))));
        }
    }
}
