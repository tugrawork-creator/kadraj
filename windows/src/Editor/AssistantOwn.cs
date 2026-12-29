using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Direction;
using Kadraj.Export;
using Kadraj.Highlights;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>What Kadraj does by itself: on this computer, for nothing, and without an account.</summary>
    sealed partial class AssistantSheet
    {
        /// <summary>The looks that are offered here; all the others are on the page of the subtitles.</summary>
        static readonly string[] offered = { "Patlayan", "Karaoke", "Kutulu", "Espor" };

        readonly Thumbnails thumbnails;
        Job<ReadyClip> clipping;
        /// <summary>What has come of the last one; its clip is null if there was no moment left</summary>
        ReadyClip ready;
        /// <summary>The recording is written down so that it gets subtitles. / That was begun here, and not on the page of the text.</summary>
        bool isSubtitling, isOwnSpeech;
        /// <summary>What is said about the last thing (ownWords) is that nothing has come of it.</summary>
        bool hasFailed;
        /// <summary>ownWords also says that a part of the video has not been written down yet.</summary>
        bool tellsOfRest;
        /// <summary>A clip is being written into the library. It is counted in HighlightClips.Making, so Kadraj does not quit now.</summary>
        bool isWriting;

        /// <summary>A clip is being made. Whoever closes the window now does not get it.</summary>
        public bool IsClipping { get { return clipping != null; } }

        void SetWriting(bool isNow)
        {
            if (isNow == isWriting) return;
            isWriting = isNow;
            HighlightClips.Making += isNow ? 1 : -1;
        }

        void Fail(string words)
        {
            ownWords = words;
            hasFailed = words != null;
            tellsOfRest = false;
        }

        static SubtitleDesign ChosenLook
        {
            get { return SubtitleDesign.All.Find(d => d.Key == Settings.Shared.ClipLook) ?? SubtitleDesign.All.Find(d => d.Key == offered[0]); }
        }

        UIElement ByItself()
        {
            Button make = Ui.Button("", MakeReadyClip, "AccentButton");
            make.Height = 46;
            Look.SetRadius(make, new CornerRadius(14));
            TextBlock note = Small("");
            OnUpdate(delegate
            {
                Ui.SetContent(make, ready != null && ready.Clip != null ? Text.Get("Bir Klip Daha Yap") : Text.Get("Bana Hazır Klip Yap"), Glyph.Wand);
                SpeechModel model = Project.HasMicAudio && Model.Speech.Spoken == null ? SpeechModel.For(ReadyClip.LanguageOf(Model)) : null;
                note.Text = (Arrangement.IsWide(Project) ? Text.Get("En iyi anı bulur, dikey yapar, konuşmana altyazı ekler. Bu kayıt olduğu gibi kalır.")
                    : Text.Get("En iyi anı bulur, konuşmana altyazı ekler. Bu kayıt olduğu gibi kalır.")) + (model != null ? TranscribePage.FirstTime(model) : "");
            });
            Button all = Wide(Text.Get("Bütün Stiller ve Yazı Tipleri"), Glyph.Letters, delegate { showText(1); });
            List<Ready> tools = new List<Ready>
            {
                new Ready { Name = Text.Get("Altyazı Ekle"), Glyph = Glyph.Letters, Own = AddSubtitles },
                new Ready { Name = Text.Get("Boş Yerleri Kes"), Glyph = Glyph.Cut, Own = CutIdle },
                new Ready { Name = Text.Get("En İyi Anları Bul"), Glyph = Glyph.Flag, Own = delegate { KadrajApp.OpenHighlights(Project); } },
                new Ready { Name = Text.Get("Özel Bilgileri Bul"), Glyph = Glyph.Shield, Own = delegate
                {
                    show(InspectorTab.Mask);
                    Model.FindPrivate();
                } }
            };
            return Section(() => HasNews ? Text.Get("Başka ne yapılsın?") : Text.Get("Kadraj Yapsın"),
                ShownWhile(() => !HasNews, Lead(Text.Get("Hepsi bu bilgisayarda olur. Ücretsiz, hesap gerekmez, kaydın dışarı çıkmaz."))),
                Ui.Column(9, make, note),
                Ui.Column(9, Caption(Text.Get("Altyazı stili")), Looks(), ShownWhile(() => Model.Speech.Spoken != null, all)),
                Tiles(tools));
        }

        /// <summary>How the subtitles look that Kadraj adds. If there are some in the video, they change at once.</summary>
        UIElement Looks()
        {
            UniformGrid grid = Tile.Table(2, true);
            Dictionary<Tile, SubtitleDesign> tiles = new Dictionary<Tile, SubtitleDesign>();
            Dictionary<Tile, SubtitleSample> samples = new Dictionary<Tile, SubtitleSample>();
            foreach (string key in offered)
            {
                SubtitleDesign design = SubtitleDesign.All.Find(d => d.Key == key);
                SubtitleSample sample = new SubtitleSample(design);
                Tile tile = new Tile(sample, design.Name, 9, delegate
                {
                    Settings.Shared.ClipLook = design.Key;
                    Settings.Shared.Save();
                    if (Project.Subtitles.Visible) Change(Text.Get("Altyazı stili"), p => design.ApplyTo(p.Subtitles), false);
                    Expire();
                }, design.Name);
                tile.MouseEnter += delegate { sample.Play(); };
                tile.MouseLeave += delegate { sample.Stop(); };
                tiles[tile] = design;
                samples[tile] = sample;
                grid.Children.Add(tile);
            }
            OnUpdate(delegate
            {
                ImageSource ground = thumbnails.At(Model.ShownSource);
                bool isShown = Project.Subtitles.Visible;
                foreach (Tile t in tiles.Keys)
                {
                    t.IsChosen = isShown ? tiles[t].Matches(Project.Subtitles) : tiles[t] == ChosenLook;
                    samples[t].Show(Project.Subtitles, ground);
                }
            });
            thumbnails.Added += Expire;
            return grid;
        }

        /// <summary>For somebody who wants more than that and has not connected anybody</summary>
        UIElement Invitation()
        {
            return Section(Text.Get("Yapay Zekâya Yaptır"),
                Lead(Text.Get("Ne istediğini yazarsın, ChatGPT ya da Claude kurgular: “Kazandığım yere yakınlaş”, “bir dakikaya indir” gibi. Kendi hesabını bağlaman gerekir.")),
                Wide(Text.Get("Hesap Bağla"), Glyph.Outside, delegate { Choose(true); }));
        }

        // ------------------------------------------------------------------ A clip that is ready

        void MakeReadyClip()
        {
            if (IsAtWork || Model.IsDeleted) return;
            if (Model.Privacy.IsSearching && Dialog.Ask(Window.GetWindow(this), Text.Get("Özel bilgiler hâlâ aranıyor"), Text.Get("Klip arama bitmeden hazır olursa, sonradan bulunan yerler klipte açık kalır."),
                new[] { Text.Get("Aramayı Bekle"), Text.Get("Yine de Klip Yap") }, 0) == 0) return;
            // The question took a while.
            if (IsAtWork || isStopped || Model.IsDeleted) return;
            Forget();
            // The one that is marked as chosen above
            ReadyClip.Order order = new ReadyClip.Order(Model, Project.Subtitles.Visible ? null : ChosenLook);
            clipping = new Job<ReadyClip>("Ready clip", (cancel, tell) => order.Make(cancel, tell), delegate(ReadyClip made, Exception e)
            {
                SetWriting(false);
                clipping = null;
                ProjectStore.Shared.Reload();
                if (e == null)
                {
                    made.IsEarly = made.Clip != null && Model.Privacy.IsSearching;
                    ready = made;
                }
                else
                {
                    if (!(e is UserException)) CrashLog.Write(e);
                    Fail(UserException.Describe(e, Text.Get("Klip yapılamadı")));
                }
                Expire();
                ScrollToTop();
                Ui.Announce(this, e != null ? ownWords : Told(made));
            });
            clipping.Changed += delegate
            {
                SetWriting(clipping != null && clipping.Stage == ReadyClip.Making);
                Expire();
            };
            Expire();
            ScrollToTop();
        }

        /// <param name="isClosing">It returns only when the files of the recording are closed.</param>
        public void StopClipping(bool isClosing)
        {
            if (clipping == null) return;
            SetWriting(false);
            clipping.Cancel();
            if (isClosing) clipping.Wait(10000);
            clipping = null;
            Expire();
        }

        static string Told(ReadyClip made)
        {
            if (made.Clip == null) return Text.Get(made.HasAll ? "Klip yapılacak başka bir an bulamadım. Kendin seçmek istersen “En İyi Anları Bul”a bas."
                : "Klip yapılacak bir an bulamadım. Kendin seçmek istersen “En İyi Anları Bul”a bas.");
            double length = 0;
            foreach (Clip c in made.Clip.Clips) length += c.OutputDuration;
            return (made.Without == null ? Text.Format("Altyazılı klibin hazır: %@. Kütüphanende ayrı bir kayıt olarak duruyor.", Format.Length(length))
                : Text.Format("Klibin hazır: %@. Kütüphanende ayrı bir kayıt olarak duruyor.", Format.Length(length)) + " " + made.Without)
                + (made.IsEarly ? " " + Text.Get("Özel bilgiler hâlâ aranıyor: şimdiden sonra bulunan yerler bu klipte açık kalır.") : "");
        }

        UIElement ReadyCard()
        {
            TextBlock name = Caption(""), words = Theme.Paint(Ui.Note("", 14), TextBlock.ForegroundProperty, Theme.Text);
            name.TextWrapping = TextWrapping.Wrap;
            words.LineHeight = 21;
            Button open = Ui.Button(Text.Get("Klibi Aç"), OpenReady, "AccentButton", Glyph.Open);
            open.Height = 42;
            Look.SetRadius(open, new CornerRadius(14));
            OnUpdate(delegate
            {
                if (ready == null) return;
                name.Text = ready.Clip != null ? ready.Clip.Name : "";
                words.Text = Told(ready);
                Ui.Show(name, ready.Clip != null);
                Ui.Show(open, ready.Clip != null);
            });
            return Section(() => ready != null && ready.Clip == null ? Text.Get("Olmadı") : Text.Get("Kadraj yaptı"), name, words, open);
        }

        void OpenReady()
        {
            Guid id = ready.Clip.Id;
            Project there = ProjectStore.Shared.Projects.Find(p => p.Id == id);
            if (there != null)
            {
                KadrajApp.OpenEditor(there);
                return;
            }
            ready = null;
            Fail(Text.Get("Bu klip kütüphanende artık yok. İstersen yeniden yapabilirsin."));
            Expire();
        }

        // ------------------------------------------------------------------ Subtitles

        void AddSubtitles()
        {
            if (IsAtWork) return;
            Forget();
            // If another program had the text, perhaps it is done with it by now.
            Model.Speech.Reload();
            if (Model.Speech.Spoken != null)
            {
                ShowSubtitles();
                return;
            }
            if (!Project.HasMicAudio)
            {
                Fail(Text.Get("Bu kayıtta mikrofon sesi yok, altyazıya dökülecek konuşma da yok."));
                Expire();
                return;
            }
            string language = ReadyClip.LanguageOf(Model);
            if (Model.Speech.IsBusy || SpeechModel.For(language) == null)
            {
                // There somebody may choose another language, or finds out what is missing.
                show(InspectorTab.Text);
                return;
            }
            isSubtitling = true;
            isOwnSpeech = !Model.Speech.IsRunning;
            if (isOwnSpeech) Model.Speech.Start(language, Passage.Of(Project.Clips));
            OnSpeech();
        }

        void OnSpeech()
        {
            // While the window asks whether it may close nothing changes: see Hold.
            if (isSubtitling && !isHeld && !Model.Speech.IsRunning)
            {
                isSubtitling = false;
                if (Model.Speech.Spoken != null) ShowSubtitles();
                // Nothing is wrong if somebody has given it up.
                else Fail(Model.Speech.Problem);
                if (ownWords != null) Ui.Announce(this, ownWords);
            }
            // The user has had the rest written down, as they were told: what was said about it is not true any more.
            if (tellsOfRest && Model.Speech.Missing.Count == 0) Fail(null);
            Expire();
        }

        void ShowSubtitles()
        {
            // The first word that the video still has: somebody who has asked for subtitles wants to see one.
            SpokenWord first = Array.Find(Model.Speech.Spoken.Words, w => Project.Clips.Exists(c => w.Middle >= c.SourceStart && w.Middle < c.SourceEnd));
            // Where nobody has listened, somebody may speak all the same.
            string rest = Model.Speech.Missing.Count == 0 ? null
                : " " + Text.Get("Videonun bir bölümü henüz yazıya dökülmedi, orada altyazı çıkmaz. Yazı sekmesinde Metin'i aç, “Eksikleri Yazıya Dök”e bas.");
            if (!SubtitleFile.HasLines(Project, Model.Speech.Spoken))
            {
                // Nothing is changed: undo would have a step that nobody has seen.
                Fail(rest != null ? Text.Get("Şimdilik gösterilecek altyazı yok.") + rest + (Project.Subtitles.Visible ? "" : " " + Text.Get("Sonra yeniden “Altyazı Ekle”ye bas."))
                    : first != null ? Text.Get("Videodaki sözlerin hepsi kesilmiş ya da iki kattan hızlı oynatılıyor.")
                    : Text.Get("Videonun bu bölümünde konuşma duyulmadı, o yüzden gösterilecek altyazı yok."));
                tellsOfRest = rest != null;
                Expire();
                return;
            }
            SubtitleDesign look = ChosenLook;
            Project before = Project;
            Change(Text.Get("Altyazı Ekle"), delegate(Project p)
            {
                if (!p.Subtitles.Visible) look.ApplyTo(p.Subtitles);
                SubtitlePage.SetVisible(p, true);
            }, false);
            applied = Project != before ? Project : null;
            if (applied != null && first != null && !Array.Exists(Model.Speech.Spoken.Words, w => Model.ShownSource >= w.Start && Model.ShownSource < w.End)) Model.Seek(Model.Map.NearestOutputTime(first.Middle));
            ownWords = applied != null ? Text.Get("Altyazı eklendi. Yanlış yazılan sözleri Yazı sekmesinde düzeltebilirsin.") : Text.Get("Altyazı zaten videoda.");
            ownWords += rest;
            tellsOfRest = rest != null;
            Expire();
        }

        // ------------------------------------------------------------------ While it is being done

        UIElement RunningOwn()
        {
            TextBlock now = Caption("");
            now.TextWrapping = TextWrapping.Wrap;
            ProgressBar bar = new ProgressBar { Maximum = 1, Height = 4 };
            OnUpdate(delegate
            {
                if (clipping == null && !isSubtitling) return;
                int stage = clipping != null ? clipping.Stage : Model.Speech.Stage == Recognizer.Fetching ? ReadyClip.Fetching : ReadyClip.Listening;
                double done = clipping != null ? clipping.Progress : Model.Speech.Stage == Recognizer.Preparing ? 0 : Model.Speech.Progress;
                now.Text = stage == ReadyClip.Looking ? Text.Get("En iyi an aranıyor…") : stage == ReadyClip.Fetching ? Text.Get("Konuşma dosyası iniyor, bu yalnızca bir kez olur…")
                    : stage == ReadyClip.Listening ? Text.Get("Konuşma yazıya dökülüyor…") : Text.Get("Klip hazırlanıyor…");
                bar.Value = done;
            });
            return Section(Text.Get("Çalışıyor"), Ui.Row(12, Ui.Middle(new Spinner(18)), Ui.Stretch(now)), bar, Small(Text.Get("Bu sırada düzenlemeye devam edebilirsin.")),
                Wide(Text.Get("Vazgeç"), Glyph.Close, delegate
                {
                    if (isSubtitling)
                    {
                        isSubtitling = false;
                        if (isOwnSpeech) Model.Speech.Cancel();
                        else ownWords = Text.Get("Altyazıdan vazgeçildi. Yazıya dökme sürüyor, metni bitince Yazı sekmesinde bulursun.");
                    }
                    StopClipping(false);
                    Expire();
                }));
        }
    }
}
