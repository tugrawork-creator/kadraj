using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shots;

namespace Kadraj.App
{
    /// <summary>What becomes of a screenshot that is edited: its pixels, what is hidden, the marks, the way back.</summary>
    static partial class ShotTest
    {
        static void CheckEditing()
        {
            CheckModel();
            CheckHiding();
            CheckGuessing();
            CheckPixels();
            CheckMarks();
        }

        // ------------------------------------------------------------------ Pictures

        /// <summary>Full of detail, as a page of text: every pixel black, white or a colour.</summary>
        static Shot Page(int width, int height, int seed)
        {
            Random random = new Random(seed);
            Shot s = new Shot { Width = width, Height = height, Pixels = new byte[width * height * 4], Bounds = new RectI(0, 0, width, height) };
            random.NextBytes(s.Pixels);
            for (int i = 0; i < width * height; i++)
            {
                int kind = s.Pixels[i * 4 + 3] % 5;
                if (kind < 4)
                    for (int k = 0; k < 3; k++) s.Pixels[i * 4 + k] = (byte)(kind == 0 ? 0 : 255);
            }
            return s;
        }

        static Shot Copy(Shot s)
        {
            return new Shot { Width = s.Width, Height = s.Height, Pixels = (byte[])s.Pixels.Clone(), Bounds = s.Bounds };
        }

        /// <summary>How many pixels of a part are not the same, transparency aside</summary>
        static int Different(Shot a, int left, int top, Shot b, RectI part)
        {
            int count = 0;
            for (int y = 0; y < part.Height; y++)
                for (int x = 0; x < part.Width; x++)
                {
                    int i = ((top + y) * a.Width + left + x) * 4, k = ((part.Top + y) * b.Width + part.Left + x) * 4;
                    if (a.Pixels[i] != b.Pixels[k] || a.Pixels[i + 1] != b.Pixels[k + 1] || a.Pixels[i + 2] != b.Pixels[k + 2]) count++;
                }
            return count;
        }

        static bool AreSame(Shot a, Shot b)
        {
            return a.Width == b.Width && a.Height == b.Height && Different(a, 0, 0, b, new RectI(0, 0, b.Width, b.Height)) == 0;
        }

        static ShotMark Hide(double left, double top, double right, double bottom, MaskKind kind)
        {
            return new ShotMark { Kind = MarkKind.Hide, Hiding = kind, X1 = left, Y1 = top, X2 = right, Y2 = bottom };
        }

        // ------------------------------------------------------------------ What is hidden

        /// <summary>Another page with the same averages: inside of each piece the pixels change places.</summary>
        static Shot Shuffled(Shot s, ShotHiding hiding)
        {
            Random random = new Random(5);
            Shot other = Copy(s);
            for (int row = 0; row < hiding.Down; row++)
                for (int column = 0; column < hiding.Across; column++)
                {
                    int left = hiding.Area.Left + ShotHiding.Part(column, hiding.Across, hiding.Area.Width), right = hiding.Area.Left + ShotHiding.Part(column + 1, hiding.Across, hiding.Area.Width);
                    int top = hiding.Area.Top + ShotHiding.Part(row, hiding.Down, hiding.Area.Height), bottom = hiding.Area.Top + ShotHiding.Part(row + 1, hiding.Down, hiding.Area.Height);
                    int w = right - left, count = w * (bottom - top);
                    for (int i = count - 1; i > 0; i--)
                    {
                        int k = random.Next(i + 1), a = ((top + i / w) * s.Width + left + i % w) * 4, b = ((top + k / w) * s.Width + left + k % w) * 4;
                        for (int c = 0; c < 4; c++)
                        {
                            byte kept = other.Pixels[a + c];
                            other.Pixels[a + c] = other.Pixels[b + c];
                            other.Pixels[b + c] = kept;
                        }
                    }
                }
            return other;
        }

