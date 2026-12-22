using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;

namespace Kadraj.Shots
{
    /// <summary>
    /// The window for one screenshot: the picture, the tools at its left, below it how what they make looks, and at its right
    /// what it lies on. What is made of it goes to the clipboard or into a file of its own; the screenshot stays as it is.
    /// </summary>
    sealed class ShotWindow : KadrajWindow
    {
        const double PanelWidth = 300;

        readonly ShotModel model;
        readonly ShotStage stage;
        readonly ShotToolbar tools;
        readonly ShotMoments moments;
        readonly HeadBar bar;
        readonly string name;
        readonly ToolButton undo, redo, show;
        readonly Button save, copy;
        readonly Action tellSaved, tellCopied;
        /// <summary>The file that this window has made; null = none yet</summary>
        ShotStore.Written file;
        /// <summary>The finished picture is on its way to the clipboard or into a file.</summary>
        public bool IsWorking { get; private set; }
        readonly List<Wish> wishes = new List<Wish>();
        /// <summary>The key that moved the focus belongs to whoever has it; the mouse only clicks.</summary>
        bool isFocusFromKeys;
        /// <summary>Closed while something is on its way: as soon as that has arrived.</summary>
        bool closesLater;

        public ShotModel Model { get { return model; } }
        public ShotStage Stage { get { return stage; } }
        public ShotRail Rail { get; private set; }
        public ShotToolbar Tools { get { return tools; } }
        /// <summary>Null if nobody knows what was seen before.</summary>
        public ShotMoments Moments { get { return moments; } }
        public ShotBackground Beside { get; private set; }
        public string File { get { return file == null ? null : file.Path; } }
        /// <summary>There is a file, or it is another one than before.</summary>
        public event Action Saved;

