using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Kadraj.App;
using Kadraj.Design;
using Kadraj.Speech;

namespace Kadraj.Editor
{
    /// <summary>A field for something that nobody has to see.</summary>
    sealed class SecretField : Grid
    {
        readonly PasswordBox box = new PasswordBox { MaxLength = 400 };

        public event Action Entered;

        /// <param name="isLarge">With a lock in it, for a field that stands by itself</param>
        public SecretField(string name, string placeholder, bool isLarge = false)
        {
            TextBlock hint = Ui.Text(placeholder, 14, null, Theme.Text3);
            hint.Margin = new Thickness(isLarge ? 43 : 14, 0, 10, 0);
            hint.IsHitTestVisible = false;
            if (isLarge)
            {
                box.Height = 44;
                box.Padding = new Thickness(40, 0, 11, 0);
            }
            AutomationProperties.SetName(box, name);
            box.PasswordChanged += delegate { hint.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Hidden; };
            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (Entered != null) Entered();
            };
            Children.Add(box);
            Children.Add(hint);
            if (!isLarge) return;
            TextBlock sign = Ui.Margin(Ui.Icon(Glyph.Lock, 16, Theme.Text2), 15, 0, 0, 0);
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            sign.IsHitTestVisible = false;
            Children.Add(sign);
        }

        public string Value
        {
            get { return box.Password; }
            set { box.Password = value; }
        }

