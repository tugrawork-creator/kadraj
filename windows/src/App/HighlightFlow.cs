using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Highlights;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;
using Keys = System.Windows.Input.Key;

namespace Kadraj.App
{
    static partial class UiTest
    {
        static void Invoke(UIElement element)
        {
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(element).GetPattern(PatternInterface.Invoke)).Invoke();
            Wait(30);
        }

        /// <summary>The button that says exactly this</summary>
        static ButtonBase Named(DependencyObject root, string name)
        {
            return All<ButtonBase>(root).FirstOrDefault(b => b.IsVisible && TextOf(b) == name);
        }

        /// <summary>A recording in the library of this test. Nothing is heard when it is played.</summary>
        static Project AddGame(string name, Action<string> film, params double[] marks)
        {
            ProjectStore store = ProjectStore.Shared;
            Project p = Project.New(name, HighlightTest.Ends, new ScreenSource { File = "screen.mp4", PixelWidth = HighlightTest.Width, PixelHeight = HighlightTest.Height, HasSystemAudio = true, Game = true }, null);
            p.Audio.SystemMuted = p.Audio.MicMuted = true;
            string own = store.FolderOf(p);
            Directory.CreateDirectory(own);
            film(Path.Combine(own, "screen.mp4"));
            RecordingEvents events = new RecordingEvents();
            events.Marks.AddRange(marks);
            events.Save(Path.Combine(own, Project.EventsFileName));
            File.WriteAllText(Path.Combine(own, Project.FileName), p.ToText());
            store.Reload();
            return store.Projects.Find(x => x.Id == p.Id);
        }

        static HighlightsWindow OpenHighlights(Project p)
        {
            KadrajApp.OpenHighlights(p);
            HighlightsWindow w = Application.Current.Windows.OfType<HighlightsWindow>().First(x => x.Model.Recording.Id == p.Id);
            Wait(50);
            return w;
        }

        /// <summary>Everything that is to be seen is there.</summary>
        static bool IsDrawn(HighlightsWindow w)
        {
            return WaitFor(() => !w.Preview.IsLoading && w.Cards.All(c => c.HasPicture) && w.Strip.Wanted.All(t => w.Pictures.At(t) != null), 20000) && w.Preview.LoadError == null;
        }

        static string Say(IEnumerable<Highlight> moments)
        {
            return string.Join(", ", moments.Select(h => Math.Round(h.From, 1) + "-" + Math.Round(h.Until, 1) + " (" + Math.Round(h.Best, 1) + ") " + h.Reasons));
        }

