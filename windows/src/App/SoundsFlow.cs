using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Kadraj.Claude;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.App
{
    /// <summary>The sound of each program, as one finds it in the editor.</summary>
    static partial class UiTest
    {
        public static int SoundsFlow(string output)
        {
            Start(output);
            Dialog.Robot = (title, buttons) => 0;
            Project p = AddSample("Üç programlı oyun kaydı", true);
            ProjectStore store = ProjectStore.Shared;
            string place = store.FolderOf(p);
            string[] names = { "Örnek Oyun", "Discord", "Uzun Adıyla Bir Müzik Çalar Programı" };
            p = Json.Copy(p);
            for (int i = 0; i < names.Length; i++)
            {
                // Whether they can be heard does not matter here: nothing is played.
                File.Copy(Path.Combine(place, p.Camera.File), Path.Combine(place, "sound-" + (i + 1) + ".m4a"));
                p.Sounds.Add(new ProgramSound { File = "sound-" + (i + 1) + ".m4a", Name = names[i], Start = i });
            }
            p.Audio.SystemMuted = false;
            File.WriteAllText(Path.Combine(place, Project.FileName), p.ToText());
            store.Reload();
            p = store.Projects.Find(x => x.Id == p.Id);
            KadrajApp.OpenEditor(p);
            EditorWindow w = Open<EditorWindow>();
            EditorModel m = w.Model;
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı " + w.Player.LoadError);
            w.Inspector.Tab = InspectorTab.Sound;
            Wait(300);
            Func<string, bool> says = text => Says(w.Inspector, Text.Get(text));
            const string before = "İstemediğini kapat ya da kıs: müziği çıkar, oyunu bırak.", after = "Şimdi her program kendi sesiyle çalıyor. Windows'un kendi uyarı sesleri duyulmaz.";
            Check(names.All(n => Says(w.Inspector, n)) && says(before) && !says(after), "üç program da adıyla duruyor");
            ShootPage(w, "sounds");
            Button off = (Button)Named(w.Inspector, Text.Format("%@ sesini kapat", names[2]));
            Press(off);
            Wait(100);
            Check(m.Project.Sounds[2].Muted && !m.Project.Sounds[1].Muted && m.Project.HasOwnMix && says(after) && !says(before), "müzik tek tıkla kapandı");
            Check(Named(w.Inspector, Text.Format("%@ sesini aç", names[2])) == off, "düğme artık açmayı söylüyor");
            m.Update("Sınama", x => x.Sounds[0].Volume = 2.5, false);
            Wait(100);
            ShootPage(w, "sounds-changed");
            RingsAreWhole(w, w.Inspector, "ses sayfası");
            m.Undo();
            m.Undo();
            Wait(100);
            Check(!m.Project.HasOwnMix && says(before), "geri alınıyor");
            m.Redo();
            m.SaveNow();
            Project read = Project.FromText(File.ReadAllText(Path.Combine(place, Project.FileName)));
            Check(read.Sounds.Count == 3 && read.Sounds[2].Muted, "projeye yazılıyor");
            Project copy = Json.Copy(read);
            copy.Id = Guid.NewGuid();
            string made = Task.Run(() => Versions.Make(store.Root, store.FolderOf(copy.Id), place, copy, null)).Result;
            Check(read.Sounds.All(s => File.Exists(Path.Combine(made, s.File))), "kayıttan yapılan kopyada sesler de var");
            m.Update("Sınama", x => x.Audio.SystemMuted = true, false);
            Wait(100);
            Check(!off.IsEnabled, "bilgisayar sesi kapalıyken programlar da beklemede");

            // Kadraj 2.7 copies a recording without the sounds of the programs, but keeps what the project says about them.
            m.SaveNow();
            w.Close();
            foreach (ProgramSound s in read.Sounds)
            {
                string file = Path.Combine(place, s.File);
                Check(WaitFor(delegate
                {
                    try
                    {
                        File.Delete(file);
                        return true;
                    }
                    catch (IOException)
                    {
                        return false;
                    }
                }, 5000), s.File + " silindi");
            }
            KadrajApp.OpenEditor(store.Projects.Find(x => x.Id == p.Id));
            w = Open<EditorWindow>();
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "program sesleri olmadan da açılıyor " + w.Player.LoadError);
            w.Inspector.Tab = InspectorTab.Sound;
            Wait(300);
            Check(w.Model.Project.Sounds.Count == 3 && !names.Any(n => Says(w.Inspector, n)) && !says(before) && !says(after), "dosyası olmayan programlar gösterilmiyor");
            ShootPage(w, "sounds-gone");
            return Finish();
        }
    }
}
