using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Export;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Editor
{
    /// <summary>The window for one recording: preview and timeline, the inspector beside them, the tools in the title bar.</summary>
    sealed class EditorWindow : KadrajWindow
    {
        readonly Grid workspace = new Grid { Margin = new Thickness(Theme.Gap, TitleHeight + 2, Theme.Gap, Theme.Gap) };
        readonly Stack tools;
        readonly UIElement failure;
        readonly TextBlock failureText, aspectText;
        readonly NameField name;
        readonly Button undo, redo, aspect, share;
        readonly DispatcherTimer glow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        Color[] glowing;
        /// <summary>The key that moved the focus belongs to whoever has it; the mouse only clicks.</summary>
        bool isFocusFromKeys, isClosing;

        public EditorModel Model { get; private set; }
        public PreviewPlayer Player { get; private set; }
        public Thumbnails Thumbnails { get; private set; }
        public PreviewPane Preview { get; private set; }
        public Timeline Timeline { get; private set; }
        public Inspector Inspector { get; private set; }
        /// <summary>Null unless it is open.</summary>
        public ExportPanel Export { get; private set; }

        public EditorWindow(Project p) : base(p.Name, ResizeMode.CanResize, 0.46)
        {
            MinWidth = 1000;
            MinHeight = 640;
            Settings.Shared.Place(this, "editor", 1400, 900);
            Model = new EditorModel(p);
            Player = new PreviewPlayer(Model.Folder, Model.Events);
            Thumbnails = new Thumbnails(Model.Project, Model.Folder);
            Model.Attach(Player);

            // Title bar
            name = new NameField(this);
            undo = Ui.IconButton(Glyph.Undo, "", Model.Undo);
            redo = Ui.IconButton(Glyph.Redo, "", Model.Redo);
            Button library = Ui.IconButton(Glyph.Library, Text.Get("Kütüphaneyi Aç"), KadrajApp.OpenLibrary);
            Stack left = Ui.Row(4, library, Ui.Margin(name, 4, 0, 6, 0), undo, redo);
            left.HorizontalAlignment = HorizontalAlignment.Left;
            aspect = new Button { Style = Theme.Style("PlainButton"), Padding = new Thickness(12, 0, 12, 0) };
            aspect.Click += delegate { OpenAspects(); };
            aspectText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            aspect.Content = Ui.Row(8, Ui.Icon(Glyph.FullScreen, 13), aspectText, Ui.Icon(Glyph.ChevronDown, 8, Theme.Text2));
            Ui.Tip(aspect, Text.Get("En-boy oranı"));
            share = Ui.Button(Text.Get("Dışa Aktar"), OpenExport, "AccentButton", Glyph.Share);
            Ui.Explain(share, Text.Get("Videoyu MP4 ya da GIF olarak dışa aktar (Ctrl+E)"));
            share.HorizontalAlignment = HorizontalAlignment.Right;
            tools = Ui.Row(0, Ui.Stretch(left), aspect, Ui.Stretch(share));
            // As much room on the left as the buttons of the window take on the right: so the middle is in the middle.
            tools.Margin = new Thickness(12, 0, CaptionWidth + 12, 0);
            foreach (FrameworkElement e in new FrameworkElement[] { library, name, undo, redo, aspect, share }) Clickable(Ui.Middle(e));
            TitleBar.Children.Insert(0, tools);

            // Content
            Preview = new PreviewPane(Model, Player);
            Timeline = new Timeline(Model, Thumbnails);
            Inspector = new Inspector(Model, Thumbnails);
            Preview.Bubble.Clicked += delegate
            {
                // The controls are those of the bubble that was clicked.
                Model.SelectLayoutHere();
                Inspector.Tab = InspectorTab.Camera;
            };
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320 + Theme.Gap) });
            workspace.RowDefinitions.Add(new RowDefinition());
            workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            workspace.Children.Add(Preview);
            Border below = Ui.Glass(Timeline, Theme.PanelRadius, 0), beside = Ui.Glass(Inspector, Theme.PanelRadius, 0);
            below.Margin = new Thickness(0, Theme.Gap, 0, 0);
            beside.Margin = new Thickness(Theme.Gap, 0, 0, 0);
            Grid.SetRow(below, 1);
            Grid.SetColumn(beside, 1);
            Grid.SetRowSpan(beside, 2);
            workspace.Children.Add(below);
            workspace.Children.Add(beside);
            Root.Children.Add(workspace);
            failureText = Ui.Note("", 13);
            failure = Failure();
            Root.Children.Add(failure);

            glowing = Glow;
            Backdrop.Change(glowing);
            glow.Tick += delegate
            {
                glow.Stop();
                if (glowing.SequenceEqual(Glow)) return;
                glowing = Glow;
                Backdrop.Change(glowing);
            };

            Model.Changed += Update;
            Model.SaveFailed += OnSaveFailed;
            Player.Changed += UpdateState;
            Update();
            UpdateState();

            PreviewKeyDown += OnKey;
            GotKeyboardFocus += delegate { isFocusFromKeys = InputManager.Current.MostRecentInputDevice is KeyboardDevice; };
            PreviewMouseDown += delegate
            {
                // Whoever clicks elsewhere has finished writing, also if what was clicked does not take the focus.
                UIElement field = Keyboard.FocusedElement as UIElement;
                if (!IsWriting || field.IsMouseOver) return;
                Inspector.TextPage.Commit();
                StopWriting();
            };
            Loaded += delegate { Focus(); };
            // Nobody hears or sees it while something else is recorded.
            IsVisibleChanged += delegate { if (!IsVisible) Model.Pause(); };
            ProjectStore.Shared.Renamed += OnRenamed;
            ProjectStore.Shared.Deleted += OnDeleted;
            Closed += OnClosed;
        }

        // ------------------------------------------------------------------ What is shown

        Color[] Glow
        {
            get { return Array.ConvertAll(Backgrounds.Ambience(Model.Project.Style.Background), c => ColorWell.ToColor(c)); }
        }

        void Update()
        {
            Title = Model.Project.Name;
            undo.IsEnabled = Model.CanUndo;
            redo.IsEnabled = Model.CanRedo;
            Ui.Tip(undo, Model.UndoTitle + " (Ctrl+Z)");
            Ui.Tip(redo, Model.RedoTitle + " (Ctrl+Y)");
            aspectText.Text = Titles.Of(Model.Project.Style.Aspect);
            name.Follow();
            // The light behind the panels follows when the choice is made, not every step of the way.
            glow.Stop();
            glow.Start();
        }

        /// <summary>The window hands the focus back to the field that had it last, unless that is forgotten first.</summary>
        void StopWriting()
        {
            FocusManager.SetFocusedElement(this, null);
            Focus();
        }

        /// <summary>Letters go into a field.</summary>
        static bool IsWriting
        {
            get
            {
                IInputElement e = Keyboard.FocusedElement;
                return e is TextBoxBase || e is PasswordBox;
            }
        }

        bool CanEdit { get { return !Player.IsLoading && Player.LoadError == null; } }

        void UpdateState()
        {
            share.IsEnabled = CanEdit;
            failureText.Text = Player.LoadError ?? "";
            Ui.Show(failure, Player.LoadError != null);
            workspace.Visibility = Player.LoadError != null ? Visibility.Hidden : Visibility.Visible;
        }

        UIElement Failure()
        {
            TextBlock sign = Ui.Icon(Glyph.Warning, 34, Theme.Orange), title = Ui.Text(Text.Get("Önizleme açılamadı"), 18, FontWeights.SemiBold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            failureText.TextAlignment = TextAlignment.Center;
            Stack buttons = Ui.Row(8, Ui.Button(Text.Get("Klasörü Göster"), delegate { ProjectStore.Reveal(Model.Folder); }, "Button", Glyph.Folder),
                Ui.Button(Text.Get("Tekrar Dene"), Player.Retry, "AccentButton", Glyph.Refresh));
            buttons.HorizontalAlignment = HorizontalAlignment.Center;
            Border b = Ui.Glass(Ui.Column(14, sign, title, failureText, Ui.Margin(buttons, 0, 6, 0, 0)), Theme.PanelRadius, 30);
            b.Width = 460;
            return Ui.Centered(b);
        }

        void OpenAspects()
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = aspect, Placement = PlacementMode.Bottom };
            foreach (AspectRatio each in Titles.All<AspectRatio>())
            {
                AspectRatio ratio = each;
                MenuItem item = Ui.MenuItem(Titles.Of(ratio), () => Model.SetAspect(ratio));
                item.IsChecked = Model.Project.Style.Aspect == ratio;
                menu.Items.Add(item);
            }
            if (!Model.Project.Screen.IsCamera)
            {
                menu.Items.Add(new Separator());
                MenuItem stack = Ui.MenuItem(Model.StackTitle, Model.StackFace);
                stack.IsChecked = Arrangement.IsStacked(Model.Project);
                menu.Items.Add(stack);
            }
            menu.IsOpen = true;
        }

        // ------------------------------------------------------------------ Export

        public void OpenExport()
        {
            if (!CanEdit || Export != null || Model.IsDeleted) return;
            Model.Pause();
            Preview.CancelCrop();
            name.Commit();
            Inspector.TextPage.Commit();
            Model.Speech.Reload();
            Model.SaveNow();
            Export = new ExportPanel(Model);
            Export.Closed += delegate
            {
                Root.Children.Remove(Export);
                Export = null;
                ShowAsUsable(true);
                Focus();
            };
            ShowAsUsable(false);
            Root.Children.Add(Export);
            Export.Opacity = 0;
            Ui.Fade(Export, 1, 0.16);
        }

        /// <summary>What lies under the sheet cannot be reached, neither with the mouse nor with the keys.</summary>
        void ShowAsUsable(bool usable)
        {
            tools.IsEnabled = usable;
            tools.Opacity = usable ? 1 : 0.35;
            KeyboardNavigationMode mode = usable ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None;
            KeyboardNavigation.SetTabNavigation(workspace, mode);
            KeyboardNavigation.SetDirectionalNavigation(workspace, mode);
        }

        // ------------------------------------------------------------------ Keyboard

        void OnKey(object sender, KeyEventArgs e)
        {
            // A key that is held deletes only once: the next time it would put the words back.
            if (e.IsRepeat && (e.Key == Key.Delete || e.Key == Key.Back) && !IsWriting) e.Handled = true;
            else e.Handled = React(e.Key, Keyboard.Modifiers);
        }

        /// <summary>True if the key means something here.</summary>
        public bool React(Key key, ModifierKeys modifiers)
        {
            if (Export != null)
            {
                if (key != Key.Escape || modifiers != ModifierKeys.None) return false;
                Export.Escape();
                return true;
            }
            // What the mouse holds must not become something else, or disappear, before it is let go.
            if (Model.IsDragging && (Mouse.LeftButton == MouseButtonState.Pressed || IsTest)) return modifiers == ModifierKeys.None;
            // Whoever writes has an undo of their own, and in a list letters look for a name.
            if (IsWriting || Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is ComboBoxItem) return false;
            bool control = modifiers == ModifierKeys.Control;
            if (control && key == Key.Z) Model.Undo();
            else if (control && key == Key.Y || modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) Model.Redo();
            else if (control && key == Key.S) Model.SaveNow();          // it is saved all the time, but the hand does not know that
            else if (control && key == Key.C) return Inspector.TextPage.CopyMarked();
            else if (!CanEdit) return false;
            else if (control && key == Key.E) OpenExport();
            else if (modifiers == ModifierKeys.Shift && (key == Key.Left || key == Key.Right) && !IsForControl(key)) Model.Seek(Model.Time + (key == Key.Left ? -1 : 1));
            else if (modifiers != ModifierKeys.None || IsForControl(key)) return false;
            else
                switch (key)
                {
                    case Key.Space: Model.TogglePlay(); break;
                    case Key.Left: Model.StepBy(-1); break;
                    case Key.Right: Model.StepBy(1); break;
                    case Key.Home: Model.Seek(0); break;
                    case Key.End: Model.Seek(Model.Duration); break;
                    case Key.PageUp:
                    case Key.PageDown:
                        // From one marked moment to the next. Without any the keys mean nothing here.
                        if (Model.Events.Moments.Count == 0) return false;
                        Model.SeekToMark(key == Key.PageUp ? -1 : 1);
                        break;
                    case Key.S:
                    case Key.Z:
                    case Key.M:
                    case Key.L:
                    case Key.Delete:
                    case Key.Back:
                        if (Model.IsCropping) return false;        // the crop comes first
                        if (key == Key.S) Model.Split();
                        else if (key == Key.Z) Model.AddZoom(Model.Time);
                        else if (key == Key.M) Model.AddMask(Model.Time);
                        else if (key == Key.L) Model.AddLayout(Model.Time);
                        else if (Model.CanDelete) Model.DeleteSelection();
                        else return false;
                        break;
                    case Key.Enter:
                        if (!Model.IsCropping) return false;
                        Preview.ApplyCrop();
                        break;
                    case Key.Escape:
                        if (Model.IsCropping) Preview.CancelCrop();
                        else if (Model.Selection.HasValue) Model.Selection = null;
                        else if (Model.Marked.HasValue) Model.Marked = null;
                        else return false;
                        break;
                    default: return false;
                }
            return true;
        }

        /// <summary>Somebody who goes from control to control with the Tab key wants to use them with the keys.</summary>
        bool IsForControl(Key key)
        {
            if (!isFocusFromKeys || !(Keyboard.FocusedElement is Control) || Keyboard.FocusedElement == this) return false;
            return key == Key.Space || key == Key.Enter || key == Key.Left || key == Key.Right || key == Key.Home || key == Key.End;
        }

        // ------------------------------------------------------------------ Saving and closing

        /// <summary>The computer is shut down.</summary>
        public void SaveNow()
        {
            name.Commit();
            Inspector.TextPage.Commit();
            Model.SaveNow();
        }

        void OnSaveFailed(Exception problem)
        {
            if (isClosing) return;
            Dispatcher.BeginInvoke((Action)delegate
            {
                if (!isClosing) Dialog.Tell(this, Text.Get("Değişiklikler kaydedilemedi"), problem.Message + "\n\n" + Text.Get("Bir sonraki değişiklikte ve pencereyi kapatırken yeniden denenecek."));
            });
        }

        void OnRenamed(Project p)
        {
            if (p.Id == Model.Project.Id) Model.WasRenamed(p.Name);
        }

        /// <summary>The folder moves as soon as this returns: all files have to be closed by then.</summary>
        void OnDeleted(Project p)
        {
            if (p.Id != Model.Project.Id) return;
            Model.WasDeleted();
            Model.Speech.Dispose();
            if (Export != null) Export.Stop();
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel) return;
            if (Export != null && Export.IsRunning)
            {
                if (Dialog.Ask(this, Text.Get("Dışa aktarma sürüyor"), Text.Get("Pencereyi kapatırsan dışa aktarma durur ve yarım kalan dosya silinir."), new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0)
                {
                    e.Cancel = true;
                    return;
                }
                if (Export != null) Export.Stop();
            }
            if (Model.Speech.IsRunning && !Model.IsDeleted && Dialog.Ask(this, Text.Get("Konuşma yazıya dökülüyor"),
                Text.Get("Pencereyi kapatırsan durur ve metin gelmez.") + " " + Text.Get("Wiro başlamış bir iş için yine de ücret alabilir.")
                    + (KadrajApp.IsQuitting ? " " + Text.Get("Hemen durdurulamazsa gönderilen ses orada bir ay kalabilir.") : ""),
                new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0)
            {
                e.Cancel = true;
                return;
            }
            isClosing = true;
            name.Commit();
            Inspector.TextPage.Commit();
            Exception problem = Model.SaveNow();
            if (problem == null || Dialog.Ask(this, Text.Get("Son değişiklikler kaydedilemedi"), problem.Message + "\n\n" + Text.Get("Pencereyi şimdi kapatırsan kaybolurlar."),
                new[] { Text.Get("Kaydetmeden Kapat"), Text.Get("Vazgeç") }, 1, 0) == 0) return;
            isClosing = false;
            e.Cancel = true;
        }

        /// <summary>Nobody waits any more for what Wiro is doing for this window.</summary>
        public void StopAtWiro()
        {
            Model.Speech.Cancel();
            Inspector.TextPage.Stop();
        }

        void OnClosed(object sender, EventArgs e)
        {
            ProjectStore.Shared.Renamed -= OnRenamed;
            ProjectStore.Shared.Deleted -= OnDeleted;
            glow.Stop();
            Thumbnails.Dispose();
            Player.Dispose();
            Model.Idle.Dispose();
            Model.Speech.Dispose();
            Model.StopLooking(true);
            Model.LetCharactersGo();
            Inspector.TextPage.Stop();
        }

        // ------------------------------------------------------------------ The name

        /// <summary>The name of the project. Return or leaving the field takes the new one, Escape brings back the old one.</summary>
        sealed class NameField : TextBox
        {
            readonly EditorWindow window;
            /// <summary>What the field was last filled with: only what has been typed since then is a new name.</summary>
            string shown = "";

            public NameField(EditorWindow window)
            {
                this.window = window;
                Style = (Style)Theme.Styles[typeof(TextBox)];
                Width = 230;
                FontWeight = FontWeights.SemiBold;
                MaxLength = 160;
                Look.SetPlaceholder(this, App.Text.Get("Proje adı"));
                System.Windows.Automation.AutomationProperties.SetName(this, App.Text.Get("Proje adı"));
                LostKeyboardFocus += delegate { Commit(); };
                PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                    e.Handled = true;
                    if (e.Key == Key.Escape) Fill();
                    window.StopWriting();
                };
            }

            void Fill()
            {
                Text = shown = window.Model.Project.Name;
            }

            public void Commit()
            {
                if (Text != shown) window.Model.Rename(Text);
                Fill();
            }

            /// <summary>The project may have got another name elsewhere. What somebody is typing stays.</summary>
            public void Follow()
            {
                if (window.Model.Project.Name != shown && (!IsKeyboardFocused || Text == shown)) Fill();
            }
        }
    }
}
