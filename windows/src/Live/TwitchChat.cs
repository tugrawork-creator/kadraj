using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using Kadraj.App;

namespace Kadraj.Live
{
    /// <summary>Who may do what in a chat; each may do what those before may, too.</summary>
    enum ChatRank
    {
        Viewer,
        Subscriber,
        /// <summary>Moderators, VIPs and the streamer</summary>
        Trusted
    }

    /// <summary>What somebody has written. All of it comes from strangers.</summary>
    sealed class ChatMessage
    {
        /// <summary>Of the message and of who wrote it: that is how a moderator takes messages away again.</summary>
        public string Id = "", UserId = "";
        public string Name = "", Text = "";
        /// <summary>0xRRGGBB; -1 = none chosen</summary>
        public int Color = -1;
        public ChatRank Rank;
        /// <summary>"/me": something that is done, not said</summary>
        public bool IsAction;
    }

    enum ChatState
    {
        Connecting,
        /// <summary>Messages arrive.</summary>
        Open,
        /// <summary>Twitch does not know a channel of this name.</summary>
        Unknown,
        Reconnecting
    }

    /// <summary>
    /// Reads the chat of a channel on Twitch, as everybody can who opens its page: without an account, so it cannot write
    /// anything either. What it gets is only text; no link is followed and no picture is loaded. On a thread of its own.
    /// </summary>
    sealed class TwitchChat : IDisposable
    {
        public const string Host = "irc.chat.twitch.tv";
        const int Port = 6697;
        /// <summary>Twitch allows 500 letters, and before them some thousand of what it says about the writer.</summary>
        internal const int LongestLine = 16384;
        const int LongestText = 500, LongestName = 30, Most = 200;
        /// <summary>Milliseconds: so often it asks whether Twitch is still there, and so long it waits for any word.</summary>
        const int Ask = 45000, Patience = 120000, Timeout = 10000;

        /// <summary>For the tests only: a server on this computer.</summary>
        internal static Func<Stream> Server;
        /// <summary>For the tests only: the first pause before it tries again (milliseconds).</summary>
        internal static int FirstPause = 1000;

        readonly string channel;
        readonly Thread thread;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly object gate = new object(), writing = new object();
        readonly Queue<Action<IChatReader>> news = new Queue<Action<IChatReader>>();
        TcpClient tcp;
        Stream stream;
        volatile bool closed;
        volatile int state;

        /// <param name="channel">See ChannelOf</param>
        public TwitchChat(string channel)
        {
            if (ChannelOf(channel) != channel) throw new ArgumentException("channel");
            this.channel = channel;
            thread = new Thread(Run) { IsBackground = true, Name = "Twitch chat" };
            thread.Start();
        }

        public ChatState State { get { return (ChatState)state; } }

        /// <summary>
        /// The name of a channel out of what the user types: the name itself, with an @, or the address of its page.
        /// null: that is none. Twitch: letters of the English alphabet, digits and underscores, up to 25.
        /// </summary>
        public static string ChannelOf(string typed)
        {
            string s = (typed ?? "").Trim();
            int page = s.IndexOf("twitch.tv/", StringComparison.OrdinalIgnoreCase);
            if (page >= 0) s = s.Substring(page + 10);
            s = s.TrimStart('@', '#');
            int end = s.IndexOfAny(new[] { '/', '?', '#' });
            if (end >= 0) s = s.Substring(0, end);
            s = s.ToLowerInvariant();
            if (s.Length < 1 || s.Length > 25) return null;
            foreach (char c in s) if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) return null;
            return s;
        }

        /// <summary>The page of the chat at Twitch, where messages can be reported.</summary>
        /// <param name="channel">As ChannelOf gives it</param>
        public static string Page(string channel)
        {
            return "https://www.twitch.tv/popout/" + channel + "/chat";
        }

