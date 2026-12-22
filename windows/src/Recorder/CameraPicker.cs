using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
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
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Recorder
{
    /// <summary>
    /// Which camera it is, or who is seen in its place: a name and a small arrow. A click opens the cameras and, below them,
    /// everybody who can stand in. Those one can try on: they stay open until somebody clicks elsewhere, and the viewfinder
    /// shows each of them at once. Behind one that the user has drawn there is a second page with its pictures.
    /// </summary>
    sealed class CameraPicker : Button
    {
        /// <summary>Four pictures beside each other and what is between them; how high one is, and a round one of the colours</summary>
        const double Wide = 372, High = 64, Side = 38;
        /// <summary>Below the pictures there are the colours of the chosen one and its ground, or what this is about. Nothing moves when they change.</summary>
        const double Under = 102;
        /// <summary>So many cameras are seen without scrolling.</summary>
        const int Most = 5;
        const int leftButton = 1, rightButton = 2;

        readonly string title;
        readonly TextBlock chosen = Ui.Text("", 14), arrow = Ui.Icon("\uE70D", 9), look = Ui.Text("", 13, null, Theme.Text2);
        readonly TextBlock colour = PanelPage.Caption(""), photo = PanelPage.Small(Text.Get("Resmin arka planı olduğu için balonun içinde duruyor. Arka planı saydam bir PNG seçersen doğrudan kaydın önünde de durabilir."));
        readonly Stack rows = Ui.Column(0), colours;
        readonly FrameworkElement line, about, chosenOne, people, everybody, pictures;
        readonly CharacterTiles tiles = new CharacterTiles(4, High, Side, Wide - 100);
        /// <summary>On the second page: the one whose pictures these are. It speaks with the voice of the user.</summary>
        readonly CharacterView actor = new CharacterView { Width = 46, Height = 46, Radius = CharacterTiles.Round, Ground = 0 };
        readonly Border actorBack = Theme.Paint(new Border { CornerRadius = new CornerRadius(CharacterTiles.Round) }, Border.BackgroundProperty, Theme.Fill);
        readonly TextBlock actorName = Ui.Text("", 16, FontWeights.ExtraBold), actorSays = PanelPage.Small("");
        readonly Popup popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, HorizontalOffset = -18, VerticalOffset = -6, PopupAnimation = PopupAnimation.Fade };
        readonly Grid board = new Grid { UseLayoutRounding = true, Focusable = true, FocusVisualStyle = null };
        List<CaptureDevice> cameras = new List<CaptureDevice>();
        CharacterStyle now;
        bool canChoose, isFilling, isForCast, hasVoice;
        /// <summary>The board is closed only for as long as something else is open; so many are. With which page it comes back</summary>
        bool isAway, wantsPictures;
        int others;
        /// <summary>When it came back from there (Environment.TickCount); null: long ago, or it was closed on purpose, or it has come back twice.</summary>
        int? cameBack;
        bool hasComeBack;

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

            tiles.Picked += delegate(CharacterStyle who, OwnCharacters.Turn turn) { if (CharacterPicked != null) CharacterPicked(who); };
            tiles.Known += ShowChosen;
            line = Ui.Margin(PanelPage.Divider(), 10, 6, 10, 6);
            about = PanelPage.Small(Text.Get("Birini seçersen kameran kapalı kalır, ağzı senin sesinle oynar."));
            Ui.Explain(tiles.Card, Text.Get("Zemini yokken doğrudan kaydın önünde durur"));
            colours = Ui.Row(12, colour, tiles.Colours, look);
            chosenOne = Ui.Column(8, colours, tiles.Card);
            Grid under = new Grid { Height = Under };
            foreach (FrameworkElement e in new[] { about, chosenOne, photo }) under.Children.Add(Ui.Middle(e));
            people = Below(1, Ui.Margin(PanelPage.Caption(Text.Get("Kameranın yerine")), 0, 6, 0, 0), Scrolling(tiles.All), under);
            people.Width = Wide;
            people.Margin = new Thickness(10, 0, 10, 2);
            ScrollViewer list = new ScrollViewer { Content = rows, MaxHeight = Most * 38 + 19 };
            // What scrolls keeps the arrow keys for itself, also at its end.
            list.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                UIElement last = rows.Children.OfType<UIElement>().LastOrDefault();
                if (e.Key == Key.Down && last != null && last.IsKeyboardFocused && people.IsVisible) e.Handled = First(true).Focus();
            };
            everybody = Below(2, list, line, people);

            OwnCharacterPicker own = tiles.Own;
            // This closes as soon as somebody goes to look for a file elsewhere.
            Ui.Explain(own.Add, Text.Get("Karakterinin PNG'lerini seç. Arka planı saydam olanlar en güzeli, bir tane bile yeter."));
            own.Outside = OpenOutside;
            own.Edit = delegate { Turn(true); };
            // Which picture is which was only a guess: one should see what came out.
            own.Added += delegate
            {
                wantsPictures = true;
                if (popup.IsOpen) Turn(true);
            };
            Grid stage = new Grid { Margin = new Thickness(4, 12, 2, 4) };
            stage.Children.Add(actorBack);
            stage.Children.Add(actor);
            Button back = Ui.IconButton(Glyph.Back, Text.Get("Geri"), delegate { Turn(false); });
            pictures = Ui.Column(12, Ui.Row(8, back, stage, Ui.Stretch(Ui.Middle(Ui.Column(1, actorName, actorSays))), own.More), own.Places, own.Hint, own.Mirror);
            pictures.Width = Wide;
            pictures.Margin = new Thickness(10, 2, 10, 8);
            pictures.VerticalAlignment = VerticalAlignment.Top;
            Grid pages = new Grid();
            pages.Children.Add(everybody);
            pages.Children.Add(pictures);
            Ui.Show(pictures, false);
            Fill(pages);
        }

        /// <summary>One below the other. On a low display the others leave less room for one of them.</summary>
        static Grid Below(int least, params UIElement[] parts)
        {
            Grid all = new Grid();
            for (int i = 0; i < parts.Length; i++)
            {
                all.RowDefinitions.Add(new RowDefinition { Height = i == least ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                Grid.SetRow(parts[i], i);
                all.Children.Add(parts[i]);
            }
            return all;
        }

        /// <summary>
        /// On a low display, or with many characters, the rows of the table scroll. Everything else stays where it is. The corners
        /// around a chosen one and the ring of the keys reach out beyond their column, and must not be cut off.
        /// </summary>
        static ScrollViewer Scrolling(UniformGrid table)
        {
            const double reach = 9, bar = 6;
            ScrollViewer scroller = new ScrollViewer
            {
                Content = new Border { Child = table, Padding = new Thickness(reach, reach, reach + bar, reach) }, MaxHeight = 3.4 * 110, Focusable = false, Margin = new Thickness(-reach, 4 - reach, -reach - bar, -reach)
            };
            // What scrolls keeps the arrow keys for itself. They go on to whatever comes next, wherever that is.
            scroller.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                UIElement from = Keyboard.FocusedElement as UIElement;
                FocusNavigationDirection? way = e.Key == Key.Up ? FocusNavigationDirection.Up : e.Key == Key.Down ? FocusNavigationDirection.Down
                    : e.Key == Key.Left ? FocusNavigationDirection.Left : e.Key == Key.Right ? FocusNavigationDirection.Right : (FocusNavigationDirection?)null;
                UIElement next = way.HasValue && from != null ? from.PredictFocus(way.Value) as UIElement : null;
                if (next != null) e.Handled = next.Focus();
            };
            return scroller;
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
                UIElement first = InputManager.Current.MostRecentInputDevice is KeyboardDevice ? First(isForCast) : null;
                (first ?? board).Focus();
            };
            popup.Closed += delegate
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { if (!popup.IsOpen) IsHitTestVisible = canChoose; }));
                // The other window was still on its way out: the end of a double click, or the window behind that became active only
                // now. Nobody has closed this.
                bool isEarly = cameBack.HasValue && unchecked(Environment.TickCount - cameBack.Value) < 1500;
                cameBack = null;
                if (!isEarly || IsMouseDown(0x8001)) return;
                isAway = true;
                ComeBack();
            };
            // A recording begins, or the window goes: nothing may stay over the desktop.
            IsVisibleChanged += delegate { if (!IsVisible) Close(); };
            // One press does one thing. What it opens or closes has the keyboard while the key is still down.
            foreach (UIElement part in new UIElement[] { this, board })
                part.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { e.Handled |= (e.Key == Key.Space || e.Key == Key.Enter) && KadrajWindow.IsHeld(e); };
            // While Space is down a button keeps the mouse for itself. When it lets go of that, this would close as if somebody had
            // clicked beside it. Enter does the same without the mouse.
            board.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                ButtonBase button = e.OriginalSource as ButtonBase;
                if (e.Key != Key.Space || button == null) return;
                e.Handled = true;
                bool takesEnter = KeyboardNavigation.GetAcceptsReturn(button);
                KeyboardNavigation.SetAcceptsReturn(button, true);
                button.RaiseEvent(new KeyEventArgs(e.KeyboardDevice, e.InputSource, e.Timestamp, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
                KeyboardNavigation.SetAcceptsReturn(button, takesEnter);
            };
            board.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                // Whoever goes on holding it wanted to go back one page.
                if (KadrajWindow.IsHeld(e)) return;
                if (pictures.IsVisible)
                {
                    Turn(false);
                    return;
                }
                Close();
                Focus();
            };
        }

        /// <summary>What a click opens</summary>
        public FrameworkElement Board { get { return board; } }

        public bool IsOpen { get { return popup.IsOpen; } }

        /// <param name="forCast">Somebody is wanted who stands in for the camera: the keys begin there.</param>
        public void Open(bool forCast = false)
        {
            if (popup.IsOpen || !canChoose) return;
            isForCast = forCast;
            Turn(false);
            // A pop-up is in no window: without this it would have the colours of the system.
            Window window = Window.GetWindow(this);
            if (window != null && window.Resources.MergedDictionaries.Count > 0)
            {
                board.Resources.MergedDictionaries.Clear();
                board.Resources.MergedDictionaries.Add(window.Resources.MergedDictionaries[0]);
            }
            board.MaxHeight = Room(window);
            popup.IsOpen = true;
        }

        /// <summary>So high it may be on this display.</summary>
        static double Room(Window window)
        {
            Desktop.MonitorInfo info = new Desktop.MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(Desktop.MonitorInfo));
            KadrajWindow own = window as KadrajWindow;
            if (own == null || !Desktop.GetMonitorInfo(Desktop.MonitorFromWindow(own.Handle, 2), ref info)) return double.PositiveInfinity;
            return info.WorkArea.Height * 96.0 / Math.Max(96, Desktop.GetDpiForWindow(own.Handle));
        }

        /// <summary>
        /// This is above everything, also above questions and the windows of Windows. So it closes while one of those is open, and
        /// is there again afterwards.
        /// </summary>
        void OpenOutside(Action<Window> open)
        {
            if (popup.IsOpen)
            {
                isAway = true;
                wantsPictures = pictures.IsVisible;
            }
            Close();
            hasComeBack = false;
            others++;
            try
            {
                open(Window.GetWindow(this));
            }
            finally
            {
                others--;
            }
            ComeBack();
        }

        /// <param name="how">0x8000: a button of the mouse is down now. 0x8001: also if it was since somebody has asked.</param>
        static bool IsMouseDown(int how)
        {
            return !KadrajWindow.IsTest && ((Desktop.GetAsyncKeyState(leftButton) | Desktop.GetAsyncKeyState(rightButton)) & how) != 0;
        }

        async void ComeBack()
        {
            // A double click has chosen a file. Letting go of the button beside this would close it again.
            while (IsMouseDown(0x8000)) await Task.Delay(20);
            // It is up, but this window may still have to hear of it.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (!isAway || others > 0) return;
            isAway = false;
            if (!IsVisible) return;
            Open(true);
            if (!hasComeBack) cameBack = Environment.TickCount;
            hasComeBack = true;
            if (wantsPictures && tiles.Own.IsChosen) Turn(true);
        }

        /// <summary>From everybody to the pictures of the chosen one, or back. The board stays as large as it is.</summary>
        void Turn(bool toPictures)
        {
            if (toPictures == (pictures.Visibility == Visibility.Visible)) return;
            bool withKeys = board.IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            everybody.Visibility = toPictures ? Visibility.Hidden : Visibility.Visible;
            Ui.Show(pictures, toPictures);
            ShowActor();
            if (!popup.IsOpen) return;
            board.UpdateLayout();
            UIElement first = !withKeys ? null : toPictures ? tiles.Own.First : First(true);
            (first ?? board).Focus();
        }

        void ShowActor()
        {
            CharacterStyle who = pictures.Visibility == Visibility.Visible ? now : null;
            actor.Character = who;
            if (who == null) return;
            Ui.Show(actorBack, !who.HasCard);
            actorName.Text = Cast.NameOf(who);
            actorSays.Text = Text.Get(!Speaks(who) ? "Sessiz duruyor" : hasVoice ? "Konuşup deneyebilirsin" : "Sesini duymuyor");
        }

        /// <summary>The voice of the user can be heard, as far as one knows.</summary>
        public bool HasVoice
        {
            set
            {
                if (hasVoice == value) return;
                hasVoice = value;
                ShowActor();
            }
        }

        /// <summary>Whether it can be seen that somebody speaks. One picture alone does not show that.</summary>
        public static bool Speaks(CharacterStyle who)
        {
            return who.Own == null || who.Own[OwnFace.Speaking].Length > 0;
        }

        /// <param name="loudest">See CharacterView.Hear</param>
        public void Hear(double loudest)
        {
            if (actor.IsVisible) actor.Hear(loudest);
        }

        /// <summary>The window is closed: nobody waits for a picture any more.</summary>
        public void Forget()
        {
            tiles.Own.Forget();
        }

        public void Close()
        {
            cameBack = null;
            popup.IsOpen = false;
        }

        /// <summary>Somebody has chosen. Whoever did that with the keys goes on from here.</summary>
        void Leave()
        {
            bool withKeys = board.IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            Close();
            if (withKeys) Focus();
        }

        /// <summary>Where the keys begin: with what is chosen, or else with the first one.</summary>
        UIElement First(bool forCast)
        {
            List<RadioButton> lines = rows.Children.OfType<RadioButton>().ToList();
            List<Tile> faces = people.Visibility == Visibility.Visible ? tiles.All.Children.OfType<Tile>().ToList() : new List<Tile>();
            UIElement camera = lines.Find(r => r.IsChecked == true), face = faces.Find(t => t.IsChosen);
            if (forCast && faces.Count > 0) return face ?? faces[0];
            return camera ?? face ?? lines.FirstOrDefault() ?? (UIElement)faces.FirstOrDefault();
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
            // The camera on which the keys are, if its line is made anew
            string here = null;
            if (!all.Select(d => d.Id + "\n" + d.Name).SequenceEqual(cameras.Select(d => d.Id + "\n" + d.Name)))
            {
                for (int i = 0; i < cameras.Count; i++) if (rows.Children[i].IsKeyboardFocusWithin) here = cameras[i].Id;
                cameras = all;
                rows.Children.Clear();
                foreach (CaptureDevice d in all) rows.Children.Add(Row(d));
            }
            isFilling = true;
            for (int i = 0; i < all.Count; i++) ((RadioButton)rows.Children[i]).IsChecked = camera != null && all[i].Id == camera.Id;
            isFilling = false;
            now = who;
            tiles.Show(who);
            Ui.Show(people, hasCast);
            Ui.Show(line, hasCast && all.Count > 0);
            ShowChosen();
            // Otherwise the window behind would get the keys, and there Enter starts a recording.
            if (here != null)
            {
                int at = all.FindIndex(d => d.Id == here);
                (at >= 0 ? rows.Children[at] : First(false) ?? board).Focus();
            }

            string called = who != null ? Cast.NameOf(who) : camera != null ? camera.Name : name;
            chosen.Text = called;
            if (who != null && who.Own == null) called += " · " + Cast.LookOf(who).Name;
            ToolTip = who == null ? called : called + "\n" + Text.Get(who.Own == null ? "Kameran kapalı kalır; ağzı senin sesinle oynar." : "Kameran kapalı kalır, onun yerine bu görünür.");
            AutomationProperties.SetName(this, (who != null ? Text.Get("Karakter") : title) + ": " + called);
            canChoose = hasCast || all.Count > (camera != null ? 1 : 0);
            Ui.Show(arrow, canChoose);
            Focusable = canChoose;
            if (!popup.IsOpen) IsHitTestVisible = canChoose;
        }

        /// <summary>Below everybody: what can be chosen about the one who is.</summary>
        void ShowChosen()
        {
            Ui.Show(about, now == null);
            Ui.Show(chosenOne, tiles.HasColours || tiles.HasSwitch);
            Ui.Show(photo, tiles.Own.IsPhoto);
            Ui.Show(colours, tiles.HasColours);
            Ui.Show(tiles.Card, tiles.HasSwitch);
            colour.Text = Text.Get(tiles.Own.IsChosen ? "Zemin" : "Renk");
            look.Text = now != null && now.Own == null ? Cast.LookOf(now).Name : "";
            if (pictures.Visibility == Visibility.Visible && !tiles.Own.IsChosen) Turn(false);
            ShowActor();
        }

        RadioButton Row(CaptureDevice camera)
        {
            RadioButton row = new RadioButton { Style = Theme.Style("ListRow"), Content = camera.Name };
            // Chosen by the mouse, the keys or a screen reader. A click on what is chosen already only closes.
            row.Checked += delegate
            {
                if (isFilling) return;
                Leave();
                if (Picked != null) Picked(camera.Id);
            };
            row.Click += delegate { Leave(); };
            return row;
        }
    }
}
