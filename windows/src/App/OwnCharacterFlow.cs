using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        const int BlueFace = 0x4488FF, RedMouth = 0xC02030, GreenWall = 0x3A8F4C;

        /// <summary>How much of the camera's place has this colour in the preview (percent).</summary>
        static double Share(EditorWindow w, int colour)
        {
            Area place = PlaceIn(w, w.Model.Time, 0.1);
            byte[] pixels = PixelsOf(w.Player.Picture);
            int width = w.Player.Picture.PixelWidth, height = w.Player.Picture.PixelHeight, all = 0, same = 0;
            for (int y = Math.Max(0, (int)place.Top); y < Math.Min(height, place.Bottom); y++)
                for (int x = Math.Max(0, (int)place.Left); x < Math.Min(width, place.Right); x++)
                {
                    int i = (y * width + x) * 4;
                    all++;
                    if (Math.Abs(pixels[i] - (colour & 255)) < 16 && Math.Abs(pixels[i + 1] - (colour >> 8 & 255)) < 16 && Math.Abs(pixels[i + 2] - (colour >> 16 & 255)) < 16) same++;
                }
            return Math.Round(100.0 * same / Math.Max(1, all), 1);
        }

        /// <summary>A moment in which it speaks, or does not, for a while before and after.</summary>
        static double MomentOf(CharacterMotion motion, bool speaks)
        {
            for (double t = 0.6; t < 11; t += 0.02)
                if (new[] { -0.06, -0.03, 0, 0.03, 0.06 }.All(d => motion.At(t + d).Pose.Speaks > 0.5 == speaks && motion.At(t + d).Pose.LeftLid < 0.2 && motion.At(t + d).Pose.Wonder < 0.2)) return t;
            Check(false, speaks ? "hiç konuşmuyor" : "hiç susmuyor");
            return 1;
        }

        static void AllDrawn(DependencyObject page)
        {
            WaitFor(() => All<CharacterView>(page).All(v => !v.IsVisible || v.HasPicture), 10000);
            Wait(250);
        }

        static string[] PicturesIn(string folder)
        {
            return Directory.GetFiles(folder, OwnPictures.Pattern).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        static bool HasExactly(string folder, OwnPictures own)
        {
            return PicturesIn(folder).SequenceEqual(own.Files.Where(n => n.Length > 0).Distinct().OrderBy(n => n, StringComparer.Ordinal));
        }

        static EditorWindow OpenAtCamera(Project p)
        {
            KadrajApp.OpenEditor(p);
            EditorWindow w = Application.Current.Windows.OfType<EditorWindow>().First(e => e.Model.Project.Id == p.Id);
            Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı " + w.Player.LoadError);
            w.Model.Seek(2.05);
            w.Inspector.Tab = InspectorTab.Camera;
            Wait(300);
            return w;
        }

        /// <summary>Somebody whom the user has drawn: brought along, changed, put away and taken into another recording.</summary>
        static void ChooseOwn(Project p, Project other)
        {
            Console.WriteLine("Kendi resmi");
            string drawings = Path.Combine(folder, "cizimler");
            Func<string, DrawingTools.Face, string> draw = (name, f) => DrawingTools.Save(drawings, name, f);
            string quiet = draw("Mavi_agzi_kapali.png", DrawingTools.Face.Quiet), speaks = draw("Mavi_agzi_acik.png", DrawingTools.Face.Speaks), blinks = draw("Mavi_gozu_kapali.png", DrawingTools.Face.Blinks),
                shouts = draw("herhangi.png", DrawingTools.Face.Shouts), photo = DrawingTools.Save(drawings, "duvar.jpg", DrawingTools.Pixels(DrawingTools.Face.Quiet, true)), broken = Path.Combine(drawings, "bozuk.png");
            File.WriteAllText(broken, "PNG değil");
            List<string> said = new List<string>();
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                said.Add(title);
                return 0;
            };
            Func<string> heard = delegate
            {
                string all = string.Join(", ", said);
                said.Clear();
                return all;
            };

            EditorWindow w = OpenAtCamera(p);
            EditorModel m = w.Model;
            FrameworkElement page = w.Inspector.Page;
            Func<string, Tile> tile = name => (Tile)Named(page, name);
            Func<OwnPictures> own = () => m.Project.Character == null ? null : m.Project.Character.Own;
            Func<OwnFace, bool> has = f => own()[f].Length > 0;
            Check(Has(page, "Kendi Resmin") && !Has(page, "Susarken"), "kendi resmini ekleyebiliyor");
            PictureFiles.Robot = null;
            Press(Button(page, "Kendi Resmin"));
            Check(m.Project.Character == null && heard() == "", "vazgeçince bir şey olmuyor");
            PictureFiles.Robot = new[] { broken };
            Press(Button(page, "Kendi Resmin"));
            Check(WaitFor(() => said.Count == 1, 10000) && heard() == Text.Get("Karakter eklenemedi") && m.Project.Character == null && OwnCharacters.All().Count == 0, "bozuk dosyayı söylüyor, bir şey eklemiyor");

            PictureFiles.Robot = new[] { speaks, quiet };
            long begin = Capture.RecordingClock.Now;
            Press(Button(page, "Kendi Resmin"));
            Check(WaitFor(() => m.Project.HasOwnCharacter, 10000), "eklendi: " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            Guid id = own().Id;
            Check(own().Name == "Mavi" && tile("Mavi").IsChosen && !m.Project.Character.HasCard && !tile(Text.Get("Kedi")).IsChosen, "adı dosyalardan, kartsız, seçili");
            Check(has(OwnFace.Quiet) && has(OwnFace.Speaking) && !has(OwnFace.Blinking) && Has(page, "Susarken") && Has(page, "Aynala"), "resimleri yerinde");
            Check(OwnCharacters.All().Count == 1 && Json.Same(OwnCharacters.Find(id), m.Project.Character), "listesinde de var");
            Check(WaitFor(() => m.Events.Motion != null, 20000), "ses dinlendi");

            // The picture with the open mouth is seen while somebody speaks, and only then.
            double speaking = MomentOf(m.Events.Motion, true), silent = MomentOf(m.Events.Motion, false);
            m.Seek(speaking);
            Settled(w);
            double open = Share(w, RedMouth), face = Share(w, BlueFace);
            m.Seek(silent);
            byte[] calm = Settled(w);
            Check(face > 15 && open > 0.4 && Share(w, RedMouth) < 0.05 && Share(w, BlueFace) > 15, "önizlemede: " + face + "% mavi, konuşurken ağzı " + open + "%, susunca " + Share(w, RedMouth) + "%");
            AllDrawn(page);
            Shoot(w, "own-editor");
            ShootPage(w, "own");

            // Another picture for one of its places, chosen or dropped there
            PictureFiles.Robot = new[] { blinks };
            Press(Button(page, "Göz kırparken"));
            Check(WaitFor(() => has(OwnFace.Blinking), 10000) && Json.Same(OwnCharacters.Find(id), m.Project.Character), "göz kırpma resmi eklendi");
            Tile place = tile(Text.Get("Bağırınca"));
            Check(Drag(place, DragDrop.DragOverEvent, Dragged(shouts)) == DragDropEffects.Copy && place.IsChosen, "resim kutunun üstüne bırakılabiliyor");
            Drag(place, DragDrop.DropEvent, Dragged(shouts));
            Check(!place.IsChosen && WaitFor(() => has(OwnFace.Shouting), 10000), "bırakınca eklendi");
            PictureFiles.Robot = new[] { broken };
            Press(Button(page, "Susarken"));
            Check(WaitFor(() => said.Count == 1, 10000) && heard() == Text.Get("Resim eklenemedi") && has(OwnFace.Quiet), "bozuk resimde eskisi kalıyor");
            string blinking = own()[OwnFace.Blinking];
            Press(Named(page, Text.Get("Göz kırparken") + ": " + Text.Get("Kaldır")));
            Check(!has(OwnFace.Blinking) && OwnCharacters.Find(id).Own[OwnFace.Blinking] == "", "resim kaldırıldı");
            m.Undo();
            Check(own()[OwnFace.Blinking] == blinking, "geri al onu geri getiriyor");

            // The other way round
            Press(Button(page, "Ağızları Değiştir"));
            Settled(w);
            Check(Share(w, RedMouth) > 0.4, "ağızlar yer değiştirdi: susunca " + Share(w, RedMouth) + "%");
            Press(Button(page, "Ağızları Değiştir"));
            Press(Button(page, "Aynala"));
            Check(own().IsFlipped, "aynalandı");
            byte[] mirrored = Settled(w);
            double inside, outside;
            Compare(calm, mirrored, w.Player.Picture.PixelWidth, PlaceIn(w, silent, 0.2), out inside, out outside);
            Check(inside > 0.2 && outside < 0.1, "önizlemede de: " + Math.Round(inside, 2) + ", dışarıda " + Math.Round(outside, 2));
            Press(Button(page, "Aynala"));
            Dialog.RobotText = "Derin Mavi";
            Choose(tile("Mavi").ContextMenu, "Yeniden Adlandır…");
            Check(own().Name == "Derin Mavi" && tile("Derin Mavi") != null && tile("Derin Mavi").IsChosen && OwnCharacters.Find(id).Own.Name == "Derin Mavi", "yeni adı: " + own().Name + " (" + heard() + ")");

            // With a card, whose colour stays with it
            Press(Button(page, "Renkli kart"));
            Press(Button(page, "Nane"));
            Check(m.Project.Character.HasCard && m.Project.Character.Look == 3 && OwnCharacters.Find(id).HasCard && OwnCharacters.Find(id).Look == 3, "kartı ve rengi listesinde de değişti");
            Settled(w);
            AllDrawn(page);
            Shoot(w, "own-editor-card");
            ShootPage(w, "own-card");
            Press(Button(page, "Tilki"));
            Check(m.Project.Character.Own == null && m.Project.Character.Kind == CharacterKind.Fox && m.Project.Character.HasCard && !Has(page, "Susarken"), "tilki seçilince resimler gidiyor");

            // A photo dropped among the others: it needs its card, and nobody is asked about it.
            Panel table = (Panel)VisualTreeHelper.GetParent(Button(page, "Kendi Resmin"));
            Drag(table, DragDrop.DropEvent, Dragged(photo));
            Check(WaitFor(() => own() != null, 10000) && own().Id != id && m.Project.Character.HasCard, "fotoğraf bırakıldı: " + own().Name);
            Check(WaitFor(() => !Has(page, "Renkli kart") && !Has(page, "Nane"), 5000), "kartı ve rengi sorulmuyor");
            Settled(w);
            Check(Share(w, GreenWall) > 5 && Share(w, BlueFace) > 15, "önizlemede arka planıyla: " + Share(w, GreenWall) + "%, " + Share(w, BlueFace) + "%");
            AllDrawn(page);
            Shoot(w, "own-editor-photo");
            ShootPage(w, "own-photo");
            Guid wall = own().Id;

            // Taken from the list it stays in the recording, and can come back from there.
            Choose(tile("Duvar").ContextMenu, "Listemden Kaldır…");
            Check(heard() == Text.Format("“%@” listenden kaldırılsın mı?", "Duvar") && OwnCharacters.Find(wall) == null && own().Id == wall && tile("Duvar") != null && tile("Duvar").IsChosen, "listeden kalktı, kayıtta duruyor");
            Press(tile("Derin Mavi"));
            Check(own().Id == id && m.Project.Character.Look == 3 && tile("Duvar") == null, "başkası seçilince kutusu da gidiyor");
            m.Undo();
            Check(own().Id == wall && tile("Duvar") != null, "geri al onu geri getiriyor");
            Choose(tile("Duvar").ContextMenu, "Listeme Ekle");
            Check(OwnCharacters.Find(wall) != null && OwnCharacters.HasAll(own()), "yine listede");
            Choose(tile("Duvar").ContextMenu, "Listemden Kaldır…");
            heard();

            // The recording has the pictures of whoever is in it, and when it is closed nobody else's.
            w.SaveNow();
            string home = ProjectStore.Shared.FolderOf(p);
            Check(own().Files.Where(n => n.Length > 0).All(PicturesIn(home).Contains), "resmi kayıtta: " + PicturesIn(home).Length);
            Press(tile("Derin Mavi"));
            w.SaveNow();
            Check(PicturesIn(home).Length == 5, "denenenlerin resimleri de duruyor: " + PicturesIn(home).Length);
            OwnPictures kept = own();
            w.Close();
            Wait(200);
            Check(HasExactly(home, kept), "kapanınca yalnızca onunkiler kalıyor: " + PicturesIn(home).Length);

            // Without the list, as on another computer
            string shelf = OwnCharacters.Folder, away = shelf + "-baska";
            Directory.Move(shelf, away);
            w = OpenAtCamera(ProjectStore.Shared.Projects.Find(x => x.Id == p.Id));
            m = w.Model;
            page = w.Inspector.Page;
            Check(own() != null && own().Id == id && tile("Derin Mavi") != null && tile("Derin Mavi").IsChosen, "listesi olmayan bilgisayarda da karakteri var");
            WaitFor(() => m.Events.Motion != null, 20000);
            m.Seek(silent);
            Settled(w);
            Check(Share(w, BlueFace) > 15, "resimleri kayıttan geliyor: " + Share(w, BlueFace) + "%");
            Choose(tile("Derin Mavi").ContextMenu, "Listeme Ekle");
            Check(OwnCharacters.Find(id) != null && OwnCharacters.HasAll(own()), "oradan listeye giriyor");
            w.Close();
            Wait(200);

            // In another recording it stands as it was seen last.
            w = OpenAtCamera(other);
            m = w.Model;
            page = w.Inspector.Page;
            Press(tile("Derin Mavi"));
            Check(own() != null && own().Id == id && m.Project.Character.HasCard && m.Project.Character.Look == 3 && m.Project.CameraStyle.Visible, "başka kayıtta da aynı duruyor");
            Press(Button(page, "Yok"));
            Check(m.Project.Character == null, "vazgeçiliyor");
            w.Close();
            Wait(200);
            Check(PicturesIn(ProjectStore.Shared.FolderOf(other)).Length == 0 && heard() == "", "denenen iz bırakmıyor");
            Dialog.Robot = usual;
        }
    }
}