        /// <summary>What has arrived since the last time, in its order. Any thread, one at a time.</summary>
        public void Read(IChatReader reader)
        {
            while (true)
            {
                Action<IChatReader> next;
                lock (gate)
                {
                    if (news.Count == 0) return;
                    next = news.Dequeue();
                }
                next(reader);
            }
        }

        void Tell(Action<IChatReader> what)
        {
            lock (gate)
            {
                // Nobody could read that many. Without the oldest ones it stays small, however fast they write.
                while (news.Count >= Most) news.Dequeue();
                news.Enqueue(what);
            }
        }

        // ------------------------------------------------------------------ The connection

        void Run()
        {
            Random random = new Random();
            int pause = FirstPause;
            while (!closed)
            {
                try
                {
                    Connect();
                    using (Timer timer = new Timer(delegate { Send("PING :kadraj"); }, null, Ask, Ask)) Listen();
                }
                catch (Exception e)
                {
                    // Not in the log: a computer without a network would fill it.
                    if (!(e is IOException || e is SocketException || e is AuthenticationException || e is TimeoutException || e is ObjectDisposedException || e is InvalidOperationException))
                        CrashLog.Write(e);
                }
                Close();
                if (closed) return;
                if (State == ChatState.Open) pause = FirstPause;
                if (State != ChatState.Unknown) state = (int)ChatState.Reconnecting;
                if (stop.WaitOne(pause + random.Next(pause / 2 + 1))) return;
                pause = Math.Min(30000, pause * 2);
            }
        }

        void Connect()
        {
            Stream s;
            if (Server != null) s = Server();
            else
            {
                TcpClient c = new TcpClient();
                tcp = c;
                IAsyncResult connecting = c.BeginConnect(Host, Port, null, null);
                if (!connecting.AsyncWaitHandle.WaitOne(Timeout)) throw new TimeoutException();
                c.EndConnect(connecting);
                c.ReceiveTimeout = c.SendTimeout = Timeout;
                SslStream ssl = new SslStream(c.GetStream(), false);
                ssl.AuthenticateAsClient(Host, null, SslProtocols.Tls12, true);
                c.ReceiveTimeout = Patience;
                s = ssl;
            }
            lock (writing) stream = s;
            if (closed) throw new ObjectDisposedException("TwitchChat");
            // A name of this form is a guest: Twitch asks for no password, and nothing can be written with it.
            Send("CAP REQ :twitch.tv/tags twitch.tv/commands");
            Send("NICK justinfan" + new Random().Next(10000, 99999));
            Send("JOIN #" + channel);
        }

        void Send(string line)
        {
            byte[] b = Encoding.UTF8.GetBytes(line + "\r\n");
            try
            {
                lock (writing) if (stream != null) stream.Write(b, 0, b.Length);
            }
            catch (Exception e)
            {
                // Whoever listens notices it as well.
                if (!(e is IOException || e is ObjectDisposedException || e is InvalidOperationException || e is NotSupportedException)) CrashLog.Write(e);
            }
        }

        void Listen()
        {
            Stream s = stream;
            byte[] buffer = new byte[8192], line = new byte[LongestLine];
            int length = 0;
            bool isTooLong = false;
            // Twitch does not say that there is no such channel. It only tells nothing about it.

            using (Timer silent = new Timer(delegate { if (State != ChatState.Open) state = (int)ChatState.Unknown; }, null, Timeout, System.Threading.Timeout.Infinite))
                while (!closed)
                {
                    int count = s.Read(buffer, 0, buffer.Length);
                    if (count <= 0) return;
                    for (int i = 0; i < count; i++)
                    {
                        byte b = buffer[i];
                        if (b == '\n')
                        {
                            if (!isTooLong && length > 0 && !Hear(Encoding.UTF8.GetString(line, 0, length).TrimEnd('\r'))) return;
                            length = 0;
                            isTooLong = false;
                        }
                        else if (length == line.Length) isTooLong = true;
                        else line[length++] = b;
                    }
                }
        }

