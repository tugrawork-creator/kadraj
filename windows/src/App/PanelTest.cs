using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>The pages of the panel: what one finds there, and what their buttons do.</summary>
    static partial class UiTest
    {
        static ColorField Strip(ColorWell well, string name)
        {
            return All<ColorField>(Laid(well.Palette)).First(f => TextOf(f) == Text.Get(name));
        }

        /// <summary>A strip of the palette, moved as somebody would who listens to the screen.</summary>
        static void Slide(ColorField strip, double value)
        {
            ((IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(strip).GetPattern(PatternInterface.RangeValue)).SetValue(value);
            Wait(30);
        }

        /// <summary>A key for something that is in no window: the palette of a colour opens above it.</summary>
        static void Tap(EditorWindow w, UIElement element, Key key)
        {
            element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, key) { RoutedEvent = UIElement.KeyDownEvent });
            Wait(30);
        }

        static ColorWell Well(EditorWindow w, string title)
        {
            return All<ColorWell>(w.Inspector).First(c => c.IsVisible && TextOf(c) == Text.Get(title));
        }

        static void Panel(EditorWindow w)
        {
            EditorModel m = w.Model;
            Func<string, bool> isMarked = name => AutomationProperties.GetItemStatus(Button(w.Inspector, name)) == Text.Get("Seçili");
            Func<string, bool> says = text => Says(w.Inspector, Text.Get(text));
            Action<InspectorTab> open = delegate(InspectorTab tab)
            {
                m.Selection = null;
                w.Inspector.Tab = tab;
                Wait(80);
            };
            Reset(m);
            double whole = m.Duration;

            Console.WriteLine("Panel: arka plan");
            open(InspectorTab.Background);
            Check(isMarked("Gradyan") && !isMarked("Renk"), "gradyan işaretli");
            WithKeys(delegate
            {
                Tile first = All<Tile>(w.Inspector).First(t => t.IsVisible && t.IsChosen && t.Parent is UniformGrid && ((UniformGrid)t.Parent).Children.Count > 9);
                UIElementCollection set = ((UniformGrid)first.Parent).Children;
                Tile second = (Tile)set[set.IndexOf(first) + 1];
                first.Focus();
                Type(System.Windows.Input.Key.Right);
                bool arrives = second.IsKeyboardFocused && !second.IsChosen;
                Type(System.Windows.Input.Key.Enter);
                Check(arrives && second.IsChosen && !first.IsChosen && second.IsKeyboardFocused, "sağ ok yandaki gradyana gidiyor, Enter onu seçiyor: " + TextOf(second));
                Type(System.Windows.Input.Key.Tab);
                Check(!set.Contains(Keyboard.FocusedElement as UIElement), "sekme tuşu gradyanların hepsini birden geçiyor");

                RadioButton[] tabs = All<RadioButton>(w.Inspector).Where(b => b.IsVisible && b.GroupName == "tabs").Skip((int)InspectorTab.Background).ToArray();
                tabs[0].Focus();
                Type(System.Windows.Input.Key.Down);
                arrives = tabs[1].IsKeyboardFocused && w.Inspector.Tab == InspectorTab.Background;
                Type(System.Windows.Input.Key.Enter);
                Check(arrives && w.Inspector.Tab == InspectorTab.Camera && tabs[1].TabIndex < tabs[0].TabIndex, "aşağı ok sonraki sayfanın düğmesine gidiyor, Enter onu açıyor");
                w.Inspector.Tab = InspectorTab.Background;
            });
            m.Undo();
            Check(m.Project.Style.Background.GradientIndex == new BackgroundStyle().GradientIndex, "geri alındı");
            Press(Button(w.Inspector, "Renk"));
            Check(m.Project.Style.Background.Kind == BackgroundKind.Solid && isMarked("Renk"), "düz renge geçti");
            Press(Button(w.Inspector, "#2F6BFF"));
            Check(ColorWell.Code(m.Project.Style.Background.Solid) == "#2F6BFF" && isMarked("#2F6BFF"), "hazır renk");
            ColorWell well = Well(w, "Kendi rengin");
            Func<string> solid = () => ColorWell.Code(m.Project.Style.Background.Solid);
            Slide(Strip(well, "Renk tonu"), 0);
            Check(solid() == "#FF2F2F" && !isMarked("#2F6BFF"), "aynı rengin kırmızısı: " + solid());
            Tap(w, Strip(well, "Renk tonu"), System.Windows.Input.Key.Right);
            string warmer = solid();
            Tap(w, Strip(well, "Doygunluk ve parlaklık"), System.Windows.Input.Key.Down);
            Check(warmer == "#FF3B2F" && solid() == "#FC3B2F", "ok tuşlarıyla: " + warmer + ", " + solid());
            TextBox code = All<TextBox>(Laid(well.Palette)).First();
            code.Text = "10a37f";
            Tap(w, code, System.Windows.Input.Key.Return);
            Check(solid() == "#10A37F" && code.Text == "#10A37F" && isMarked("#10A37F"), "yazılan kod: " + solid());
            code.Text = "yeşil";
            Tap(w, code, System.Windows.Input.Key.Return);
            Check(solid() == "#10A37F" && code.Text == "#10A37F", "kod olmayan bir şey rengi değiştirmiyor");
            m.Selection = new Part(PartKind.Clip, m.Project.Clips[0].Id);
            w.Inspector.Tab = InspectorTab.Background;
            Wait(80);
            well.Palette.Opacity = 0;
            WithKeys(delegate
            {
                well.Focus();
                Type(System.Windows.Input.Key.Enter);
                bool isOpen = well.Palette.IsKeyboardFocused;
                Type(System.Windows.Input.Key.Escape, 3);
                Check(isOpen && !well.Palette.IsVisible && well.IsKeyboardFocused && m.SelectedClip != null, "Esc paleti kapatıyor, basılı tutulunca da yalnızca onu");
                Type(System.Windows.Input.Key.Escape);
                Check(m.SelectedClip == null, "bir daha basılınca seçimi bırakıyor");
            });
            well.Palette.Opacity = 1;
            while (solid() != "#2F6BFF" && m.CanUndo) m.Undo();
            Wait(30);
            Check(isMarked("#2F6BFF") && ColorWell.Code(well.Color) == "#2F6BFF", "geri alındı");
            Press(Button(w.Inspector, "9:16"));
            Check(m.Project.Style.Aspect == AspectRatio.Portrait9x16 && isMarked("9:16"), "dikey biçim");
            m.Undo();
            ComboBox standard = All<ComboBox>(w.Inspector.Page).First(b => b.IsVisible);
            Check((string)standard.SelectedItem == Text.Get("Varsayılan"), "yeni kayıtlarda: " + standard.SelectedItem);
            standard.SelectedItem = Text.Get("Vitrin");
            Wait(30);
            Check(SavedStyles.Shared.IsStandard(SavedStyle.BuiltIn.First(s => s.Name == Text.Get("Vitrin"))) && (string)standard.SelectedItem == Text.Get("Vitrin"), "yeni kayıtlar Vitrin'le başlayacak");
            standard.SelectedItem = Text.Get("Varsayılan");
            Wait(30);
            Check(SavedStyles.Shared.IsStandard(SavedStyle.BuiltIn[0]), "yine varsayılanla");

            Console.WriteLine("Panel: kamera");
            open(InspectorTab.Camera);
            Check(says("Ekran ve Kamera") && isMarked("Balon") && isMarked("Sağ Alt"), "balon sağ altta");
            Press(Button(w.Inspector, "Sol Üst"));
            Vec place = Arrangement.PlaceOf(m.Project.CameraStyle);
            Check(place.X == 0 && place.Y == 0 && isMarked("Sol Üst") && !isMarked("Sağ Alt"), "sol üste geçti");
            m.Seek(whole * 0.25);
            Press(Button(w.Inspector, "Görünüm Ekle"));
            Check(m.Project.Layouts.Count == 1 && m.SelectedLayout != null && says("Seçili Görünüm"), "görünüm eklendi ve seçildi");
            Press(Button(w.Inspector, "Görünümü Sil"));
            Check(m.Project.Layouts.Count == 0 && says("Ekran ve Kamera"), "görünüm silindi");

            Console.WriteLine("Panel: zoom");
            m.Update("Sınama", p => p.Zooms.Clear(), false);
            open(InspectorTab.Zoom);
            Check(says("Önemli bir yeri büyüt, izleyen tam oraya baksın.") && !Has(w.Inspector, "Tüm Zoom'ları Kaldır"), "zoom yokken ne yapılacağı yazıyor");
            Press(Button(w.Inspector, "Zoom Ekle"));
            Wait(60);
            Check(m.Project.Zooms.Count == 1 && m.SelectedZoom != null && says("Seçili Zoom"), "zoom eklendi ve seçildi");
            Press(Button(w.Inspector, "Sabit nokta"));
            Check(m.SelectedZoom.Focus.Manual && All<FocusPad>(w.Inspector).Any(p => p.IsVisible) && says("Sabit"), "sabit nokta");
            Press(Button(w.Inspector, "İmleci takip et"));
            Check(!m.SelectedZoom.Focus.Manual && !All<FocusPad>(w.Inspector).Any(p => p.IsVisible), "imleci takip ediyor");
            Press(Button(w.Inspector, "Zoom'u Sil"));
            Check(m.Project.Zooms.Count == 0 && says("Önemli bir yeri büyüt, izleyen tam oraya baksın."), "zoom silindi");

            Console.WriteLine("Panel: maske");
            open(InspectorTab.Mask);
            Press(Button(w.Inspector, "Maske Ekle"));
            Wait(60);
            Check(m.SelectedMask != null && says("Seçili Maske") && isMarked("Bulanık"), "maske eklendi ve seçildi");
            Press(Button(w.Inspector, "Mozaik"));
            Check(m.SelectedMask.Kind == MaskKind.Pixelate && isMarked("Mozaik") && !isMarked("Bulanık"), "mozaik");
            m.Selection = null;
            Wait(30);
            Check(says("Değiştirmek istediğin maskeye zaman çizelgesinde tıkla ya da yenisini ekle."), "seçim kalkınca nasıl seçileceği yazıyor");

            Console.WriteLine("Panel: klip");
            m.Seek(whole / 2);
            open(InspectorTab.Clip);
            Press(Button(w.Inspector, "Buradan Böl"));
            Check(m.Project.Clips.Count == 2 && !Button(w.Inspector, "Buradan Böl").IsEnabled, "bölündü; aynı yerden bir daha bölünmüyor");
            m.Seek(whole / 4);
            Wait(30);
            Check(Button(w.Inspector, "Buradan Böl").IsEnabled, "video başka yerdeyken yine bölünebiliyor");
            open(InspectorTab.Sound);
            m.Seek(whole / 2);
            open(InspectorTab.Clip);
            Check(!Button(w.Inspector, "Buradan Böl").IsEnabled, "başka sayfadayken gidilen yer de biliniyor");
            m.Selection = new Part(PartKind.Clip, m.Project.Clips[1].Id);
            Wait(60);
            Check(Says(w.Inspector, "2 / 2"), "seçili klip ikincisi");

            Console.WriteLine("Panel: ses");
            open(InspectorTab.Sound);
            const string warning = "Kaydedildiğinden daha yüksek çalar. Çok açarsan ses bozulabilir.";
            Check(!says(warning), "olduğu gibi çalıyor");
            m.Update("Sınama", p => p.Audio.MicVolume = p.Audio.SystemVolume = 2, false);
            Wait(30);
            Check(says(warning) == (m.Project.HasMicAudio || m.Project.Screen.HasSystemAudio), "yükseltilince uyarıyor");
            m.Update("Sınama", p => p.Audio = new AudioSettings(), false);
            m.Selection = null;
            Reset(m);
        }
    }
}
