using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>
    /// Which camera it is, or who is seen in its place: a name and a small arrow. A click opens the cameras and, below them,
    /// everybody who can stand in. Those one can try on: they stay open until somebody clicks elsewhere, and the viewfinder
    /// shows each of them at once.
    /// </summary>
    sealed class CameraPicker : Button
    {
        /// <summary>Three pictures beside each other and what is between them; how high one is, and a round one of the colours</summary>
        const double Wide = 340, High = 64, Side = 38;
        /// <summary>Below the pictures there are the colours of the chosen one and its card, or what this is about. Nothing moves when they change.</summary>
        const double Under = 90;
        /// <summary>So many cameras are seen without scrolling.</summary>
        const int Most = 5;

        readonly string title;
        readonly TextBlock chosen = Ui.Text("", 14), arrow = Ui.Icon("\uE70D", 9), look = Ui.Text("", 13, null, Theme.Text2);
        readonly Stack rows = Ui.Column(0), people;
        readonly FrameworkElement line, about, chosenOne;
        readonly CharacterTiles tiles = new CharacterTiles(3, High, Side);
        readonly Popup popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, HorizontalOffset = -18, VerticalOffset = -6, PopupAnimation = PopupAnimation.Fade };
        readonly Grid board = new Grid { UseLayoutRounding = true, Focusable = true, FocusVisualStyle = null };
        List<CaptureDevice> cameras = new List<CaptureDevice>();
        bool canChoose, isFilling;

        /// <summary>The user has chosen another camera.</summary>
        public event Action<string> Picked;
        /// <summary>The user has chosen somebody who stands in for it.</summary>
        public event Action<CharacterStyle> CharacterPicked;

        /// <param name="title">What is chosen here, for those who listen to the screen</param>
        public CameraPicker(string title)
        {
            this.title = title;
            Style = Theme.Style("InlineButton");
            arrow.Margin = new Thickness(7, 2, 0, 0);
            foreach (TextBlock t in new[] { chosen, arrow }) t.ClearValue(TextBlock.ForegroundProperty);
            DockPanel closed = new DockPanel();
            DockPanel.SetDock(arrow, Dock.Right);
            closed.Children.Add(arrow);
            closed.Children.Add(chosen);
            Content = closed;
            Click += delegate { Open(); };

            tiles.Picked += delegate(CharacterStyle who) { if (CharacterPicked != null) CharacterPicked(who); };
            line = Ui.Margin(PanelPage.Divider(), 10, 6, 10, 6);
            about = PanelPage.Small(Text.Get("Kameran kapalı kalır; ağzı senin sesinle oynar."));
            Ui.Explain(tiles.Card, Text.Get("Kartı yokken kaydın önünde durur"));
            chosenOne = Ui.Column(2, Ui.Row(12, PanelPage.Caption(Text.Get("Renk")), tiles.Colours, look), tiles.Card);
            Grid under = new Grid { Height = Under };
            under.Children.Add(Ui.Middle(about));
            under.Children.Add(Ui.Middle(chosenOne));
            people = Ui.Column(0, Ui.Margin(PanelPage.Caption(Text.Get("Kameranın yerine")), 0, 6, 0, 0), Ui.Margin(new Border { Child = tiles.All }, 0, 4, 0, 0), under);
            people.Width = Wide;
            people.Margin = new Thickness(10, 0, 10, 2);
            ScrollViewer list = new ScrollViewer { Content = rows, MaxHeight = Most * 38 + 19 };
            Fill(Ui.Column(0, list, line, people));
        }

        void Fill(UIElement content)
        {
            // The shadow belongs to a plate of its own: it is not drawn anew with every picture of a character that moves.
            Border plate = new Border { Margin = new Thickness(12, 2, 14, 18), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
            Theme.Paint(plate, Border.BackgroundProperty, Theme.Menu);
            Theme.Paint(plate, Border.BorderBrushProperty, Theme.Line);
            plate.SetResourceReference(EffectProperty, "Shadow");
            board.Children.Add(plate);
            board.Children.Add(new Border { Margin = plate.Margin, Padding = new Thickness(7), MinWidth = 240, Child = content });
            TextElement.SetFontFamily(board, Theme.Font);
            TextOptions.SetTextFormattingMode(board, TextFormattingMode.Ideal);
            KeyboardNavigation.SetTabNavigation(board, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(board, KeyboardNavigationMode.Contained);
            popup.PlacementTarget = this;
            popup.Child = board;
            popup.Opened += delegate
            {
                IsHitTestVisible = false;       // the click that closes it must not open it again
                // Whoever came with the keys goes on from what is chosen. Nobody else sees a ring.
                UIElement first = InputManager.Current.MostRecentInputDevice is KeyboardDevice ? First() : null;
                (first ?? board).Focus();
            };
            popup.Closed += delegate { Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { IsHitTestVisible = canChoose; })); };
            // A recording begins, or the window goes: nothing may stay over the desktop.
            IsVisibleChanged += delegate { if (!IsVisible) Close(); };
            board.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                Close();
                Focus();
            };
        }

        /// <summary>What a click opens</summary>
        public FrameworkElement Board { get { return board; } }

        public bool IsOpen { get { return popup.IsOpen; } }

        public void Open()
        {
            if (popup.IsOpen || !canChoose) return;
            // A pop-up is in no window: without this it would have the colours of the system.
            Window window = Window.GetWindow(this);
            if (window != null && window.Resources.MergedDictionaries.Count > 0)
            {
                board.Resources.MergedDictionaries.Clear();
                board.Resources.MergedDictionaries.Add(window.Resources.MergedDictionaries[0]);
            }
            popup.IsOpen = true;
        }

        public void Close()
        {
            popup.IsOpen = false;
        }

        UIElement First()
        {
            return rows.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)
                ?? tiles.All.Children.OfType<Tile>().FirstOrDefault(t => t.IsChosen)
                ?? rows.Children.OfType<UIElement>().FirstOrDefault() ?? tiles.All.Children.OfType<UIElement>().FirstOrDefault();
        }

        /// <summary>
        /// The cameras, and who can be seen instead. A chosen camera that is not connected stays in the list: it is only
        /// unplugged, not forgotten.
        /// </summary>
        /// <param name="id">Of the chosen camera; empty: there is none</param>
        /// <param name="name">What it is called if it is not among the others, or the word for that</param>
        /// <param name="hasCast">Whether somebody can stand in for it at all</param>
        /// <param name="who">This one does, and no camera is chosen.</param>
        public void Show(List<CaptureDevice> devices, string id, string name, bool hasCast, CharacterStyle who)
        {
            List<CaptureDevice> all = new List<CaptureDevice>(devices);
            CaptureDevice camera = who != null ? null : all.Find(delegate(CaptureDevice d) { return d.Id == id; });
            if (camera == null && who == null && id.Length > 0) all.Insert(0, camera = new CaptureDevice { Id = id, Name = name });
            if (!all.Select(d => d.Id + "\n" + d.Name).SequenceEqual(cameras.Select(d => d.Id + "\n" + d.Name)))
            {
                cameras = all;
                rows.Children.Clear();
                foreach (CaptureDevice d in all) rows.Children.Add(Row(d));
            }
            isFilling = true;
            for (int i = 0; i < all.Count; i++) ((RadioButton)rows.Children[i]).IsChecked = camera != null && all[i].Id == camera.Id;
            isFilling = false;
            tiles.Show(who);
            Ui.Show(people, hasCast);
            Ui.Show(line, hasCast && all.Count > 0);
            Ui.Show(chosenOne, who != null);
            Ui.Show(about, who == null);

            string called = who != null ? Cast.NameOf(who.Kind) : camera != null ? camera.Name : name;
            chosen.Text = called;
            if (who != null)
            {
                look.Text = Cast.LookOf(who).Name;
                called += " · " + look.Text;
            }
            ToolTip = who != null ? called + "\n" + Text.Get("Kameran kapalı kalır; ağzı senin sesinle oynar.") : called;
            AutomationProperties.SetName(this, title + ": " + called);
            canChoose = hasCast || all.Count > (camera != null ? 1 : 0);
            Ui.Show(arrow, canChoose);
            Focusable = canChoose;
            if (!popup.IsOpen) IsHitTestVisible = canChoose;
        }

        RadioButton Row(CaptureDevice camera)
        {
            RadioButton row = new RadioButton { Style = Theme.Style("ListRow"), Content = camera.Name };
            // Chosen by the mouse, the keys or a screen reader. A click on what is chosen already only closes.
            row.Checked += delegate
            {
                if (isFilling) return;
                Close();
                if (Picked != null) Picked(camera.Id);
            };
            row.Click += delegate { Close(); };
            return row;
        }
    }
}
