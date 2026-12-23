using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Live;
using Kadraj.Shield;

namespace Kadraj.Recorder
{
    /// <summary>Which programs a stream may show: those that are open now, and those that were allowed before. Each has a switch.</summary>
    sealed class ShieldList : ScrollViewer
    {
        public const double High = 46;
        readonly Stack rows = Ui.Column(0);
        /// <summary>How often the list was asked for: only the last answer counts.</summary>
        int turn;
        /// <summary>See Meet: for whom the list was made anew, when, and how often.</summary>
        string met;
        long metAt;
        int meetings;

        /// <summary>The user has allowed something (key, name), or taken it back.</summary>
        public event Action<string, string, bool> Changed;
        /// <summary>The open programs are known.</summary>
        public event Action Known;

        /// <param name="most">So many are seen without scrolling. Half of the next one tells that there are more.</param>
        public ShieldList(double most)
        {
            MaxHeight = High * most;
            Focusable = false;
            Content = Ui.Margin(rows, 0, 0, 10, 0);
        }

        public List<Programs.Shown> All { get; private set; }
        /// <summary>Those that the lines were made for.</summary>
        List<Programs.Shown> filled;
        /// <summary>Whether a program (Programs.KeyOf) may be seen. While it streams, a game has been let in that no setting knows.</summary>
        public Func<string, bool> Shows = key => Settings.Shared.ShieldPrograms.Exists(p => p.Key == key);

        /// <summary>The user is at a program that was perhaps not open yet when the list was made: it gets a line, too.</summary>
        /// <param name="key">Programs.KeyOf; null: nobody</param>
        public void Meet(string key)
        {
            if (key == null || All == null || All.Exists(p => p.Key == key && p.IsOpen)) return;
            // Windows may name it a moment later, or never.
            long now = Capture.RecordingClock.Now;
            if (key == met && (meetings >= 3 || now - metAt < 2 * Capture.RecordingClock.Second)) return;
            meetings = key == met ? meetings + 1 : 1;
            met = key;
            metAt = now;
            Load(true);
        }

        /// <summary>Asks Windows which programs are open.</summary>
        /// <param name="isInUse">What is there stays in its order, and what is new comes first.</param>
        public async void Load(bool isInUse = false)
        {
            int own = ++turn;
            List<Programs.Shown> open = await Task.Run(Programs.Open);
            if (own != turn) return;
            foreach (Settings.ShownProgram p in Settings.Shared.ShieldPrograms)
                if (!open.Exists(o => o.Key == p.Key)) open.Insert(Math.Max(0, open.FindIndex(o => o.Key == Programs.TheDesktop)), new Programs.Shown { Key = p.Key, Name = p.Name });
            // What the viewers see comes first. It stays where it is while the user goes through the list.
            List<Programs.Shown> before = All;
            if (isInUse && before != null) All = open.OrderBy(p => before.FindIndex(b => b.Key == p.Key)).ToList();
            else All = open.OrderBy(p => p.IsOpen && Shows(p.Key) ? 0 : p.Key == Programs.TheDesktop || p.Key == Programs.TheTaskbar ? 3 : p.IsOpen ? 1 : 2).ToList();
            Fill();
            if (Known != null) Known();
        }

        /// <summary>The switches as things stand.</summary>
        public void Fill()
        {
            if (All == null) return;
            if (filled != All)
            {
                filled = All;
                rows.Children.Clear();
                foreach (Programs.Shown p in All) rows.Children.Add(Row(p, Shows(p.Key)));
                return;
            }
            // The same lines: only what has changed moves.
            for (int i = 0; i < All.Count; i++) ((ToggleButton)rows.Children[i]).IsChecked = Shows(All[i].Key);
        }

        ToggleButton Row(Programs.Shown p, bool isShown)
        {
            return Line(p.Name, p.IsOpen ? null : Text.Get("Şu an açık değil"), Sign(p, 24), isShown, delegate(bool on) { if (Changed != null) Changed(p.Key, p.Name, on); });
        }

        /// <summary>A line with a switch, as in all of these lists.</summary>
        /// <param name="more">Below the name; null: nothing</param>
        public static ToggleButton Line(string title, string more, FrameworkElement sign, bool isOn, Action<bool> changed)
        {
            ToggleButton b = Ui.Switch(title, isOn, changed);
            TextBlock name = Ui.Text(title, 14.5, FontWeights.Bold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            UIElement what = name;
            if (more != null) what = Ui.Column(0, name, Ui.Text(more, 12.5, null, Theme.Text2));
            b.Content = Ui.Row(11, sign, Ui.Stretch(Ui.Middle((FrameworkElement)what)));
            b.Height = High;
            b.FocusVisualStyle = Theme.Style("LineSwitchFocus");
            return b;
        }

        /// <summary>The sign of a program, or one of ours for what has none.</summary>
        public static FrameworkElement Sign(Programs.Shown p, double side)
        {
            Grid g = new Grid { Width = side, Height = side, VerticalAlignment = VerticalAlignment.Center };
            if (p.Sign != null)
            {
                Image picture = new Image { Source = p.Sign, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                g.Children.Add(picture);
            }
            else g.Children.Add(Ui.Icon(p.Key == Programs.TheDesktop ? Glyph.Display : p.Key == Programs.TheTaskbar ? Glyph.Layout : Glyph.Window, side * 0.75, Theme.Text2));
            return g;
        }
    }

    /// <summary>
    /// Whether to ask the user about a program that they use while the viewers cannot see it. Once for each program and stream,
    /// and not about what only passes.
    /// </summary>
    sealed class ShieldQuestion
    {
        const long Patience = Capture.RecordingClock.Second;
        readonly HashSet<string> answered = new HashSet<string>();
        string front;
        long since;

        /// <returns>The program (Programs.KeyOf); null: there is nothing to ask</returns>
        public string About(ShieldStatus status, long now)
        {
            string key = status == null ? null : status.Front;
            if (key != front)
            {
                front = key;
                since = now;
            }
            return key != null && now - since >= Patience && !answered.Contains(key) ? key : null;
        }

        public void Answer(string key)
        {
            answered.Add(key);
        }
    }
}