        /// <summary>The grid itself cannot have it.</summary>
        public new bool Focus()
        {
            return box.Focus();
        }
    }

    /// <summary>
    /// A page for something that is done at wiro.ai, with the account of the user and at their expense. Kadraj has no account
    /// of its own there. Nothing is sent because a page is opened, only when a button is pressed.
    /// </summary>
    abstract class WiroPage : InspectorPage
    {
        sealed class Connection
        {
            public double Balance;
            public WiroAccess Access;
        }

        readonly SecretField key = new SecretField(Text.Get("API anahtarı"), Text.Get("API anahtarı")), secret = new SecretField("API Secret", "API Secret");
        readonly Button connect;
        readonly TextBlock refusal = Small("");
        Job<Connection> connecting;
        bool needsSecret, isPaying;
        Window window;

        protected WiroPage(EditorModel model) : base(model)
        {
            connect = Ui.Button(Text.Get("Bağla"), Connect, "AccentButton");
            connect.Height = 38;
            Look.SetRadius(connect, new CornerRadius(12));
            key.Entered += Connect;
            secret.Entered += Connect;
            Theme.Paint(refusal, TextBlock.ForegroundProperty, Theme.Text);
            // The account belongs to all windows, and outlives this one.
            Loaded += delegate
            {
                WiroAccount.Changed -= Expire;
                WiroAccount.Changed += Expire;
                if (window != null) window.Activated -= Return;
                window = Window.GetWindow(this);
                window.Activated += Return;
                Expire();
            };
            Unloaded += delegate
            {
                WiroAccount.Changed -= Expire;
                if (window != null) window.Activated -= Return;
                if (connecting != null) connecting.Cancel();
                connecting = null;
            };
        }

        protected static bool IsConnected { get { return WiroAccount.Key != null; } }

        /// <summary>Whoever comes back from paying in wants to see it.</summary>
        void Return(object sender, EventArgs e)
        {
            if (isPaying && IsVisible) WiroAccount.WasUsed();
        }

        protected static void Browse(string address)
        {
            try
            {
                Process.Start(address);
            }
            catch (Win32Exception e)
            {
                Dialog.Tell(null, Text.Get("Tarayıcı açılamadı"), e.Message + "\n\n" + address);
            }
        }

        /// <summary>For somebody without a key: the way to one, who is paid, and where the key goes.</summary>
        protected UIElement Beginning()
        {
            TextBlock sign = Ui.Icon(Glyph.Warning, 15, Theme.Warning), safe = Ui.Icon(Glyph.Lock, 14, Theme.Text2);
            sign.VerticalAlignment = safe.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = safe.Margin = new Thickness(0, 2, 0, 0);
            return Section(Text.Get("Üç adımda başla"), Small(Text.Get("Bu işi wiro.ai yapar ve ücretini senin Wiro hesabından alır. Kadraj ücretsizdir, araya girip para almaz.")),
                Ui.Margin(Ui.Column(22,
                    Step(1, Text.Get("Wiro'da bir proje aç"), Text.Get("Proje açarken “API Key Only (Simple)” ve “Full Access” seçeneklerini işaretle."),
                        Wide(Text.Get("Proje Aç"), Glyph.Globe, delegate { Browse(WiroAccount.NewProject); })),
                    Step(2, Text.Get("Bakiye yükle"), Text.Get("Wiro'ya şu an en az 20 $ yüklenebiliyor. Bir saatlik konuşma yaklaşık 0,15 $ tutar."),
                        Wide(Text.Get("Bakiye Ekle"), Glyph.Globe, delegate { Browse(WiroAccount.Deposit); })),
                    Step(3, Text.Get("API anahtarını yapıştır"), Text.Get("Wiro'daki projenden kopyala."),
                        key, ShownWhile(() => needsSecret, secret), ShownWhile(() => refusal.Text.Length > 0, Ui.Row(9, sign, Ui.Stretch(refusal))), connect,
                        Ui.Row(9, safe, Ui.Stretch(Small(Text.Get("Anahtar bu bilgisayarda, Windows'un kimlik kasasında durur ve yalnızca Wiro'ya gönderilir.")))))), 0, 6, 0, 0));
        }

        /// <summary>One thing after the other: a large number, what to do in a few words, and what to do it with.</summary>
        static UIElement Step(int number, string title, string note, params UIElement[] rows)
        {
            TextBlock digit = Ui.Text(number.ToString(Text.Culture), 30, FontWeights.ExtraBold), name = Ui.Text(title, 15, FontWeights.Bold);
            digit.Width = 32;
            digit.VerticalAlignment = VerticalAlignment.Top;
            // The upper edges of the number and of the title are on one line.
            digit.Margin = new Thickness(0, -9, 0, 0);
            name.TextWrapping = TextWrapping.Wrap;
            Stack all = Ui.Column(11, Ui.Column(4, name, Small(note)));
            foreach (UIElement e in rows) all.Children.Add(e);
            return Ui.Row(0, digit, Ui.Stretch(all));
        }

        /// <summary>The key is there, and this is what the account still has.</summary>
        protected UIElement Connected()
        {
            TextBlock balance = Theme.Paint(Value(""), TextBlock.ForegroundProperty, Theme.Text2);
            OnUpdate(delegate { balance.Text = WiroAccount.Balance.HasValue ? Text.Format("Bakiye: %@", Format.Dollars(WiroAccount.Balance.Value)) : ""; });
            Button disconnect = Wide(Text.Get("Bağlantıyı Kaldır"), Glyph.Exit, delegate { Disconnect(this); });
            Ui.Explain(disconnect, Text.Get("Anahtarı bu bilgisayardan siler. Wiro hesabın ve projen olduğu gibi kalır."));
            return Section(Text.Get("Wiro hesabın"), Ui.Row(9, Ui.Icon(Glyph.Check, 14, Theme.Good), Caption(Text.Get("Bağlı")), Ui.Spacer(), balance), disconnect);
        }

        /// <summary>Not without a question: the button comes to lie where "Vazgeç" was a moment ago.</summary>
        public static void Disconnect(DependencyObject place)
        {
            if (Dialog.Ask(Window.GetWindow(place), Text.Get("Wiro Bağlantısını Kaldır"), Text.Get("Anahtarı bu bilgisayardan siler. Wiro hesabın ve projen olduğu gibi kalır."),
                new[] { Text.Get("Bağlantıyı Kaldır"), Text.Get("Vazgeç") }, 1, 0) == 0) WiroAccount.Disconnect();
        }

        /// <summary>Why the last attempt has failed, and the way out if it is about money or about the key.</summary>
        protected UIElement Trouble(Func<string> problem, Func<WiroProblem> cause)
        {
            TextBlock text = Ui.Note("");
            Button way = Wide("", Glyph.Globe, delegate
            {
                if (cause() == WiroProblem.Key)
                {
                    Disconnect(this);
                    return;
                }
                isPaying = true;
                Browse(WiroAccount.Deposit);
            });
            OnUpdate(delegate
            {
                text.Text = problem() ?? "";
                bool isKey = cause() == WiroProblem.Key;
                Ui.SetContent(way, isKey ? Text.Get("Başka Anahtar Gir…") : Text.Get("Bakiye Ekle"), isKey ? Glyph.Edit : Glyph.Globe);
            });
            return ShownWhile(() => problem() != null && !(isPaying && cause() == WiroProblem.Balance && WiroAccount.Balance >= WiroAccount.Least),
                Hint(text, Ui.Icon(Glyph.Warning, 18, Theme.Warning), null, ShownWhile(() => cause() == WiroProblem.Balance || cause() == WiroProblem.Key, way)));
        }

        /// <summary>What has become of something that was given up, if it has cost money or left a voice at Wiro.</summary>
        protected UIElement Notice(Func<bool> condition)
        {
            return Trouble(() => condition() ? WiroAccount.Notice : null, () => WiroProblem.Other);
        }

        // ------------------------------------------------------------------ Connecting

        /// <summary>Asks Wiro whether the key is good, which costs nothing.</summary>
        void Connect()
        {
            if (connecting != null) return;
            string k = WiroKey.Clean(key.Value), s = secret.Value.Trim().Length == 0 || !needsSecret ? "" : WiroKey.Clean(secret.Value);
            if (k == null || s == null)
            {
                Say(Text.Get("Bu bir API anahtarına benzemiyor. Anahtarı wiro.ai'daki projenden kopyalayıp olduğu gibi yapıştır."));
                return;
            }
            WiroKey tried = new WiroKey(k, s);
            connect.IsEnabled = false;
            Ui.SetContent(connect, Text.Get("Deneniyor…"), null);
            Say("");
            connecting = new Job<Connection>("Connect", delegate(System.Threading.CancellationToken cancel, Action<int, double> progress)
            {
                WiroClient wiro = new WiroClient(k, s, cancel);
                return new Connection { Balance = wiro.Balance(), Access = wiro.Access() };
            }, delegate(Connection found, Exception e) { Finish(tried, found, e); });
        }

        void Finish(WiroKey tried, Connection found, Exception e)
        {
            connecting = null;
            connect.IsEnabled = true;
            Ui.SetContent(connect, Text.Get("Bağla"), null);
            if (e != null)
            {
                WiroException answer = e as WiroException;
                if (answer == null) CrashLog.Write(e);
                else if (answer.NeedsSecret) needsSecret = true;
                Say(answer != null ? answer.Message : UserException.Describe(e, Text.Get("Wiro'ya bağlanılamadı.")));
                return;
            }
            if (found.Access == WiroAccess.Read)
            {
                Say(Text.Get("Bu anahtar yalnızca bilgi okuyabiliyor. wiro.ai'daki projede “Key Access” ayarını “Full Access” yap, sonra yeniden bağla."));
                return;
            }
            try
            {
                WiroAccount.Connect(tried, found.Balance, found.Access == WiroAccess.Run);
            }
            catch (Win32Exception refused)
            {
                Say(UserException.Describe(refused, Text.Get("Anahtar Windows'un kimlik kasasına yazılamadı.")));
                return;
            }
            key.Value = secret.Value = "";
            needsSecret = false;
            Say("");
        }

        void Say(string text)
        {
            refusal.Text = text;
            Expire();
        }

        /// <summary>For pictures of the page (tests): what Wiro has said about a key that it never got.</summary>
        internal void Pretend(string answer, bool needsSecret)
        {
            this.needsSecret = needsSecret;
            Say(answer);
        }
    }
}