        /// <param name="name">Of the screenshot, without folder and ending</param>
        public ShotWindow(Shot shot, string name) : base(name, ResizeMode.CanResize, Theme.Studio, HeadBar.Room)
        {
            this.name = name;
            MinWidth = 1000;
            MinHeight = 560;
            Settings.Shared.Place(this, "shot", 1240, 800);
            model = new ShotModel(shot, Settings.Shared.ShotHabits, ShotPast.Of(name, shot));
            stage = new ShotStage(model);
            Rail = new ShotRail(model, stage);
            tools = new ShotToolbar(model, stage);
            Beside = new ShotBackground(model);

            // Title bar
            ToolButton others = new ToolButton(Text.Get("Görüntüler"), Glyph.Picture, ShowOthers);
            Ui.Explain(others, Text.Get("Bütün ekran görüntülerini gösterir"));
            TextBlock title = Ui.Text(name, 15, FontWeights.Bold);
            title.MaxWidth = 300;
            title.ToolTip = name;
            undo = new ToolButton(Text.Get("Geri Al"), Glyph.Undo, Undo);
            redo = new ToolButton(Text.Get("Yinele"), Glyph.Redo, Redo);
            Ui.Explain(undo, Text.Get("Geri Al") + " (Ctrl+Z)");
            Ui.Explain(redo, Text.Get("Yinele") + " (Ctrl+Y)");
            show = new ToolButton(Text.Get("Klasörde Göster"), Glyph.Folder, delegate { ProjectStore.Reveal(file.Path); });
            save = HeadBar.Main(Text.Get("Kaydet"), Glyph.Save, Save, "Button");
            Ui.Explain(save, Text.Get("Ekran görüntülerinin klasörüne yeni bir dosya olarak kaydeder (Ctrl+S)"));
            copy = HeadBar.Main(Text.Get("Kopyala"), Glyph.Copy, Copy, "AccentButton");
            Ui.Explain(copy, Text.Get("Bitmiş hâlini panoya kopyalar (Ctrl+C)"));
            tellSaved = NewsOf(save, Text.Get("Kaydet"), Glyph.Save, Text.Get("Kaydedildi"));
            tellCopied = NewsOf(copy, Text.Get("Kopyala"), Glyph.Copy, Text.Get("Kopyalandı"));
            foreach (ToolButton t in new[] { others, undo, redo, show }) t.Height = HeadBar.ToolHeight;
            foreach (FrameworkElement e in new FrameworkElement[] { others, undo, redo, show, save, copy }) Clickable(Ui.Middle(e));
            bar = new HeadBar(Ui.Row(4, others, Ui.Margin(title, 8, 0, 14, 0), undo, redo), null, Ui.Row(8, show, save, copy))
            {
                Height = HeadBar.Room, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(HeadBar.Edge, 0, CaptionWidth + 16, 0)
            };
            bar.Give(ToolButton.Bare, undo, redo);
            bar.Give(ToolButton.Bare, show);
            bar.Give(ToolButton.Bare, others);
            Root.Children.Add(bar);

            // Content
            Grid workspace = new Grid { Margin = new Thickness(HeadBar.Edge, HeadBar.Room, HeadBar.Edge, HeadBar.Edge) };
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelWidth) });
            Grid well = new Grid { Margin = new Thickness(Theme.Gap, 0, Theme.Gap, 0) };
            well.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < 2; i++) well.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Border ground = new Border { Background = Theme.Well, CornerRadius = new CornerRadius(Theme.PanelRadius) };
            Grid.SetRowSpan(ground, 3);
            well.Children.Add(ground);
            well.Children.Add(stage);
            if (model.Before != null)
            {
                moments = new ShotMoments(model);
                Grid.SetRow(moments, 1);
                well.Children.Add(moments);
            }
            Grid.SetRow(tools, 2);
            well.Children.Add(tools);
            Border panel = Theme.Paint(new Border { CornerRadius = new CornerRadius(Theme.PanelRadius), Child = Beside }, Border.BackgroundProperty, Theme.Card);
            Grid.SetColumn(well, 1);
            Grid.SetColumn(panel, 2);
            foreach (UIElement e in new UIElement[] { Rail, well, panel }) workspace.Children.Add(e);
            Root.Children.Add(workspace);

            model.Changed += Update;
            Update();
            ShowFile();
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { e.Handled = React(e.Key, Keyboard.Modifiers, e.IsRepeat); };
            GotKeyboardFocus += delegate { isFocusFromKeys = InputManager.Current.MostRecentInputDevice is KeyboardDevice; };
            PreviewMouseDown += delegate { StopWriting(); };
            Loaded += delegate { Focus(); };
            Closed += delegate { stage.Close(); };
        }

        void Update()
        {
            undo.IsEnabled = model.CanUndo;
            redo.IsEnabled = model.CanRedo;
        }

        /// <summary>There is a new file.</summary>
        void ShowFile()
        {
            Ui.Show(show, file != null);
            if (file != null) Ui.Explain(show, System.IO.Path.GetFileName(file.Path));
            bar.UpdateLayout();             // it reckons with the widths of now
            bar.MakeRoom();
        }

        /// <summary>For a moment the button tells that it is done.</summary>
        Action NewsOf(Button button, string title, string glyph, string news)
        {
            // It is as wide as both of its words need it, so that nothing beside it moves.
            button.MinWidth = Math.Ceiling(Math.Max(HeadBar.WidthOf(title), HeadBar.WidthOf(news)));
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            timer.Tick += delegate
            {
                timer.Stop();
                HeadBar.Say(button, title, glyph);
            };
            Closed += delegate { timer.Stop(); };
            return delegate
            {
                timer.Stop();
                HeadBar.Say(button, news, Glyph.Check);
                timer.Start();
            };
        }

        /// <summary>The page of the library where all of them are, with this one chosen.</summary>
        void ShowOthers()
        {
            KadrajApp.ShowShot(File ?? System.IO.Path.Combine(ShotStore.Folder, name + ".png"));
        }

        // ------------------------------------------------------------------ Mouse and keyboard

        /// <summary>
        /// Whoever clicks elsewhere has finished writing, also if what was clicked does not take the focus. Colour and size of the tools
        /// belong to the text, though.
        /// </summary>
        void StopWriting()
        {
            if (stage.IsWriting)
            {
                if (!stage.IsMouseOver && !tools.IsMouseOver) stage.EndWriting();
                return;
            }
            UIElement field = Keyboard.FocusedElement as UIElement;
            if (!(field is TextBoxBase) || field.IsMouseOver) return;
            FocusManager.SetFocusedElement(this, null);
            Focus();
        }

        void Undo()
        {
            stage.EndWriting();
            model.Undo();
        }

        void Redo()
        {
            stage.EndWriting();
            model.Redo();
        }

        /// <summary>True if the key means something here.</summary>
        /// <param name="isHeld">It went down some time ago, and repeats itself.</param>
        public bool React(Key key, ModifierKeys modifiers, bool isHeld = false)
        {
            bool control = modifiers == ModifierKeys.Control;
            // Whoever writes has an undo and a clipboard of their own.
            bool isWriting = stage.IsWriting || Keyboard.FocusedElement is TextBoxBase;
            if (!isWriting && (stage.IsHolding || model.IsDragging))
            {
                // What the mouse holds must not become something else, or disappear, before it is let go.
                if (key == Key.Escape) stage.Cancel();
                return modifiers == ModifierKeys.None;
            }
            if (control && key == Key.S)
            {
                if (!isHeld) Save();
                return true;
            }
            if (isWriting) return false;
            if (control && key == Key.C)
            {
                if (!isHeld) Copy();
                return true;
            }
            if (control && key == Key.Z) model.Undo();
            else if (control && key == Key.Y || modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) model.Redo();
            else if (modifiers != ModifierKeys.None && modifiers != ModifierKeys.Shift || IsForControl(key)) return false;
            else if (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down)
            {
                int step = modifiers == ModifierKeys.Shift ? 10 : 1;
                if (stage.Nudge(key == Key.Left ? -step : key == Key.Right ? step : 0, key == Key.Up ? -step : key == Key.Down ? step : 0, isHeld)) return true;
                if (model.Before == null || key == Key.Up || key == Key.Down) return false;
                model.MoveBy(key == Key.Left ? -step : step, isHeld);
            }
            else if (modifiers != ModifierKeys.None) return false;
            else if (key >= Key.D1 && key <= Key.D5) Rail.Choose((ShotTool)(key - Key.D1));
            else if (key >= Key.NumPad1 && key <= Key.NumPad5) Rail.Choose((ShotTool)(key - Key.NumPad1));
            else
                switch (key)
                {
                    case Key.Delete:
                    case Key.Back:
                        if (model.IsCropping || model.Selected == null) return false;
                        if (!isHeld) model.RemoveSelected();
                        break;
                    case Key.Enter:
                        if (!model.IsCropping) return false;
                        model.ApplyCrop();
                        break;
                    case Key.Home:
                    case Key.End:
                        if (model.Before == null) return false;
                        model.GoBack(key == Key.Home ? model.Before.Length : 0);
                        break;
                    case Key.Escape:
                        if (model.IsCropping) model.CancelCrop();
                        else if (model.Selected != null) model.SelectedIndex = -1;
                        else return false;          // the window stays: something could be lost
                        break;
                    default: return false;
                }
            return true;
        }

        /// <summary>Somebody who goes from control to control with the Tab key wants to use them with the keys.</summary>
        bool IsForControl(Key key)
        {
            if (!isFocusFromKeys || !(Keyboard.FocusedElement is Control) || Keyboard.FocusedElement == this) return false;
            return key == Key.Space || key == Key.Enter || key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down;
        }

        // ------------------------------------------------------------------ The finished picture

        /// <summary>What is half done counts as it is seen.</summary>
        void Settle()
        {
            stage.EndWriting();
            model.ApplyCrop();
        }

        public void Copy()
        {
            Give(true);
        }

        public void Save()
        {
            Give(false);
        }

        /// <summary>What lies below the marks, to be called on another thread than that of the interface</summary>
        Func<Shot> Below(ShotEdit edit)
        {
            Shot shown = model.ShownBack == edit.Back ? model.Shot : null;      // otherwise it is still on its way
            return () => stage.Painter.Finish(shown ?? stage.Under(edit.Back), edit);
        }

        /// <summary>The painter must not be on the thread of the interface, and the marks must.</summary>
        Shot Marked(Shot below, ShotEdit edit)
        {
            ShotMarks.Paint(below, edit, new ShotLayout(edit, model.Shot.Width, model.Shot.Height), model.Unit);
            return below;
        }

        /// <summary>What was asked for: the picture as it was at that moment</summary>
        sealed class Wish
        {
            public bool ToClipboard;
            public ShotEdit Edit;
        }

        /// <summary>One after the other: whoever copies and saves in the same moment gets both.</summary>
        async void Give(bool toClipboard)
        {
            Settle();
            wishes.RemoveAll(w => w.ToClipboard == toClipboard);
            wishes.Add(new Wish { ToClipboard = toClipboard, Edit = model.Edit });
            if (IsWorking) return;
            IsWorking = true;
            List<string[]> problems = new List<string[]>();
            while (wishes.Count > 0)
            {
                Wish next = wishes[0];
                wishes.RemoveAt(0);
                string problem = await Fulfil(next.ToClipboard, next.Edit);
                if (problem != null) problems.Add(new[] { next.ToClipboard ? Text.Get("Görüntü kopyalanamadı") : Text.Get("Görüntü kaydedilemedi"), problem });
            }
            IsWorking = false;
            foreach (string[] p in problems) Dialog.Tell(this, p[0], p[1]);
            if (!closesLater) return;
            closesLater = false;
            Close();
        }

        /// <returns>Null = it worked; otherwise the reason</returns>
        async Task<string> Fulfil(bool toClipboard, ShotEdit edit)
        {
            try
            {
                Shot picture = Marked(await Task.Run(Below(edit)), edit);
                byte[] png = null, bitmap = null;
                if (toClipboard)
                {
                    await Task.Run(() => Parallel.Invoke(() => png = ShotStore.Png(picture), () => bitmap = ShotStore.Bitmap(picture)));
                    if (!Ui.CopyPicture(png, bitmap, picture.Width + "x" + picture.Height)) return Text.Get("Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene.");
                }
                else Keep(await Task.Run(() => ShotStore.SaveEdited(ShotStore.Png(picture), name, file)));
            }
            catch (Exception e)
            {
                return Describe(e);
            }
            model.Keep(edit);
            (toClipboard ? tellCopied : tellSaved)();
            KeepHabits();
            Settings.Shared.Save();
            return null;
        }

        void Keep(ShotStore.Written written)
        {
            file = written;
            ShowFile();
            if (Saved != null) Saved();
        }

        static string Describe(Exception e)
        {
            if (!(e is UserException)) CrashLog.Write(e);
            return UserException.Describe(e, Text.Get("Görüntü hazırlanamadı."));
        }

        /// <summary>Here and now, because the window closes. Null = it worked; otherwise the reason</summary>
        string SaveAtOnce()
        {
            try
            {
                ShotEdit edit = model.Edit;
                Shot picture = Marked(Task.Run(Below(edit)).GetAwaiter().GetResult(), edit);
                Keep(ShotStore.SaveEdited(ShotStore.Png(picture), name, file));
                model.Keep(edit);
                return null;
            }
            catch (Exception e)
            {
                return Describe(e);
            }
        }

        /// <summary>The computer is shut down: nobody can be asked any more.</summary>
        public void SaveInAHurry()
        {
            Settle();
            KeepHabits();
            if (model.HasNews) SaveAtOnce();
        }

        // ------------------------------------------------------------------ Closing

        void KeepHabits()
        {
            Settings.Shared.ShotHabits = model.Habits;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (IsWorking)
            {
                closesLater = e.Cancel = true;
                return;
            }
            stage.Cancel();
            Settle();
            if (model.HasNews)
            {
                int answer = Dialog.Ask(this, Text.Get("Değişiklikler kaydedilsin mi?"), Text.Get("Kaydetmezsen yaptıkların kaybolur. Ekran görüntüsünün kendisi değişmez."),
                    new[] { Text.Get("Kaydet"), Text.Get("Kaydetme"), Text.Get("Vazgeç") }, 2);
                string problem = answer == 0 ? SaveAtOnce() : null;
                if (problem != null) Dialog.Tell(this, Text.Get("Görüntü kaydedilemedi"), problem);
                if (answer == 2 || problem != null)
                {
                    e.Cancel = true;
                    return;
                }
            }
            KeepHabits();           // written together with the place of the window
            base.OnClosing(e);
        }
    }
}
