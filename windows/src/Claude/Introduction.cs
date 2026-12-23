using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;
using Microsoft.Win32;

namespace Kadraj.Claude
{
    /// <summary>
    /// Claude only knows Kadraj once the user has introduced it: to the Claude app with an extension, a small file that says
    /// how Kadraj is started, and to Claude Code with a command. Kadraj changes nothing in the settings of other programs.
    /// </summary>
    static class Introduction
    {
        const string Ending = ".mcpb";

        /// <summary>From the menu. Claude looks for Kadraj in the same place every time, so it has to be installed.</summary>
        public static void Begin(Window owner)
        {
            if (Setup.IsInstalled) Choose(owner);
            else if (Dialog.Ask(owner, Text.Get("Önce Kadraj'ı kur"),
                Text.Get("Claude, Kadraj'ı her seferinde aynı yerde arar. Yönetici izni gerekmez. Kurulunca bu menüden yeniden bağla."),
                new[] { Text.Get("Kur"), Text.Get("Vazgeç") }) == 0) Setup.MoveIn(owner);
        }

        public static void Choose(Window owner)
        {
            int answer = Dialog.Ask(owner, Text.Get("Kaydını Claude kurgulasın"),
                Text.Get("Claude'a “son kaydımı bir dakikaya indir” yazman yeter. Görüntülere bakar, yazıya döktüysen konuşmanı okur ve kurgusunu kütüphanene yeni bir kayıt olarak ekler. Senin kaydın olduğu gibi kalır.\n\nKendi Claude hesabın gerekir. Videodan resimler, konuşmanın metni ve nereye tıkladığın gibi bilgiler Claude'a gider; video dosyaların bilgisayarında kalır.\n\nHangisini kullanıyorsun?"),
                new[] { Text.Get("Claude Uygulaması"), "Claude Code", Text.Get("Vazgeç") });
            if (answer == 0) GiveExtension(owner);
            else if (answer == 1) GiveCommand(owner);
        }

        // ------------------------------------------------------------------ The Claude app

        public static string ExtensionFile { get { return Path.Combine(StorePackage.TemporaryFolder, "Kadraj", "Kadraj" + Ending); } }

        public static void GiveExtension(Window owner)
        {
            string file = ExtensionFile;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                WriteExtension(file);
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                Dialog.Tell(owner, Text.Get("Uzantı hazırlanamadı"), e.Message);
                return;
            }
            if (OpenWithClaude(file))
            {
                if (WantsFolder(owner)) ProjectStore.Reveal(file);
                return;
            }
            if (Dialog.Ask(owner, Text.Get("Uzantıyı Claude'a bırak"),
                Text.Get("Açılacak klasörde Kadraj.mcpb dosyası seçili olacak. Onu Claude penceresinin üstüne sürükle ve kurulumu onayla. Claude dosyayı almazsa önce onun ayarlarında Uzantılar sayfasını aç, sonra oraya sürükle. Kurulunca yeni bir sohbette ne istediğini yaz."),
                new[] { Text.Get("Klasörü Aç"), Text.Get("Vazgeç") }) == 0) ProjectStore.Reveal(file);
        }

        /// <summary>Claude has been opened with the extension: what there is to do. Whether the user would rather drag it there.</summary>
        public static bool WantsFolder(Window owner)
        {
            return Dialog.Ask(owner, Text.Get("Kurulumu Claude'da onayla"),
                Text.Get("Claude birazdan Kadraj'ın sayfasını açar. Orada “Install” düğmesine bas, çıkan soruyu da onayla. Sayfa gelmezse klasörü aç ve Kadraj.mcpb dosyasını Claude penceresinin üstüne sürükle. Kurulunca yeni bir sohbette ne istediğini yaz."),
                new[] { Text.Get("Tamam"), Text.Get("Klasörü Aç") }, 0) == 1;
        }

