using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Editor
{
    /// <summary>
    /// What stands below everything that an AI has made: that it can be wrong, and the way to report it. Kadraj has no server that
    /// a report could go to, so it goes where the problems of Kadraj are collected. That place is public, and the user hears so
    /// before it opens. Nothing of the recording or of the answer goes along.
    /// </summary>
    static class AiNote
    {
        const string Form = "https://github.com/tugrawork-creator/kadraj/issues/new";

        /// <param name="place">Where in Kadraj the result stands, in the language of the user</param>
        public static UIElement Below(string place)
        {
            Button report = null;
            report = Ui.Button(Text.Get("Sonucu Bildir…"), delegate { Report(Window.GetWindow(report), place); }, "PlainButton");
            report.Height = 30;
            report.Padding = new Thickness(8, 0, 8, 0);
            report.FontSize = 13;
            report.FontWeight = FontWeights.Bold;
            report.HorizontalAlignment = HorizontalAlignment.Left;
            return Ui.Column(2, PanelPage.Small(Text.Get("Yapay zekâ yanılabilir, paylaşmadan önce bak.")), Ui.Margin(report, -8, 0, 0, 0));
        }

        static void Report(Window window, string place)
        {
            if (Dialog.Ask(window, Text.Get("Bildirimin herkese açık olur"),
                Text.Get("Tarayıcında GitHub'ın bir formu açılır ve yazdığını herkes görür; GitHub hesabı gerekir. Kadraj forma yalnızca kendi sürümünü ve sonucun yerini yazar, kaydından ya da sonuçtan bir şey eklemez."),
                new[] { Text.Get("Formu Aç"), Text.Get("Vazgeç") }) != 0) return;
            string wanted = Address(place);
            try
            {
                Outside.Open(wanted);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(window, Text.Get("Tarayıcı açılamadı"), e.Message + "\n\n" + wanted);
            }
        }

        internal static string Address(string place)
        {
            string version = typeof(AiNote).Assembly.GetName().Version.ToString(3);
            return Form + "?title=" + Uri.EscapeDataString(Text.Format("Yapay zekâ sonucu: %@", place))
                + "&body=" + Uri.EscapeDataString("Kadraj " + version + ", Windows, " + place + "\n\n" + Text.Get("Sonuçta uygunsuz ya da yanlış olan neydi? Bu sayfa herkese açık, özel bilgi yazma.") + "\n\n");
        }
    }
}