        /// <returns>False: Twitch wants us to connect again.</returns>
        bool Hear(string line)
        {
            IrcLine l = IrcLine.Parse(line);
            if (l == null) return true;
            string first = l.Parameters.Count > 0 ? l.Parameters[0] : "", last = l.Parameters.Count > 1 ? l.Parameters[l.Parameters.Count - 1] : "";
            if (l.Command == "PING")
            {
                Send("PONG :" + (first.Length <= 100 ? first : ""));
                return true;
            }
            if (l.Command == "RECONNECT") return false;
            if (!first.Equals("#" + channel, StringComparison.OrdinalIgnoreCase)) return true;
            switch (l.Command)
            {
                case "ROOMSTATE":
                    state = (int)ChatState.Open;
                    break;
                case "PRIVMSG":
                    state = (int)ChatState.Open;
                    ChatMessage m = MessageOf(l, last);
                    if (m != null) Tell(r => r.Said(m));
                    break;
                case "CLEARMSG":
                    string id = l.Tag("target-msg-id");
                    if (id.Length > 0) Tell(r => r.TakenAway(id));
                    break;
                case "CLEARCHAT":
                    string user = l.Tag("target-user-id");
                    // Without a user the whole chat was cleared.
                    if (user.Length > 0) Tell(r => r.Banned(user));
                    else if (l.Parameters.Count < 2) Tell(r => r.Cleared());
                    break;
            }
            return true;
        }

        internal static ChatMessage MessageOf(IrcLine l, string text)
        {
            const string action = "\u0001ACTION ";
            bool isAction = text.StartsWith(action, StringComparison.Ordinal);
            text = Plain(isAction ? text.Substring(action.Length) : text, LongestText);
            string name = Plain(l.Tag("display-name"), LongestName);
            if (name.Length == 0) name = Plain(l.Nick, LongestName);
            if (text.Length == 0 || name.Length == 0) return null;
            int color;
            string c = l.Tag("color"), badges = "," + l.Tag("badges");
            if (c.Length != 7 || c[0] != '#' || !int.TryParse(c.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color)) color = -1;
            return new ChatMessage
            {
                Id = l.Tag("id"), UserId = l.Tag("user-id"), Name = name, Text = text, Color = color, IsAction = isAction,
                Rank = l.Tag("mod") == "1" || badges.Contains(",broadcaster/") || badges.Contains(",moderator/") || badges.Contains(",vip/") ? ChatRank.Trusted
                    : l.Tag("subscriber") == "1" || badges.Contains(",subscriber/") || badges.Contains(",founder/") ? ChatRank.Subscriber : ChatRank.Viewer
            };
        }

