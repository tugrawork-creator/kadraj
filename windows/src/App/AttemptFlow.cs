using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kadraj.Attempts;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;
using Keys = System.Windows.Input.Key;

namespace Kadraj.App
{
    static partial class UiTest
    {
        static bool IsDrawn(AttemptsWindow w)
        {
            return WaitFor(() => w.Shown.All(t => t.HasPicture), 20000);
        }

        /// <summary>
        /// "--ui-attempts": the made-up game of --attempts-test in its window, from the library to the film. Nothing is seen or heard.
        /// </summary>
        public static int AttemptFlow(string output)
        {
            Start(output);
            string asked = null;
            int answer = 0;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked = title;
                return answer;
            };
            ProjectStore store = ProjectStore.Shared;
            Directory.CreateDirectory(store.Root);
            Project p = Project.New("Cumartesi gecesi arkadaşlarla uzun kampanya turu, ikinci bölüm", AttemptTest.Length,
                new ScreenSource { File = "screen.mp4", PixelWidth = AttemptTest.Width, PixelHeight = AttemptTest.Height, HasSystemAudio = true, Game = true }, null);
            p.Audio.SystemMuted = p.Audio.MicMuted = true;
            string own = store.FolderOf(p);
            Directory.CreateDirectory(own);
            Task.Run(delegate { using (Gpu gpu = new Gpu()) AttemptTest.WriteGame(gpu, Path.Combine(own, "screen.mp4")); }).Wait();
            new RecordingEvents().Save(Path.Combine(own, Project.EventsFileName));
            File.WriteAllText(Path.Combine(own, Project.FileName), p.ToText());
            store.Reload();
            p = store.Projects.Find(x => x.Id == p.Id);

            Console.WriteLine("Açılış");
            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(300);
            Check(Item(library.MenuFor(p), Text.Get("Bin Deneme…")) != null, "kütüphanedeki sağ tık menüsünde var");
            KadrajApp.OpenAttempts(p);
            AttemptsWindow w = Open<AttemptsWindow>();
            Check(w != null && Says(w, Text.Get("Kaç kere denedin?")) && !Button(w, "Filmi Yap").IsEnabled && Button(w, "Böyle Başlayanları Bul").IsEnabled, "ne yapılacağını söylüyor");
            Check(WaitFor(() => w.Player.Clip != null && w.Stage.Place.Width > 0, 10000), "kayıt görünüyor");
            Wait(500);
            Shoot(w, "attempts-empty");
            RingsAreWhole(w, w, "bin deneme, boşken");
            KadrajApp.OpenAttempts(p);
            Check(Application.Current.Windows.OfType<AttemptsWindow>().Count() == 1, "ikinci kez açınca aynı pencere geliyor");

            Console.WriteLine("Bulmak");
            w.Player.Seek(AttemptTest.Starts[3] + 0.3);
            Press(Button(w, "Böyle Başlayanları Bul"));
            Check(w.IsFinding && !Button(w, "Böyle Başlayanları Bul").IsEnabled, "arıyor");
            Press(Button(w, "Vazgeç"));
            Check(!w.IsFinding && w.Model.Beginnings.Count == 0 && Button(w, "Böyle Başlayanları Bul").IsEnabled, "vazgeçince duruyor");
            w.React(Keys.B, ModifierKeys.None);
            Check(w.IsFinding, "B de arıyor");
            Wait(150);
            Shoot(w, "attempts-finding");
            Check(WaitFor(() => !w.IsFinding, 60000) && w.Model.Beginnings.Count == AttemptTest.Starts.Length, "bulundu: " + w.Model.Beginnings.Count);
            Check(w.Shown.Count == AttemptTest.Starts.Length && Says(w, Text.Format("%lld deneme bulundu", AttemptTest.Starts.Length)) && IsDrawn(w), "hepsi listede, resimleriyle: " + w.Shown[3].Words);
            Check(!Says(w, Text.Get("Kaç kere denedin?")) && Button(w, "Filmi Yap").IsEnabled && Says(w, Text.Format("Film %@ sürecek", Format.Length(w.Model.Length))), "film yapılabilir: " + Format.Length(w.Model.Length));
            Check(IsNear(w.Model.UntilOf(w.Model.Beginnings[4]), AttemptTest.Ends[4], 0.15) && w.Model.At(18) == null, "menü denemeden sayılmıyor: " + w.Model.UntilOf(w.Model.Beginnings[4]));
            Wait(400);
            Shoot(w, "attempts");
            // What has the keyboard already would get no new ring.
            Keyboard.ClearFocus();
            RingsAreWhole(w, w, "bin deneme");