        /// <summary>
        /// "--ui-highlights": a made-up game, its best moments, and the clips that are made of them. Nothing is seen or heard, and
        /// the clipboard of the user stays as it is.
        /// </summary>
        /// <param name="existing">The folder of a recording: only pictures of its best moments are made. It is only read.</param>
        public static int HighlightFlow(string output, string existing)
        {
            Start(output);
            Dialog.Robot = (title, buttons) => 0;
            ProjectStore store = ProjectStore.Shared;
            Directory.CreateDirectory(store.Root);
            if (existing != null)
            {
                ShowHighlights(existing);
                return Finish();
            }
            Project p = AddGame("Oyun", film => Task.Run(delegate { using (Gpu gpu = new Gpu()) HighlightTest.WriteGame(gpu, film); }).Wait(), 25);
            string own = store.FolderOf(p);

            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(300);
            Console.WriteLine("Aramak");
            Choose(Item(library.MenuFor(p), Text.Get("En İyi Anlar…")));
            HighlightsWindow w = Open<HighlightsWindow>();
            Check(w != null && w.Search.IsRunning && w.Cards.Count == 0 && w.Model.Clip == null && Says(w, Text.Get("En iyi anların aranıyor…")), "kütüphaneden açıldı, hemen arıyor");
            Shoot(w, "highlights-listening");
            Check(WaitFor(() => w.Model.Moments.Count > 0, 30000), "ilk liste: " + Say(w.Model.Moments));
            Highlight mark = w.Model.Moments[0];
            Check(mark.Reasons == HighlightReason.Mark && w.Model.Selected == mark && w.Player.Clip != null && !w.Player.IsPlaying, "işaret en başta, kendiliğinden oynamıyor");
            if (w.Search.IsRunning) Shoot(w, "highlights-reading");
            Check(WaitFor(() => w.Search.IsComplete, 90000) && w.Search.Problem == null, "bitti " + w.Search.Problem);
            // Not every Windows can read what stands on the screen.
            bool canRead = w.Model.Moments.Count == 3;
            mark = w.Model.Moments[0];
            Check(string.Join(" ", w.Model.Moments.Select(h => h.Reasons)) == (canRead ? "Mark News Game" : "Mark Game"), Say(w.Model.Moments));
            Check(w.Cards.Count == w.Model.Moments.Count && IsDrawn(w), "kartların ve filmin resimleri geldi");
            Shoot(w, "highlights");

            Console.WriteLine("Bakmak");
            Highlight second = w.Model.Moments[1];
            Invoke(w.Cards[1]);
            Check(w.Model.Selected == second && w.Player.IsPlaying && WaitFor(() => w.Player.Time > 0.4, 8000), "karta tıklayınca oynuyor: " + w.Player.Time);
            w.React(Keys.Space, ModifierKeys.None);
            double time = w.Player.Time;
            Wait(200);
            Check(!w.Player.IsPlaying && w.Player.Time == time, "boşluk durduruyor");
            w.React(Keys.Right, ModifierKeys.None);
            Check(IsNear(w.Player.Time, time + 1, 0.001), "sağ ok bir saniye ileri: " + w.Player.Time);
            w.React(Keys.Up, ModifierKeys.None);
            Check(w.Model.Selected == mark && w.Player.IsPlaying, "yukarı ok bir öncekini oynatıyor");
            w.React(Keys.Space, ModifierKeys.None);
            w.React(Keys.Down, ModifierKeys.None);
            w.React(Keys.Space, ModifierKeys.None);
            w.Player.Seek(3);
            Press(Button(w.Shapes, "Dikey"));
            Check(w.Model.Shape == ClipShape.Upright && IsNear(w.Player.Time, 3, 0.001) && !w.Player.IsPlaying && w.Stage.Place.Height > 0, "dikey olunca aynı yerde kalıyor");
            Check(IsDrawn(w) && WaitFor(() => { w.UpdateLayout(); return w.Stage.Place.Height > 1.6 * w.Stage.Place.Width; }, 3000), "dikey görünüyor: " + w.Stage.Place);
            Wait(300);
            Shoot(w, "highlights-upright");

            Console.WriteLine("Klip yapmak");
            Press(Button(w, "Klip Yap"));
            Check(w.IsMaking || store.Projects.Count == 2, "yapılıyor");
            Check(WaitFor(() => !w.IsMaking, 20000) && store.Projects.Count == 2, "kütüphanede");
            Project clip = store.Projects.Find(x => x.Id != p.Id);
            Check(clip.Name == HighlightClips.NameOf(p, 2, true) && clip.OutputDuration < 60 && IsNear(clip.OutputDuration, w.Player.Duration, 0.001), clip.Name + ", " + clip.OutputDuration.ToString("0.0") + " sn");
            Wait(300);
            Check(Says(w, Text.Format("“%@” kütüphanende", clip.Name)), "söyleniyor");
            Shoot(w, "highlights-made");
            // Not a second time, also after something else was looked at.
            w.React(Keys.Up, ModifierKeys.None);
            w.React(Keys.Down, ModifierKeys.None);
            w.React(Keys.Space, ModifierKeys.None);
            w.React(Keys.Enter, ModifierKeys.None);
            Wait(200);
            Check(!w.IsMaking && store.Projects.Count == 2 && !w.Player.IsPlaying, "ikinci kez yapılmıyor");
            Press(Button(w, "Düzenle"));
            EditorWindow editor = Open<EditorWindow>();
            Check(editor != null && editor.Model.Project.Id == clip.Id, "düzenleyicide açılıyor");
            editor.Close();
            Press(Button(w.Shapes, "Yatay"));

            Console.WriteLine("Birden çok an");
            Press(w.Cards[1].Circle);
            Check(w.Model.TickedCount == 1 && !w.Model.IsJoined && w.Model.Selected == second && !w.Player.IsPlaying, "biri seçili");
            Press(w.Cards[0].Circle);
            Check(w.Model.IsJoined && w.Model.Clip.Clips.Count == 2 && w.Model.Clip.Clips[0].SourceStart < w.Model.Clip.Clips[1].SourceStart && IsNear(w.Player.Duration, w.Model.TickedLength, 0.001), "ikisi tek video: " + w.Player.Duration);
            string join = Text.Format("%lld Anı Birleştir", 2);
            Check(Named(w, join) != null && IsDrawn(w), join);
            Wait(300);
            Shoot(w, "highlights-joined");
            // Not every display is wide. The buttons take a row of their own then.
            Size size = new Size(w.Width, w.Height);
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            Wait(200);
            ButtonBase make = Named(w, join);
            Point corner = make.TranslatePoint(new Point(make.ActualWidth, 0), w.Shapes);
            Check(corner.Y > w.Shapes.ActualHeight && make.TranslatePoint(new Point(make.ActualWidth, 0), w).X < w.Cards[0].TranslatePoint(new Point(), w).X && IsDrawn(w), "dar pencerede düğmeler alt satırda");
            Wait(200);
            Shoot(w, "highlights-small");
            w.Width = size.Width;
            w.Height = size.Height;
            Wait(100);
            Press(Named(w, join));
            Check(WaitFor(() => !w.IsMaking, 20000) && store.Projects.Count == 3 && store.Projects.Any(x => x.Name == HighlightClips.NameOf(p, 0, false) && x.Clips.Count == 2), "birleşik klip kütüphanede");
            Invoke(w.Cards[1]);
            Check(!w.Model.IsJoined && w.Model.TickedCount == 2 && Named(w, Text.Get("Klip Yap")) != null && Has(w, "Hepsini İzle"), "karta bakarken seçilenler kalıyor");
            Press(Button(w, "Hepsini İzle"));
            Check(w.Model.IsJoined && w.Player.IsPlaying, "yeniden birlikte");
            Press(Button(w, "Seçimi temizle (Esc)"));
            Check(w.Model.TickedCount == 0 && !w.Player.IsPlaying && w.Player.Clip == w.Model.Clip, "seçim temizlendi");
            Press(Button(w, "60 sn Özet"));
            Check(w.Model.TickedCount == w.Model.Moments.Count && w.Model.TickedLength <= HighlightModel.Minute && w.Player.IsPlaying, "özet: " + w.Model.TickedCount + " an, " + w.Model.TickedLength.ToString("0.0") + " sn");
            w.React(Keys.Escape, ModifierKeys.None);
            Check(w.Model.TickedCount == 0 && w.IsVisible, "Esc seçimi temizliyor, pencere duruyor");

            Console.WriteLine("Kendi anı");
            double free = Enumerable.Range(12, 70).Select(i => (double)i).First(t => w.Model.Moments.All(h => t < h.From - 1 || t > h.Until + 1));
            int count = w.Model.Moments.Count;
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(free), 100));
            Highlight mine = w.Model.Selected;
            Check(HighlightModel.IsOwn(mine) && IsNear(mine.Best, free, 0.2) && w.Model.Moments.Count == count + 1 && w.Player.IsPlaying, "nabızda bir yere tıklayınca orası: " + Say(new[] { mine }));
            w.Player.Pause();
            IsDrawn(w);
            Wait(300);
            Shoot(w, "highlights-own");
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(second.Best), 100));
            Check(w.Model.Selected == second, "bulunmuş bir ana tıklayınca o");
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(free), 100));
            Check(w.Model.Moments.Count == count + 1, "bakınılan yer listeyi doldurmuyor");
            mine = w.Model.Selected;
            w.Player.Pause();

            Console.WriteLine("Başı ve sonu");
            double from = mine.From, until = mine.Until, place = w.Strip.PlaceOf(from);
            w.Strip.Press(place - 3);
            w.Strip.Move(place + 40);
            Check(mine.From > from + 0.5 && mine.Until == until && w.Player.Time == 0 && !w.Player.IsPlaying, "başı taşındı: " + Say(new[] { mine }));
            Wait(150);
            Shoot(w, "highlights-stretching");
            w.Strip.Release();
            place = w.Strip.PlaceOf(until);
            w.Strip.Press(place + 3);
            w.Strip.Move(place - 5000);
            Check(IsNear(mine.Until - mine.From, HighlightModel.Shortest, 0.001), "en az bir saniye kalıyor");
            w.Strip.Move(w.Strip.PlaceOf(until) + 60);
            w.Strip.Release();
            Check(mine.Until > until, "uzatılabiliyor: " + Say(new[] { mine }));
            w.Player.Seek(2);
            double beginning = mine.From;
            w.React(Keys.I, ModifierKeys.None);
            Check(IsNear(mine.From, beginning + 2, 0.001) && w.Player.Time == 0, "I: buradan başlıyor");
            w.Player.Seek(3);
            w.React(Keys.O, ModifierKeys.None);
            Check(IsNear(mine.Until, mine.From + 3, 0.001), "O: burada bitiyor");
            w.Strip.Press(w.Strip.PlaceOf(mine.From + 1));
            w.Strip.Release();
            Check(IsNear(w.Player.Time, 1, 0.1), "filmde bir yere tıklayınca orası: " + w.Player.Time);

            Console.WriteLine("Discord");
            Ui.Copied = null;
            ChatCopy chat = ChatCopy.Shared;
            w.React(Keys.C, ModifierKeys.Control);
            Check(WaitFor(() => chat.IsRunning || chat.Ready != null, 20000), "hazırlanıyor");
            Wait(200);
            if (chat.IsRunning) Shoot(w, "highlights-chat-running");
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == chat.Path && chat.Ready.Bytes < 20 * Exporter.Megabyte, "panoda: " + chat.Problem);
            Wait(300);
            Check(Says(w, Text.Get("Panoda, yapıştırman yeter")), "ne yapacağı yazıyor");
            Shoot(w, "highlights-chat");
            Check(store.Projects.Count == 4, "klibi de kütüphanede");
            w.Stage.Quiet();
            Wait(500);
            Check(chat.Ready == null && !Says(library, Text.Get("Tamam")), "kütüphane bir daha söylemiyor");

            Console.WriteLine("Yeniden açmak");
            w.Close();
            Wait(100);
            Check(Open<HighlightsWindow>() == null, "kapandı");
            Stopwatch clock = Stopwatch.StartNew();
            w = OpenHighlights(p);
            Check(w.Search.IsComplete && !w.Search.IsRunning && w.Cards.Count == count && w.Model.Moments.All(h => !HighlightModel.IsOwn(h)), "yeniden aranmıyor: " + clock.ElapsedMilliseconds + " ms");
            Check(OpenHighlights(p) == w, "ikinci pencere açılmıyor");
            // What is cut out of the recording in the editor is not in its best moments, either.
            Project changed = Json.Copy(store.Latest(p));
            Highlight last = w.Model.Moments[count - 1];
            changed.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = last.From - 1 } };
            store.Save(changed);
            w.LookAgain();
            Check(w.Cards.Count == count - 1 && !w.Model.Moments.Contains(last), "kesilen yer listeden çıkıyor");
            Point gone = new Point(w.Pulse.PlaceOf(last.Best + 2), 60);
            w.Pulse.Hover(gone);
            w.Pulse.Click(gone);
            Check(w.Cards.Count == count - 1 && Says(w, Text.Get("Burayı düzenlerken kesmişsin")), "oraya tıklayınca neden çıkmadığı söyleniyor");
            IsDrawn(w);
            Wait(200);
            Shoot(w, "highlights-cut");
            changed.Clips = Json.Copy(p).Clips;
            store.Save(changed);
            w.LookAgain();
            Check(w.Cards.Count == count && w.Model.Moments.Contains(last), "geri gelince listede de geri geliyor");
            w.Close();

            Console.WriteLine("Gizlenince ve silinince");
            string film2 = Path.Combine(own, "screen.mp4");
            Project other = AddGame("Başka oyun", film => File.Copy(film2, film));
            w = OpenHighlights(other);
            Check(w.Search.IsRunning, "arıyor");
            w.Hide();
            Wait(50);
            Check(!w.Search.IsRunning, "pencere gizlenince duruyor");
            w.Reveal();
            Wait(50);
            Check(w.Search.IsRunning && WaitFor(() => w.Model.Moments.Count > 0, 30000), "görününce sürüyor");
            Invoke(w.Cards[0]);
            WaitFor(() => w.Player.Time > 0.2, 5000);
            string folderOfOther = store.FolderOf(other);
            clock.Restart();
            Check(store.Delete(other) && !Directory.Exists(folderOfOther) && !w.IsVisible, "kayıt silindi, pencere kapandı: " + clock.ElapsedMilliseconds + " ms");

            Console.WriteLine("Bulunamayınca");
            Project calm = AddGame("Sakin oyun", film => File.Copy(film2, film));
            HighlightNotes.Save(store.FolderOf(calm), calm, new HighlightReport { Curve = Enumerable.Range(0, 60).Select(i => (float)(0.1 + 0.1 * Math.Sin(i / 5.0))).ToArray() });
            w = OpenHighlights(calm);
            Check(w.Cards.Count == 0 && Says(w, Text.Get("Öne çıkan bir an bulamadım")) && !Button(w, "Klip Yap").IsEnabled, "söyleniyor");
            Wait(200);
            Shoot(w, "highlights-nothing");
            double wide = w.Stage.ActualWidth;
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(30), 100));
            Check(w.Cards.Count == 1 && w.Player.IsPlaying && !Says(w, Text.Get("Öne çıkan bir an bulamadım")), "yine de bir an seçilebiliyor");
            w.UpdateLayout();
            Check(wide > w.ActualWidth - 60 && w.Stage.ActualWidth < wide - 300 && w.Cards[0].ActualWidth > 300, "boş liste yer kaplamıyor, dolunca geliyor");
            w.Close();
            Project lost = AddGame("Kayıp film", film => { });
            w = OpenHighlights(lost);
            Check(WaitFor(() => w.Search.Problem != null, 10000) && Says(w, Text.Get("Kayda bakılamadı")) && Has(w, "Tekrar Dene"), "film yoksa: " + w.Search.Problem);
            Wait(100);
            Shoot(w, "highlights-problem");
            File.Copy(film2, Path.Combine(store.FolderOf(lost), "screen.mp4"));
            Press(Button(w, "Tekrar Dene"));
            Check(WaitFor(() => w.Model.Moments.Count > 0, 30000) && w.Search.Problem == null, "yeniden denenebiliyor");
            w.Close();
            Check(!library.MenuFor(clip).Items.OfType<MenuItem>().Any(i => (string)i.Header == Text.Get("En İyi Anlar…")), "kısa bir klipte menüde yok");
            library.Close();
            return Finish();
        }

        /// <summary>How smoothly it plays, and how busy the thread of the interface is with it</summary>
        static void CountPictures(HighlightsWindow w, string when)
        {
            int count = 0;
            long longest = 0;
            Stopwatch clock = Stopwatch.StartNew();
            Action seen = delegate
            {
                count++;
                longest = Math.Max(longest, clock.ElapsedMilliseconds);
                clock.Restart();
            };
            w.Player.Toggle();
            if (!w.Player.IsPlaying) w.Player.Toggle();
            WaitFor(() => w.Player.Time > 0.3, 5000);
            w.Player.Moved += seen;
            clock.Restart();
            TimeSpan busy = OwnTime();
            Wait(3000);
            busy = OwnTime() - busy;
            w.Player.Moved -= seen;
            w.Player.Pause();
            Console.WriteLine("  " + when + " saniyede " + count / 3 + " kare, en uzun ara " + longest + " ms, arayüz " + Math.Round(busy.TotalMilliseconds / 30) + "% meşgul");
        }

        /// <summary>How long this thread has worked so far</summary>
        static TimeSpan OwnTime()
        {
            long created, ended, kernel, user;
            return GetThreadTimes(GetCurrentThread(), out created, out ended, out kernel, out user) ? TimeSpan.FromTicks(kernel + user) : TimeSpan.Zero;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GetThreadTimes(IntPtr thread, out long created, out long ended, out long kernel, out long user);

        /// <summary>Pictures of the window with a real recording, for the eye. The film gets a second name in the library of the test.</summary>
        static void ShowHighlights(string existing)
        {
            ProjectStore store = ProjectStore.Shared;
            Project p = Project.FromText(File.ReadAllText(Path.Combine(existing, Project.FileName)));
            p.Audio.SystemMuted = p.Audio.MicMuted = true;
            string own = store.FolderOf(p);
            Directory.CreateDirectory(own);
            foreach (string file in Directory.GetFiles(existing))
            {
                string name = Path.GetFileName(file), there = Path.Combine(own, name);
                if (name == Project.FileName || name == HighlightNotes.FileName || File.Exists(there)) continue;
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) File.Copy(file, there);
                else Files.Link(file, there);
            }
            File.WriteAllText(Path.Combine(own, Project.FileName), p.ToText());
            store.Reload();
            Stopwatch clock = Stopwatch.StartNew();
            HighlightsWindow w = OpenHighlights(store.Projects.Find(x => x.Id == p.Id));
            Console.WriteLine("  açıldı: " + clock.ElapsedMilliseconds + " ms");
            WaitFor(() => w.Search.Progress > 0.3 || w.Search.Found != null, 20000);
            Shoot(w, "real-listening");
            WaitFor(() => w.Model.Moments.Count > 0 || w.Search.IsComplete, 60000);
            Console.WriteLine("  ilk liste: " + clock.ElapsedMilliseconds + " ms, " + Say(w.Model.Moments));
            WaitFor(() => !w.Preview.IsLoading, 20000);
            Console.WriteLine("  önizleme: " + clock.ElapsedMilliseconds + " ms" + (w.Search.IsRunning ? ", okuma sürerken" : ""));
            CountPictures(w, "okuma sürerken");
            Shoot(w, "real-reading");
            WaitFor(() => w.Search.IsComplete, 300000);
            Console.WriteLine("  son liste: " + clock.ElapsedMilliseconds + " ms, " + Say(w.Model.Moments));
            Check(w.Model.Moments.Count > 0 && IsDrawn(w), "resimler geldi: " + clock.ElapsedMilliseconds + " ms");
            Wait(1200);
            Shoot(w, "real");
            Invoke(w.Cards[Math.Min(1, w.Cards.Count - 1)]);
            WaitFor(() => w.Player.Time > 2, 8000);
            w.Pulse.Hover(new Point(w.Pulse.PlaceOf(w.Model.Recording.Duration * 0.8), 60));
            Shoot(w, "real-playing");
            w.Pulse.Hover(null);
            CountPictures(w, "okuma bitince");
            w.Player.Pause();
            Press(Button(w.Shapes, "Dikey"));
            IsDrawn(w);
            w.Player.Seek(w.Player.Duration * 0.6);
            Wait(1500);
            Shoot(w, "real-upright");
            Press(Button(w.Shapes, "Yatay"));
            for (int i = 0; i < Math.Min(3, w.Cards.Count); i++) Press(w.Cards[i].Circle);
            IsDrawn(w);
            Wait(1500);
            Shoot(w, "real-joined");
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            Wait(800);
            Shoot(w, "real-small");
            w.Close();
        }
    }
}
