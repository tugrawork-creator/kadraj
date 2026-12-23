using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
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

        /// <summary>Leaves three seconds of the chosen moment. GitHub's machines have no graphics card and need minutes for a whole one.</summary>
        static void Shorten(HighlightsWindow w)
        {
            Highlight h = w.Model.Selected;
            w.Model.Stretch(h, h.Best - 1.5, h.Best + 1.5);
        }

        /// <summary>When a stream is over, somebody looks for its best moments by themself.</summary>
        static void AfterAStream(Project p)
        {
            Console.WriteLine("Yayından sonra");
            int count = -1, calls = 0;
            StreamMoments moments = new StreamMoments(delegate(Guid id, int n) { calls++; count = id == p.Id ? n : -1; });
            moments.Look(p);
            Check(moments.IsRunning && calls == 0, "yayın bitince kendiliğinden arıyor");
            // Another recording begins.
            moments.Rest(true);
            Wait(400);
            Check(!moments.IsRunning && calls == 0, "yeni kayıt sırasında bekliyor");
            moments.Rest(false);
            Check(moments.IsRunning && WaitFor(() => calls > 0, 30000) && calls == 1 && count >= 1, "sonra yeniden arayıp haber veriyor: " + count + " an");
            moments.Rest(false);
            Check(!moments.IsRunning, "bir kez yetiyor");
            moments.Look(p);
            moments.Forget(Guid.NewGuid());
            Check(moments.IsRunning, "başka bir kayıt silinince sürüyor");
            moments.Forget(p.Id);
            Wait(400);
            Check(!moments.IsRunning && calls == 1, "kullanıcı kendisi bakınca ya da silince susuyor");
            Check(!File.Exists(Path.Combine(ProjectStore.Shared.FolderOf(p), HighlightNotes.FileName)), "ekran okunmadan bitmiş sayılmıyor");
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
            // Whoever plays with friends gives long names.
            Project p = AddGame("Cumartesi gecesi arkadaşlarla uzun kampanya turu, ikinci bölüm", film => Task.Run(delegate { using (Gpu gpu = new Gpu()) HighlightTest.WriteGame(gpu, film); }).Wait(), 25);
            string own = store.FolderOf(p);
            AfterAStream(p);

            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(300);
            Console.WriteLine("Aramak");
            Check(Item(library.MenuFor(p), Text.Get("En İyi Anlar…")) != null, "sağ tık menüsünde var");
            Press(Button(library, "En İyi Anlar"));
            HighlightsWindow w = Open<HighlightsWindow>();
            Check(w != null && w.Search.IsRunning && w.Cards.Count == 0 && w.Model.Clip == null && Says(w, Text.Get("En iyi anların aranıyor…")), "kütüphanedeki karttan açıldı, hemen arıyor");
            Shoot(w, "highlights-listening");
            Check(!w.Pulse.IsEnabled && !w.React(Keys.Down, ModifierKeys.None), "dinlenirken nabza tıklanamıyor");
            Check(WaitFor(() => w.Model.Moments.Count > 0, 30000), "ilk liste: " + Say(w.Model.Moments));
            Check(w.Pulse.IsEnabled && Ui.Announced == Text.Format("%lld an bulundu", w.Model.Moments.Count), "ekran okuyucuya söyleniyor: " + Ui.Announced);
            Highlight mark = w.Model.Moments[0];
            Check(mark.Reasons == HighlightReason.Mark && w.Model.Selected == mark && w.Player.Clip != null && !w.Player.IsPlaying, "işaret en başta, kendiliğinden oynamıyor");
            Check(All<ButtonBase>(w).Any(b => b.IsVisible && b.Focusable && AutomationProperties.GetName(b) == Text.Get("Oynat (Boşluk)")), "oynatma düğmesinin adı baştan var");
            if (w.Search.IsRunning) Shoot(w, "highlights-reading");
            Check(WaitFor(() => w.Search.IsComplete, 90000) && w.Search.Problem == null, "bitti " + w.Search.Problem);
            // Not every Windows can read what stands on the screen.
            bool canRead = w.Model.Moments.Count == 3;
            mark = w.Model.Moments[0];
            Check(string.Join(" ", w.Model.Moments.Select(h => h.Reasons)) == (canRead ? "Mark News Game" : "Mark Game"), Say(w.Model.Moments));
            Check(w.Cards.Count == w.Model.Moments.Count && IsDrawn(w), "kartların ve filmin resimleri geldi");
            Check(w.Cards.Select((c, i) => AutomationProperties.GetName(c.Circle).StartsWith(i + 1 + ". ") && AutomationProperties.GetItemStatus(c) == (i == 0 ? Text.Get("Seçili") : "")).All(x => x), "dairelerin adı anın adı: " + AutomationProperties.GetName(w.Cards[0].Circle));
            Shoot(w, "highlights");
            RingsAreWhole(w, w, "en iyi anlar");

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
            // As if one had been found in the picture
            Check(!Has(w.Shapes, "Yüzün üstte"), "yüz yoksa düğmesi de yok");
            w.Model.FoundFace = new Crop { X = 0.02, Y = 0.7, Width = 0.18, Height = 0.24 };
            Check(Has(w.Shapes, "Yüzün üstte") && IsDrawn(w), "yüz bulununca üstte duruyor, düğmesi geliyor");
            Wait(300);
            Shoot(w, "highlights-face");
            string with = w.Model.Key;
            Press(Button(w.Shapes, "Yüzün üstte"));
            Check(!w.Model.ShowsFace && w.Model.Key != with && Has(w.Shapes, "Yüzün üstte"), "istenmezse yalnızca oyun");
            w.React(Keys.D3, ModifierKeys.None);
            Check(w.Model.Shape == ClipShape.UprightWhole && !Has(w.Shapes, "Yüzün üstte"), "3: kırpmadan dikey");
            w.React(Keys.D2, ModifierKeys.None);
            w.Model.ShowsFace = true;
            w.Model.FoundFace = null;
            Check(w.Model.Shape == ClipShape.Upright && !w.Model.HasFace, "2: dikey");

            Console.WriteLine("Klip yapmak");
            Press(Button(w, "Klip Yap"));
            Check(w.IsMaking || store.Projects.Count == 2, "yapılıyor");
            Check(WaitFor(() => !w.IsMaking, 20000) && store.Projects.Count == 2, "kütüphanede");
            Project clip = store.Projects.Find(x => x.Id != p.Id);
            Check(clip.Name == HighlightClips.NameOf(p, 2, true) && clip.OutputDuration < 60 && IsNear(clip.OutputDuration, w.Player.Duration, 0.001), clip.Name + ", " + clip.OutputDuration.ToString("0.0") + " sn");
            Wait(300);
            Check(Says(w, Text.Get("Klip kütüphanende")) && Says(w, clip.Name) && Ui.Announced.StartsWith(Text.Get("Klip kütüphanende")), "söyleniyor: " + Ui.Announced);
            Check(w.Cards[1].SaysClip && !w.Cards[0].SaysClip && w.Cards[1].Words.EndsWith(Text.Get("Klip")), "kartında yazıyor: " + w.Cards[1].Words);
            Shoot(w, "highlights-made");
            // Not a second time, also after something else was looked at.
            w.React(Keys.Up, ModifierKeys.None);
            Wait(500);
            Check(!w.Stage.News.IsVisible, "başka bir ana geçince söylenen kalkıyor");
            w.React(Keys.Down, ModifierKeys.None);
            w.React(Keys.Space, ModifierKeys.None);
            w.React(Keys.Enter, ModifierKeys.None);
            Wait(200);
            Check(!w.IsMaking && store.Projects.Count == 2 && !w.Player.IsPlaying, "ikinci kez yapılmıyor");
            Press(Button(w, "Düzenle"));
            EditorWindow editor = Open<EditorWindow>();
            Check(editor != null && editor.Model.Project.Id == clip.Id && editor.Export == null, "düzenleyicide açılıyor");
            editor.Close();
            Press(Button(w.Stage, "Dışa Aktar"));
            editor = Open<EditorWindow>();
            Check(editor != null && editor.Model.Project.Id == clip.Id && WaitFor(() => editor.Export != null, 20000), "bir düğmeyle dışa aktarma sayfasında");
            editor.Close();
            // Whoever has changed it since does not get that one for what is seen here.
            KadrajApp.OpenEditor(clip);
            editor = Open<EditorWindow>();
            editor.Model.Update("kısalt", q => q.Clips[0].SourceEnd -= 2);
            w.LookAgain();
            Press(Button(w, "Klip Yap"));
            Check(WaitFor(() => !w.IsMaking, 20000) && store.Projects.Count == 3, "düzenleyicide değişen klibin yerine yenisi yapılıyor");
            Project anew = store.Projects.Find(x => x.Id != p.Id && x.Id != clip.Id);
            Check(anew != null && anew.Name != clip.Name && IsNear(anew.OutputDuration, w.Player.Duration, 0.001), "görünen klip: " + (anew == null ? "yok" : anew.Name + ", " + anew.OutputDuration.ToString("0.0") + " sn"));
            editor.Close();
            store.Delete(anew);
            Press(Button(w.Shapes, "Yatay"));

            Console.WriteLine("Birden çok an");
            Press(w.Cards[1].Circle);
            Check(w.Model.TickedCount == 1 && !w.Model.IsJoined && w.Model.Selected == second && !w.Player.IsPlaying, "biri seçili");
            Press(w.Cards[0].Circle);
            Check(w.Model.IsJoined && w.Model.Clip.Clips.Count == 2 && w.Model.Clip.Clips[0].SourceStart < w.Model.Clip.Clips[1].SourceStart && IsNear(w.Player.Duration, w.Model.TickedLength, 0.001), "ikisi tek video: " + w.Player.Duration);
            string join = Text.Format("%lld Andan Tek Klip Yap", 2);
            Check(Named(w, join) != null && IsDrawn(w), join);
            Wait(300);
            Shoot(w, "highlights-joined");
            // Not every display is wide. Then the bar gives up words, but no button.
            Size size = new Size(w.Width, w.Height);
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            Wait(200);
            ButtonBase make = Named(w, join), send = Named(w, Text.Get("Hepsini Discord için Kopyala"));
            Func<FrameworkElement, Rect> place_ = e => new Rect(e.TranslatePoint(new Point(), w), e.RenderSize);
            Check(make != null && send != null && place_(send).Right < place_(make).Left && place_(make).Right < w.ActualWidth && place_(w.Shapes).Bottom < place_(w.Pulse).Top && IsDrawn(w), "dar pencerede de her şey yerinde");
            Wait(200);
            Shoot(w, "highlights-small");
            Press(Named(w, join));
            Check(WaitFor(() => !w.IsMaking, 20000) && store.Projects.Count == 3 && store.Projects.Any(x => x.Name == HighlightClips.NameOf(p, 0, false) && x.Clips.Count == 2), "birleşik klip kütüphanede");
            Wait(300);
            Rect told = place_(w.Stage.News), stage = place_(w.Stage);
            Check(told.Left >= stage.Left && told.Right <= stage.Right && All<ButtonBase>(w.Stage.News).Count(b => b.IsVisible && told.Contains(place_(b)) && IsNear(b.DesiredSize.Width, b.ActualWidth, 1)) == 2, "uzun adla dar pencerede de iki düğmesi yerinde");
            Shoot(w, "highlights-small-made");
            w.Width = size.Width;
            w.Height = size.Height;
            Wait(100);
            Invoke(w.Cards[1]);
            Check(!w.Model.IsJoined && w.Model.TickedCount == 2 && Named(w, Text.Get("Bunu Klip Yap")) != null && Named(w, Text.Get("Bunu Discord için Kopyala")) != null && Has(w, "Hepsini İzle"), "karta bakarken seçilenler kalıyor, düğme yalnızca bunu diyor");
            Shoot(w, "highlights-one-of-them");
            Press(Button(w, "Hepsini İzle"));
            Check(w.Model.IsJoined && w.Player.IsPlaying, "yeniden birlikte");
            Press(Button(w, "Seçimi temizle (Esc)"));
            Check(w.Model.TickedCount == 0 && !w.Player.IsPlaying && w.Player.Clip == w.Model.Clip, "seçim temizlendi");
            Check(!Has(w, "1 Dakikalık Özet"), "hepsi bir dakikaya sığınca özet denmiyor");
            Press(Button(w, "Hepsini Birleştir"));
            Check(w.Model.TickedCount == w.Model.Moments.Count && w.Model.TickedLength <= HighlightModel.Minute && w.Player.IsPlaying, "özet: " + w.Model.TickedCount + " an, " + w.Model.TickedLength.ToString("0.0") + " sn");
            w.React(Keys.Escape, ModifierKeys.None);
            Check(w.Model.TickedCount == 0 && w.IsVisible, "Esc seçimi temizliyor, pencere duruyor");

            Console.WriteLine("Kendi anı");
            double free = Enumerable.Range(12, 70).Select(i => (double)i).First(t => w.Model.Moments.All(h => t < h.From - 1 || t > h.Until + 1));
            int count = w.Model.Moments.Count;
            w.Height = w.MinHeight;
            Wait(100);
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(free), 100));
            Highlight mine = w.Model.Selected;
            Wait(100);
            ScrollViewer view = All<ScrollViewer>(w).First(v => v.IsAncestorOf(w.Cards[0]));
            Func<HighlightCard, bool> isSeen = c => c.TranslatePoint(new Point(), view).Y >= 0 && c.TranslatePoint(new Point(0, c.ActualHeight), view).Y <= view.ViewportHeight;
            Check(isSeen(w.Cards[count]) && !isSeen(w.Cards[0]), "seçilen anın kartı görünür yere geliyor");
            w.Height = size.Height;
            Wait(100);
            Check(HighlightModel.IsOwn(mine) && IsNear(mine.Best, free, 0.2) && w.Model.Moments.Count == count + 1 && w.Player.IsPlaying, "nabızda bir yere tıklayınca orası: " + Say(new[] { mine }));
            w.Player.Pause();
            IsDrawn(w);
            Wait(300);
            Shoot(w, "highlights-own");
            Check(w.Pulse.Pins.Count == count + 1 && w.Pulse.Pins.OrderBy(x => x).Zip(w.Pulse.Pins.OrderBy(x => x).Skip(1), (a, b) => b - a).All(d => d > NumberSign.Wide), "numaralar üst üste binmiyor");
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
            Check(IsNear(w.Player.Time, 1, 0.1) && !w.Player.IsPlaying, "filmde bir yere tıklayınca orası: " + w.Player.Time);
            w.Player.Play();
            w.Strip.Press(w.Strip.PlaceOf(mine.From + 0.5));
            Check(!w.Player.IsPlaying, "film sürüklenirken oynamıyor");
            w.Strip.Move(w.Strip.PlaceOf(mine.From + 1.5));
            Check(IsNear(w.Player.Time, 1.5, 0.1) && !w.Player.IsPlaying, "farenin altındaki görünüyor: " + w.Player.Time);
            w.Strip.Release();
            Check(w.Player.IsPlaying, "bırakınca sürüyor");
            w.Player.Pause();
            // The keys, for whoever has no mouse
            w.React(Keys.O, ModifierKeys.None);
            until = mine.Until;
            for (int i = 0; i < 5; i++) w.React(Keys.O, ModifierKeys.None, true);
            Check(mine.Until == until, "basılı tutulan O kesmeyi sürdürmüyor");
            from = mine.From;
            w.React(Keys.I, ModifierKeys.Shift);
            w.React(Keys.O, ModifierKeys.Shift);
            Check(IsNear(mine.From, from - 1, 0.001) && IsNear(mine.Until, until + 1, 0.001), "Shift ile I ve O birer saniye uzatıyor: " + Say(new[] { mine }));
            w.Strip.Press(w.Strip.PlaceOf(mine.Until) + 3);
            Check(w.React(Keys.Down, ModifierKeys.None) && w.React(Keys.Space, ModifierKeys.Control) && w.React(Keys.Enter, ModifierKeys.None) && w.Model.Selected == mine && w.Model.TickedCount == 0 && !w.IsMaking, "bir ucu tutarken tuşlar başka bir şey yapmıyor");
            w.Strip.Move(w.Strip.PlaceOf(mine.Until) + 3);
            w.Strip.Release();
            w.Player.Pause();
            KadrajWindow.RobotFocus = w.Pulse;
            Check(!w.React(Keys.Left, ModifierKeys.None) && !w.React(Keys.Enter, ModifierKeys.None) && w.React(Keys.Space, ModifierKeys.None), "nabza Tab ile gelince oklar ve Enter onun, boşluk yine oynatıyor");
            w.Player.Pause();
            w.Pulse.React(Keys.Home, ModifierKeys.None);
            string first = w.Pulse.Words;
            w.Pulse.React(Keys.PageDown, ModifierKeys.None);
            Highlight earliest = w.Model.Moments.OrderBy(h => h.Best).First();
            Check(first.StartsWith(Format.Clock(0)) && w.Pulse.Words != first, "ilk ana gidiyor: " + first + " → " + w.Pulse.Words);
            Wait(100);
            Shoot(w, "highlights-keys");
            w.Pulse.React(Keys.Enter, ModifierKeys.None);
            Check(w.Model.Selected == earliest && w.Player.IsPlaying, "Enter oradaki anı oynatıyor");
            KadrajWindow.RobotFocus = null;
            w.Pulse.Hover(null);
            Invoke(w.Cards[w.Model.Moments.IndexOf(mine)]);
            w.Player.Pause();

            Console.WriteLine("Discord");
            Ui.Copied = null;
            ChatCopy chat = ChatCopy.Shared;
            w.React(Keys.C, ModifierKeys.Control);
            Check(WaitFor(() => chat.IsRunning || chat.Ready != null, 20000), "hazırlanıyor");
            Wait(200);
            if (chat.IsRunning) Shoot(w, "highlights-chat-running");
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == chat.Path && chat.Ready.Bytes < 20 * Exporter.Megabyte, "panoda: " + chat.Problem);
            Wait(300);
            Check(Says(w, Text.Get("Klip panoda ve kütüphanende")), "ne yapacağı yazıyor");
            Shoot(w, "highlights-chat");
            Check(store.Projects.Count == 4, "klibi de kütüphanede");
            w.Stage.Quiet();
            Wait(500);
            Check(chat.Ready == null && !Says(library, Text.Get("Tamam")), "kütüphane bir daha söylemiyor");
            // Another one while the first is still on its way
            Ui.Copied = null;
            Invoke(w.Cards[0]);
            w.Player.Pause();
            w.Copy();
            Check(WaitFor(() => chat.IsRunning, 20000), "bir an daha");
            Guid before = chat.Id;
            Invoke(w.Cards[1]);
            w.Player.Pause();
            Shorten(w);
            w.Copy();
            Check(WaitFor(() => !w.IsMaking && chat.Id != before, 20000) && Says(w, Text.Get("Discord için hazırlanıyor")), "ilki sürerken ikincisi istendi");
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == chat.Path && Says(w, Text.Get("Klip panoda ve kütüphanende")), "ikincinin haberi geliyor " + chat.Problem);
            w.Shapes.Choose(1);
            w.Copy();
            Check(WaitFor(() => chat.IsRunning && Has(w, "Vazgeç"), 20000), "bir de dikey");
            Press(Button(w, "Vazgeç"));
            Wait(500);
            Check(!chat.IsRunning && chat.Ready == null && !w.Stage.News.IsVisible, "vazgeçince haberi de kalkıyor");
            w.Shapes.Choose(0);
            // Another program holds the clipboard, and meanwhile something else is told.
            Ui.IsClipboardHeld = true;
            w.Copy();
            Check(WaitFor(() => Says(w, Text.Get("Klip hazır")), 90000) && Has(w, "Kopyala"), "pano doluysa bir düğme");
            w.Make();
            bool isOver = Says(w, Text.Get("Klip kütüphanende")) && !Says(w, Text.Get("Klip hazır"));
            w.Stage.Quiet();
            Check(isOver && chat.Ready != null && Says(w, Text.Get("Klip hazır")), "araya giren haberden sonra düğme geri geliyor");
            Ui.IsClipboardHeld = false;
            Ui.Copied = null;
            Press(Button(w, "Kopyala"));
            Check(Ui.Copied == chat.Path && Says(w, Text.Get("Klip panoda ve kütüphanende")), "düğme kopyalıyor");
            chat.Start(clip, 10);
            Check(WaitFor(() => !w.Stage.News.IsVisible, 5000), "başka bir şey kopyalanınca panodakinin haberi kalkıyor");
            // A clip takes a moment, and in that moment somebody asks for something else.
            HashSet<Guid> known = new HashSet<Guid>(store.Projects.Select(x => x.Id));
            w.Shapes.Choose(2);
            w.Copy();
            bool isMaking = w.IsMaking;
            chat.Start(clip, 20);
            Check(isMaking && WaitFor(() => !w.IsMaking, 20000) && chat.Id == clip.Id && Says(w, Text.Get("Klip kütüphanende")), "panoya son istenen gidiyor");
            chat.Cancel();
            Wait(300);                  // the library is just reading its picture
            store.Delete(store.Projects.First(x => !known.Contains(x.Id)));
            Wait(500);
            Check(!w.Stage.News.IsVisible, "klip silinince haberi de kalkıyor");
            w.Shapes.Choose(0);
            // How the recording is exported does not change what is seen of it.
            Project slower = Json.Copy(store.Latest(p));
            slower.Export.Fps = 30;
            store.Save(slower);
            Project same = w.Model.Clip;
            w.LookAgain();
            w.Make();
            Check(w.Model.Recording.Export.Fps == 30 && w.Model.Clip == same && !w.IsMaking && store.Projects.Count == known.Count, "başka dışa aktarma ayarıyla ikinci kez yapılmıyor");
            Check(w.Cards[0].SaysClip && w.Cards[1].SaysClip, "ikisinin de klibi var");
            double best = w.Model.Moments[0].Best;
            foreach (Project one in store.Projects.Where(x => x.Id != p.Id && x.Clips.Count == 1 && x.Clips[0].SourceStart <= best && x.Clips[0].SourceEnd >= best).ToList()) store.Delete(one);
            Check(!w.Cards[0].SaysClip && w.Cards[1].SaysClip, "klibi silinince kartında da yazmıyor");
            // What somebody has made very short is still a moment when the list changes.
            w.Model.Select(second);
            w.Model.Stretch(second, second.Best, second.Best + 1);
            w.Model.Tick(second, true);
            double free2 = Enumerable.Range(12, 70).Select(i => (double)i).First(t => w.Model.Moments.All(h => t < h.From - 1 || t > h.Until + 1));
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(free2), 100));
            Check(IsNear(w.Model.Selected.Best, free2, 0.2) && w.Model.Moments.Contains(second) && w.Model.IsTicked(second), "kısacık yapılan an listede kalıyor");

            Console.WriteLine("Yeniden açmak");
            w.Close();
            Wait(100);
            Check(Open<HighlightsWindow>() == null, "kapandı");
            KadrajApp.OpenEditor(p);
            editor = Open<EditorWindow>();
            editor.Inspector.Tab = InspectorTab.Clip;
            Wait(300);
            Shoot(editor, "highlights-editor");
            Press(Button(editor, "En İyi Anları Bul"));
            Check((w = Open<HighlightsWindow>()) != null && w.Model.Recording.Id == p.Id, "düzenleyiciden de açılıyor");
            w.Close();
            editor.Close();
            Wait(100);
            Stopwatch clock = Stopwatch.StartNew();
            w = OpenHighlights(p);
            Check(w.Search.IsComplete && !w.Search.IsRunning && w.Cards.Count == count && w.Model.Moments.All(h => !HighlightModel.IsOwn(h)), "yeniden aranmıyor: " + clock.ElapsedMilliseconds + " ms");
            Check(OpenHighlights(p) == w, "ikinci pencere açılmıyor");
            Check(w.Cards.Select(c => c.SaysClip).SequenceEqual(w.Cards.Select((c, i) => i == 1)), "hangisinin klibi olduğu yeniden açınca da yazıyor: " + string.Join(" ", w.Cards.Select(c => c.SaysClip)));
            // The text of a recording is not in the recording itself.
            Project shown = w.Model.Clip;
            w.LookAgain();
            bool isSame = w.Model.Clip == shown;
            Files.WriteSafely(Path.Combine(own, Project.TranscriptFileName), Json.Write(Json.From(new Transcript { Language = "tr" })));
            w.LookAgain();
            Check(isSame && w.Model.Clip != shown && w.Player.Clip == w.Model.Clip, "yazıya dökülünce görünen yenileniyor");
            // What is cut out of the recording in the editor is not in its best moments, either: at once, before it is saved by itself.
            Highlight last = w.Model.Moments[count - 1];
            KadrajApp.OpenEditor(p);
            editor = Open<EditorWindow>();
            editor.Model.Update("kes", q => q.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = last.From - 1 } });
            w.LookAgain();
            Check(w.Cards.Count == count - 1 && !w.Model.Moments.Contains(last), "düzenleyicide kesilen yer hemen listeden çıkıyor");
            string called = editor.Model.Project.Name;
            editor.Model.Rename("Kısa ad");
            w.LookAgain();
            bool isRenamed = Says(w, "Kısa ad") && !Says(w, called);
            editor.Model.Rename(called);
            w.LookAgain();
            Check(isRenamed && Says(w, called) && !Says(w, "Kısa ad"), "düzenleyicide değişen ad burada da değişiyor");
            All<TextBox>(editor).First(t => AutomationProperties.GetName(t) == Text.Get("Proje adı")).Text = "Yazılan ad";
            w.LookAgain();
            isRenamed = Says(w, "Yazılan ad");
            editor.Model.Rename(called);
            w.LookAgain();
            Check(isRenamed && Says(w, called), "Enter'a basmadan yazılan ad da");
            editor.Close();
            Project changed = Json.Copy(store.Latest(p));
            Point gone = new Point(w.Pulse.PlaceOf(last.Best + 2), 60);
            w.Pulse.Hover(gone);
            w.Pulse.Click(gone);
            Check(w.Cards.Count == count - 1 && Says(w, Text.Get("Burayı düzenlerken kesmişsin")), "oraya tıklayınca neden çıkmadığı söyleniyor");
            IsDrawn(w);
            Wait(200);
            Shoot(w, "highlights-cut");
            Func<double, bool> isKept = t => changed.Clips.Any(c => t >= c.SourceStart && t <= c.SourceEnd);
            // The nearest picture that is quick to have may lie on the other side of a cut.
            Highlight begun = w.Model.Moments[0];
            double whole = Math.Floor(begun.Best);
            changed.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = whole + 0.7 }, new Clip { SourceStart = whole + 3.4, SourceEnd = p.Duration } };
            store.Save(changed);
            w.LookAgain();
            List<double> seconds = w.Cards.SelectMany(c => c.Others.Concat(new[] { c.First })).Concat(w.Strip.Wanted).ToList();
            Check(WaitFor(() => seconds.All(t => w.Pictures.At(t) != null), 20000) && seconds.All(t => isKept(t) && isKept(w.Pictures.SecondOf(t))), "hiçbir küçük resim kesilen yerden değil: "
                + string.Join(" ", seconds.Where(t => !isKept(w.Pictures.SecondOf(t))).Select(t => t.ToString("0.00") + "→" + w.Pictures.SecondOf(t).ToString("0.00"))));
            int left = (int)Math.Round(HighlightClips.Length(changed, new[] { begun }));
            Check(left < Math.Round(begun.Until - begun.From) && w.Cards[0].Words.Contains(", " + Text.Format("%lld sn", left)), "kartında kalan süre yazıyor: " + w.Cards[0].Words + " / " + (begun.Until - begun.From).ToString("0.0"));
            // The one who stands in for the camera may be chosen while this window is open.
            w.Shapes.Choose(1);
            bool wasThere = Has(w.Shapes, "Karakter üstte");
            changed.Character = new CharacterStyle { Kind = CharacterKind.Fox };
            store.Save(changed);
            w.LookAgain();
            Check(!wasThere && Has(w.Shapes, "Karakter üstte") && !Has(w.Shapes, "Yüzün üstte"), "karakter seçilince düğmesi onu söylüyor");
            changed.Character = null;
            w.Shapes.Choose(0);
            // A cut that begins in the middle of a moment: nothing of it can be made a clip of its own.
            changed.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = begun.Best } };
            store.Save(changed);
            w.LookAgain();
            Check(w.Cards.All(c => isKept(c.First) && c.Others.All(isKept)), "kartlarda kesilen yerin resmi yok");
            Invoke(w.Cards[w.Model.Moments.IndexOf(begun)]);
            w.Player.Pause();
            w.React(Keys.End, ModifierKeys.None);
            from = begun.From;
            w.Strip.Press(w.Strip.PlaceOf(from) - 3);
            w.Strip.Move(w.Strip.PlaceOf(begun.Until) - 3);
            w.Strip.Release();
            Check(w.Model.Clip != null && begun.From < begun.Best && w.Strip.IsVisible, "kesilen yerin içine çekilemiyor: " + Say(new[] { begun }));
            // Two moments, and the beginning of the later one is cut out
            changed.Clips = Json.Copy(p).Clips;
            store.Save(changed);
            w.LookAgain();
            Check(w.Cards.Count == count && w.Model.Moments.Contains(last), "geri gelince listede de geri geliyor");
            Highlight[] two = w.Model.Moments.OrderBy(h => h.From).Take(2).ToArray();
            changed.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = two[1].From - 0.2 }, new Clip { SourceStart = two[1].From + 1.5, SourceEnd = p.Duration } };
            store.Save(changed);
            w.LookAgain();
            foreach (Highlight h in two) Press(w.Cards[w.Model.Moments.IndexOf(h)].Circle);
            Check(w.Model.IsJoined && w.Player.Time > 1 && IsNear(w.Player.Time, HighlightClips.Length(changed, two.Take(1)), 0.1), "başı kesik an eklenince kendi yerinden görünüyor: " + w.Player.Time.ToString("0.0"));
            w.React(Keys.Escape, ModifierKeys.None);
            changed.Clips = Json.Copy(p).Clips;
            store.Save(changed);
            w.LookAgain();
            // Whoever closes the window at once has still asked for it.
            Ui.Copied = null;
            Invoke(w.Cards[0]);
            w.Player.Pause();
            Shorten(w);
            w.Shapes.Choose(2);
            before = chat.Id;
            w.Copy();
            bool wasMaking = w.IsMaking;
            w.Close();
            Check(wasMaking && WaitFor(() => chat.Id != before, 20000) && WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == chat.Path, "pencere hemen kapatılınca da kopyalanıyor: " + chat.Problem);
            chat.Forget();
            // Unless somebody has asked for something else since. Kadraj does not end before the clip is there.
            w = OpenHighlights(p);
            w.Shapes.Choose(1);
            w.Copy();
            wasMaking = w.IsMaking;
            w.Close();
            chat.Start(clip, 10);
            Check(wasMaking && HighlightsWindow.IsAnyMaking && WaitFor(() => !HighlightsWindow.IsAnyMaking, 20000) && chat.Id == clip.Id, "pencere kapalıyken de panoya son istenen gidiyor");
            chat.Cancel();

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
            if (canRead)
            {
                Check(WaitFor(() => w.Search.IsReading && w.Search.Progress > 0.2, 60000), "ekran okunuyor");
                double far = w.Search.Progress;
                w.Stage.Tell(Ui.Text("Deneme", 14), 0.3);
                w.Hide();
                Wait(1600);
                w.Reveal();
                Check(w.Search.IsReading && w.Search.Progress >= far, "yeniden görününce okuma baştan başlamıyor: " + far.ToString("0.00") + " → " + w.Search.Progress.ToString("0.00"));
                Wait(1600);
                Check(w.Stage.News.IsVisible, "gizliyken söylenen dönünce duruyor");
                w.Stage.Quiet();
                Check(WaitFor(() => w.Search.IsComplete, 90000) && string.Join(" ", w.Model.Moments.Select(h => h.Reasons)) == "News Game", "sonuç aynı: " + Say(w.Model.Moments));
            }
            w.Hide();
            w.Stage.Tell(Ui.Text("Deneme", 14), 0.3);
            w.Reveal();
            Wait(1600);
            Check(w.Stage.News.IsVisible, "pencere öne gelmeden söylenen de okunacak kadar duruyor");
            w.Stage.Quiet();
            Invoke(w.Cards[0]);
            WaitFor(() => w.Player.Time > 0.2, 5000);
            string folderOfOther = store.FolderOf(other);
            clock.Restart();
            Check(store.Delete(other) && !Directory.Exists(folderOfOther) && !w.IsVisible, "kayıt silindi, pencere kapandı: " + clock.ElapsedMilliseconds + " ms");

            Console.WriteLine("Bulunamayınca");
            Project calm = AddGame("Sakin oyun", film => File.Copy(film2, film));
            HighlightNotes.Save(store.FolderOf(calm), calm, new HighlightReport { Curve = Enumerable.Range(0, 60).Select(i => (float)(0.1 + 0.1 * Math.Sin(i / 5.0))).ToArray() });
            w = OpenHighlights(calm);
            Check(w.Cards.Count == 0 && Says(w, Text.Get("Öne çıkan bir an bulunamadı")) && !Button(w, "Klip Yap").IsEnabled, "söyleniyor");
            Wait(200);
            Shoot(w, "highlights-nothing");
            double wide = w.Stage.ActualWidth;
            w.Pulse.Click(new Point(w.Pulse.PlaceOf(30), 100));
            Check(w.Cards.Count == 1 && w.Player.IsPlaying && !Says(w, Text.Get("Öne çıkan bir an bulunamadı")), "yine de bir an seçilebiliyor");
            w.UpdateLayout();
            Check(wide > w.ActualWidth - w.Shapes.ActualWidth - 60 && w.Stage.ActualWidth < wide - 300 && w.Cards[0].ActualWidth > 300, "boş liste yer kaplamıyor, dolunca geliyor");
            Project shorter = Json.Copy(store.Latest(calm));
            shorter.Clips = new List<Clip> { new Clip { SourceStart = 60, SourceEnd = calm.Duration } };
            bool wasPlaying = w.Player.IsPlaying;
            store.Save(shorter);
            w.LookAgain();
            Check(wasPlaying && w.Model.Clip == null && !w.Player.IsPlaying && w.Cards.Count == 0, "görünen an kesilince ses de susuyor");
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
            Check(KadrajApp.Told == null, "pencereler varken saatin yanında bir şey söylenmiyor: " + KadrajApp.Told);
            library.Close();
            // Whoever copies a clip and closes everything still wants to know when it can be pasted.
            chat.Start(clip, 10);
            Check(WaitFor(() => !chat.IsRunning, 90000) && KadrajApp.Told != null && KadrajApp.Told.Length < 64 && KadrajApp.Told.EndsWith("…" + Text.Format("“%@” panoda", "").Substring(1)), "pencere kalmayınca söyleniyor: " + KadrajApp.Told);
            string failed, why, ending = Text.Format("“%@” hazırlanamadı", "").Substring(1);
            typeof(ChatCopy).GetProperty("Problem").SetValue(chat, "-", null);
            chat.Describe(out failed, out why, 63);
            Check(failed.Length > 60 && failed.Length <= 63 && failed.EndsWith("…" + ending) && why == "-", "olmadığını söyleyen de sığıyor: " + failed);
            chat.Forget();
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
            clock.Restart();
            Invoke(w.Cards[Math.Min(1, w.Cards.Count - 1)]);
            IsDrawn(w);
            Console.WriteLine("  bir anın şeridi: " + clock.ElapsedMilliseconds + " ms, " + w.Strip.Wanted.Count() + " resim");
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