        /// <summary>
        /// The Claude app from the Microsoft Store. It does not say that it opens such files, but when it is started with one,
        /// it shows the extension and asks whether to install it.
        /// </summary>
        static string StoreApp
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\claude-desktop.exe"); }
        }

        /// <summary>Whether a program opens such files.</summary>
        static bool IsKnown(string ending)
        {
            using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(ending)) return k != null && !string.IsNullOrEmpty(k.GetValue(null) as string);
        }

        /// <summary>For the automatic tests: whether there is a Claude app. Null: as it is on this computer.</summary>
        public static bool? IsAppThere;

        static bool OpenWithClaude(string file)
        {
            string app = StoreApp;
            bool isFromStore = IsAppThere ?? File.Exists(app);
            if (!isFromStore && (IsAppThere.HasValue || !IsKnown(Ending))) return false;
            try
            {
                Outside.Open(isFromStore ? new ProcessStartInfo(app, "\"" + file + "\"") { UseShellExecute = false } : new ProcessStartInfo(file));
                return true;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        /// <summary>A ZIP archive with a description of Kadraj: https://github.com/modelcontextprotocol/mcpb</summary>
        public static void WriteExtension(string file)
        {
            const string icon = "icon.png", note = "kadraj.txt";
            using (FileStream output = new FileStream(file, FileMode.Create))
            using (ZipArchive archive = new ZipArchive(output, ZipArchiveMode.Create))
            {
                Add(archive, "manifest.json", Encoding.UTF8.GetBytes(Json.Write(Manifest(icon, note))));
                using (MemoryStream picture = new MemoryStream())
                {
                    PngBitmapEncoder encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(KadrajWindow.AppIcon(256)));
                    encoder.Save(picture);
                    Add(archive, icon, picture.ToArray());
                }
                // The description has to name a program in the archive. There is none: the installed one shall always be used.
                Add(archive, note, Encoding.UTF8.GetBytes("Kadraj is not in this archive. Claude starts the one that is installed:\r\n" + Setup.FileForOthers + "\r\n"));
            }
        }

        static void Add(ZipArchive archive, string name, byte[] content)
        {
            using (Stream s = archive.CreateEntry(name, CompressionLevel.Optimal).Open()) s.Write(content, 0, content.Length);
        }

        static Dictionary<string, object> Manifest(string icon, string note)
        {
            List<object> tools = new List<object>();
            foreach (object t in (List<object>)Json.Parse(Resources.Text("claude.tools.json")))
            {
                Dictionary<string, object> tool = (Dictionary<string, object>)t;
                tools.Add(new Dictionary<string, object> { { "name", tool["name"] }, { "description", tool["title"] } });
            }
            Dictionary<string, object> command = new Dictionary<string, object> { { "command", Setup.FileForOthers }, { "args", new List<object> { McpServer.Command } } };
            return new Dictionary<string, object>
            {
                { "manifest_version", "0.3" },
                { "name", "kadraj" },
                { "display_name", "Kadraj" },
                { "version", typeof(Introduction).Assembly.GetName().Version.ToString(3) },
                { "description", Text.Get("Kadraj'la çektiğin kayıtları Claude kurgular.") },
                { "author", new Dictionary<string, object> { { "name", "Tuğra Avcı" }, { "url", "https://kadraj.space" } } },
                { "homepage", "https://kadraj.space" },
                { "license", "MIT" },
                { "icon", icon },
                { "server", new Dictionary<string, object> { { "type", "binary" }, { "entry_point", note }, { "mcp_config", command } } },
                { "tools", tools },
                { "compatibility", new Dictionary<string, object> { { "platforms", new List<object> { "win32" } } } }
            };
        }

        // ------------------------------------------------------------------ Claude Code

        /// <summary>For every folder the user works in. Understood by PowerShell, by the command prompt and by Git Bash.</summary>
        public static string CommandLine
        {
            get { return "claude mcp add --scope user kadraj \"" + Setup.FileForOthers + "\" " + McpServer.Command; }
        }

        public static void GiveCommand(Window owner)
        {
            bool isCopied = Ui.Copy(CommandLine);
            Dialog.Tell(owner, isCopied ? Text.Get("Komut kopyalandı") : Text.Get("Komut kopyalanamadı"),
                (isCopied ? Text.Get("Terminale yapıştırıp çalıştır, sonra Claude Code'da yeni bir oturum aç ve ne istediğini yaz. Terminalin claude komutunu tanımıyorsa Claude Uygulaması'nı seç.")
                    : Text.Get("Panoyu başka bir program kullanıyor. Biraz sonra yeniden dene.")) + (isCopied ? "\n\n" + CommandLine : ""));
        }
    }
}
