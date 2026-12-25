using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Shots;
using Keys = System.Windows.Input.Key;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>A chat on a made-up display, with something in it that nobody else should read.</summary>
        static Shot PretendedChat(int width, int height)
        {
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                d.DrawRectangle(new SolidColorBrush(Color.FromRgb(49, 51, 56)), null, new Rect(0, 0, width, height));
                d.DrawRectangle(new SolidColorBrush(Color.FromRgb(43, 45, 49)), null, new Rect(0, 0, 260, height));
                string[] lines =
                {
                    "Deniz: Bu akşam oynuyor muyuz?", "Ada: Evet, saat dokuzda. Sunucu adresi 203.0.113.40", "Deniz: Şifre neydi?", "Ada: kirmizi-balon-7291", "Deniz: Tamam, geliyorum",
                    "Ada: Dünkü maçın son dakikası efsaneydi", "Deniz: Klibini aldım, atıyorum", "Ada: Bir de skor tablosunun ekran görüntüsü olsa"
                };
                for (int i = 0; i < lines.Length; i++)
                {
                    double y = 60 + i * 78;
                    d.DrawEllipse(new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(88, 101, 242) : Color.FromRgb(235, 69, 158)), null, new Point(316, y + 14), 20, 20);
                    d.DrawText(new FormattedText(lines[i], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 22, new SolidColorBrush(Color.FromRgb(219, 222, 225)), null,
                        TextFormattingMode.Ideal, 1), new Point(354, y));
                }
            }
            RenderTargetBitmap b = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            byte[] pixels = new byte[width * height * 4];
            b.CopyPixels(pixels, width * 4, 0);
            RectI bounds = new RectI(0, 0, width, height);
            return new Shot { Pixels = pixels, Width = width, Height = height, Bounds = bounds, Source = new Capture.CaptureSource { Title = "Yapma", Device = "", Bounds = bounds } };
        }

        static void Drag(ShotStage stage, double x1, double y1, double x2, double y2, bool isStraight = false)
        {
            Point from = stage.Seen(x1, y1), to = stage.Seen(x2, y2);
            stage.Press(from);
            stage.Move(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), isStraight);
            stage.Move(to, isStraight);
            stage.Release();
            Wait(10);
        }

        static bool IsNear(double a, double b, double most = 1.5)
        {
            return Math.Abs(a - b) <= most;
        }

        static Shot OpenShotFile(string path)
        {
            BitmapSource b = Kadraj.Rendering.Pictures.Open(path, 20000);
            byte[] pixels = new byte[b.PixelWidth * b.PixelHeight * 4];
            new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, b.PixelWidth * 4, 0);
            return new Shot { Width = b.PixelWidth, Height = b.PixelHeight, Pixels = pixels };
        }

        /// <summary>How many pixels are not the same, transparency aside; -1 = another size</summary>
        static int Differing(Shot a, Shot b)
        {
            if (a.Width != b.Width || a.Height != b.Height) return -1;
            int count = 0;
            for (int i = 0; i < a.Pixels.Length; i += 4) if (a.Pixels[i] != b.Pixels[i] || a.Pixels[i + 1] != b.Pixels[i + 1] || a.Pixels[i + 2] != b.Pixels[i + 2]) count++;
            return count;
        }

        /// <summary>The window in which screenshots are edited, with everything that mouse and keys do there. The mouse is only pretended.</summary>
        static void CheckShotWindow()
        {
            Console.WriteLine("Düzenleme penceresi");
            foreach (string f in ShotFiles) File.Delete(f);
            Settings.Shared.ShotHabits = new ShotHabits();
            Shot chat = PretendedChat(1600, 760);
            byte[] original = (byte[])chat.Pixels.Clone();
            KadrajApp.OpenShot(chat, "Sohbet 2026-12-22 21.14.05");
            ShotWindow window = Open<ShotWindow>();
            Check(window != null && window.IsVisible, "açıldı");
            if (window == null) return;
            Wait(300);
            ShotModel model = window.Model;
            ShotStage stage = window.Stage;
            Shoot(window, "shot-edit-empty");
            Check(!model.HasNews && !model.CanUndo, "başta değişiklik yok");
            string hint = stage.Hint;
            Check(hint != null, "ne yapılacağı yazıyor: " + hint);
            Sized(window, 1000, 560);
            Shoot(window, "shot-edit-empty-small");
            Sized(window, 1240, 800);

            // An arrow, a frame, a text
            Drag(stage, 1100, 500, 720, 232);
            Check(stage.Hint == null, "bir kez çizilince o yazı gidiyor");
            ShotMark arrow = model.Selected;
            Check(model.Edit.Marks.Count == 1 && arrow != null && arrow.Kind == MarkKind.Arrow && IsNear(arrow.X1, 1100) && IsNear(arrow.Y2, 232), "ok çizildi");
            Check(window.React(Keys.D2, ModifierKeys.None) && model.Tool == ShotTool.Frame && model.Selected == null, "2 tuşu: çerçeve");
            Check(stage.Hint != null && stage.Hint != hint, "onunki de yazıyor: " + stage.Hint);
            Press(window.Tools.ColorTile(1));
            Drag(stage, 340, 430, 830, 510);
            Check(model.Edit.Marks.Count == 2 && model.Selected.Kind == MarkKind.Frame && Json.Same(model.Selected.Color, ShotMark.Colors[1]), "sarı çerçeve");
            Press(Button(window.Rail, "Yazı"));
            Check(model.Tool == ShotTool.Text, "yandaki düğme: yazı");
            Press(window.Tools.ColorTile(0));
            stage.Press(stage.Seen(1120, 520));
            stage.Release();
            Check(stage.IsWriting && model.Edit.Marks.Count == 3, "tıklanan yere yazılıyor");
            Check(stage.Hint == Text.Get("Enter bitirir, Shift+Enter yeni satır açar"), "ilk yazıda yeni satırın nasıl açıldığı yazıyor: " + stage.Hint);
            stage.Field.Text = "Şifreyi değiştir!";
            Wait(60);
            Shoot(window, "shot-edit-writing");
            Press(window.Tools.SizeTile(2));
            Check(stage.IsWriting && model.Selected.Size == ShotMark.Sizes[2], "yazarken boyutu değişiyor, yazı sürüyor");
            Check(!window.React(Keys.D1, ModifierKeys.None) && model.Tool == ShotTool.Text, "yazarken harfler harf olarak kalıyor");
            stage.EndWriting();
            Check(!stage.IsWriting && model.Selected.Text == "Şifreyi değiştir!" && !stage.Field.IsKeyboardFocused, "yazı yerinde, klavye yeniden pencerenin");
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit.Marks.Count == 2, "yazının tamamı tek adımda geri alınıyor");
            window.React(Keys.Y, ModifierKeys.Control);
            Check(model.Edit.Marks.Count == 3 && model.Edit.Marks[2].Text == "Şifreyi değiştir!", "ve yineleniyor");
            stage.Press(stage.Seen(300, 700));
            stage.Release();
            Check(stage.IsWriting && stage.Hint == null, "sonrakilerde yazmıyor");
            stage.EndWriting();
            Check(model.Edit.Marks.Count == 3, "boş yazı geride kalmıyor");

            // Hiding
            window.React(Keys.D4, ModifierKeys.None);
            Drag(stage, 350, 290, 640, 330);
            ShotMark hidden = model.Selected;
            Check(hidden != null && hidden.Kind == MarkKind.Hide, "şifre gizlendi");
            Wait(100);
            Shoot(window, "shot-edit-hidden");

            FindsPrivatePlaces(window);

            // Taking hold of something: it is moved, by the mouse and by the keys.
            window.React(Keys.D1, ModifierKeys.None);
            stage.Press(stage.Seen(910, 366));
            Check(model.Selected != null && model.Selected.Kind == MarkKind.Arrow, "ok üstüne basınca seçiliyor");
            stage.Move(stage.Seen(960, 416));
            stage.Release();
            Check(IsNear(model.Selected.X1, 1150, 3) && IsNear(model.Selected.Y1, 550, 3), "sürükleyince taşınıyor");
            double x = model.Selected.X1;
            window.React(Keys.Right, ModifierKeys.None);
            window.React(Keys.Right, ModifierKeys.None, true);
            window.React(Keys.Right, ModifierKeys.Shift, true);
            Check(model.Selected.X1 == x + 12, "ok tuşları: 1 ve 10 piksel");
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit.Marks[0].X1 == x, "basılı tutulan tuş tek adım");
            stage.Press(stage.Seen(200, 600));
            stage.Move(stage.Seen(400, 700));
            Check(window.React(Keys.Escape, ModifierKeys.None) && model.Edit.Marks.Count == 4 && !stage.IsHolding, "çizerken Esc: hiç çizilmemiş gibi");
            stage.Release();
            window.React(Keys.Escape, ModifierKeys.None);
            Check(!window.React(Keys.Escape, ModifierKeys.None) && window.IsVisible, "Esc pencereyi kapatmıyor");

            Console.WriteLine("Kopyalamak, kaydetmek");
            Ui.Copied = null;
            Check(window.React(Keys.C, ModifierKeys.Control) && WaitFor(() => Ui.Copied != null, 10000) && Ui.Copied == "1600x760", "Ctrl+C: " + Ui.Copied);
            Check(WaitFor(() => Has(window, "Kopyalandı"), 1000), "düğme söylüyor");
            Check(!model.HasNews && ShotFiles.Length == 0, "panodaki kaybolacak bir şey değil, dosya da oluşmadı");
            window.Save();
            Check(WaitFor(() => window.File != null, 10000) && Path.GetFileName(window.File) == "Sohbet 2026-12-22 21.14.05 (" + Text.Get("düzenlendi") + ").png", "kaydedildi: " + Path.GetFileName(window.File));
            Check(WaitFor(() => Has(window, "Kaydedildi") && Has(window, "Klasörde Göster"), 1000), "düğme söylüyor, klasörü de açılabiliyor");
            string path = window.File;
            Press(Button(window, "Görüntüler"));
            Check(WaitFor(() => Open<LibraryWindow>() != null && All<ShotTile>(Open<LibraryWindow>()).Any(t => t.IsSelected && t.File.Path == path), 5000), "kütüphanede, seçili olarak");
            Shot first = OpenShotFile(path);
            Check(first.Width == 1600 && first.Height == 760 && Differing(first, chat) > 10000, "dosyada çizilenler var");
            Check(original.SequenceEqual(chat.Pixels), "ekran görüntüsünün kendisi değişmedi");
            Check(WaitFor(() => Has(window, "Kopyala") && Has(window, "Kaydet"), 3000), "düğmeler eski hâline döndü");
            window.React(Keys.D1, ModifierKeys.None);
            Drag(stage, 1300, 100, 1200, 200);
            Check(model.HasNews, "yeni bir şey var");
            Save(window);
            Check(window.File == path && ShotFiles.Length == 1 && Differing(OpenShotFile(path), first) > 100, "yeniden kaydedince aynı dosya yenileniyor");
            // Somebody else has done something with it: that is not to be lost.
            File.WriteAllText(path, "başkasının");
            Drag(stage, 1300, 300, 1200, 400);
            Save(window);
            Check(window.File != path && File.ReadAllText(path) == "başkasının" && ShotFiles.Length == 2, "başkası değiştirdiyse yanına: " + Path.GetFileName(window.File));
            FileStream held = null;
            Func<bool> hold = delegate
            {
                try
                {
                    held = File.Open(window.File, FileMode.Open, FileAccess.Read, FileShare.None);
                    return true;
                }
                catch (IOException) { return false; }           // the library is just looking at it
            };
            Check(WaitFor(hold, 5000), "dosya elimizde");
            using (held)
            {
                string open = window.File;
                Drag(stage, 1300, 500, 1200, 600);
                Save(window);
                Check(window.File != open && ShotFiles.Length == 3, "başka bir programda açıksa da: " + Path.GetFileName(window.File));
            }

            Console.WriteLine("Arka plan");
            ShotBackground beside = window.Beside;
            Press(Button(beside, "Bulanık"));
            Check(model.Edit.HasBackground && model.Edit.Style.Background.Kind == BackgroundKind.Video, "resmin kendisi");
            Check(WaitFor(() => stage.IsPainted, 5000), "arka plan çizildi");
            Wait(100);
            Shoot(window, "shot-edit-itself");
            foreach (string kind in new[] { "Renk", "Yok" }) Press(Button(beside, kind));
            Check(!model.Edit.HasBackground, "Yok: yalnızca resim");
            Press(All<Tile>(beside).First(t => t.IsVisible && System.Windows.Automation.AutomationProperties.GetName(t) == Kadraj.Rendering.Backgrounds.At(model.Edit.Style.Background.GradientIndex).Name));
            Check(WaitFor(() => stage.IsPainted, 5000) && model.Edit.Style.Background.Kind == BackgroundKind.Gradient, "gradyan");
            Wait(200);
            Shoot(window, "shot-edit-gradient");
            Sized(window, 1000, 560);
            Shoot(window, "shot-edit-gradient-small");
            Sized(window, 1600, 1000);
            Shoot(window, "shot-edit-gradient-large");
            Sized(window, 1240, 800);
            CheckKeysBeside(window, arrow);
            Point seen = stage.Seen(350, 290);
            // The background is drawn as it will be in the file, and the marks lie where they were drawn.
            Save(window);
            Shot framed = OpenShotFile(window.File);
            ShotLayout layout = model.Layout;
            Check(framed.Width == layout.Width && framed.Height == layout.Height && layout.Left > 20, "dosya arka planla: " + framed.Width + "x" + framed.Height);
            ShotEdit bare = Json.Copy(model.Edit);
            bare.HasBackground = false;
            Shot marked = Task.Run(() => stage.Painter.Finish(chat, bare)).Result;
            ShotMarks.Paint(marked, bare, new ShotLayout(bare, chat.Width, chat.Height), model.Unit);
            int inset = (int)layout.Radius + 2, wrong = 0;
            for (int py = 0; py < marked.Height; py++)
                for (int px = inset; px < marked.Width - inset; px++)
                {
                    int i = (py * marked.Width + px) * 4, k = ((py + layout.Top) * framed.Width + px + layout.Left) * 4;
                    if (Math.Abs(marked.Pixels[i] - framed.Pixels[k]) + Math.Abs(marked.Pixels[i + 1] - framed.Pixels[k + 1]) + Math.Abs(marked.Pixels[i + 2] - framed.Pixels[k + 2]) > 6) wrong++;
                }
            Check(wrong == 0, "resmin kendisi arka planda da piksel piksel aynı: " + wrong);

            Console.WriteLine("Kırpmak");
            Drag(stage, 600, -45, 700, -45);
            ShotMark heading = model.Edit.Marks.Last();
            Check(IsNear(heading.X1, 600, 2) && IsNear(heading.Y1, -45, 2), "arka planın üstüne de çiziliyor");
            Drag(stage, 1500, 300, 1400, 400);
            Guid outside = model.Edit.Marks.Last().Id;
            int marks = model.Edit.Marks.Count;
            Press(Button(beside, "Yok"));
            window.React(Keys.D5, ModifierKeys.None);
            Check(model.IsCropping, "5 tuşu: kırpma");
            // From below: in a small window the upper edge, which can be pulled as well, is too near to the other end.
            Drag(stage, 1240, 620, 280, 40);
            Check(Same(model.Cropping, new RectI(280, 40, 1240, 620)), "çizilen parça: " + model.Cropping.Width + "x" + model.Cropping.Height);
            Drag(stage, 1240, 330, 1300, 330);
            Check(IsNear(model.Cropping.Right, 1300, 2) && model.Cropping.Left == 280, "kenarından büyüyor");
            Shoot(window, "shot-edit-crop");
            Sized(window, 1000, 560);
            Shoot(window, "shot-edit-crop-small");
            Sized(window, 1240, 800);
            ShotEdit uncut = model.Edit;
            window.React(Keys.Z, ModifierKeys.Control);
            Check(!model.IsCropping && model.Edit == uncut && model.Edit.Marks.Count == marks, "kırparken Ctrl+Z yalnızca kırpmayı bırakıyor, çizilenler duruyor");
            window.React(Keys.D5, ModifierKeys.None);
            window.React(Keys.Escape, ModifierKeys.None);
            Check(!model.IsCropping && model.Edit.CropWidth == 0 && model.Tool == ShotTool.Arrow, "Esc: vazgeçildi");
            window.React(Keys.D5, ModifierKeys.None);
            Drag(stage, 1240, 620, 280, 40);
            KadrajWindow.RobotFocus = All<ValueSlider>(beside).First();
            window.React(Keys.Enter, ModifierKeys.None);
            KadrajWindow.RobotFocus = null;
            Check(!model.IsCropping && model.Edit.CropWidth == 960 && model.Edit.CropHeight == 580, "Enter: kırpıldı, klavye bir sürgüdeyken de");
            Check(model.Edit.Marks.Count == marks - 1 && model.Edit.Marks.All(m => m.Id != outside) && model.Edit.Marks.Any(m => m.Id == hidden.Id), "dışarıda kalan işaret gitti, öbürleri duruyor");
            ShotMark moved = model.Edit.Marks.FirstOrDefault(m => m.Id == heading.Id);
            Check(moved != null && moved.X1 == heading.X1 - 40 && moved.Y1 == heading.Y1 + 40, "resmin üstündeki işaret kırpılınca da üstünde");
            Wait(50);
            Shoot(window, "shot-edit-cropped");
            Ui.Copied = null;
            window.Copy();
            Check(WaitFor(() => Ui.Copied != null, 10000) && Ui.Copied == "960x580", "panoda kırpılmışı: " + Ui.Copied);
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit.CropWidth == 0 && model.Edit.Marks.Count == marks, "geri alınca hepsi yerinde");

            Console.WriteLine("Kapatmak");
            List<string> asked = new List<string>();
            int answer = 2;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked.Add(title);
                return answer;
            };
            Drag(stage, 1350, 100, 1450, 200);
            window.Close();
            Check(asked.Count == 1 && window.IsVisible, "değişiklik varken soruyor, Vazgeç: açık kalıyor");
            QuitsNotWhenARecordingBegins(window);
            QuitsWhileAWindowAsks(window);
            int files = ShotFiles.Length;
            answer = 0;
            window.Close();
            Check(asked.Count == 2 && !window.IsVisible && Open<ShotWindow>() == null, "Kaydet: kapandı");
            Check(File.Exists(window.File) && ShotFiles.Length <= files + 1 && !ShotFiles.Any(f => f.EndsWith(".tmp")), "kaydedildi, yarım dosya yok");
            Check(Json.Same(Settings.Shared.ShotHabits.Color, ShotMark.Colors[0]) && Settings.Load().ShotHabits.Size == ShotMark.Sizes[2], "renk ve boyut sonraki için hatırlanıyor");

            // The next one: as the last one was, without a background. Closed at once: no question. Copied and closed: neither.
            asked.Clear();
            KadrajApp.OpenShot(PretendedChat(900, 500), "Sohbet 2026-12-22 21.20.00 (düzenlendi)");
            window = Open<ShotWindow>();
            Wait(200);
            Check(!window.Model.Edit.HasBackground && window.Model.Size == ShotMark.Sizes[2], "sonraki pencere aynı boyutla, arka plansız");
            Drag(window.Stage, 100, 100, 300, 300);
            Ui.Copied = null;
            window.Copy();
            window.Close();         // right after it, and once more because nothing seems to happen
            window.Close();
            Check(window.IsWorking && window.IsVisible && asked.Count == 0, "kopyalanırken kapatınca bekliyor");
            Check(WaitFor(() => !window.IsVisible, 10000) && Ui.Copied == "900x500" && asked.Count == 0 && Open<ShotWindow>() == null, "kopyalar kopyalamaz kapatınca: pano dolu, soru yok");
            KadrajApp.OpenShot(PretendedChat(900, 500), "Sohbet 2026-12-22 21.19.00");
            window = Open<ShotWindow>();
            Wait(100);
            Drag(window.Stage, 100, 100, 300, 300);
            Ui.Copied = null;
            window.Copy();
            window.Save();
            Check(WaitFor(() => !window.IsWorking, 10000) && Ui.Copied == "900x500" && window.File != null && File.Exists(window.File), "kopyala ve hemen kaydet: ikisi de yapılıyor");
            window.Close();
            Check(!window.IsVisible && asked.Count == 0, "kapanırken soru yok");
            KadrajApp.OpenShot(PretendedChat(900, 500), "Sohbet 2026-12-22 21.20.00 (düzenlendi)");
            window = Open<ShotWindow>();
            Wait(100);
            window.Close();
            Check(!window.IsVisible && asked.Count == 0, "bakıp kapatınca soru yok");
            AsksForWhatIsOpenedMeanwhile();
            CheckHintBeside();
            KadrajApp.OpenShot(PretendedChat(900, 500), "Sohbet 2026-12-22 21.20.00 (düzenlendi)");
            window = Open<ShotWindow>();
            Wait(100);
            Drag(window.Stage, 100, 100, 300, 300);
            window.SaveInAHurry();
            Check(asked.Count == 0 && Path.GetFileName(window.File) == "Sohbet 2026-12-22 21.20.00 (" + Text.Get("düzenlendi") + ").png", "bilgisayar kapanırken sormadan: " + Path.GetFileName(window.File));
            answer = 1;
            Drag(window.Stage, 100, 300, 300, 400);
            window.Close();
            Check(asked.Count == 1 && !window.IsVisible, "Kaydetme: kapandı");
            CheckShotFile(window.File);
            Dialog.Robot = (title, buttons) => 0;
        }

        /// <summary>
        /// Kadraj asks on its way out whether something shall be saved, and somebody presses the shortcut for a recording instead of
        /// answering: the question goes and the window is hidden, but Kadraj stays, and so does what is not saved yet.
        /// </summary>
        static void QuitsNotWhenARecordingBegins(ShotWindow window)
        {
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = null;
            bool isAsking = false, wasQuitting = false;
            Action begins = delegate
            {
                isAsking = WaitFor(() => Open<Dialog>() != null, 5000);
                wasQuitting = KadrajApp.IsQuitting;
                KadrajApp.CloseQuestions(new Window[] { window });
                window.Hide();
            };
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, begins);
            KadrajApp.Quit();
            Wait(300);
            bool isLeft = !KadrajApp.IsQuitting && !window.IsVisible && window.Handle != IntPtr.Zero;
            window.Show();
            Dialog.Robot = usual;
            Check(isAsking && wasQuitting && isLeft && window.IsVisible && window.Model.HasNews, "çıkarken sorduğu soru açıkken kayıt başlayınca Kadraj kapanmıyor, kaydedilmemiş olan da duruyor");
        }

        /// <summary>
        /// Somebody closes the window, leaves its question alone and quits with the menu beside the clock. The question comes again,
        /// and whoever thinks better of it can still quit later. Kadraj once stayed for good then.
        /// </summary>
        static void QuitsWhileAWindowAsks(ShotWindow window)
        {
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = null;
            int asked = 0;
            Exception problem = null;
            DispatcherUnhandledExceptionEventHandler caught = delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                problem = e.Exception;
                e.Handled = true;
            };
            window.Dispatcher.UnhandledException += caught;
            Action quits = delegate
            {
                if (!WaitFor(() => Open<Dialog>() != null, 5000)) return;
                Dialog.Robot = delegate
                {
                    asked++;
                    return 2;
                };
                KadrajApp.Quit();
            };
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, quits);
            window.Close();
            bool hasAskedAgain = WaitFor(() => asked == 1 && !KadrajApp.IsQuitting, 5000), isLeft = Open<Dialog>() == null && window.IsVisible && window.Model.HasNews;
            KadrajApp.Quit();
            bool canStillQuit = WaitFor(() => asked == 2 && !KadrajApp.IsQuitting, 5000);
            window.Dispatcher.UnhandledException -= caught;
            Dialog.Robot = usual;
            Check(hasAskedAgain && isLeft && canStillQuit && problem == null, "pencere kapanırken sorarken çıkınca soru yeniden geliyor, sonra yine çıkılabiliyor" + (problem == null ? "" : ": " + problem.Message));
        }

        /// <summary>
        /// Kadraj asks on its way out about one screenshot, and somebody opens another one meanwhile and draws in it. That one is
        /// asked for, too: it once disappeared without a word.
        /// </summary>
        static void AsksForWhatIsOpenedMeanwhile()
        {
            Func<string, string[], int> usual = Dialog.Robot;
            Func<string, ShotWindow> drawn = delegate(string name)
            {
                KadrajApp.OpenShot(PretendedChat(900, 500), name);
                ShotWindow w = Application.Current.Windows.OfType<ShotWindow>().Last();
                Wait(100);
                Drag(w.Stage, 100, 100, 300, 300);
                return w;
            };
            ShotWindow first = drawn("Sohbet 2026-12-22 21.30.00"), second = null;
            int asked = 0;
            Dialog.Robot = delegate
            {
                // The first one may go. The second one stays, and Kadraj with it.
                if (asked++ > 0) return 2;
                second = drawn("Sohbet 2026-12-22 21.31.00");
                return 1;
            };
            KadrajApp.Quit();
            bool isOver = WaitFor(() => !KadrajApp.IsQuitting, 5000);
            Check(isOver && asked == 2 && !first.IsVisible && second != null && second.IsVisible && second.Model.HasNews, "çıkarken sorulan soru açıkken açılıp çizilen görüntü de soruluyor, kaybolmuyor: " + asked + " soru");
            Dialog.Robot = (title, buttons) => 1;
            if (second != null) second.Close();
            Dialog.Robot = usual;
        }

        /// <summary>
        /// Somebody has gone to a slider with the Tab key: the arrows are for that, not for the mark that is still chosen. And
        /// however long such a key is held, it is one step to undo.
        /// </summary>
        /// <summary>The address of the server stands in the chat. Behind it everything is as it was before.</summary>
        static void FindsPrivatePlaces(ShotWindow window)
        {
            ShotModel model = window.Model;
            int before = model.Edit.Marks.Count;
            Sized(window, 1000, 560);
            Shoot(window, "shot-edit-hiding-small");
            Sized(window, 1240, 800);
            var find = Button(window.Tools, "Özel Yerleri Bul");
            Press(find);
            Check(!find.IsEnabled && Has(window.Tools, "Aranıyor…"), "özel yerler aranıyor");
            Check(WaitFor(() => find.IsEnabled, 30000), "bitti");
            List<ShotMark> found = model.Edit.Marks.Skip(before).ToList();
            ShotMark address = found.Find(m => m.Y1 < 160 && m.Y2 > 140);
            Check(found.Count == 1 && address != null && address.X1 > 700 && address.X2 > 850 && address.X2 < 960, "yalnızca sunucu adresi gizlendi: " + found.Count + (address == null ? "" : " " + Math.Round(address.X1) + "–" + Math.Round(address.X2)));
            Check(Has(window.Tools, Text.Format("%lld yer gizlendi", found.Count)), "kaç yer olduğu yazıyor");
            Shoot(window, "shot-edit-found");
            Press(find);
            WaitFor(() => find.IsEnabled, 30000);
            Check(model.Edit.Marks.Count == before + found.Count && Has(window.Tools, "Yeni bir yer yok"), "ikinci kez aynı yer eklenmiyor");
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit.Marks.Count == before, "tek adımda geri alınıyor");
            // Somebody draws while it is looking. That may be over sooner than a test can press two things.
            model.BeginDrag();
            Press(find);
            bool waits = !WaitFor(() => find.IsEnabled, 3000) && Has(window.Tools, "Aranıyor…") && model.Edit.Marks.Count == before;
            model.EndDrag();
            Check(waits && WaitFor(() => find.IsEnabled, 30000) && model.Edit.Marks.Count == before + found.Count, "o sırada bir şey çizilirken bulunanlar kaybolmuyor, çizim bitince geliyor");
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit.Marks.Count == before, "o da tek adımda geri alınıyor");
        }

        static void CheckKeysBeside(ShotWindow window, ShotMark arrow)
        {
            ShotModel model = window.Model;
            ShotEdit before = model.Edit;
            model.SelectedIndex = model.Edit.Marks.FindIndex(m => m.Id == arrow.Id);
            double x = model.Selected.X1;
            ValueSlider slider = All<ValueSlider>(window.Beside).First(s => s.IsVisible);
            KadrajWindow.RobotFocus = slider;
            Check(!window.React(Keys.Right, ModifierKeys.None) && model.Selected.X1 == x, "sürgüdeyken ok tuşu işareti oynatmıyor");
            double from = slider.Value;
            Action press = delegate
            {
                slider.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(slider), 0, from > slider.Low + 6 ? Keys.Left : Keys.Right) { RoutedEvent = Keyboard.KeyDownEvent });
            };
            for (int i = 0; i < 6; i++) press();
            bool isElsewhere = Math.Abs(slider.Value - from) > 1e-6 && model.Edit != before;
            KadrajWindow.RobotFocus = null;
            window.React(Keys.Z, ModifierKeys.Control);
            Check(isElsewhere && model.Edit == before && IsNear(slider.Value, from, 1e-6), "basılı tutulan tuş tek adımda geri alınıyor");
            press();
            ShotEdit first = model.Edit;
            Wait(700);
            press();
            bool isAnother = model.Edit != first;
            window.React(Keys.Z, ModifierKeys.Control);
            Check(isAnother && model.Edit == first && first != before, "biraz sonra basılan tuş ayrı adım");
            window.React(Keys.Z, ModifierKeys.Control);
            model.SelectedIndex = model.Edit.Marks.FindIndex(m => m.Id == arrow.Id);
            Check(window.React(Keys.Right, ModifierKeys.None) && model.Selected.X1 == x + 1, "sürgüden çıkınca yine işareti oynatıyor");
            window.React(Keys.Z, ModifierKeys.Control);
            Check(model.Edit == before, "geri alındı");
        }

        /// <summary>Beside a picture as high as the window there is no room for a hint, and it must not lie on what is being written.</summary>
        static void CheckHintBeside()
        {
            ShotHabits habits = Settings.Shared.ShotHabits;
            Settings.Shared.ShotHabits = new ShotHabits();
            KadrajApp.OpenShot(PretendedChat(900, 1500), "Uzun sohbet");
            ShotWindow window = Open<ShotWindow>();
            Wait(200);
            ShotStage stage = window.Stage;
            FrameworkElement hint = (FrameworkElement)Field(stage, "hint");
            window.React(Keys.D3, ModifierKeys.None);
            double upper = hint.TranslatePoint(new Point(), stage).Y;
            foreach (int y in new[] { 60, 1300 })
            {
                stage.Press(stage.Seen(300, y));
                stage.Release();
                stage.Field.Text = "Uzun bir başlık yazılıyor";
                Wait(60);
                Rect written = stage.Field.TransformToVisual(stage).TransformBounds(new Rect(stage.Field.RenderSize)), said = hint.TransformToVisual(stage).TransformBounds(new Rect(hint.RenderSize));
                Check(stage.IsWriting && stage.Hint != null && !written.IntersectsWith(said) && said.Top >= 0 && said.Bottom <= stage.ActualHeight && (y == 60 ? said.Top > upper : said.Top == upper),
                    "ipucu yazılanın üstünde durmuyor: " + written.Top.ToString("0") + "–" + written.Bottom.ToString("0") + ", " + said.Top.ToString("0") + "–" + said.Bottom.ToString("0"));
                if (y == 60) Shoot(window, "shot-edit-writing-above");
                window.React(Keys.Escape, ModifierKeys.None);
                stage.Field.Text = "";
                stage.EndWriting();
            }
            window.Close();
            Settings.Shared.ShotHabits = habits;
        }

        /// <summary>One that was saved some time ago, a picture that is not ours, and something that is none.</summary>
        static void CheckShotFile(string file)
        {
            Console.WriteLine("Dosyadan");
            List<string> asked = new List<string>();
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                asked.Add(title);
                return 0;
            };
            KadrajApp.OpenShot(file);
            KadrajApp.OpenShot(file);
            Check(WaitFor(() => Open<ShotWindow>() != null, 10000), "kayıtlı görüntü açıldı");
            Wait(300);
            KadrajApp.OpenShot(file);
            Wait(300);
            ShotWindow window = Open<ShotWindow>();
            Check(Application.Current.Windows.OfType<ShotWindow>().Count() == 1 && window.Title == Path.GetFileNameWithoutExtension(file), "iki kez istenince tek pencere");
            Check(Differing(window.Model.Shot, OpenShotFile(file)) == 0 && !window.Model.HasNews, "her pikseli aynı");
            window.Close();
            string strange = Path.Combine(Path.GetDirectoryName(file), "saydam.png");
            byte[] red = new byte[40 * 30 * 4];
            for (int i = 0; i < red.Length; i += 4)
            {
                red[i + 2] = 255;
                red[i + 3] = (byte)(i < red.Length / 2 ? 128 : 255);
            }
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(40, 30, 96, 96, PixelFormats.Bgra32, null, red, 160)));
            using (FileStream s = File.Create(strange)) encoder.Save(s);
            KadrajApp.OpenShot(strange);
            Check(WaitFor(() => Open<ShotWindow>() != null, 10000), "saydam bir resim de açılıyor");
            window = Open<ShotWindow>();
            byte[] seen = window.Model.Shot.Pixels;
            Check(IsNear(seen[0], 127) && seen[2] == 255 && seen[3] == 255 && seen[seen.Length - 4] == 0 && seen[seen.Length - 2] == 255, "saydam yeri beyazın üstünde: " + seen[2] + ", " + seen[1] + ", " + seen[0]);
            window.Close();
            File.WriteAllText(strange, "bu bir resim değil");
            KadrajApp.OpenShot(strange);
            Check(WaitFor(() => asked.Count > 0, 10000) && asked[0] == Text.Get("Görüntü açılamadı") && Open<ShotWindow>() == null, "bozuk dosyanın nedeni söyleniyor");
            File.Delete(strange);
        }

        static void Save(ShotWindow window)
        {
            window.Save();
            WaitFor(() => !window.IsWorking, 10000);
        }
    }
}
