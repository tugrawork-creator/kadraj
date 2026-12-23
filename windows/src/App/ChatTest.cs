using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Kadraj.Live;
using Kadraj.Recorder;

namespace Kadraj.App
{
    /// <summary>
    /// --chat-test: what is read out of a chat, with a server on this computer. Everything in it is made up, and some of it
    /// means harm. Nothing leaves this computer.
    /// </summary>
    static class ChatTest
    {
        static int failures;

        static void Check(bool right, string what)
        {
            Console.WriteLine((right ? "  tamam: " : "  HATA: ") + what);
            if (!right) failures++;
        }

        public static int Run()
        {
            failures = 0;
            Names();
            Lines();
            Texts();
            Clips();
            Connection();
            Console.WriteLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " SORUN");
            return failures == 0 ? 0 : 1;
        }

        static void Names()
        {
            Check(new[] { "Ornek_Kanal", " @ornek_kanal ", "#ornek_kanal", "https://www.twitch.tv/Ornek_Kanal?x=1", "twitch.tv/ornek_kanal/videos" }.All(n => TwitchChat.ChannelOf(n) == "ornek_kanal"), "kanal adı her yazılışıyla tanınıyor");
            Check(new[] { "", null, "iki kelime", "örnek", "a\r\nQUIT", "a,b", new string('a', 26), "https://example.com/kanal", "a:b" }.All(n => TwitchChat.ChannelOf(n) == null), "ad olmayan şey ad sayılmıyor");
        }

        static ChatMessage Of(string line)
        {
            IrcLine l = IrcLine.Parse(line);
            return TwitchChat.MessageOf(l, l.Parameters[l.Parameters.Count - 1]);
        }

        const string Said = " :deneme!deneme@deneme.tmi.twitch.tv PRIVMSG #ornek :";

        static void Lines()
        {
            ChatMessage m = Of("@badges=moderator/1,subscriber/12;color=#1E90FF;display-name=Deneme\\sBir;id=a-1;mod=1;subscriber=1;user-id=42" + Said + "selam :) nasılsın");
            Check(m.Name == "Deneme Bir" && m.Text == "selam :) nasılsın" && m.Color == 0x1E90FF && m.Id == "a-1" && m.UserId == "42" && m.Rank == ChatRank.Trusted, "mesaj, yazanı ve rengi okunuyor");
            Check(Of("@badges=broadcaster/1" + Said + "a").Rank == ChatRank.Trusted && Of("@badges=vip/1" + Said + "a").Rank == ChatRank.Trusted && Of("@badges=founder/0" + Said + "a").Rank == ChatRank.Subscriber
                && Of("@badges=;mod=0;subscriber=0" + Said + "a").Rank == ChatRank.Viewer && Of("@badges=premium/1;display-name=broadcaster/1" + Said + "a").Rank == ChatRank.Viewer, "yetkiler doğru");
            // Whoever writes decides about their name and their text, but not about what Twitch says of them.
            Check(Of("@badges=" + Said + "@badges=broadcaster/1;mod=1 :x PRIVMSG #ornek :!klip").Rank == ChatRank.Viewer, "metindeki etiket yetki vermiyor");
            Check(Of("@color=;display-name=" + Said + "a").Name == "deneme" && Of("@color=#GGGGGG" + Said + "a").Color == -1 && Of("@color=#-12345" + Said + "a").Color == -1, "eksik ad ve bozuk renk");
            m = Of("@id=1" + Said + "\u0001ACTION dans ediyor\u0001");
            Check(m.IsAction && m.Text == "dans ediyor", "/me");
            Check(new[] { "", "@", "@a", "@a=b ", ":", ":x", " ", ":x ", "@a=b :c" }.All(s => IrcLine.Parse(s) == null || IrcLine.Parse(s).Command.Length > 0), "yarım satırlar bir şey bozmuyor");
            Random random = new Random(3);
            const string letters = "@:;=\\ #!abPRIVMSG\u0001\u202E\uD83D\uDE00\r";
            Stopwatch clock = Stopwatch.StartNew();
            for (int i = 0; i < 100000; i++)
            {
                StringBuilder b = new StringBuilder();
                for (int n = random.Next(60); n > 0; n--) b.Append(letters[random.Next(letters.Length)]);
                IrcLine l = IrcLine.Parse(b.ToString());
                if (l != null && l.Parameters.Count > 0) TwitchChat.MessageOf(l, l.Parameters[l.Parameters.Count - 1]);
            }
            Check(true, "100.000 bozuk satır okundu (" + clock.ElapsedMilliseconds + " ms)");
        }

