using System.Reflection;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Export;
using Kadraj.Models;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>
        /// Every page of the sheet that exports. It is only told what it shall show: nothing is written, and nobody is asked
        /// for a place. Then the buttons lead from page to page, as far as they do so without a file: its folder does not exist.
        /// </summary>
        static void ExportShots(EditorWindow w)
        {
            const string file = @"C:\Videolar\Örnek Kayıt.mp4";
            EditorModel m = w.Model;
            w.OpenExport();
            Wait(700);
            // The smallest window that the editor can have: all of it has to be there.
            Shoot(w, "export-small");
            RingsAreWhole(w, w.Export, "dışa aktarma");
            ShootPages(w, file, "export-small-");
            w.Width = 1400;
            w.Height = 900;
            w.Export.ShowSettings(false);
            Wait(400);
            Shoot(w, "export");
            ShootPages(w, file, "export-");
            w.Export.ShowSettings(false);
            ExportPanel.Robot = () => System.IO.Path.Combine(folder, "yok", "Örnek Kayıt.mp4");
            Press(Button(w.Export, "720p"));
            Press(Button(w.Export, "30 fps"));
            Check(m.Project.Export.Quality == ExportQuality.Hd720 && m.Project.Export.Fps == 30, "kalite ve kare hızı seçildi");
            Press(Button(w.Export, "Dışa Aktar…"));
            Check(WaitFor(() => !w.Export.IsRunning, 10000) && w.Export.Result == null && w.Export.Problem == Text.Get("Hedef klasör bulunamadı."), "olmayan klasöre yazılmadı: " + w.Export.Problem);
            Press(Button(w.Export, "Tekrar Dene"));
            Check(WaitFor(() => !w.Export.IsRunning, 10000) && w.Export.Problem != null, "yeniden denendi");
            Press(Button(w.Export, "Ayarlara Dön"));
            Check(Button(w.Export, "Dışa Aktar…").IsEnabled, "ayarlara dönüldü");
            ExportPanel.Robot = null;
            m.Update("a", delegate(Project p)
            {
                p.Export.Quality = ExportQuality.Fhd1080;
                p.Export.Fps = 60;
            });
            w.Export.ShowSettings(true);
            Wait(100);
            Shoot(w, "export-cancelled");

            m.Update("a", p => p.Export.Format = ExportFormat.Gif);
            Wait(100);
            Shoot(w, "export-gif-chosen");
            w.Export.Escape();
            w.OpenExport();
            Wait(300);
            Shoot(w, "export-gif");
            m.Update("a", delegate(Project p)
            {
                p.Export.Format = ExportFormat.Mp4HEVC;
                p.Export.Quality = ExportQuality.Hd720;
                p.Style.Aspect = AspectRatio.Portrait9x16;
                p.Crop = null;
            });
            // The film is drawn again in its new shape.
            Wait(900);
            Shoot(w, "export-upright");

            // As on a computer that cannot write HEVC, and with everything that there may be to say.
            typeof(ExportPanel).GetField("hevcRows", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w.Export, 0);
            m.Update("a", delegate(Project p)
            {
                p.Export.Format = ExportFormat.Mp4H264;
                p.Export.Quality = ExportQuality.Uhd2160;
                p.Export.SubtitleFile = true;
                p.Style.Aspect = AspectRatio.Auto;
            });
            w.Width = 1000;
            w.Height = 640;
            w.Export.ShowSettings(true);
            Wait(700);
            Shoot(w, "export-small-full");
            w.Export.Escape();
            // A question of the editor has the colours of the editor.
            ShootDialog("dialog-editor", delegate
            {
                Dialog.Ask(w, Text.Get("Dışa aktarma sürüyor"), Text.Get("Pencereyi kapatırsan dışa aktarma durur ve yarım kalan dosya silinir."), new[] { Text.Get("Durdur ve Kapat"), Text.Get("Vazgeç") }, 1, 0);
            });
        }

        static void ShootPages(EditorWindow w, string file, string name)
        {
            w.Export.ShowRunning(file);
            w.Export.ShowProgress(0, 0.2, false);
            Wait(100);
            Shoot(w, name + "begins");
            w.Export.ShowProgress(0.64, 21, false);
            Wait(100);
            Shoot(w, name + "running");
            w.Export.ShowFinished(new ExportPanel.Outcome { File = file, Length = 11874000, Seconds = 33, Subtitles = @"C:\Videolar\Örnek Kayıt.tr.srt" });
            Wait(100);
            Shoot(w, name + "finished");
            w.Export.ShowFailed(Text.Get("Aynı adlı dosya başka bir programda açık, belki bir oynatıcıda. Orada kapat ya da başka bir ad seç."));
            Wait(100);
            Shoot(w, name + "failed");
        }
    }
}
