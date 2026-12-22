using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>
        /// "--ui-shield": what the user gets to see of the shield. Nothing is recorded, streamed, seen or heard.
        /// </summary>
        public static int ShieldFlow(string output)
        {
            Start(output);
            EditCovered(AddSample("Yayın kaydı", true));
            return Finish();
        }

        static HiddenPlace Place(HiddenKind kind, double start, double end, double x, double y, double width, double height)
        {
            return new HiddenPlace { Kind = kind, Start = start, End = end, X = x, Y = y, Width = width, Height = height };
        }

        static void ClickOn(Tracks tracks, Part part, double beside = 0)
        {
            Point p = tracks.PointOf(part, Edge.None);
            tracks.Press(p);
            if (beside != 0) tracks.Drag(new Point(p.X + beside, p.Y));
            tracks.Release();
            Wait(60);
        }

        /// <summary>What a stream did not show: one thing in the timeline, places that can be clicked, and nothing that is uncovered by accident.</summary>
        static void EditCovered(Project recording)
        {
            Console.WriteLine("Kalkanın kapattıkları düzenleyicide");
            List<string> asked = new List<string>();
            int answer = 1;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked.Add(title);
                return answer;
            };
            EditorWindow w = OpenFirst(p => p.Id == recording.Id);
            EditorModel m = w.Model;
            Tracks tracks = w.Timeline.Tracks;
            WaitFor(() => w.Player.Picture != null, 15000);
            Reset(m);
            w.Inspector.Tab = InspectorTab.Mask;
            Check(!Has(w.Inspector, "Kalkanın Kapattıkları"), "kalkansız bir kayıtta sözü edilmiyor");

            Part group = EditorModel.GroupOf(MaskOrigin.Shield);
            HiddenPlace[] places =
            {
                Place(HiddenKind.Window, 1, 4, 0.62, 0.08, 0.3, 0.4), Place(HiddenKind.Text, 1.5, 5, 0.1, 0.2, 0.25, 0.06), Place(HiddenKind.Text, 2, 3.5, 0.7, 0.2, 0.12, 0.06),
                Place(HiddenKind.Unread, 8, 9.5, 0.2, 0.6, 0.3, 0.08)
            };
            m.Update("kalkan", p =>
            {
                p.Masks.AddRange(Mask.Over(places, MaskOrigin.Shield));
                p.Masks.Add(new Mask { Start = 6, End = 7, X = 0.4, Y = 0.4, Width = 0.2, Height = 0.2 });
            }, false);
            Mask own = m.Project.Masks.Find(x => x.Origin == null);
            m.Selection = null;
            m.Seek(0);
            Shoot(w, "covered");
            ShootPage(w, "covered-unselected");
            Check(Has(w.Inspector, "Kalkanın Kapattıkları") && Has(w.Inspector, "Maske Ekle"), "maske sayfasında onlara giden bir düğme");
            Press(Button(w.Inspector, "Kalkanın Kapattıkları"));
            Check(m.SelectedGroup == MaskOrigin.Shield && m.SelectedMask == null && Math.Abs(m.Time - 1.001) < 0.01, "hepsi birden seçildi, ilki görünüyor: " + Say(m.Time));
            m.Selection = null;

            m.Seek(3);
            ClickOn(tracks, group);
            Check(m.SelectedGroup == MaskOrigin.Shield && Math.Abs(m.Time - 3) < 0.001, "zaman çizelgesindeki çubuk da onları seçiyor, konum yerinde kalıyor");
            Check(m.HiddenNow(MaskOrigin.Shield).Count == 3 && w.Preview.HiddenPlaces.IsVisible && !w.Preview.MaskFrame.IsVisible, "o anda kapalı üç yer videoda gösteriliyor");
            Wait(200);
            Shoot(w, "covered-group");
            ShootPage(w, "covered-group");
            ShootTimeline(w, "covered");
            ShootMenu(tracks.MenuFor(group), "covered");
            int steps = m.Project.Masks.Count;
            ClickOn(tracks, group, 60);
            Check(!m.CanDelete && m.Project.Masks.Count == steps && m.Project.Masks.Where(x => x.Origin != null).Select(x => x.Start).Min() == 1, "sürüklenmiyor, Delete tuşuyla da açılmıyor");

            // The small one lies on the large one.
            HiddenOverlay overlay = w.Preview.HiddenPlaces;
            Func<double, double, Point> at = (x, y) => new CanvasMap(m.Shown, overlay.RenderSize, m.ShownSource).ToView(new Vec(x, y));
            overlay.Press(at(0.75, 0.22));
            Wait(150);
            Check(m.SelectedMask != null && m.SelectedMask.Width == 0.12 && w.Preview.MaskFrame.IsVisible && overlay.IsVisible, "videoda tıklanan yer seçildi");
            Check(Has(w.Inspector, "Bu Yeri Aç") && !Has(w.Inspector, "Maskeyi Sil"), "tek başına açılabiliyor");
            Shoot(w, "covered-one");
            ShootPage(w, "covered-one");
            overlay.Press(at(0.65, 0.42));
            Check(m.SelectedMask != null && m.SelectedMask.Width == 0.3, "sonra bir başkası");
            overlay.Press(at(0.2, 0.23));
            Guid text = m.SelectedMask.Id;
            Press(Button(w.Inspector, "Bu Yeri Aç"));
            Check(m.MaskOf(text) == null && m.Project.Masks.Count == steps - 1 && m.SelectedGroup == MaskOrigin.Shield, "yalnızca o açıldı, ötekiler yine seçili");
            m.Undo();
            Check(m.MaskOf(text) != null && m.MaskOf(text).Origin == MaskOrigin.Shield, "geri alınabiliyor");

            // What the user changes is theirs.
            m.SelectMask(text);
            m.UpdateMask(text, x => x.Height = 0.1);
            Check(m.MaskOf(text).Origin == null && m.MasksBy(MaskOrigin.Shield).Count == 3, "kullanıcının değiştirdiği yer artık onun maskesi");
            Check(Has(w.Inspector, "Maskeyi Sil") && !Has(w.Inspector, "Bu Yeri Aç"), "öyle de silinir");
            m.Undo();
            Check(m.MasksBy(MaskOrigin.Shield).Count == 4, "o da geri alınabiliyor");

            m.SelectGroup(MaskOrigin.Shield, 0);
            Press(Button(w.Inspector, "Bu Andakileri Aç"));
            Check(m.MasksBy(MaskOrigin.Shield).Count == 1 && m.MaskOf(own.Id) != null, "o andakiler açıldı, sonrakiler ve kullanıcının maskesi duruyor");
            Check(!Button(w.Inspector, "Bu Andakileri Aç").IsEnabled, "o anda açılacak bir şey kalmadı");
            m.Undo();
            m.SelectGroup(MaskOrigin.Shield, 0);
            Press(Button(w.Inspector, "Hepsini Aç…"));
            Check(asked.Count == 1 && m.MasksBy(MaskOrigin.Shield).Count == 4, "hepsi için önce soruyor, vazgeçince hiçbiri açılmıyor");
            answer = 0;
            Press(Button(w.Inspector, "Hepsini Aç…"));
            Check(asked.Count == 2 && m.Project.Masks.Count == 1 && m.MaskOf(own.Id) != null && !m.Selection.HasValue, "sonra hepsi açıldı, kullanıcının maskesi duruyor");
            Check(!Has(w.Inspector, "Kalkanın Kapattıkları"), "artık sözü edilmiyor");
            m.Undo();
            Check(m.MasksBy(MaskOrigin.Shield).Count == 4, "hepsi tek adımda geri geldi");

            // A moment of which nobody knows what should have been hidden, and as many places as there can be.
            m.Update("kalkan", p => p.Masks.AddRange(Mask.Over(new[] { Place(HiddenKind.Unread, 10, 12, 0, 0, 1, 1) }, MaskOrigin.Shield)), false);
            m.SelectGroup(MaskOrigin.Shield, 0);
            Check(Says(w, "Bazı anlarda bütün görüntü bulanık: o sırada neyin gizlenmesi gerektiği bilinmiyor."), "bütünüyle bulanık anların nedeni söyleniyor");
            ShootPage(w, "covered-fog");
            double length = m.Project.Duration;
            m.Update("kalkan", p => p.Masks.AddRange(Mask.Over(Enumerable.Range(0, 1200).Select(i => Place(HiddenKind.Text, i * length / 1200, i * length / 1200 + 0.4, i % 40 / 41.0, i % 23 / 24.0, 0.02, 0.03)), MaskOrigin.Shield)), false);
            Wait(300);
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) m.UpdateMask(own.Id, x => x.X = 0.3 + i * 0.01);
            double change = watch.Elapsed.TotalMilliseconds / 10;
            watch.Restart();
            for (int i = 0; i < 10; i++)
            {
                tracks.Hover(new Point(200 + i * 20, tracks.MiddleOf(PartKind.Mask)));
                m.Selection = i % 2 == 0 ? group : new Part(PartKind.Mask, own.Id);
            }
            double choice = watch.Elapsed.TotalMilliseconds / 10;
            double limit = ShotTest.IsOnGitHub ? 250 : 60;
            Check(change < limit && choice < limit, "1.200 kapalı yerle de akıcı: değişiklik " + Say(change) + " ms, seçim " + Say(choice) + " ms");
            Wait(300);
            Shoot(w, "covered-many");
            w.Close();
            Wait(300);
            Dialog.Robot = null;
        }

        static string Say(double number)
        {
            return number.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