        static void Texts()
        {
            Func<string, string> plain = s => TwitchChat.Plain(s, 500);
            Check(plain("abc\u202Edcba\u2066x\u200E\u200F\uFEFF") == "abcdcbax", "yazının yönü çevrilemiyor");
            Check(plain("a\r\n\t  b\u0007\u0000c\u2028d") == "a bc d", "satır atlanamıyor: " + plain("a\r\n\t  b\u0007\u0000c\u2028d"));
            Check(plain("e" + new string('\u0301', 50) + "f") == "e\u0301\u0301\u0301f", "üst üste yığılan işaretler kesiliyor");
            Check(plain("\uD83D\uDE00 \uD83D x \uDE00") == "\uD83D\uDE00 x", "yarım kalan harf atılıyor");
            Check(plain("\uD83D\uDC68\u200D\uD83D\uDC69") == "\uD83D\uDC68\u200D\uD83D\uDC69", "birleşik emoji bütün kalıyor");
            Check(plain("a\uDB40\uDC61\uDB40\uDC62") == "a", "görünmeyen harfler atılıyor");
            Check(plain(new string('a', 5000)).Length == 500 && TwitchChat.Plain(new string('a', 499) + "\uD83D\uDE00", 500).Length == 499, "uzun metin harfin ortasından kesilmiyor");
            Check(Enumerable.Range(0, 0x1000000 / 4097).All(i =>
            {
                System.Windows.Media.Color c = ChatWindow.Legible(new ChatMessage { Name = "a", Color = i * 4097 });
                Func<double, double> light = v => (v /= 255) <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
                return light(c.R) * 0.2126 + light(c.G) * 0.7152 + light(c.B) * 0.0722 >= 0.19;
            }), "her ad koyu zeminde okunuyor");
        }

        static void Clips()
        {
            Check(new[] { "!klip", "!KLİP", "!KLIP", "!clip", "!Clip lütfen" }.All(TwitchChat.IsClip) && !new[] { "klip", "!klipp", "bak !klip", "", "!" }.Any(TwitchChat.IsClip), "!klip tanınıyor");
            double time = 100;
            int made = 0;
            bool can = true;
            ChatOptions o = new ChatOptions { Channel = "ornek", Clips = ChatOptions.Trusted };
            ChatRoom room = new ChatRoom(o, () => time, () => { if (can) made++; return can; });
            Action<ChatRank> ask = r => room.Said(new ChatMessage { Name = "a", Text = "!klip", Rank = r, Id = "k" + room.Version, UserId = "7" });
            ask(ChatRank.Viewer);
            ask(ChatRank.Subscriber);
            Check(made == 0, "yetkisi olmayan klip alamıyor");
            ask(ChatRank.Trusted);
            time += 29;
            ask(ChatRank.Trusted);
            Check(made == 1, "30 saniyede bir klip");
            time += 2;
            can = false;
            ask(ChatRank.Trusted);
            can = true;
            ask(ChatRank.Trusted);
            Check(made == 2, "duraklamışken istenen, bekleme süresini başlatmıyor");
            time += 31;
            o.Clips = ChatOptions.Subscribers;
            ask(ChatRank.Viewer);
            ask(ChatRank.Subscriber);
            Check(made == 3, "abonelere açıkken aboneler alıyor");
            time += 31;
            o.Clips = ChatOptions.Nobody;
            ask(ChatRank.Trusted);
            Check(made == 3, "kimseye açık değilken kimse alamıyor");
            o.Clips = ChatOptions.Everybody;
            ask(ChatRank.Viewer);
            Check(made == 4, "herkese açıkken herkes alıyor");
            Check(!new ChatOptions { Clips = "başka" }.MayClip(ChatRank.Trusted), "bilinmeyen ayar kimseye izin vermiyor");

            int said = 0;
            room = new ChatRoom(o, () => time, () => false, () => said++);
            for (int i = 0; i < 100; i++) room.Said(new ChatMessage { Id = "m" + i, UserId = i % 2 == 0 ? "çift" : "tek", Name = "a", Text = "" + i });
            Check(room.Messages.Count == ChatRoom.Most && room.Messages.Last().Id == "m99", "yalnızca son " + ChatRoom.Most + " mesaj tutuluyor");
            Check(said == 100, "hepsi sayılıyor");
            room.TakenAway("m99");
            Check(!room.Messages.Exists(m => m.Id == "m99") && room.Messages.Count == ChatRoom.Most - 1, "silinen mesaj gidiyor");
            room.Banned("çift");
            Check(room.Messages.Count > 0 && room.Messages.All(m => m.UserId == "tek"), "susturulanın mesajları gidiyor");
            room.Cleared();
            Check(room.Messages.Count == 0, "temizlenen sohbet boşalıyor");
        }

