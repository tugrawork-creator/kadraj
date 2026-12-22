using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.Capture;
using Kadraj.Characters;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Recorder;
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

        /// <summary>Whom the user has drawn, before a recording: chosen, changed and gone again. In the end the window is closed. A part of "--ui-live".</summary>
        /// <param name="speak">Sets how loud the microphone is, which is made up.</param>
        static void DrawnStandsIn(RecorderWindow recorder, DeviceCard card, CameraPicker picker, Action<float> speak)
        {
            Console.WriteLine("Kayıt penceresi: kendi resmi");
            Settings settings = Settings.Shared;
            string drawings = Path.Combine(folder, "cizimler");
            Func<string, DrawingTools.Face, string> draw = (name, f) => DrawingTools.Save(drawings, name, f);
            string quiet = draw("Mavi_agzi_kapali.png", DrawingTools.Face.Quiet), speaks = draw("Mavi_agzi_acik.png", DrawingTools.Face.Speaks), blinks = draw("Mavi_gozu_kapali.png", DrawingTools.Face.Blinks),
                shouts = draw("Mavi_bagiran.png", DrawingTools.Face.Shouts), photo = DrawingTools.Save(drawings, "duvar.jpg", DrawingTools.Pixels(DrawingTools.Face.Quiet, true)), broken = Path.Combine(drawings, "bozuk.png");
            File.WriteAllText(broken, "PNG değil");
            FrameworkElement board = picker.Board;
            // A question of Kadraj would lie under the board, which is above everything.
            string said = "";
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                said += title + (picker.IsOpen ? " (pano açık)" : "") + "|";
                return 0;
            };
            Func<string> heard = delegate
            {
                string all = said;
                said = "";
                return all;
            };
            Func<string, Tile> tile = name => (Tile)Named(board, name);
            Func<CharacterStyle> chosen = () => Cast.Read(settings.Character);
            Func<OwnFace, bool> has = f => chosen() != null && chosen().Own != null && chosen().Own[f].Length > 0;
            Func<RecordingOptions> wanted = delegate
            {
                CaptureSource source = (CaptureSource)typeof(RecorderWindow).GetProperty("Chosen", Inner).GetValue(recorder, null);
                return (RecordingOptions)typeof(RecorderWindow).GetMethod("Wanted", Inner).Invoke(recorder, new object[] { source, null, false });
            };
            Func<bool> areDrawn = () => WaitFor(() => All<CharacterView>(board).Concat(All<CharacterView>(recorder)).All(v => !v.IsVisible || v.Character == null || v.HasPicture), 15000);
            Func<string> cut = delegate { return string.Join(", ", All<TextBlock>(board).Concat(All<TextBlock>(card)).Where(t => t.IsVisible && IsCut(t)).Select(t => t.Text)); };
            string word = Text.Get("Kendi Resmin"), web = settings.CameraId = "file:yok.mp4", swap = "Susarken ve konuşurken görünen resimlerin yerini değiştirir";
            speak(0.5f);
            foreach (string last in new[] { "cat", "" })
            {
                settings.Character = settings.LastCharacter = last;
                recorder.Refresh();
                Wait(300);
            }
            OpenUnseen(picker);

            PictureFiles.Robot = null;
            Press(tile(word));
            Check(picker.IsOpen && settings.Character == "" && heard() == "", "vazgeçince pano yine açık, bir şey değişmiyor");
            PictureFiles.Robot = new[] { broken };
            Press(tile(word));
            Check(WaitFor(() => said != "", 10000) && heard() == Text.Get("Karakter eklenemedi") + "|" && picker.IsOpen && settings.Character == "", "bozuk dosyayı söylerken pano çekiliyor, sonra geri geliyor");
            PictureFiles.Robot = new[] { speaks, quiet };
            Press(tile(word));
            Check(WaitFor(() => has(OwnFace.Quiet), 10000) && has(OwnFace.Speaking) && !chosen().HasCard, "eklendi: " + settings.Character);
            Guid id = chosen().Own.Id;
            Check(picker.IsOpen && Has(board, "Susarken") && !Has(board, "Kedi") && Says(board, "Mavi") && Says(board, Text.Get("Konuşup deneyebilirsin")), "panonun ikinci sayfasında hangi resim ne zaman görünecek, yazıyor");
            areDrawn();
            CharacterView actor = All<CharacterView>(board).Single(v => v.IsVisible), large = All<CharacterView>((Viewfinder)Field(recorder, "finder")).First();
            Check(WaitFor(() => actor.Pose.Speaks > 0.5 && large.Pose.Speaks > 0.5, 4000), "orada ve vizörde sesle konuşuyor");
            ShootUnseen(board, "people-own-pictures");
            speak(0);
            Check(WaitFor(() => actor.Pose.Speaks < 0.5 && large.Pose.Speaks < 0.5, 4000), "susunca susuyor");
            speak(0.5f);
            TextBlock sentence = (TextBlock)Field(recorder, "sentence");
            Check(sentence.Text.EndsWith(Text.Format("Kameranın yerine %@ görünecek.", "Mavi")) && Says(card, "Mavi") && Says(card, Text.Get("Sesinle konuşuyor")) && large.Ground == 0 && cut() == "", "pencerede de o: " + sentence.Text + " " + cut());
            RecordingOptions o = wanted();
            Check(o.Character != null && o.Character.Own != null && o.Character.Own.Id == id && o.CameraId == null && settings.CameraId == web, "kayıt onu istiyor, kamerayı değil");
            Shoot(recorder, "recorder-own");

            PictureFiles.Robot = new[] { blinks };
            Press(Named(board, Text.Get("Göz kırparken") + ": " + Text.Get("Susarken")));
            Check(WaitFor(() => has(OwnFace.Blinking), 10000) && picker.IsOpen && Has(board, "Susarken"), "resim eklenince aynı sayfada kalıyor");
            Press(Button(board, "Aynala"));
            Check(chosen().Own.IsFlipped && ((ToggleButton)Button(board, "Aynala")).IsChecked == true, "aynalanıyor");
            Press(Button(board, "Aynala"));
            Dialog.RobotText = "Derin Mavi";
            Press(Button(board, "Geri"));
            Check(picker.IsOpen && Has(board, "Kedi") && !Has(board, "Susarken") && tile("Mavi").IsChosen && !tile(Text.Get("Kedi")).IsChosen, "geri dönünce herkes yine orada");
            Choose(tile("Mavi").ContextMenu, "Yeniden Adlandır…");
            Check(tile("Derin Mavi") != null && Says(card, "Derin Mavi") && picker.IsOpen && heard() == Text.Get("Karakterin Adı") + "|" && cut() == "", "yeni adı her yerde " + cut());
            ContextMenu menu = tile("Derin Mavi").ContextMenu;
            Theme.Borrow(menu, tile("Derin Mavi"));
            Check(menu.Resources.MergedDictionaries.Contains(recorder.Resources.MergedDictionaries[0]), "menüsü pencerenin renklerinde");

            // What can be behind it: nothing, or a colour. That is one question, and there is no switch beside it.
            Func<string> ground = () => string.Join(", ", new[] { "Zeminsiz", "Gece", "Mor", "Pembe", "Nane", "Gri" }.Where(n => Named(board, Text.Get(n)) is Tile && tile(Text.Get(n)).IsChosen));
            Check(!Has(board, "Renkli zemin") && ground() == "Zeminsiz" && Says(board, Text.Get("Zemin")), "zeminsiz olduğu renklerin yanında görünüyor: " + ground());
            areDrawn();
            ShootUnseen(board, "people-own-free");
            Press(tile(Text.Get("Nane")));
            Check(ground() == "Nane" && chosen().HasCard && chosen().Look == 3 && wanted().Character.HasCard, "renk seçince zemini oluyor");
            Press(tile(Text.Get("Zeminsiz")));
            Check(ground() == "Zeminsiz" && !chosen().HasCard && chosen().Look == 3, "yeniden zeminsiz");
            Press(tile(Text.Get("Nane")));
            areDrawn();
            Wait(300);
            ShootUnseen(board, "people-own");
            Press(tile(Text.Get("Tilki")));
            Check(chosen().Own == null && chosen().HasCard && Says(board, Text.Get("Renk")) && Has(board, "Renkli zemin") && !Has(board, "Zeminsiz"), "sonra tilki, zeminiyle");
            Press(tile("Derin Mavi"));
            Check(chosen().Own != null && chosen().Look == 3 && Has(board, "Kedi"), "ona dönünce kaldığı gibi, resimleri kendiliğinden açılmıyor");
            Press(tile("Derin Mavi"));
            Check(Has(board, "Susarken"), "yeniden basınca açılıyor");

            // One picture alone cannot show that somebody speaks.
            Press(Named(board, Text.Get("Konuşurken") + ": " + Text.Get("Kaldır")));
            Check(!has(OwnFace.Speaking) && Says(card, Text.Get("Sessiz duruyor")) && Says(board, Text.Get("Sessiz duruyor")) && !Has(board, swap), "ağzı açık resmi yokken konuştuğunu söylemiyor");
            ShootUnseen(board, "people-own-silent");
            PictureFiles.Robot = new[] { speaks };
            Press(Named(board, Text.Get("Konuşurken")));
            WaitFor(() => has(OwnFace.Speaking), 10000);
            speak(0);
            typeof(RecorderWindow).GetField("lastHeard", Inner).SetValue(recorder, DateTime.UtcNow.AddSeconds(-60));
            Wait(300);
            Check(Says(board, Text.Get("Sesini duymuyor")) && Says(card, Text.Get("Sesini duymuyor")), "ses gelmiyorsa iki yerde de yazıyor");
            speak(0.5f);
            Wait(300);

            // The same with the keys
            WithKeys(delegate
            {
                Button start = (Button)Field(recorder, "start");
                start.IsDefault = false;
                Press(Button(board, "Geri"));
                tile("Derin Mavi").Focus();
                Type(System.Windows.Input.Key.Enter);
                string first = TextOf((DependencyObject)Keyboard.FocusedElement);
                // Between the two there is the button that exchanges them.
                Type(System.Windows.Input.Key.Right, 2);
                string second = TextOf((DependencyObject)Keyboard.FocusedElement);
                Type(System.Windows.Input.Key.Delete);
                bool isGone = !has(OwnFace.Speaking);
                Type(System.Windows.Input.Key.Escape, 3);
                Check(first == Text.Get("Susarken") && second == Text.Get("Konuşurken") && isGone && picker.IsOpen && Has(board, "Kedi") && Keyboard.FocusedElement == tile("Derin Mavi"),
                    "tuşlarla: Enter resimleri açıyor, Delete siliyor, Esc yalnızca bir sayfa geri gidiyor: " + first + ", " + second);
                Type(System.Windows.Input.Key.Escape);
                Check(!picker.IsOpen && recorder.IsVisible, "bir Esc daha panoyu kapatıyor");
                start.IsDefault = true;
            });
            PictureFiles.Robot = new[] { photo };
            OpenUnseen(picker);
            Press(tile(word));
            Check(WaitFor(() => chosen().Own != null && chosen().Own.Id != id, 10000), "fotoğraf eklendi");
            Press(Button(board, "Geri"));
            Check(chosen().HasCard && WaitFor(() => !Has(board, "Nane"), 5000) && !Has(board, "Zeminsiz") && !Has(board, "Renkli zemin") && Has(board, "Kedi"), "zemini sorulmuyor");
            areDrawn();
            ShootUnseen(board, "people-own-photo");
            Guid wall = chosen().Own.Id;

            // Many of them, and a low display
            double usualHeight = board.ActualHeight;
            for (int i = 0; i < 7; i++)
            {
                CharacterStyle more = OwnCharacters.Find(id);
                more.Own.Id = Guid.NewGuid();
                more.Own.Name = "Mavi " + (i + 2);
                more.Look = i % 5;
                OwnCharacters.Put(more);
            }
            Wait(200);
            areDrawn();
            ScrollViewer scroller = All<ScrollViewer>(board).First(s => s.IsAncestorOf(tile(word)));
            Func<string> outside = delegate
            {
                FrameworkElement now = Keyboard.FocusedElement as FrameworkElement;
                if (now == null || !scroller.IsAncestorOf(now)) return "";
                Rect there = now.TransformToAncestor(scroller).TransformBounds(new Rect(now.RenderSize));
                return there.Top < -0.5 || there.Bottom > scroller.ActualHeight + 0.5 ? TextOf(now) + " " + there : "";
            };
            Check(scroller.ScrollableHeight > 0 && board.ActualHeight < usualHeight + 260, "çok olunca resimler kayıyor, pano büyümüyor: " + Math.Round(usualHeight) + ", " + Math.Round(board.ActualHeight));
            foreach (bool isLow in new[] { false, true })
            {
                if (isLow) board.MaxHeight = 500;
                board.UpdateLayout();
                string way = "", hidden = "";
                WithKeys(delegate
                {
                    tile(Text.Get("Kedi")).Focus();
                    for (int i = 0; i < 6; i++)
                    {
                        hidden += outside();
                        way += TextOf((DependencyObject)Keyboard.FocusedElement) + ", ";
                        Type(System.Windows.Input.Key.Down);
                    }
                    for (int i = 0; i < 6; i++)
                    {
                        Type(System.Windows.Input.Key.Up);
                        hidden += outside();
                    }
                });
                Check(hidden == "" && way.Split(',').Distinct().Count() > 4 && picker.IsOpen && (!isLow || board.ActualHeight < 500.5), "okla hepsine gidiliyor, üstünde durulan hep görünüyor (" + Math.Round(board.ActualHeight) + "): " + way + hidden);
                ShootUnseen(board, isLow ? "people-own-low" : "people-own-many");
            }

            // Whoever wanted somebody else to be seen is not seen when that one is gone.
            Choose(tile("Duvar").ContextMenu, "Listemden Kaldır…");
            o = wanted();
            Check(heard().EndsWith(Text.Format("“%@” listenden kaldırılsın mı?", "Duvar") + "|") && OwnCharacters.Find(wall) == null && tile("Duvar") == null && picker.IsOpen, "listeden kalktı");
            Check(o.Character == null && o.CameraId == null && settings.CameraId == web && ((CameraWatch)Field(recorder, "camera")).State == CameraState.Off && Says(card, Text.Get("Kapalı")) && card.Power.IsChecked == false,
                "yerine geçen gidince kamera kendiliğinden açılmıyor");
            picker.Close();
            Press(card.Power);
            Check(wanted().CameraId == web && settings.Character == "", "düğmesine basınca açılıyor");

            // Closed while one is made ready: nobody waits for that any more.
            int count = OwnCharacters.All().Count;
            PictureFiles.Robot = new[] { shouts };
            OpenUnseen(picker);
            Press(tile(word));
            Check(Says(board, Text.Get("Hazırlanıyor…")), "hazırlanırken söylüyor");
            recorder.Close();
            Wait(1500);
            Check(!picker.IsOpen && OwnCharacters.All().Count == count && settings.Character == "" && heard() == "", "o sırada pencere kapanınca bir şey olmuyor");
            foreach (CharacterStyle one in OwnCharacters.All()) OwnCharacters.Remove(one.Own.Id);
            Dialog.Robot = usual;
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
            string blinksThere = Text.Get("Göz kırparken") + ": " + Text.Get("Susarken");
            Press(Named(page, blinksThere));
            Tile place = tile(Text.Get("Bağırırken"));
            Check(Drag(place, DragDrop.DragOverEvent, Dragged(shouts)) == DragDropEffects.Copy && place.IsChosen, "resim kutunun üstüne bırakılabiliyor");
            Drag(place, DragDrop.DropEvent, Dragged(shouts));
            Check(!place.IsChosen && WaitFor(() => has(OwnFace.Blinking) && has(OwnFace.Shouting), 10000) && Json.Same(OwnCharacters.Find(id), m.Project.Character), "seçilen de, hemen ardından bırakılan da eklendi");
            PictureFiles.Robot = new[] { broken };
            Press(Button(page, "Susarken"));
            Check(WaitFor(() => said.Count == 1, 10000) && heard() == Text.Get("Resim eklenemedi") && has(OwnFace.Quiet), "bozuk resimde eskisi kalıyor");
            string blinking = own()[OwnFace.Blinking];
            Press(Named(page, blinksThere + ": " + Text.Get("Kaldır")));
            Check(!has(OwnFace.Blinking) && OwnCharacters.Find(id).Own[OwnFace.Blinking] == "", "resim kaldırıldı");
            m.Undo();
            Check(own()[OwnFace.Blinking] == blinking, "geri al onu geri getiriyor");
            double length = m.Duration;
            WithKeys(delegate
            {
                tile(blinksThere).Focus();
                Type(System.Windows.Input.Key.Delete);
                bool isGone = !has(OwnFace.Blinking);
                Type(System.Windows.Input.Key.Delete);
                tile(Text.Get("Susarken")).Focus();
                Type(System.Windows.Input.Key.Delete);
                Check(isGone && has(OwnFace.Quiet) && m.Duration == length, "Delete resmi kaldırıyor, videoya dokunmuyor, ilk resim kalıyor");
            });
            m.Undo();
            Check(has(OwnFace.Blinking), "o da geri geliyor");
            RingsAreWhole(w, page, "kendi resminin sayfası");

            // The other way round
            Press(Button(page, "Susarken ve konuşurken görünen resimlerin yerini değiştirir"));
            Settled(w);
            Check(Share(w, RedMouth) > 0.4, "ağızlar yer değiştirdi: susunca " + Share(w, RedMouth) + "%");
            Press(Button(page, "Susarken ve konuşurken görünen resimlerin yerini değiştirir"));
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

            // With a ground, whose colour stays with it
            Check(tile(Text.Get("Zeminsiz")).IsChosen && !Has(page, "Renkli zemin"), "zeminsiz olduğu görünüyor");
            Press(Button(page, "Nane"));
            Check(m.Project.Character.HasCard && m.Project.Character.Look == 3 && OwnCharacters.Find(id).HasCard && OwnCharacters.Find(id).Look == 3 && !tile(Text.Get("Zeminsiz")).IsChosen, "zemini listesinde de değişti");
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
            Check(WaitFor(() => !Has(page, "Zeminsiz") && !Has(page, "Nane"), 5000), "zemini sorulmuyor");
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
