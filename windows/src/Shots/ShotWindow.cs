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
using Kadraj.Library;

namespace Kadraj.Shots
{
    /// <summary>
    /// The window for one screenshot: the picture, the tools below it, and beside it what it lies on. What is made of it goes to
    /// the clipboard or into a file of its own; the screenshot stays as it is.
    /// </summary>
    sealed class ShotWindow : KadrajWindow
    {
        const double PanelWidth = 300;

        readonly ShotModel model;
        readonly ShotStage stage;
        readonly ShotToolbar tools;
        readonly ShotMoments moments;
        readonly string name;
        readonly Button undo, redo, show, save, copy;
        readonly Action<string> tellSaved, tellCopied;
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
        public ShotToolbar Tools { get { return tools; } }
        /// <summary>Null if nobody knows what was seen before.</summary>
        public ShotMoments Moments { get { return moments; } }
        public ShotBackground Beside { get; private set; }
        public string File { get { return file == null ? null : file.Path; } }

        /// <param name="name">Of the screenshot, without folder and ending</param>
        public ShotWindow(Shot shot, string name) : base(name, ResizeMode.CanResize, 0.46)
        {
            this.name = name;
            MinWidth = 1000;
            MinHeight = 560;
            Settings.Shared.Place(this, "shot", 1240, 800);
            model = new ShotModel(shot, Settings.Shared.ShotHabits, ShotPast.Of(name, shot));
            stage = new ShotStage(model);
            tools = new ShotToolbar(model, stage);
            Beside = new ShotBackground(model);

            // Title bar
            TextBlock title = Ui.Text(name, 13, FontWeights.SemiBold);
            title.MaxWidth = 420;
            undo = Ui.IconButton(Glyph.Undo, Text.Get("Geri Al") + " (Ctrl+Z)", Undo);
            redo = Ui.IconButton(Glyph.Redo, Text.Get("Yinele") + " (Ctrl+Y)", Redo);
            show = Ui.IconButton(Glyph.Folder, Text.Get("Klasörde Göster"), delegate { ProjectStore.Reveal(file.Path); });
            save = Ui.Button(Text.Get("Kaydet"), Save, "Button", Glyph.Save);
            Ui.Explain(save, Text.Get("Ekran görüntülerinin klasörüne yeni bir dosya olarak kaydeder (Ctrl+S)"));
            copy = Ui.Button(Text.Get("Kopyala"), Copy, "AccentButton", Glyph.Copy);
            Ui.Explain(copy, Text.Get("Bitmiş hâlini panoya kopyalar (Ctrl+C)"));
            // What they tell afterwards is a little longer.
            save.MinWidth = 104;
            copy.MinWidth = 118;
            tellSaved = NewsOf(save, Text.Get("Kaydet"), Glyph.Save);
            tellCopied = NewsOf(copy, Text.Get("Kopyala"), Glyph.Copy);
            Stack left = Ui.Row(4, title, Ui.Margin(new Border(), 4, 0, 0, 0), undo, redo), right = Ui.Row(8, show, save, copy);
            left.HorizontalAlignment = HorizontalAlignment.Left;
            Stack bar = Ui.Row(12, Ui.Stretch(left), right);
            bar.Margin = new Thickness(18, 0, CaptionWidth + 12, 0);
            foreach (FrameworkElement e in new FrameworkElement[] { undo, redo, show, save, copy }) Clickable(Ui.Middle(e));
            TitleBar.Children.Insert(0, bar);

            // Content
            Grid workspace = new Grid { Margin = new Thickness(Theme.Gap, TitleHeight + 2, Theme.Gap, Theme.Gap) };
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelWidth + Theme.Gap) });
            workspace.RowDefinitions.Add(new RowDefinition());
            workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Border panel = Ui.Glass(Beside, Theme.PanelRadius, 0);
            panel.Margin = new Thickness(Theme.Gap, 0, 0, 0);
            Grid.SetRow(tools, 2);
            Grid.SetColumn(panel, 1);
            Grid.SetRowSpan(panel, 3);
            workspace.Children.Add(stage);
            if (model.Before != null)
            {
                moments = new ShotMoments(model);
                Grid.SetRow(moments, 1);
                workspace.Children.Add(moments);
            }
            workspace.Children.Add(tools);
            workspace.Children.Add(panel);
            Root.Children.Add(workspace);

            model.Changed += Update;
            Update();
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
            Ui.Show(show, file != null);
        }

        /// <summary>For a moment the button tells that it is done.</summary>
        Action<string> NewsOf(Button button, string title, string glyph)
        {
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            timer.Tick += delegate
            {
                timer.Stop();
                Ui.SetContent(button, title, glyph);
            };
            Closed += delegate { timer.Stop(); };
            return delegate(string news)
            {
                timer.Stop();
                Ui.SetContent(button, news, Glyph.Check);
                timer.Start();
            };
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
            else if (key >= Key.D1 && key <= Key.D5) tools.Choose((ShotTool)(key - Key.D1));
            else if (key >= Key.NumPad1 && key <= Key.NumPad5) tools.Choose((ShotTool)(key - Key.NumPad1));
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
                else file = await Task.Run(() => ShotStore.SaveEdited(ShotStore.Png(picture), name, file));
            }
            catch (Exception e)
            {
                return Describe(e);
            }
            model.Keep(edit);
            Update();
            (toClipboard ? tellCopied : tellSaved)(toClipboard ? Text.Get("Kopyalandı") : Text.Get("Kaydedildi"));
            KeepHabits();
            Settings.Shared.Save();
            return null;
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
                file = ShotStore.SaveEdited(ShotStore.Png(picture), name, file);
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
