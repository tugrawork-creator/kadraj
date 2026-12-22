using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Recorder;

namespace Kadraj.App
{
    /// <summary>Saved styles: applying, saving, and what new recordings make of them.</summary>
    static partial class UiTest
    {
        static void Choose(ContextMenu menu, string title)
        {
            MenuItem item = menu.Items.OfType<MenuItem>().FirstOrDefault(m => (string)m.Header == Text.Get(title));
            if (item == null || !item.IsEnabled) Check(false, "menüde yok: " + title);
            else item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Wait(30);
        }

        static void Looks(EditorWindow w, Action<int> answerWith)
        {
            Console.WriteLine("Stiller");
            EditorModel m = w.Model;
            SavedStyles all = SavedStyles.Shared;
            w.Inspector.Tab = InspectorTab.Background;
            Wait(150);
            BackgroundPage page = (BackgroundPage)w.Inspector.Page;
            Func<List<Tile>> tiles = () => All<Tile>(page).Where(t => All<StylePicture>(t).Any()).ToList();
            Func<string, Tile> tile = name => tiles().FirstOrDefault(t => TextOf(t).Split('·')[0].Trim() == Text.Get(name));
            Func<string> chosen = () => string.Join(", ", tiles().Where(t => t.IsChosen).Select(t => TextOf(t).Split('·')[0].Trim()));
            Press(tile("Varsayılan"));
            Check(chosen() == Text.Get("Varsayılan"), "görünüm varsayılan: " + chosen());
            Press(tile("Vitrin"));
            Check(m.Project.Style.Padding == 0.12 && chosen() == Text.Get("Vitrin"), "hazır stil uygulandı: " + chosen());
            m.Undo();
            Wait(30);
            Check(chosen() == Text.Get("Varsayılan"), "geri alındı");
            m.Update("deneme", p => p.Layouts.Add(new LayoutPart { Start = 0.5, End = 1.5, Layout = LayoutKind.Split }), false);
            Press(tile("Alt Alta"));
            Check(m.Project.CameraStyle.Layout == LayoutKind.Split && m.Project.CameraStyle.Side == CameraSide.Bottom && chosen() == Text.Get("Alt Alta"), "hazır stil: alt alta");
            Check(m.Project.Layouts.Count == 1 && m.Project.Layouts[0].Side == CameraSide.Bottom, "bölümün görünümü kaldı, kamerası alta geçti");
            Press(tile("Yan Yana"));
            Check(m.Project.CameraStyle.Side == CameraSide.Right && m.Project.Layouts[0].Side == CameraSide.Right && chosen() == Text.Get("Yan Yana"), "hazır stil: yan yana");
            m.Update("deneme", p => p.Layouts.Clear(), false);
            Press(tile("Varsayılan"));
            Check(chosen() == Text.Get("Varsayılan") && m.Project.CameraStyle.Layout == LayoutKind.Bubble, "varsayılana dönüldü");
            // With the aspect ratio "Auto" a style can meet a picture of another shape.
            Project wide = Json.Copy(m.Project), tall = Json.Copy(m.Project);
            wide.CameraStyle.Layout = LayoutKind.Split;
            tall.Crop = new Crop { X = 0.3, Y = 0, Width = 0.3, Height = 1 };
            SavedStyle beside = SavedStyle.Of(wide, "Yanda");
            beside.ApplyTo(tall);
            Check(tall.CameraStyle.Side == CameraSide.Bottom && beside.Matches(tall) && beside.Matches(wide), "kendi stili dar görüntüde kamerayı alta koyuyor");
            beside = SavedStyle.Of(tall, "Altta");
            beside.ApplyTo(wide);
            Check(wide.CameraStyle.Side == CameraSide.Right && beside.Matches(wide) && beside.Matches(tall), "geniş görüntüde yana");
            beside.IsWide = null;
            beside.ApplyTo(wide);
            Check(wide.CameraStyle.Side == CameraSide.Bottom && beside.Matches(wide), "biçimi yazılmamış stil olduğu gibi");
            // Only who has subtitles in the video saves them with its look.
            Project silent = Json.Copy(m.Project), loud = Json.Copy(m.Project);
            loud.Subtitles.Visible = true;
            loud.Subtitles.Length = SubtitleLength.FewWords;
            SavedStyle quiet = SavedStyle.Of(silent, "Altyazısız"), spoken = SavedStyle.Of(loud, "Altyazılı");
            quiet.ApplyTo(loud);
            Check(quiet.Subtitles == null && loud.Subtitles.Visible && quiet.Matches(loud), "altyazısız stil altyazıyı kapatmıyor");
            Check(!spoken.Matches(silent), "altyazılı stil altyazısız videoya benzemiyor");
            spoken.ApplyTo(silent);
            Check(silent.Subtitles.Visible && silent.Subtitles.Length == SubtitleLength.FewWords && spoken.Matches(silent), "altyazılı stil altyazıyı da getiriyor");
            m.Update("deneme", delegate(Project p)
            {
                p.Style.Padding = 0.1234567;
                p.Style.Background.Grain = 1 / 3.0;
                p.CursorStyle.Size = 2.3;
                p.CameraStyle.Size = 0.3;
                p.ZoomSettings.DefaultScale = 1.7;
            }, false);
            Wait(30);
            Check(chosen() == "", "kendi görünümü hiçbir stile benzemiyor");

            answerWith(0);
            Dialog.RobotText = "Benim Stilim";
            Press(Button(page, "Stil Olarak Kaydet…"));
            Check(all.All.Count == 1 && chosen() == Text.Get("Benim Stilim"), "kaydedildi: " + chosen());
            Press(tile("Yalın"));
            Check(chosen() == Text.Get("Yalın") && m.Project.CursorStyle.Size == 1.6, "başka stil");
            Press(tile("Benim Stilim"));
            Check(chosen() == Text.Get("Benim Stilim") && m.Project.Style.Padding == 0.1234567 && m.Project.CursorStyle.Size == 2.3, "kendi stili geri geldi");
            Choose(page.MenuFor(all.All[0]), "Yeni Kayıtlarda Kullan");
            Check(all.Standard != null && TextOf(tile("Benim Stilim")).Contains("·") && !TextOf(tile("Varsayılan")).Contains("·"), "yeni kayıtların stili");
            Check((string)All<ComboBox>(page).First().SelectedItem == "Benim Stilim", "listede de o yazıyor");
            SavedStyles again = new SavedStyles(Path.Combine(folder, "styles.json"));
            Check(again.All.Count == 1 && again.Standard != null && again.Standard.Matches(m.Project), "dosyadan aynısı okunuyor");
            RecordingEvents events = new RecordingEvents();
            for (int i = 0; i < 3; i++) events.Clicks.Add(new ClickEvent { T = 2 + i * 0.3, X = 0.3, Y = 0.3 });
            Project fresh = RecordingRebuilder.MakeProject(Guid.NewGuid(), m.Project.CreatedAt, 9, m.Project.Screen, m.Project.Camera, events);
            Check(all.Standard.Matches(fresh) && fresh.Zooms.Count == 1 && fresh.Zooms[0].Scale == 1.7, "yeni kayıt bu stille başlıyor");
            fresh = RecordingRebuilder.MakeProject(Guid.NewGuid(), m.Project.CreatedAt, 9, m.Project.Screen, null, events);
            Check(!fresh.CameraStyle.Visible, "kamerasız kayıtta kamera kapalı");
            SavedStyle blind = SavedStyle.Of(fresh, "Kamerasız");
            Check(blind.CameraStyle.Visible && blind.Matches(fresh), "kamerasız kayıttan alınan stil kamerayı gizlemiyor");
            fresh.Style.CornerRadius = 12;
            fresh.CameraStyle.Size = 0.19;
            all.Replace(all.All[0].Id, fresh);
            Check(all.All[0].Style.CornerRadius == 12 && all.All[0].CameraStyle.Visible && all.All[0].CameraStyle.Size == 0.3, "kamerasız kayıtla güncellenen stilin kamerası yerinde");
            Wait(30);

            Dialog.RobotText = "Başka Ad";
            Choose(page.MenuFor(all.All[0]), "Yeniden Adlandır…");
            m.Update("deneme", p => p.Style.CornerRadius = 33, false);
            Wait(30);
            Check(tile("Başka Ad") != null && chosen() == "", "adı değişti");
            Choose(page.MenuFor(all.All[0]), "Şimdiki Görünümle Güncelle");
            Check(all.All.Count == 1 && all.All[0].Name == "Başka Ad" && all.All[0].Style.CornerRadius == 33 && chosen() == Text.Get("Başka Ad") && all.Standard != null, "güncellendi");
            ShootPage(w, "background-styles");
            Choose(page.MenuFor(all.All[0]), "Sil…");
            Check(all.All.Count == 0 && all.Standard == null && tile("Başka Ad") == null && TextOf(tile("Varsayılan")).Contains("·"), "silindi");
            Check(m.Project.Style.CornerRadius == 33, "video olduğu gibi kaldı");
            Check(page.MenuFor(SavedStyle.BuiltIn[1]).Items.Count == 1, "hazır stiller silinemiyor");
            Press(tile("Varsayılan"));
        }
    }
}
