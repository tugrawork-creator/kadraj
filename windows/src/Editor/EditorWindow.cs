using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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
        const double Head = HeadBar.Room, Edge = HeadBar.Edge, PanelWidth = 382;
        readonly Grid workspace = new Grid { Margin = new Thickness(Edge, Head, Edge, Edge) };
        readonly HeadBar tools;
        readonly UIElement failure;
        readonly TextBlock failureText;
        readonly NameField name;
        readonly ToolButton library, undo, redo, aspect;
        readonly Button share;
        readonly Rectangle aspectSign;
        bool isClosing, isToExport;

        public EditorModel Model { get; private set; }
        public PreviewPlayer Player { get; private set; }
        public Thumbnails Thumbnails { get; private set; }
        public PreviewPane Preview { get; private set; }
        public Timeline Timeline { get; private set; }
        public Inspector Inspector { get; private set; }
        /// <summary>Null unless it is open.</summary>
        public ExportPanel Export { get; private set; }

        public EditorWindow(Project p) : base(p.Name, ResizeMode.CanResize, Theme.Studio, Head)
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
            library = new ToolButton(Text.Get("Kütüphane"), Glyph.Library, KadrajApp.OpenLibrary);
            Ui.Explain(library, Text.Get("Bütün kayıtlarını gösterir"));
            undo = new ToolButton(Text.Get("Geri Al"), Glyph.Undo, Model.Undo);
            redo = new ToolButton(Text.Get("Yinele"), Glyph.Redo, Model.Redo);
            aspectSign = ShapeSign(2);
            aspect = new ToolButton("", new Border { Height = 20, Child = aspectSign }, 22, OpenAspects, true);
            Ui.Explain(aspect, Text.Get("Videonun biçimi: yatay, dikey ya da kare"));
            share = HeadBar.Main(Text.Get("Dışa Aktar"), Glyph.Share, OpenExport, "AccentButton");
            Ui.Explain(share, Text.Get("Videoyu dosya olarak kaydeder: MP4 ya da GIF (Ctrl+E)"));
            foreach (ToolButton t in new[] { library, undo, redo, aspect }) t.Height = HeadBar.ToolHeight;
            foreach (FrameworkElement e in new FrameworkElement[] { library, name, undo, redo, aspect, share }) Clickable(Ui.Middle(e));
            Stack left = Ui.Row(4, library, Ui.Margin(name, 4, 0, 8, 0), undo, redo);
            tools = new HeadBar(left, aspect, share) { Height = Head, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Edge, 0, CaptionWidth + 16, 0) };
            // The arrows are known without words.
            tools.Give(ToolButton.Bare, undo, redo);
            tools.Give(ToolButton.Brief, aspect);
            tools.Give(ToolButton.Bare, library);
            // Not in the title bar itself, which lies above everything: in a low window the sheet for exporting reaches up here.
            Root.Children.Add(tools);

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
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelWidth + Theme.Gap) });
            workspace.RowDefinitions.Add(new RowDefinition());
            workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            workspace.Children.Add(Preview);
            Border below = Surface(Timeline), beside = Surface(Inspector);
            below.Margin = new Thickness(0, Theme.Gap, 0, 0);
            beside.Margin = new Thickness(Theme.Gap, 0, 0, 0);
            Grid.SetRow(below, 1);
            Grid.SetColumn(beside, 1);
            Grid.SetRowSpan(beside, 2);
            workspace.Children.Add(below);
            workspace.Children.Add(beside);
            // Half of the height is for the picture; what remains beside it is the room of the timeline.
            workspace.SizeChanged += delegate { Timeline.Room = workspace.ActualHeight / 2 - PreviewPane.BesidePicture - Theme.Gap; };
            Root.Children.Add(workspace);
            failureText = Ui.Note("", 13);
            failure = Failure();
            Root.Children.Add(failure);

            Model.Changed += Update;
            Model.SaveFailed += OnSaveFailed;
            Player.Changed += UpdateState;
            Update();
            UpdateState();

            PreviewKeyDown += OnKey;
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

        void Update()
        {
            Title = Model.Project.Name;
            undo.IsEnabled = Model.CanUndo;
            redo.IsEnabled = Model.CanRedo;
            // What the next step would be: the tip says it.
            Ui.Explain(undo, Model.UndoTitle + " (Ctrl+Z)");
            Ui.Explain(redo, Model.RedoTitle + " (Ctrl+Y)");
            string shape = Titles.Of(Model.Project.Style.Aspect);
            aspect.SetTitle(Text.Format("En boy: %@", shape), shape);
            FitShape(aspectSign, Scene.Aspect(Model.Project), 22, 18);
            tools.MakeRoom();
            name.Follow();
        }

        // ------------------------------------------------------------------ Parts of the window

        /// <summary>A panel on the ground: one plain surface.</summary>
        static Border Surface(UIElement content)
        {
            return Theme.Paint(new Border { CornerRadius = new CornerRadius(Theme.PanelRadius), Child = content }, Border.BackgroundProperty, Theme.Card);
        }

        /// <summary>A small frame that shows the shape of a video.</summary>
        static Rectangle ShapeSign(double thickness)
        {
            return Ui.Centered(Theme.Paint(new Rectangle { RadiusX = 2.5, RadiusY = 2.5, StrokeThickness = thickness }, Shape.StrokeProperty, Theme.Text));
        }

        /// <param name="ratio">Width / height of the video</param>
        static void FitShape(Rectangle sign, double ratio, double width, double height)
        {
            ratio = Maths.Sane(ratio, 0.4, 2.5, 1);
            sign.Width = Math.Round(Math.Min(width, height * ratio));
            sign.Height = Math.Round(Math.Min(height, width / ratio));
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
            if (isToExport && CanEdit)
            {
                isToExport = false;
                Dispatcher.BeginInvoke((Action)OpenExport);
            }
            failureText.Text = Player.LoadError ?? "";
            Ui.Show(failure, Player.LoadError != null);
            workspace.Visibility = Player.LoadError != null ? Visibility.Hidden : Visibility.Visible;
        }

        UIElement Failure()
        {
            TextBlock sign = Ui.Icon(Glyph.Warning, 34, Theme.Warning), title = Ui.Text(Text.Get("Önizleme açılamadı"), 20, FontWeights.ExtraBold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            failureText.TextAlignment = TextAlignment.Center;
            Stack buttons = Ui.Row(8, Ui.Button(Text.Get("Klasörü Göster"), delegate { ProjectStore.Reveal(Model.Folder); }, "Button", Glyph.Folder),
                Ui.Button(Text.Get("Tekrar Dene"), Player.Retry, "AccentButton", Glyph.Refresh));
            buttons.HorizontalAlignment = HorizontalAlignment.Center;
            Border b = Surface(Ui.Column(14, sign, title, failureText, Ui.Margin(buttons, 0, 6, 0, 0)));
            b.Padding = new Thickness(32);
            b.Width = 480;
            return Ui.Centered(b);
        }

        void OpenAspects()
        {
            ContextMenu menu = BuildAspects();
            menu.PlacementTarget = aspect;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        /// <summary>The shapes that the video can have, each with a small frame. The pictures for the tests need it, too.</summary>
        public ContextMenu BuildAspects()
        {
            ContextMenu menu = new ContextMenu();
            foreach (AspectRatio each in Titles.All<AspectRatio>())
            {
                AspectRatio ratio = each;
                MenuItem item = Ui.MenuItem(Titles.Of(ratio), () => Model.SetAspect(ratio));
                Rectangle sign = ShapeSign(1.5);
                FitShape(sign, Scene.Ratio(ratio) ?? Scene.ShownAspect(Model.Project, 16.0 / 9), 18, 16);
                item.Icon = new Border { Width = 18, Child = sign };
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
            return menu;
        }

        // ------------------------------------------------------------------ Export

        /// <summary>For whoever opens the window only for that: as soon as the video can be seen.</summary>
        public void ExportSoon()
        {
            if (CanEdit) OpenExport();
            else isToExport = true;
        }

        public void OpenExport()
        {
            if (!CanEdit || Export != null || Model.IsDeleted) return;
            if (Model.Privacy.IsSearching && Dialog.Ask(this, Text.Get("Özel bilgiler hâlâ aranıyor"), Text.Get("Şimdi dışa aktarırsan bulunacak yerler videoda açık kalır."),
                new[] { Text.Get("Aramayı Bekle"), Text.Get("Yine de Dışa Aktar") }, 0) == 0) return;
            // The question took a while.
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

        /// <summary>What lies under the sheet cannot be reached with the keys either.</summary>
        void ShowAsUsable(bool usable)
        {
            KeyboardNavigationMode mode = usable ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None;
            foreach (UIElement below in new UIElement[] { tools, workspace })
            {
                KeyboardNavigation.SetTabNavigation(below, mode);
                KeyboardNavigation.SetDirectionalNavigation(below, mode);
            }
        }

        // ------------------------------------------------------------------ Keyboard

        void OnKey(object sender, KeyEventArgs e)
        {
            // A key that is held deletes only once: the next time it would put the words back. And it closes one thing, not all.
            if (IsHeld(e) && (e.Key == Key.Delete || e.Key == Key.Back || e.Key == Key.Escape) && !IsWriting) e.Handled = true;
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

        // ------------------------------------------------------------------ Saving and closing

        /// <summary>
        /// Another window needs what has just been done here. Words of the text that are still being written are not done: to take
        /// them this window would get the keyboard back, and come to the front with it.
        /// </summary>
        public void SaveDone()
        {
            name.Commit();
            Model.SaveNow();
        }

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
            Model.Privacy.Dispose();
            Model.StopDirecting(true);
            if (Export != null) Export.Stop();
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel) return;
            Inspector.Assistant.Hold();
            if (MayClose())
            {
                // Only now is it certain.
                if (Export != null) Export.Stop();
                return;
            }
            Inspector.Assistant.Release();
            e.Cancel = true;
        }

        /// <summary>Asks about everything that would be lost, and saves. Nothing is stopped yet: the last answer may be no.</summary>
        bool MayClose()
        {
            if (Export != null && Export.IsRunning && Dialog.Ask(this, Text.Get("Dışa aktarma sürüyor"), Text.Get("Pencereyi kapatırsan dışa aktarma durur ve yarım kalan dosya silinir."),
                new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0) return false;
            if (Model.Privacy.IsSearching && !Model.IsDeleted && Dialog.Ask(this, Text.Get("Özel bilgiler hâlâ aranıyor"), Text.Get("Pencereyi kapatırsan arama durur ve hiçbir yer kapatılmaz."), new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1) != 0) return false;
            if (Model.Speech.IsRunning && !Model.IsDeleted && Dialog.Ask(this, Text.Get("Konuşma yazıya dökülüyor"),
                Text.Get("Pencereyi kapatırsan durur ve metin gelmez."),
                new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0) return false;
            if (Inspector.Assistant.IsClipping && !Model.IsDeleted && Dialog.Ask(this, Text.Get("Klip hazırlanıyor"), Text.Get("Pencereyi kapatırsan durur ve klip gelmez."),
                new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0) return false;
            // Also if it has finished behind one of the other questions: it is paid, and the user has not seen it yet.
            if (Inspector.Assistant.IsUnfinished && !Model.IsDeleted)
            {
                double spent = Inspector.Assistant.Spent;
                if (Dialog.Ask(this, Text.Get("Yapay zekâ hâlâ çalışıyor"), Text.Get("Pencereyi kapatırsan iş durur ve o ana kadar yaptığı kaybolur.")
                    + (spent > 0 ? " " + Text.Format("Bu kısım en az %@ tuttu, ücreti yine alınır.", Format.Dollars(spent)) : ""), new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0) return false;
            }
            isClosing = true;
            name.Commit();
            Inspector.TextPage.Commit();
            Exception problem = Model.SaveNow();
            if (problem != null && Dialog.Ask(this, Text.Get("Son değişiklikler kaydedilemedi"), problem.Message + "\n\n" + Text.Get("Pencereyi şimdi kapatırsan kaybolurlar."),
                new[] { Text.Get("Kaydetmeden Kapat"), Text.Get("Vazgeç") }, 1, 0) != 0)
            {
                isClosing = false;
                return false;
            }
            return true;
        }

        /// <summary>Nobody waits any more for the texts that are being made for this window.</summary>
        public void StopTexts()
        {
            Model.Speech.Cancel();
            Inspector.TextPage.Stop();
        }

        void OnClosed(object sender, EventArgs e)
        {
            ProjectStore.Shared.Renamed -= OnRenamed;
            ProjectStore.Shared.Deleted -= OnDeleted;
            Thumbnails.Dispose();
            Player.Dispose();
            Model.Idle.Dispose();
            Model.Privacy.Dispose();
            Model.Speech.Dispose();
            Model.StopLooking(true);
            Model.StopDirecting(true);
            Model.LetCharactersGo();
            Inspector.TextPage.Stop();
            Inspector.Assistant.Stop();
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
                Width = 236;
                Height = HeadBar.ToolHeight;
                Look.SetRadius(this, new CornerRadius(12));
                FontSize = 15;
                FontWeight = FontWeights.Bold;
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
