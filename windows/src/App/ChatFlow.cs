using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Library;
using Kadraj.Media;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    static partial class UiTest
    {
        static MenuItem Item(ItemsControl menu, string title)
        {
            return menu.Items.OfType<MenuItem>().First(i => (string)i.Header == title);
        }

        static void IsTest(bool value)
        {
            KadrajWindow.IsTest = value;
        }

        /// <summary>A command of Windows that shows nothing</summary>
        static void Run(string program, string arguments)
        {
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                p.StandardOutput.ReadToEnd();
                p.WaitForExit(10000);
            }
        }

        static void Choose(MenuItem item)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Wait(30);
        }

        /// <summary>
        /// "--ui-chat": a recording is made small enough for Discord, from the library and in the export sheet. The clipboard of
        /// the user stays as it is.
        /// </summary>
        public static int ChatFlow(string output)
        {
            Start(output);
            Dialog.Robot = (title, buttons) => 0;
            ProjectStore store = ProjectStore.Shared;
            string made = Path.Combine(folder, "örnek-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            // Not on the thread of the interface: what works for the encoder could not reach it there.
            if (Task.Run(() => SampleTools.Make(made)).Result != 0) return 1;
            Project p = Project.FromText(File.ReadAllText(Path.Combine(made, Project.FileName)));
            // Short, because not every computer has a graphics card.
            p.Clips[0].SourceEnd = 3;
            File.WriteAllText(Path.Combine(made, Project.FileName), p.ToText());
            Directory.CreateDirectory(store.Root);
            string own = store.FolderOf(p), place = Path.Combine(own, Exporter.ShareFolder);
            Directory.Move(made, own);
            store.Reload();
            p = store.Projects.Find(x => x.Id == p.Id);
            // As a clip that Kadraj has named itself
            Check(store.Rename(p, Text.Format("Klip %@", p.CreatedAt.Local.ToString("d MMM yyyy HH.mm.ss", Text.Culture))) == null, "kayıt hazır");
            p = store.Projects.Find(x => x.Id == p.Id);

            KadrajApp.OpenLibrary();
            LibraryWindow library = Open<LibraryWindow>();
            Wait(500);
            ChatCopy chat = ChatCopy.Shared;

            Console.WriteLine("Kütüphaneden");
            ContextMenu menu = library.MenuFor(p);
            Shoot(Laid(menu), "chat-menu");
            MenuItem copy = Item(menu, Text.Format("Discord için Kopyala (%lld MB)", 20)), sizes = Item(menu, Text.Get("Başka Boyutta Kopyala"));
            Check(copy.InputGestureText == "Ctrl+C" && sizes.Items.Count == ChatCopy.Limits.Length && ((MenuItem)sizes.Items[1]).IsChecked && !((MenuItem)sizes.Items[0]).IsChecked, "menüde, sınır 20 MB");
            Ui.Copied = null;
            Choose(copy);
            Check(chat.IsRunning && Says(library, Text.Format("“%@” Discord için hazırlanıyor", p.Name)), "hazırlanırken söyleniyor");
            Shoot(library, "chat-running");
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && chat.Problem == null, "bitti " + chat.Problem);
            if (chat.Ready == null) return Finish();
            ChatVideo first = chat.Ready;
            string file = Path.Combine(place, "Kadraj " + p.Name + ".mp4");
            Check(chat.Path == file && Ui.Copied == file && chat.IsCopied, "panoda: " + Ui.Copied);
            Check(own.StartsWith(folder, StringComparison.OrdinalIgnoreCase), "denemenin kendi kütüphanesinde");
            Check(new FileInfo(file).Length == first.Bytes && first.Bytes < 20 * Exporter.Megabyte && first.Width > 0 && first.Fps > 0, Format.FileSize(first.Bytes) + ", " + first.Width + "x" + first.Height + ", " + first.Fps + " fps");
            Check(Says(library, Text.Format("“%@” panoda", p.Name)), "ne yapacağı yazıyor");
            Wait(100);
            Shoot(library, "chat-ready");
            Press(Button(library, "Tamam"));
            Check(chat.Ready == null && !Has(library, "Tamam"), "bildirim kapandı");

            Console.WriteLine("Yeniden");
            DateTime written = File.GetLastWriteTimeUtc(file);
            Ui.Copied = null;
            library.CopyForChat(p, 20);
            Check(WaitFor(() => !chat.IsRunning, 3000) && Ui.Copied == file && File.GetLastWriteTimeUtc(file) == written, "değişmediyse hemen panoda");
            Choose((MenuItem)Item(library.MenuFor(p), Text.Get("Başka Boyutta Kopyala")).Items[0]);
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && chat.Ready.Bytes < 10 * Exporter.Megabyte && File.GetLastWriteTimeUtc(file) != written, "başka boyut: " + chat.Problem);
            Check(Settings.Shared.ChatLimit == 10 && Settings.Load().ChatLimit == 10 && Item(library.MenuFor(p), Text.Format("Discord için Kopyala (%lld MB)", 10)) != null, "sınır hatırlanıyor");
            store.Rename(p, "Benim klibim: 1/2");
            p = store.Projects.Find(x => x.Id == p.Id);
            library.CopyForChat(p, 10);
            Check(WaitFor(() => !chat.IsRunning, 90000) && Path.GetFileName(Ui.Copied) == "Benim klibim- 1-2.mp4" && !File.Exists(file), "kullanıcının verdiği ad olduğu gibi: " + Path.GetFileName(Ui.Copied));
            string endless = new string('ş', 99);
            Check(ExportPanel.FileName(endless + "\U0001F600 ve daha uzun") == endless && ExportPanel.FileName(endless + " . ve daha uzun") == endless, "çok uzun bir ad kısalıyor");
            Check(Directory.GetFiles(place).Length == 1, "tek video duruyor: " + string.Join(", ", Directory.GetFiles(place).Select(f => Path.GetFileName(f))));

            Console.WriteLine("Oyundan doğrudan panoya");
            FieldInfo saved = typeof(RecordingCoordinator).GetField("ClipSaved", BindingFlags.NonPublic | BindingFlags.Instance);
            Action<Project> clip = (Action<Project>)saved.GetValue(RecordingCoordinator.Shared);
            RecordingSignWindow sign = new RecordingSignWindow(RecordingCoordinator.Shared, PaintedSources.Displays()[0]);
            Ui.Copied = null;
            Settings.Shared.CopyClips = false;
            clip(p);
            Check(!chat.IsRunning && Ui.Copied == null, "istenmedikçe klip panoya gitmiyor");
            Settings.Shared.CopyClips = true;
            clip(p);
            Check(chat.IsRunning && WaitFor(() => !chat.IsRunning, 90000) && Ui.Copied == chat.Path && File.Exists(chat.Path), "istenince kendiliğinden panoda " + chat.Problem);
            Check(((TextBlock)Field(sign, "clock")).Text == Text.Get("Klip panoda: Ctrl+V"), "oyunun üstündeki işaret söylüyor: " + ((TextBlock)Field(sign, "clock")).Text);
            ShootFloating(sign, "chat-sign");
            // Something else was copied while it was being made.
            Ui.Copied = null;
            clip(p);
            Ui.TimesCopied++;
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == null && chat.WasLeft, "bu arada kopyalanan başka bir şeyin üstüne yazılmıyor");
            Check(((TextBlock)Field(sign, "clock")).Text == Text.Get("Klip hazır, kütüphanede") && Says(library, chat.Obstacle), "işaret de kütüphane de söylüyor: " + ((TextBlock)Field(sign, "clock")).Text);
            Wait(100);
            Shoot(library, "chat-left");
            Press(Button(library, "Kopyala"));
            Check(Ui.Copied == chat.Path && chat.IsCopied && !chat.WasLeft, "istenince panoya geçiyor");
            clip(p);
            library.CopyForChat(p, Settings.Shared.ChatLimit);
            Ui.TimesCopied++;
            Ui.Copied = null;
            Check(WaitFor(() => !chat.IsRunning, 90000) && Ui.Copied == chat.Path, "elle istenen her zaman panoya gidiyor");
            Settings.Shared.CopyClips = false;
            sign.Close();

            Console.WriteLine("Başkasından gelen klasör");
            string mine = Ui.Copied;
            byte[] foreign = { 1, 2, 3, 4 };
            File.WriteAllBytes(mine, foreign);
            library.CopyForChat(p, 10);
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == mine && new FileInfo(mine).Length > 10000, "yerine konan başka bir dosya panoya gitmiyor");
            store.Rename(p, "Yabancı");
            p = store.Projects.Find(x => x.Id == p.Id);
            File.WriteAllBytes(Path.Combine(place, "Yabancı.mp4"), foreign);
            File.WriteAllBytes(Path.Combine(place, "~12345678" + Exporter.Unfinished), foreign);
            library.CopyForChat(p, 10);
            Check(WaitFor(() => !chat.IsRunning, 90000) && Ui.Copied == Path.Combine(place, "Yabancı.mp4") && new FileInfo(Ui.Copied).Length > 10000 && Directory.GetFiles(place).Length == 1, "hazır duran da gitmiyor, yenisi yapılıyor");
            // A folder that only seems to be there: whatever is written into it and deleted from it would be somewhere else.
            string elsewhere = Path.Combine(folder, "baska-yer");
            Directory.CreateDirectory(elsewhere);
            foreach (string f in new[] { "tatil.mp4", "Yabancı.mp4", "mektup.txt" }) File.WriteAllBytes(Path.Combine(elsewhere, f), foreign);
            foreach (string f in Directory.GetFiles(place)) File.Delete(f);
            Directory.Delete(place);
            Run("cmd.exe", "/c mklink /J \"" + place + "\" \"" + elsewhere + "\"");
            Check(Files.IsLink(place) && !Files.IsLink(own) && !Files.IsLink(elsewhere) && File.Exists(Path.Combine(place, "tatil.mp4")), "klasör bir bağlantı");
            library.CopyForChat(p, 10);
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && !Files.IsLink(place) && File.Exists(Ui.Copied) && Directory.GetFiles(place).Length == 1, "bağlantı gitti, video kaydın kendi klasöründe " + chat.Problem);
            Check(Directory.GetFiles(elsewhere).Length == 3 && Directory.GetFiles(elsewhere).All(f => File.ReadAllBytes(f).SequenceEqual(foreign)), "gösterdiği yerde hiçbir şey değişmedi");

            Console.WriteLine("Vazgeçmek");
            Ui.Copied = null;
            library.CopyForChat(p, 50);
            Check(chat.IsRunning && Has(library, "Vazgeç"), "hazırlanıyor");
            Press(Button(library, "Vazgeç"));
            Job.WaitForAll(20000);
            Wait(100);
            Check(!chat.IsRunning && chat.Ready == null && chat.Problem == null && Ui.Copied == null && !Has(library, "Vazgeç"), "vazgeçildi");
            Check(!Directory.Exists(place) || Directory.GetFiles(place, "*.kadraj-tmp").Length == 0, "geride bir şey kalmadı");
            // The last wish counts.
            library.CopyForChat(p, 50);
            library.CopyForChat(p, 20);
            Check(chat.Limit == 20 && WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == chat.Path && File.Exists(chat.Path), "son istek geçerli " + chat.Problem);

            Console.WriteLine("Hazırlanırken değişince");
            library.CopyForChat(p, 20);
            object running = Field(chat, "job");
            library.CopyForChat(Json.Copy(p), 20);
            Check(running != null && Field(chat, "job") == running, "aynısı yeniden istenince sürüyor, baştan başlamıyor");
            Project cut = Json.Copy(p);
            cut.Clips[0].SourceEnd -= 1;
            store.Save(cut);
            library.CopyForChat(cut, 20);
            Check(chat.IsRunning && Field(chat, "job") != running, "kesilip yeniden istenince yenisi hazırlanıyor");
            running = Field(chat, "job");
            store.Rename(cut, "Kısa");
            p = store.Projects.Find(x => x.Id == p.Id);
            library.CopyForChat(p, 20);
            Check(chat.IsRunning && Field(chat, "job") != running, "adı değişince de");
            Ui.Copied = null;
            bool isThere = WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null;
            double length = isThere ? Mp4Info.Read(chat.Path).Duration : 0;
            Check(isThere && Ui.Copied == Path.Combine(place, "Kısa.mp4") && IsNear(length, cut.OutputDuration, 0.2), "panoda son hâli: " + Path.GetFileName(Ui.Copied) + ", " + length.ToString("0.0") + " sn " + chat.Problem);
            // Nobody asks again. What was just cut out must not get into a chat by mistake.
            Ui.Copied = null;
            library.CopyForChat(p, 20);
            cut = Json.Copy(p);
            cut.Clips[0].SourceEnd -= 0.5;
            store.Save(cut);
            Check(WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null && Ui.Copied == null && !chat.IsCopied && Says(library, chat.Obstacle), "bu arada kesilen kaydın eski hâli panoya gitmiyor, söyleniyor: " + Path.GetFileName(Ui.Copied));
            Wait(100);
            Shoot(library, "chat-old");
            Press(Button(library, "Kopyala"));
            isThere = chat.IsRunning && WaitFor(() => !chat.IsRunning, 90000) && chat.Ready != null;
            length = isThere ? Mp4Info.Read(chat.Path).Duration : 0;
            Check(isThere && Ui.Copied == chat.Path && IsNear(length, cut.OutputDuration, 0.2), "düğmesi yeni hâlini kopyalıyor: " + length.ToString("0.0") + " sn " + chat.Problem);
            p = store.Projects.Find(x => x.Id == p.Id);

            Console.WriteLine("Sığmayacak kadar uzun");
            Project film = Json.Copy(p);
            film.Clips = Enumerable.Range(0, 40).Select(i => new Clip { SourceStart = 0, SourceEnd = 12 }).ToList();
            chat.Start(film, 10);
            Check(WaitFor(() => !chat.IsRunning, 20000) && chat.Ready == null && chat.Problem == Fit.WhyTooLong(10 * Exporter.Megabyte) && Says(library, chat.Problem), "söyleniyor: " + chat.Problem);
            Wait(100);
            Shoot(library, "chat-too-long");
            Press(Button(library, "Tamam"));

            Console.WriteLine("Dışa aktarma penceresinden");
            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı");
            w.OpenExport();
            Wait(200);
            Check(Has(w.Export, "1080p") && Button(w.Export, "20 MB").IsVisible, "sınır seçilebiliyor");
            Shoot(w, "chat-export-free");
            Press(Button(w.Export, "20 MB"));
            Check(w.Model.Project.Export.SizeLimit == 20 && !Has(w.Export, "1080p") && Says(w.Export, Text.Get("Kadraj klibe bakar, bu boyuta sığan en iyi çözünürlüğü seçer.")), "çözünürlüğü Kadraj seçiyor");
            Check(Says(w.Export, Text.Format("en fazla %@", "20 MB")), "özet");
            Wait(100);
            Shoot(w, "chat-export");
            string target = Path.Combine(folder, "chat.mp4");
            if (File.Exists(target)) File.Delete(target);
            ExportPanel.Robot = () => target;
            Press(Button(w.Export, "Dışa Aktar…"));
            Check(WaitFor(() => !w.Export.IsRunning, 90000) && w.Export.Result == target && new FileInfo(target).Length < 20 * Exporter.Megabyte, "dosya hazır " + w.Export.Problem);
            Wait(100);
            Shoot(w, "chat-export-done");
            Check(Settings.Shared.LastExport.SizeLimit == 0, "sonraki kayıtlar sınırsız başlıyor");
            Ui.Copied = null;
            Press(Button(w.Export, "Kopyala"));
            Check(Ui.Copied == target, "kopyalanıyor");
            // The real clipboard belongs to the user, except where nobody works.
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                IsTest(false);
                bool copied = Ui.CopyFile(target);
                IsTest(true);
                Check(copied && Clipboard.GetFileDropList().Contains(target), "gerçek panoda da dosya var");
            }
            Press(Button(w.Export, "Kapat"));
            // The sample is short, so the limit has to be small.
            w.Model.Update("deneme", delegate(Project x)
            {
                x.Clips[0].SourceEnd = 12;
                x.Clips[0].Speed = 0.5;
                x.Export.SizeLimit = 1;
            });
            w.OpenExport();
            Wait(100);
            Check(!Button(w.Export, "Dışa Aktar…").IsEnabled && Says(w.Export, Fit.WhyTooLong(Exporter.Megabyte)), "çok uzunsa baştan söyleniyor: " + Fit.WhyTooLong(Exporter.Megabyte));
            Shoot(w, "chat-export-too-long");
            Press(Button(w.Export, "Sınırsız"));
            Check(Button(w.Export, "Dışa Aktar…").IsEnabled && Has(w.Export, "1080p"), "sınırsız yine olur");
            ExportPanel.Robot = null;
            w.Export.Close();
            w.Close();
            Wait(200);

            Console.WriteLine("Hazırlanırken silmek");
            p = store.Projects.Find(x => x.Id == p.Id);
            library.CopyForChat(p, 100);
            Wait(100);
            Check(chat.IsRunning, "hazırlanıyor");
            Check(store.Delete(p) && !Directory.Exists(own) && !chat.IsRunning && chat.Ready == null, "kayıt silindi, iş durdu");
            library.Close();
            return Finish();
        }
    }
}