        static void CheckHiding()
        {
            Console.WriteLine("Gizleme");
            Shot page = Page(641, 367, 1);
            using (ShotPainter painter = new ShotPainter())
                foreach (MaskKind kind in Kadraj.Editor.Titles.All<MaskKind>())
                {
                    string name = Kadraj.Editor.Titles.Of(kind) + ": ";
                    ShotMark mark = Hide(100.4, 60.7, 380.2, 199.5, kind);
                    ShotHiding hiding = ShotHiding.Of(page, mark, 1);
                    Check(Is(hiding.Area, 100, 60, 381, 200), name + "yarım pikseller de gizli");
                    Check(kind == MaskKind.Cover ? hiding.Across * hiding.Down == 1 : hiding.Area.Width / hiding.Across >= 46 && hiding.Area.Height / hiding.Down >= 46,
                        name + "resimden alınan parçalar iri: " + hiding.Area.Width / hiding.Across + "x" + hiding.Area.Height / hiding.Down);
                    ShotEdit edit = new ShotEdit { Marks = { mark } };
                    Shot done = painter.Finish(page, edit), other = Shuffled(page, hiding);
                    Check(Different(done, 0, 0, page, new RectI(0, 0, 641, 60)) == 0 && Different(done, 0, 200, page, new RectI(0, 200, 641, 367)) == 0
                        && Different(done, 0, 60, page, new RectI(0, 60, 100, 200)) == 0 && Different(done, 381, 60, page, new RectI(381, 60, 641, 200)) == 0, name + "çevresine dokunulmadı");
                    Check(Different(done, 100, 60, page, hiding.Area) > hiding.Area.Width * hiding.Area.Height * 0.99, name + "yerinde başka bir şey var");
                    // Whatever could be read there, the result is the same to the last bit. Also where the picture is its own background.
                    Check(Different(page, 100, 60, other, hiding.Area) > 10000 && AreSame(done, painter.Finish(other, edit)), name + "altında ne yazdığı sonucu değiştirmiyor");
                    edit.HasBackground = true;
                    edit.Style.Background.Kind = BackgroundKind.Video;
                    Shot framed = painter.Finish(page, edit);
                    Check(AreSame(framed, painter.Finish(other, edit)), name + "resmin kendisi arka plan olunca da");
                    Check(!AreSame(framed, painter.Finish(page, new ShotEdit { HasBackground = true, Style = edit.Style })), name + "arka plandaki de gizli");
                    ShotMark second = Json.Copy(mark);
                    second.Id = Guid.NewGuid();
                    if (kind != MaskKind.Cover) Check(!AreSame(done, painter.Finish(page, new ShotEdit { Marks = { second } })), name + "deseni her seferinde rastgele");
                }
            Shot plain = new Shot { Width = 300, Height = 200, Pixels = Enumerable.Repeat((byte)200, 300 * 200 * 4).ToArray() };
            byte[] pixels = (byte[])plain.Pixels.Clone();
            ShotHiding.Of(plain, Hide(20, 20, 280, 180, MaskKind.Blur), 1).Apply(pixels, 300);
            Check(pixels.Where((b, i) => i % 4 < 3).All(b => b == 200), "boş yer düz kalıyor");
            Check(ShotHiding.Of(plain, Hide(400, 20, 480, 180, MaskKind.Blur), 1) == null, "resmin dışında gizlenecek bir şey yok");
            Shot tiny = Page(3, 2, 4);
            ShotHiding.Of(tiny, Hide(1, 0, 2, 2, MaskKind.Pixelate), 1).Apply(tiny.Pixels, 3);
            BitmapSource small = ShotHiding.Of(page, Hide(100, 60, 380, 200, MaskKind.Blur), 1).Picture(70, 35);
            Check(small.PixelWidth == 70 && small.PixelHeight == 35 && small.IsFrozen, "göz için küçüğü");
        }