        /// <summary>
        /// Text that stays in its line: nothing that turns the direction of writing around, no towers of accents, no halves
        /// of letters, one space where there are many.
        /// </summary>
        internal static string Plain(string s, int longest)
        {
            StringBuilder b = new StringBuilder();
            int marks = 0;
            for (int i = 0; i < s.Length && b.Length < longest; i++)
            {
                char c = s[i];
                bool isPair = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);
                if (char.IsSurrogate(c) && !isPair) continue;
                UnicodeCategory kind = CharUnicodeInfo.GetUnicodeCategory(s, i);
                if (isPair)
                {
                    i++;
                    // Tags and other signs beyond the letters that nobody sees
                    if (kind == UnicodeCategory.Format || kind == UnicodeCategory.PrivateUse || kind == UnicodeCategory.OtherNotAssigned && c == '\uDB40') continue;
                    if (b.Length + 2 > longest) break;
                    b.Append(c).Append(s[i]);
                    marks = 0;
                    continue;
                }
                if (kind == UnicodeCategory.NonSpacingMark || kind == UnicodeCategory.EnclosingMark || kind == UnicodeCategory.SpacingCombiningMark)
                {
                    if (++marks > 3) continue;
                }
                else marks = 0;
                // A joiner holds an emoji of several parts together, and some languages need it.
                if (kind == UnicodeCategory.Format && c != '\u200D' && c != '\u200C') continue;
                bool isSpace = char.IsWhiteSpace(c) || kind == UnicodeCategory.Control || kind == UnicodeCategory.LineSeparator || kind == UnicodeCategory.ParagraphSeparator;
                if (!isSpace) b.Append(c);
                else if (kind == UnicodeCategory.Control && !char.IsWhiteSpace(c)) continue;
                else if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' ');
            }
            return b.ToString().Trim();
        }

        /// <summary>Whether somebody wants a clip: "!klip" or "!clip", alone or with something behind it, however large the letters.</summary>
        internal static bool IsClip(string text)
        {
            int end = text.IndexOf(' ');
            string word = (end < 0 ? text : text.Substring(0, end)).Replace('\u0130', 'i').Replace('\u0131', 'i').ToLowerInvariant();
            return word == "!klip" || word == "!clip";
        }

        void Close()
        {
            Stream s;
            TcpClient c = tcp;
            tcp = null;
            // Not under the lock: somebody may be writing into a connection that takes nothing any more. Closing it wakes them.
            s = stream;
            if (c != null) c.Close();
            if (s != null) s.Dispose();
            lock (writing) stream = null;
        }

        public void Dispose()
        {
            closed = true;
            stop.Set();
            Close();
        }
    }

    /// <summary>Who hears what happens in a chat.</summary>
    interface IChatReader
    {
        void Said(ChatMessage message);
        /// <summary>A moderator has deleted this one.</summary>
        void TakenAway(string id);
        /// <summary>Somebody has to be silent, and what they wrote is gone.</summary>
        void Banned(string userId);
        void Cleared();
    }

    /// <summary>A line of the protocol: [@tags ][:who ]command[ parameters][ :last parameter]</summary>
    sealed class IrcLine
    {
        readonly Dictionary<string, string> tags = new Dictionary<string, string>();
        public string Nick = "", Command = "";
        public readonly List<string> Parameters = new List<string>();

        public string Tag(string name)
        {
            string value;
            return tags.TryGetValue(name, out value) ? value : "";
        }

        /// <summary>null: there is no command in it.</summary>
        public static IrcLine Parse(string s)
        {
            IrcLine l = new IrcLine();
            int at = 0;
            if (s.StartsWith("@", StringComparison.Ordinal))
            {
                int end = s.IndexOf(' ');
                if (end < 0) return null;
                foreach (string tag in s.Substring(1, end - 1).Split(';'))
                {
                    int equals = tag.IndexOf('=');
                    if (equals > 0) l.tags[tag.Substring(0, equals)] = Open(tag.Substring(equals + 1));
                }
                at = Next(s, end);
            }
            if (at < s.Length && s[at] == ':')
            {
                int end = s.IndexOf(' ', at);
                if (end < 0) return null;
                string who = s.Substring(at + 1, end - at - 1);
                int bang = who.IndexOf('!');
                l.Nick = bang < 0 ? who : who.Substring(0, bang);
                at = Next(s, end);
            }
            while (at < s.Length)
            {
                if (s[at] == ':' && l.Command.Length > 0)
                {
                    l.Parameters.Add(s.Substring(at + 1));
                    break;
                }
                int end = s.IndexOf(' ', at);
                if (end < 0) end = s.Length;
                string word = s.Substring(at, end - at);
                if (l.Command.Length == 0) l.Command = word;
                else l.Parameters.Add(word);
                at = Next(s, end);
            }
            return l.Command.Length > 0 ? l : null;
        }

        static int Next(string s, int at)
        {
            while (at < s.Length && s[at] == ' ') at++;
            return at;
        }

        /// <summary>What must not stand in a tag is written differently there.</summary>
        static string Open(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\')
                {
                    b.Append(s[i]);
                    continue;
                }
                if (++i == s.Length) break;
                b.Append(s[i] == ':' ? ';' : s[i] == 's' ? ' ' : s[i] == 'r' ? '\r' : s[i] == 'n' ? '\n' : s[i]);
            }
            return b.ToString();
        }
    }
}