            Console.WriteLine("Düzeltmek");
            Invoke(w.Shown[4]);
            Check(w.Player.IsPlaying && WaitFor(() => w.Player.Time > AttemptTest.Starts[4] + 0.3, 8000), "karoya tıklayınca oradan oynuyor: " + w.Player.Time);
            w.React(Keys.Space, ModifierKeys.None);
            Check(!w.Player.IsPlaying, "boşluk durduruyor");
            w.Player.Seek(AttemptTest.Ends[4]);
            Press(Button(w, "Burada Bitsin"));
            Check(IsNear(w.Model.UntilOf(w.Model.Beginnings[4]), AttemptTest.Ends[4], 0.05), "burada bitsin: " + w.Model.UntilOf(w.Model.Beginnings[4]));
            Press(w.Shown[1].Circle);
            Check(w.Model.Beginnings[1].IsOut && w.Model.Attempts.Count == AttemptTest.Starts.Length - 1 && w.Shown[1].Words.StartsWith(Text.Get("Filmde değil")), "yuvarlak filmden çıkarıyor: " + w.Shown[1].Words);
            Wait(100);
            Shoot(w, "attempts-out");
            Press(w.Shown[1].Circle);
            Check(!w.Model.Beginnings[1].IsOut && w.Shown[1].Circle.IsChecked == true, "geri alıyor");
            w.React(Keys.Home, ModifierKeys.None);
            w.React(Keys.Down, ModifierKeys.None);
            Check(IsNear(w.Player.Time, w.Model.Beginnings[0].At, 0.001), "aşağı ok bir sonraki denemeye gidiyor: " + w.Player.Time);
            w.React(Keys.Down, ModifierKeys.None);
            w.React(Keys.Up, ModifierKeys.None);
            Check(IsNear(w.Player.Time, w.Model.Beginnings[0].At, 0.001), "yukarı ok bir öncekine");
            w.React(Keys.OemPeriod, ModifierKeys.None);
            Check(IsNear(w.Player.Time, w.Model.Beginnings[0].At + 1 / 30.0, 0.001), "nokta bir kare ileri");
            w.Player.Seek(18);
            w.React(Keys.I, ModifierKeys.None);
            Check(w.Model.Beginnings.Count == AttemptTest.Starts.Length + 1 && w.Shown.Count == w.Model.Beginnings.Count, "I burada bir deneme başlatıyor");
            w.React(Keys.Delete, ModifierKeys.None);
            Check(w.Model.Beginnings.Count == AttemptTest.Starts.Length && !w.Model.Beginnings.Any(b => b.At > 17 && b.At < 19), "Sil onu kaldırıyor");
            Check(w.ItemsFor(w.Model.Beginnings[2]).Count() == 2, "sağ tık menüsü var");
            // With the keyboard on something of the window, the keys are for that.
            Action<UIElement, Key> press = delegate(UIElement at, Key key)
            {
                KadrajWindow.RobotFocus = at;
                if (!w.React(key, ModifierKeys.None)) at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(at), 0, key) { RoutedEvent = UIElement.KeyDownEvent });
                KadrajWindow.RobotFocus = null;
            };
            w.Player.Seek(w.Model.Beginnings[1].At + 0.2);
            double wrongAt = w.Model.Begin(18).At;
            AttemptTile wrong = w.Shown.Single(t => t.Beginning.At == wrongAt);
            press(wrong.Circle, Keys.Delete);
            Check(w.Model.Beginnings.Count == AttemptTest.Starts.Length && !w.Model.Beginnings.Any(b => b.At == wrongAt) && IsNear(w.Model.Beginnings[1].At, AttemptTest.Starts[1], 0.1), "listede Sil, üstünde durulanı kaldırıyor, oynayanı değil");
            press(w.Shown[3].Circle, Keys.Enter);
            Check(w.Player.IsPlaying && !w.IsMaking && w.Player.Time > AttemptTest.Starts[3] - 0.1, "listede Enter o denemeyi oynatıyor: " + w.Player.Time);
            w.React(Keys.Space, ModifierKeys.None);
            w.Player.Seek(10);
            press(Button(w, "Böyle Başlayanları Bul"), Keys.Left);
            Check(IsNear(w.Player.Time, 9, 0.001), "düğmelerdeyken de ok kayıtta gezdiriyor: " + w.Player.Time);
            All<RadioButton>(All<Segments>(w).Single()).ElementAt(1).IsChecked = true;
            Check(w.Model.Speed == 2 && IsNear(w.Model.Length, 3.1, 0.2), "iki kat hızlı: " + Format.Length(w.Model.Length));

            Console.WriteLine("Film");
            Press(Button(w, "Filmi Yap"));
            Check(w.IsMaking && !w.Shown[0].IsEnabled && !w.React(Keys.Delete, ModifierKeys.None), "yapılıyor, liste bekliyor");
            Wait(500);
            Shoot(w, "attempts-making");
            answer = 1;
            w.Close();
            Check(w.IsVisible && w.IsMaking && asked == Text.Get("Film henüz bitmedi"), "kapatırken soruyor: " + asked);
            Press(Button(w, "Vazgeç"));
            Check(!w.IsMaking && Button(w, "Filmi Yap").IsEnabled, "vazgeçince duruyor");
            Check(WaitFor(() => Directory.GetDirectories(store.Root).Length == 1, 20000), "geriye bir şey kalmıyor");
            w.React(Keys.Enter, ModifierKeys.None);
            Check(w.IsMaking && WaitFor(() => !w.IsMaking, 240000) && store.Projects.Count == 2, "Enter yapıyor, kütüphanede");
            Project film = store.Projects.Find(x => x.Id == w.Made);
            Check(film != null && IsNear(film.OutputDuration, w.Model.Length, 0.1) && film.Name == Text.Format("%@: Bin Deneme", p.Name), film == null ? "film yok" : film.Name + ", " + Format.Length(film.OutputDuration));
            Wait(300);
            Check(Says(w, Text.Get("Filmin kütüphanende")), "söyleniyor: " + Ui.Announced);
            Shoot(w, "attempts-made");
            w.React(Keys.Enter, ModifierKeys.None);
            Check(!w.IsMaking && store.Projects.Count == 2 && Says(w, Text.Get("Filmin kütüphanende")), "aynı film ikinci kez yapılmıyor");
            Press(Button(w, "İzle"));
            EditorWindow editor = Open<EditorWindow>();
            Check(editor != null && editor.Model.Project.Id == film.Id, "düzenleyicide açılıyor");
            editor.Close();

            Console.WriteLine("Kenarda kalanlar");
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            Wait(400);
            Shoot(w, "attempts-small");
            Check(All<ToolButton>(w).Where(b => b.IsVisible).All(b => { Rect r = b.TransformToAncestor(w).TransformBounds(new Rect(b.RenderSize)); return r.Left >= 0 && r.Right <= w.ActualWidth; }), "küçük pencerede düğmeler sığıyor");
            // Something was cut out in the editor meanwhile.
            Project cut = Json.Copy(store.Latest(p));
            cut.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 7 }, new Clip { SourceStart = 8, SourceEnd = AttemptTest.Length } };
            store.Save(cut);
            store.Reload();
            KadrajApp.OpenAttempts(p);
            Wait(100);
            typeof(AttemptsWindow).GetMethod("LookAgain", Inner).Invoke(w, null);
            Check(w.Model.Recording.Clips.Count == 2 && IsNear(w.Player.Duration, AttemptTest.Length - 1, 0.001) && w.Model.Attempts[2].Parts.Count == 2, "düzenleyicide kesilen yer burada da yok");
            cut = Json.Copy(store.Latest(p));
            cut.Clips = new List<Clip> { new Clip { SourceStart = 0, SourceEnd = 4 }, new Clip { SourceStart = 13, SourceEnd = AttemptTest.Length } };
            store.Save(cut);
            store.Reload();
            typeof(AttemptsWindow).GetMethod("LookAgain", Inner).Invoke(w, null);
            w.React(Keys.End, ModifierKeys.None);
            for (int i = 0; i < AttemptTest.Starts.Length; i++) w.React(Keys.Up, ModifierKeys.None);
            Check(IsNear(w.Player.Time, w.Model.Beginnings[0].At, 0.001), "yukarı ok kesilen yerde takılmıyor: " + w.Player.Time);
            Press(Button(w, "Listeyi boşalt"));
            Check(w.Model.Beginnings.Count > 0 && asked == Text.Get("Liste boşaltılsın mı?"), "boşaltmadan soruyor");
            answer = 0;
            Press(Button(w, "Listeyi boşalt"));
            Check(w.Model.Beginnings.Count == 0 && Says(w, Text.Get("Kaç kere denedin?")), "boşaltıyor");
            w.Player.Seek(1);
            w.React(Keys.B, ModifierKeys.None);
            store.Delete(store.Projects.Find(x => x.Id == p.Id), true);
            Check(!w.IsVisible && !Application.Current.Windows.OfType<AttemptsWindow>().Any() && !Directory.Exists(own), "kayıt silinince pencere kapanıyor, dosyalar serbest");
            return Finish();
        }
    }
}
