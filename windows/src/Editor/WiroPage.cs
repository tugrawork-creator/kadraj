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

        readonly SecretField key = new SecretField(Text.Get("API anahtarı"), Text.Get("API anahtarını yapıştır")), secret = new SecretField("API Secret", "API Secret");
        readonly Button connect;
        readonly TextBlock refusal = Small("");
        Job<Connection> connecting;
        bool needsSecret, isPaying;
        Window window;

        protected WiroPage(EditorModel model) : base(model)
        {
            connect = Ui.Button(Text.Get("Bağla"), Connect, "AccentButton");
            connect.Height = 30;
            Look.SetRadius(connect, new CornerRadius(8));
            key.Entered += Connect;
            secret.Entered += Connect;
            refusal.Foreground = Theme.Orange;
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

        /// <summary>How to get a key, and where it goes; once it is there, that it is.</summary>
        protected UIElement Account()
        {
            return Card(Text.Get("Wiro hesabın"), Glyph.Globe, ShownWhile(() => !IsConnected, Steps()), ShownWhile(() => IsConnected, Connected()));
        }

        UIElement Steps()
        {
            Button project = Wide(Text.Get("1. Proje Aç"), Glyph.Globe, delegate { Browse(WiroAccount.NewProject); });
            Button deposit = Wide(Text.Get("2. Bakiye Ekle"), Glyph.Globe, delegate { Browse(WiroAccount.Deposit); });
            return Ui.Column(12,
                Ui.Note(Text.Get("Bu işi wiro.ai yapar ve ücretini senin Wiro hesabından alır. Kadraj ücretsizdir, araya girip para almaz."), 12),
                Ui.Column(5, project, Small(Text.Get("Proje açarken “API Key Only (Simple)” ve “Full Access” seçeneklerini işaretle."))),
                Ui.Column(5, deposit, Small(Text.Get("Wiro'ya şu an en az 20 $ yüklenebiliyor. Bir saatlik konuşma yaklaşık 0,15 $ tutar."))),
                Ui.Column(6, Caption(Text.Get("3. Projenin API anahtarını buraya yapıştır")), key, ShownWhile(() => needsSecret, secret), connect, ShownWhile(() => refusal.Text.Length > 0, refusal),
                    Small(Text.Get("Anahtar bu bilgisayarda, Windows'un parola kasasında durur ve yalnızca Wiro'ya gönderilir."))));
        }

        UIElement Connected()
        {
            TextBlock sign = Ui.Icon(Glyph.Check, 13, Theme.Brush(0xFF4CD28A)), balance = Ui.Text("", 12.5, null, Theme.Text2);
            OnUpdate(delegate { balance.Text = WiroAccount.Balance.HasValue ? Text.Format("Bakiye: %@", Format.Dollars(WiroAccount.Balance.Value)) : ""; });
            Button disconnect = Wide(Text.Get("Bağlantıyı Kaldır"), Glyph.Exit, delegate { Disconnect(this); });
            Ui.Explain(disconnect, Text.Get("Anahtarı bu bilgisayardan siler. Wiro hesabın ve projen olduğu gibi kalır."));
            return Ui.Column(11, Ui.Row(8, sign, Ui.Text(Text.Get("Bağlı"), 12.5), Ui.Spacer(), balance), disconnect);
        }

        /// <summary>Not without a question: the button comes to lie where "Vazgeç" was a moment ago.</summary>
        public static void Disconnect(DependencyObject place)
        {
            if (Dialog.Ask(Window.GetWindow(place), Text.Get("Wiro Bağlantısını Kaldır"), Text.Get("Anahtarı bu bilgisayardan siler. Wiro hesabın ve projen olduğu gibi kalır."),
                new[] { Text.Get("Bağlantıyı Kaldır"), Text.Get("Vazgeç") }, 1, 0) == 0) WiroAccount.Disconnect();
        }

        /// <summary>Why the last attempt has failed, and what can be done if it was about money.</summary>
        protected UIElement Trouble(Func<string> problem, Func<WiroProblem> cause)
        {
            Border hint = Hint("", Glyph.Warning, true);
            TextBlock text = Ui.Note("", 12);
            Stack inside = (Stack)hint.Child;
            inside.Children.RemoveAt(1);
            inside.Children.Add(Ui.Stretch(text));
            OnUpdate(delegate { text.Text = problem() ?? ""; });
            return ShownWhile(() => problem() != null && !(isPaying && cause() == WiroProblem.Balance && WiroAccount.Balance >= WiroAccount.Least), Ui.Column(8, hint,
                ShownWhile(() => cause() == WiroProblem.Balance, Wide(Text.Get("Bakiye Ekle"), Glyph.Globe, delegate
                {
                    isPaying = true;
                    Browse(WiroAccount.Deposit);
                }))));
        }

        /// <summary>What has become of something that was given up, if it has cost money or left a voice at Wiro.</summary>
        protected UIElement Notice()
        {
            return Trouble(() => WiroAccount.Notice, () => WiroProblem.Other);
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
                Say(UserException.Describe(refused, Text.Get("Anahtar Windows'un parola kasasına yazılamadı.")));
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
    }
}