        static Shot Written(string text)
        {
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                d.DrawRectangle(Brushes.White, null, new Rect(0, 0, 260, 60));
                d.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 18, Brushes.Black, null, TextFormattingMode.Ideal, 1), new Point(20, 16));
            }
            RenderTargetBitmap b = new RenderTargetBitmap(260, 60, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            Shot s = new Shot { Width = 260, Height = 60, Pixels = new byte[260 * 60 * 4], Bounds = new RectI(0, 0, 260, 60) };
            b.CopyPixels(s.Pixels, 260 * 4, 0);
            return s;
        }

        /// <summary>
        /// Somebody who knows Kadraj, the font and the place tries which of thirty addresses is the hidden one: they hide each
        /// of them as Kadraj would, very often, and take the one that comes closest. Squares of the usual size give it away every
        /// time.
        /// </summary>
        static void CheckGuessing()
        {
            const int texts = 30, rounds = 90;
            Random random = new Random(11);
            Shot[] pages = Enumerable.Range(0, texts).Select(i => Written(new string(Enumerable.Range(0, 11).Select(k => (char)('a' + random.Next(26))).ToArray()) + "@mail.com")).ToArray();
            RectI area = new RectI(16, 14, 236, 44);
            // Averages of 8 x 8: what most programs do
            Func<Shot, int, int, double[]> averages = (s, columns, rows) =>
            {
                double[] a = new double[columns * rows];
                int[] n = new int[a.Length];
                for (int y = 0; y < area.Height; y++)
                    for (int x = 0; x < area.Width; x++)
                    {
                        int cell = y * rows / area.Height * columns + x * columns / area.Width;
                        a[cell] += s.Pixels[((area.Top + y) * s.Width + area.Left + x) * 4 + 1];
                        n[cell]++;
                    }
                return a.Select((v, i) => v / n[i]).ToArray();
            };
            Func<double[], double[][], int> closest = (seen, all) => Enumerable.Range(0, all.Length).OrderBy(i => all[i].Zip(seen, (a, b) => (a - b) * (a - b)).Sum()).First();
            foreach (MaskKind kind in Kadraj.Editor.Titles.All<MaskKind>())
            {
                int found = 0, foundUsual = 0;
                ShotHiding first = ShotHiding.Of(pages[0], Hide(area.Left, area.Top, area.Right, area.Bottom, kind), 1);
                double[][] known = pages.Select(p => averages(p, first.Across, first.Down)).ToArray(), usual = pages.Select(p => averages(p, area.Width / 8, area.Height / 8)).ToArray();
                for (int i = 0; i < rounds; i++)
                {
                    int secret = random.Next(texts);
                    Shot hidden = Copy(pages[secret]);
                    ShotHiding.Of(pages[secret], Hide(area.Left, area.Top, area.Right, area.Bottom, kind), 1).Apply(hidden.Pixels, hidden.Width);
                    if (closest(averages(hidden, first.Across, first.Down), known) == secret) found++;
                    if (closest(usual[secret].Select(v => v + random.NextDouble() * 6 - 3).ToArray(), usual) == secret) foundUsual++;
                }
                Check(found < rounds / 4 && foundUsual > rounds * 0.95, Kadraj.Editor.Titles.Of(kind) + ": " + texts + " adresten hangisi gizli, tahmin edenin tutturduğu " + found * 100 / rounds
                    + "%, alışılmış karelerde " + foundUsual * 100 / rounds + "%");
            }
        }

        // ------------------------------------------------------------------ Pixels

        static void CheckPixels()
        {
            Console.WriteLine("Arka plan");
            using (ShotPainter painter = new ShotPainter())
            {
                Shot page = Page(643, 365, 2);
                Check(AreSame(painter.Finish(page, new ShotEdit()), page), "dokunulmayan resim aynı kalıyor");
                byte[] before = (byte[])page.Pixels.Clone();
                ShotEdit part = new ShotEdit();
                part.SetPart(new RectI(33, 21, 514, 300), 643, 365);
                Shot cut = painter.Finish(page, part);
                Check(cut.Width == 481 && cut.Height == 279 && Different(cut, 0, 0, page, new RectI(33, 21, 514, 300)) == 0, "kırpılan yer: " + cut.Width + "x" + cut.Height);

                int wrong = 0, count = 0, uneven = 0;
                foreach (Shot shot in new[] { page, Page(364, 641, 3), Page(97, 95, 4), Page(900, 41, 6) })
                    foreach (AspectRatio aspect in Kadraj.Editor.Titles.All<AspectRatio>())
                        foreach (double padding in new[] { 0, 0.031, 0.08, 0.3 })
                            foreach (bool isCut in new[] { false, true })
                            {
                                ShotEdit e = new ShotEdit { HasBackground = true };
                                e.Style.Aspect = aspect;
                                e.Style.Padding = padding;
                                e.Style.CornerRadius = count % 3 * 30;
                                e.Style.Background.GradientIndex = count % 5;
                                if (isCut) e.SetPart(new RectI(7, 5, shot.Width - 4, shot.Height - 11), shot.Width, shot.Height);
                                ShotLayout l = new ShotLayout(e, shot.Width, shot.Height);
                                Shot done = painter.Finish(shot, e);
                                count++;
                                double? ratio = Scene.Ratio(aspect);
                                if (done.Width != l.Width || done.Height != l.Height || ratio.HasValue && Math.Abs(l.Width - l.Height * ratio.Value) > 2 + 2 * ratio.Value) uneven++;
                                // What the graphics card made of it, before the original pixels were put back
                                wrong += OutsideCorners(done, l, shot);
                                ShotPainter.Painting shown = painter.Preview(shot, e, 1);
                                Shot seen = Of(shown.Picture);
                                wrong += OutsideCorners(seen, l, shot);
                                if (Math.Abs(shown.Screen.Left * l.Width - l.Left) > 0.01 || Math.Abs(shown.Screen.Bottom * l.Height - l.Top - l.Part.Height) > 0.01) uneven++;
                            }
                Check(uneven == 0, count + " biçimde boyu ve yeri doğru");
                Check(wrong == 0, count + " biçimde resmin pikselleri aynı, ekran kartından geçse de: " + wrong + " başka");
                Check(before.SequenceEqual(page.Pixels), "çekilen resim hiç değişmiyor");

                ShotEdit big = new ShotEdit { HasBackground = true };
                Shot large = Page(3840, 2160, 9);
                Stopwatch watch = Stopwatch.StartNew();
                Shot whole = painter.Finish(large, big);
                long first = watch.ElapsedMilliseconds;
                watch.Restart();
                big.Marks.Add(new ShotMark { Kind = MarkKind.Frame, X1 = 100, Y1 = 100, X2 = 3700, Y2 = 2000 });
                ShotMarks.Paint(whole, big, new ShotLayout(big, 3840, 2160), 2);
                long marks = watch.ElapsedMilliseconds;
                watch.Restart();
                painter.Preview(large, big, 0.3);
                long preview = watch.ElapsedMilliseconds;
                watch.Restart();
                big.Style.Padding = 0.1;
                painter.Preview(large, big, 0.3);
                Console.WriteLine("         4K: arka plan " + first + " ms, işaretler " + marks + " ms, göz için ilk " + preview + " ms, sonra " + watch.ElapsedMilliseconds + " ms; sonuç " + whole.Width + "x" + whole.Height);
            }
        }

        /// <summary>Pixels of the picture that are not as they were, its round corners left out</summary>
        static int OutsideCorners(Shot done, ShotLayout l, Shot shot)
        {
            int corner = l.Radius > 0.5 ? (int)Math.Ceiling(l.Radius) + 1 : 0, w = l.Part.Width, h = l.Part.Height, wrong = 0;
            if (h > 2 * corner) wrong += Different(done, l.Left, l.Top + corner, shot, new RectI(l.Part.Left, l.Part.Top + corner, l.Part.Right, l.Part.Bottom - corner));
            if (w > 2 * corner)
            {
                wrong += Different(done, l.Left + corner, l.Top, shot, new RectI(l.Part.Left + corner, l.Part.Top, l.Part.Right - corner, l.Part.Top + Math.Min(h, corner)));
                wrong += Different(done, l.Left + corner, l.Top + h - Math.Min(h, corner), shot, new RectI(l.Part.Left + corner, l.Part.Bottom - Math.Min(h, corner), l.Part.Right - corner, l.Part.Bottom));
            }
            return wrong;
        }

        static Shot Of(BitmapSource b)
        {
            Shot s = new Shot { Width = b.PixelWidth, Height = b.PixelHeight, Pixels = new byte[b.PixelWidth * b.PixelHeight * 4] };
            new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0).CopyPixels(s.Pixels, s.Width * 4, 0);
            return s;
        }

        // ------------------------------------------------------------------ Marks

        static void CheckMarks()
        {
            Console.WriteLine("İşaretler");
            Shot page = Page(640, 400, 7);
            ShotMark arrow = new ShotMark { Kind = MarkKind.Arrow, X1 = 60, Y1 = 60, X2 = 200, Y2 = 120 };
            ShotMark frame = new ShotMark { Kind = MarkKind.Frame, X1 = 300, Y1 = 50, X2 = 420, Y2 = 140, Color = ShotMark.Colors[3] };
            ShotMark text = new ShotMark { Kind = MarkKind.Text, X1 = 80, Y1 = 220, Text = "Buraya\nbak", Color = ShotMark.Colors[1] };
            foreach (bool isFramed in new[] { false, true })
                foreach (ShotMark m in new[] { arrow, frame, text })
                    using (ShotPainter painter = new ShotPainter())
                    {
                        ShotEdit e = new ShotEdit { HasBackground = isFramed, Marks = { m } };
                        ShotLayout l = new ShotLayout(e, 640, 400);
                        Shot done = painter.Finish(page, e), bare = Copy(done);
                        ShotMarks.Paint(done, e, l, 1);
                        Area b = ShotMarks.Bounds(m, 1).Offset(l.Left, l.Top).Outward();
                        int inside = 0, outside = 0;
                        for (int i = 0; i < done.Width * done.Height; i++)
                        {
                            if (done.Pixels[i * 4] == bare.Pixels[i * 4] && done.Pixels[i * 4 + 1] == bare.Pixels[i * 4 + 1] && done.Pixels[i * 4 + 2] == bare.Pixels[i * 4 + 2]) continue;
                            if (b.Contains(i % done.Width, i / done.Width)) inside++;
                            else outside++;
                        }
                        Check(outside == 0 && inside > 300, m.Kind + (isFramed ? " arka planla" : "") + ": çevresi aynı, kendisi " + inside + " piksel");
                    }
            Shot red = Copy(page);
            ShotEdit both = new ShotEdit { Marks = { arrow, new ShotMark { Kind = MarkKind.Text, X1 = 100, Y1 = 60, Text = "    ", Color = ShotMark.Colors[4] } } };
            ShotMarks.Paint(red, both, new ShotLayout(both, 640, 400), 1);
            Check(IsLike(At(red, 118, 84), Colors.White), "sonuncusu üstte: " + At(red, 118, 84));
            Check(ShotMarks.IsAt(arrow, 1, new Vec(130, 90), 6, false) && !ShotMarks.IsAt(arrow, 1, new Vec(130, 130), 6, false) && !ShotMarks.IsAt(arrow, 1, new Vec(260, 146), 6, false), "ok üzerinden tutuluyor");
            Check(ShotMarks.IsAt(frame, 1, new Vec(302, 90), 6, false) && !ShotMarks.IsAt(frame, 1, new Vec(360, 95), 6, false) && ShotMarks.IsAt(frame, 1, new Vec(360, 95), 6, true), "çerçeve kenarından, seçiliyse içinden de");
            Rect place = ShotMarks.PlaceOf(text, 1);
            Check(ShotMarks.IsAt(text, 1, new Vec(place.Right - 3, place.Bottom - 3), 0, false) && place.Height > 70 && place.Width > 90, "yazı yüzeyinden: " + place.Width.ToString("0") + "x" + place.Height.ToString("0"));
            Check(ShotMarks.LetterColor(new ShotMark { Color = ShotMark.Colors[4] }) != Brushes.White && ShotMarks.LetterColor(new ShotMark { Color = ShotMark.Colors[1] }) != Brushes.White
                && ShotMarks.LetterColor(new ShotMark { Color = ShotMark.Colors[0] }) == Brushes.White && ShotMarks.LetterColor(new ShotMark { Color = ShotMark.Colors[5] }) == Brushes.White, "açık renkte harfler koyu");
        }

        // ------------------------------------------------------------------ The way back

        static void CheckModel()
        {
            Console.WriteLine("Düzenleme");
            ShotModel m = new ShotModel(Page(640, 400, 8));
            int told = 0;
            m.Changed += delegate { told++; };
            Check(!m.HasNews && !m.CanUndo && !m.HasAnything, "yeni açılan resimde kaybolacak bir şey yok");
            m.Color = ShotMark.Colors[3];
            m.Size = 1.7;
            ShotMark arrow = m.NewMark(MarkKind.Arrow);
            arrow.X1 = 10;
            arrow.Y1 = 10;
            arrow.X2 = 100;
            arrow.Y2 = 100;
            m.Add(arrow);
            Check(m.HasNews && m.SelectedIndex == 0 && m.Selected.Color.Equals(ShotMark.Colors[3]) && m.Selected.Size == 1.7, "yeni işaret seçili, eldeki renk ve boyla");
            m.BeginDrag();
            for (int i = 0; i < 30; i++) m.UpdateSelected(k => k.Move(1, 2));
            m.EndDrag();
            Check(m.Selected.X1 == 40 && m.Selected.Y1 == 70, "sürükleniyor");
            m.Undo();
            Check(m.Edit.Marks.Count == 1 && m.Edit.Marks[0].X1 == 10 && m.CanRedo, "sürüklemenin tümü tek adımda geri");
            m.Redo();
            Check(m.Edit.Marks[0].X1 == 40, "yeniden ileri");
            m.Undo();
            m.SelectedIndex = 0;
            m.BeginDrag();
            m.UpdateSelected(k => k.Move(50, 0));
            m.CancelDrag();
            Check(m.Edit.Marks[0].X1 == 10 && m.CanRedo && !m.IsDragging, "vazgeçilen sürükleme iz bırakmıyor");
            m.SelectedIndex = 0;
            m.Color = ShotMark.Colors[1];
            Check(m.Edit.Marks[0].Color.Equals(ShotMark.Colors[1]) && m.NewMark(MarkKind.Frame).Color.Equals(ShotMark.Colors[1]), "seçilinin rengi değişiyor, sonrakiler de öyle");
            m.Keep(m.Edit);
            Check(!m.HasNews && m.HasAnything, "kaydedilince kaybolacak bir şey kalmıyor");

            m.Tool = ShotTool.Crop;
            Check(m.IsCropping && Is(m.Cropping, 0, 0, 640, 400) && m.SelectedIndex < 0, "kırparken bütün resim");
            m.Cropping = new RectI(200, 100, 600, 380);
            m.CancelCrop();
            Check(!m.IsCropping && m.Tool == ShotTool.Arrow && m.Edit.CropWidth == 0, "vazgeçince olduğu gibi");
            m.Tool = ShotTool.Text;
            ShotMark kept = m.NewMark(MarkKind.Frame);
            kept.Area = new Area(250, 150, 330, 220);
            m.Add(kept);
            m.Tool = ShotTool.Crop;
            m.Cropping = new RectI(200, 100, 600, 380);
            m.ApplyCrop();
            Check(m.Tool == ShotTool.Text && m.Edit.CropWidth == 400 && m.Edit.Marks.Count == 1 && m.Edit.Marks[0].Kind == MarkKind.Frame, "kırpılan yerdeki işaret de gidiyor, içerideki kalıyor");
            m.Undo();
            Check(m.Edit.Marks.Count == 2 && m.Edit.CropWidth == 0, "tek adımda geri");
            m.SelectedIndex = 1;
            m.RemoveSelected();
            Check(m.Edit.Marks.Count == 1 && m.Selected == null, "seçili silindi");

            // Cut away and back again: what the user has covered must not be readable then.
            ShotMark cover = m.NewMark(MarkKind.Hide);
            cover.Area = new Area(20, 20, 120, 60);
            m.Add(cover);
            foreach (RectI part in new[] { new RectI(200, 100, 600, 380), new RectI(300, 150, 600, 380), new RectI(0, 0, 640, 400) })
            {
                m.Tool = ShotTool.Crop;
                m.Cropping = part;
                m.ApplyCrop();
            }
            List<ShotMark> covers = m.Edit.Marks.Where(x => x.Kind == MarkKind.Hide).ToList();
            Check(covers.Count == 1 && covers[0].X1 == 20 && covers[0].Y1 == 20 && covers[0].X2 == 120 && covers[0].Y2 == 60, "iki kez kırpılıp geri açılınca gizlenen yer yine gizli");
            while (m.CanUndo) m.Undo();
            Check(!m.HasAnything && !m.HasNews && told > 40, "en başa kadar geri");
            Check(Json.Same(m.Shot.Pixels.Length, 640 * 400 * 4), "resim yerinde");
        }
    }
}