        sealed class Heard : IChatReader
        {
            public readonly List<string> All = new List<string>();
            public void Said(ChatMessage m) { All.Add(m.Name + ": " + m.Text); }
            public void TakenAway(string id) { All.Add("silindi " + id); }
            public void Banned(string userId) { All.Add("susturuldu " + userId); }
            public void Cleared() { All.Add("temizlendi"); }
        }

        /// <summary>In place of Twitch, until it is disposed of: a server on this computer that says these lines to whoever connects.</summary>
        internal static IDisposable Pretend(params string[] lines)
        {
            return new Pretender(lines);
        }

        sealed class Pretender : IDisposable
        {
            readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);

            public Pretender(string[] lines)
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                TwitchChat.Server = () => new TcpClient("127.0.0.1", port).GetStream();
                new Thread(delegate()
                {
                    try
                    {
                        while (true)
                        {
                            byte[] all = Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\r\n")));
                            listener.AcceptTcpClient().GetStream().Write(all, 0, all.Length);
                        }
                    }
                    catch (Exception)
                    {
                        // It is over.
                    }
                }) { IsBackground = true }.Start();
            }

            public void Dispose()
            {
                TwitchChat.Server = null;
                listener.Stop();
            }
        }

        static void Connection()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            TwitchChat.Server = delegate
            {
                TcpClient c = new TcpClient("127.0.0.1", port);
                return c.GetStream();
            };
            TwitchChat.FirstPause = 200;
            Heard heard = new Heard();
            try
            {
                using (TwitchChat chat = new TwitchChat("ornek"))
                {
                    Func<Func<bool>, bool> soon = delegate(Func<bool> when)
                    {
                        Stopwatch wait = Stopwatch.StartNew();
                        while (wait.ElapsedMilliseconds < 5000)
                        {
                            chat.Read(heard);
                            if (when()) return true;
                            Thread.Sleep(10);
                        }
                        return false;
                    };
                    using (TcpClient c = listener.AcceptTcpClient())
                    using (StreamReader reads = new StreamReader(c.GetStream(), Encoding.UTF8))
                    using (StreamWriter writes = new StreamWriter(c.GetStream(), new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true })
                    {
                        string all = reads.ReadLine() + "|" + reads.ReadLine() + "|" + reads.ReadLine();
                        Check(all.StartsWith("CAP REQ :twitch.tv/tags twitch.tv/commands|NICK justinfan") && all.EndsWith("|JOIN #ornek"), "misafir olarak bağlanıyor, şifre göndermiyor: " + all);
                        Check(chat.State == ChatState.Connecting, "kanal cevap verene kadar bağlanıyor");
                        writes.WriteLine("@room-id=1 :tmi.twitch.tv ROOMSTATE #ornek");
                        Check(soon(() => chat.State == ChatState.Open), "kanal bulundu");
                        writes.WriteLine("PING :tmi.twitch.tv");
                        Check(reads.ReadLine() == "PONG :tmi.twitch.tv", "ses veriyor");
                        writes.Write("@id=1;display-name=Bir" + Said + "ilk ");
                        Thread.Sleep(30);
                        writes.WriteLine("mesaj ğüşıöç");
                        writes.WriteLine("@id=2;display-name=Baska :b!b@b PRIVMSG #baskasi :buraya ait değil");
                        writes.WriteLine("@target-msg-id=1 :tmi.twitch.tv CLEARMSG #ornek :ilk mesaj");
                        writes.WriteLine("@target-user-id=42 :tmi.twitch.tv CLEARCHAT #ornek :deneme");
                        writes.WriteLine(":tmi.twitch.tv CLEARCHAT #ornek");
                        writes.WriteLine("@id=3;display-name=" + new string('x', 200000) + Said + "çok uzun");
                        writes.WriteLine("@id=4;display-name=Son" + Said + "son");
                        soon(() => heard.All.Contains("Son: son"));
                        Check(string.Join("|", heard.All) == "Bir: ilk mesaj ğüşıöç|silindi 1|susturuldu 42|temizlendi|Son: son", "sırayla geliyor, uzun satır atlanıyor: " + string.Join("|", heard.All).Substring(0, Math.Min(200, string.Join("|", heard.All).Length)));
                        heard.All.Clear();
                        long before = GC.GetTotalMemory(true);
                        for (int i = 0; i < 50000; i++) writes.Write("@id=" + i + ";display-name=Sel" + Said + i + "\r\n");
                        writes.WriteLine("PING :bitti");
                        reads.ReadLine();
                        long grown = GC.GetTotalMemory(true) - before;
                        chat.Read(heard);
                        Check(heard.All.Count <= 200 && heard.All.Last() == "Sel: 49999" && grown < 2000000, "50.000 mesajlık selden yalnızca sonuncular kalıyor: " + heard.All.Count + ", " + grown / 1024 + " KB");
                        writes.WriteLine(":tmi.twitch.tv RECONNECT");
                        Check(soon(() => chat.State == ChatState.Reconnecting), "Twitch isteyince bağlantıyı yeniliyor");
                    }
                    IAsyncResult again = listener.BeginAcceptTcpClient(null, null);
                    Check(again.AsyncWaitHandle.WaitOne(5000), "yeniden bağlandı");
                    using (TcpClient c = listener.EndAcceptTcpClient(again))
                    using (StreamWriter writes = new StreamWriter(c.GetStream(), new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true })
                    {
                        heard.All.Clear();
                        writes.WriteLine("@id=5;display-name=Yine" + Said + "buradayım");
                        Check(soon(() => heard.All.Contains("Yine: buradayım")) && chat.State == ChatState.Open, "mesajlar yine geliyor");
                        Stopwatch end = Stopwatch.StartNew();
                        chat.Dispose();
                        Check(end.ElapsedMilliseconds < 500, "kapanması " + end.ElapsedMilliseconds + " ms sürdü");
                    }
                }
            }
            finally
            {
                listener.Stop();
                TwitchChat.Server = null;
                TwitchChat.FirstPause = 1000;
            }
        }

        /// <summary>The real Twitch. Tells how many wrote how much, not who and what.</summary>
        public static int Read(string name, int seconds)
        {
            string channel = TwitchChat.ChannelOf(name);
            if (channel == null) return 2;
            Heard heard = new Heard();
            using (TwitchChat chat = new TwitchChat(channel))
            {
                Stopwatch clock = Stopwatch.StartNew();
                ChatState was = ChatState.Connecting;
                while (clock.Elapsed.TotalSeconds < seconds)
                {
                    chat.Read(heard);
                    if (chat.State != was) Console.WriteLine("  " + clock.ElapsedMilliseconds + " ms: " + (was = chat.State));
                    Thread.Sleep(20);
                }
            }
            Console.WriteLine("  " + heard.All.Count + " haber");
            return 0;
        }
    }
}
