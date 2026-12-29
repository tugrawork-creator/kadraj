using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Kadraj.App;
using Kadraj.Interop;

namespace Kadraj.Capture
{
    /// <summary>
    /// What the user hears does not always come from the one device that Windows plays on by default. A chat takes the one "for
    /// communication", and with a mixer for players (SteelSeries Sonar, GoXLR, Wave Link, headsets with "Game" and "Chat") the
    /// game, the chat and the music each have an output of their own. This finds the others that belong to it.
    ///
    /// Nothing may be heard twice. Such a mixer plays everything once more on the real headphones, and so does a program that
    /// takes the noise out of voices. And the voice of the user goes into an output that only serves as a microphone for others:
    /// that is not listened to.
    /// </summary>
    static class OtherOutputs
    {
        /// <summary>Something that Windows can play on.</summary>
        internal sealed class Output
        {
            /// <summary>The name is without the card: "Speakers".</summary>
            public string Id, Name = "", Card = "";
            /// <summary>What it hangs on: "USB", "HDAUDIO"; "ROOT" is one that some program has made.</summary>
            public string Bus = "";
            /// <summary>Who has opened it, and whether that one plays right now.</summary>
            public Dictionary<uint, bool> Players = new Dictionary<uint, bool>();

            /// <summary>Nobody can put his ear to it: a program plays once more what comes there, somewhere else.</summary>
            public bool IsMadeUp { get { return Bus.Length == 0 || Bus == "ROOT" || Bus == "SWD"; } }

            public bool HasPlayer(Func<uint, bool> isOne, bool now = false)
            {
                return Players.Any(p => (p.Value || !now) && isOne(p.Key));
            }
        }

        internal sealed class Choice
        {
            /// <summary>Everything that is played there</summary>
            public List<string> Devices = new List<string>();
            /// <summary>Chats that play somewhere else: only they are heard there.</summary>
            public List<uint> Chats = new List<uint>();
            /// <summary>Who has opened one of the outputs that are heard, the usual one as well.</summary>
            public List<uint> Players = new List<uint>();
            /// <summary>A chat has opened an output that is not listened to. When it begins to play, or moves, that has to be noticed soon.</summary>
            public bool IsWaiting;
        }

        const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        /// <summary>
        /// Outputs that are made up, by their name or card, and the programs that play once more what comes there. Of Sonar this was
        /// looked at, the others are known by name only: whoever is not found counts as heard already.
        /// </summary>
        static readonly KeyValuePair<Regex, Regex>[] Makers =
        {
            Maker("sonar", "^audiodg\\b|sonar"), Maker("voicemeeter", "voicemeeter"), Maker("wave ?link|elgato", "wave ?link"), Maker("krisp", "krisp"),
            Maker("nvidia broadcast|rtx voice", "broadcast|rtx ?voice"), Maker("fxsound|\\bdfx\\b", "fxsound|\\bdfx\\b"), Maker("nahimic|a-volute", "nahimic|a-volute|^audiodg\\b")
        };
        /// <summary>
        /// Programs that play what others have played. Not the one of the GoXLR: that mixes in the device, and its program only plays
        /// sounds of its own.
        /// </summary>
        static readonly Regex Mixer = new Regex("^audiodg\\b|sonar|voicemeeter|wave ?link|krisp|nvidia.*broadcast|nvbroadcast|rtx ?voice|fxsound|\\bdfx\\b|nahimic|a-volute|audiorelay|audio ?repeater", Loose);
        /// <summary>Programs that play the voice of the user, on the headphones or as a microphone for others</summary>
        static readonly Regex Voice = new Regex("voicemod|morphvox|clownfish|voice\\.?ai", Loose);
        /// <summary>Outputs that serve as a microphone for others, or that get the finished mix for a stream, with the microphone in it</summary>
        static readonly Regex Microphone = new Regex("mi[ck]ro(ph|f)|\\bmic\\b|^cable|virtual (audio )?cable|\\bstream( mix)?$|voicemod|morphvox|clownfish|voice\\.?ai", Loose);
        static readonly Regex Chat = new Regex("^(discord|vesktop|ts3client|teamspeak|mumble|guilded|ventrilo)", Loose);

        /// <summary>
        /// What is built in: all displays hang on one graphics card, and a film may be played on the television for somebody else.
        /// The outputs of a headset or a mixer belong together.
        /// </summary>
        static readonly Regex BuiltIn = new Regex("^(hdaudio|intelaudio|soundwire)$", Loose);

        static KeyValuePair<Regex, Regex> Maker(string output, string program)
        {
            return new KeyValuePair<Regex, Regex>(new Regex(output, Loose), new Regex(program, Loose));
        }

        static Regex MakerOf(Output o)
        {
            return Makers.FirstOrDefault(m => m.Key.IsMatch(o.Name) || m.Key.IsMatch(o.Card)).Value;
        }

        /// <summary>Nobody has to listen to it. A real microphone can have a socket for headphones, and then its card says "Microphone".</summary>
        static bool IsMicrophone(Output o)
        {
            return Microphone.IsMatch(o.Name) || o.IsMadeUp && Microphone.IsMatch(o.Card);
        }

        /// <param name="first">What Windows plays on by default</param>
        /// <param name="forChats">What it has for communication</param>
        /// <param name="nameOf">The file name of the program of a process; null: nobody knows</param>
        /// <param name="isBelow">Whether the first process was started by the second one, or by one that this has started</param>
        internal static Choice Choose(List<Output> all, string first, string forChats, Func<uint, string> nameOf, Func<uint, uint, bool> isBelow)
        {
            Choice c = new Choice();
            Output usual = all.Find(o => o.Id == first);
            if (usual == null) return c;
            Func<Regex, Func<uint, bool>> isOf = kind => delegate(uint process)
            {
                string name = nameOf(process);
                return name != null && kind.IsMatch(name);
            };
            Func<uint, bool> isMixer = isOf(Mixer), isVoice = isOf(Voice), isChat = isOf(Chat), isEither = p => isMixer(p) || isVoice(p);
            foreach (uint process in usual.Players.Keys) if (!isVoice(process)) c.Players.Add(process);

            List<Output> heard = new List<Output> { usual }, others = all.FindAll(o => o != usual && !IsMicrophone(o));
            // Of the same card, or another channel of the same mixer: each input of Voicemeeter can have a card of its own.
            Regex own = usual.IsMadeUp ? MakerOf(usual) : null;
            Func<Output, bool> isSibling = o => o.Card.Length > 0 && o.Card == usual.Card || own != null && o.IsMadeUp && MakerOf(o) == own;
            // What is played there comes to an output that is heard anyway, or nobody knows where it comes to.
            Func<Output, bool> isRepeated = delegate(Output o)
            {
                if (!o.IsMadeUp || isSibling(o)) return false;
                Regex maker = MakerOf(o);
                if (maker == null) return true;
                List<Output> there = all.FindAll(x => x != o && x.Card != o.Card && !IsMicrophone(x) && x.HasPlayer(isOf(maker)));
                return there.Count == 0 || there.Exists(heard.Contains);
            };
            // What is played on a made-up output comes out of a real one, perhaps out of this. It may be a program nobody knows here.
            Func<Output, bool> mayBeMix = o => usual.IsMadeUp && !o.IsMadeUp;
            Action<Output> listen = delegate(Output o)
            {
                heard.Add(o);
                c.Devices.Add(o.Id);
                c.Chats.RemoveAll(chat => o.HasPlayer(p => p == chat, true));
                foreach (uint process in o.Players.Keys) if (!isEither(process) && !c.Players.Contains(process)) c.Players.Add(process);
            };
            foreach (Output o in others) if (isSibling(o) && !BuiltIn.IsMatch(o.Bus) && !o.HasPlayer(isEither, true)) listen(o);
            Output talks = others.Find(o => o.Id == forChats);
            if (talks != null && !heard.Contains(talks) && !talks.HasPlayer(isEither) && !isRepeated(talks) && !mayBeMix(talks)) listen(talks);

            // The user may have chosen any device in the chat itself.
            foreach (Output o in others)
            {
                if (heard.Contains(o) || isRepeated(o)) continue;
                if (o.HasPlayer(isChat)) c.IsWaiting = true;
                foreach (uint chat in o.Players.Where(p => p.Value && isChat(p.Key)).Select(p => p.Key))
                {
                    if (c.Chats.Contains(chat) || heard.Exists(x => x.HasPlayer(p => p == chat, true))) continue;
                    // With a chat one hears all that it has started: also the browser with a link that was clicked in it.
                    bool hasStarted = heard.Exists(x => x.HasPlayer(p => p != chat && isBelow(p, chat)));
                    if (hasStarted && !o.HasPlayer(isEither) && !mayBeMix(o))
                    {
                        listen(o);
                        break;
                    }
                    c.Chats.Add(chat);
                    if (!c.Players.Contains(chat)) c.Players.Add(chat);
                }
            }
            return c;
        }

        // ------------------------------------------------------------------ Windows

        /// <summary>For tests: another computer</summary>
        internal static Func<Choice> Look = Now;
        /// <summary>So long an answer is good (100 ns units): two ask for it, again and again, behind a game.</summary>
        const long Fresh = RecordingClock.Second * 2, FreshForChats = RecordingClock.Second / 2;
        static readonly object gate = new object();
        static Choice last = new Choice();
        static long lookedAt = long.MinValue;
        /// <summary>All processes when somebody came who was not known, and those who have opened an output.</summary>
        static Dictionary<uint, Desktop.ProcessEntry> running = new Dictionary<uint, Desktop.ProcessEntry>();
        static readonly HashSet<uint> known = new HashSet<uint>();
        static bool isRead;

        /// <summary>MTA threads.</summary>
        static Choice Now()
        {
            lock (gate)
            {
                long now = RecordingClock.Now;
                isRead = false;
                if (!Settings.Shared.OtherOutputs)
                {
                    // IsVoice still asks for names. Whoever has gone must not keep his, see NameOf.
                    if (lookedAt == long.MinValue || now - lookedAt > 15 * Fresh)
                    {
                        known.Clear();
                        lookedAt = now;
                    }
                    return last = new Choice();
                }
                if (lookedAt != long.MinValue && now - lookedAt < (last.IsWaiting ? FreshForChats : Fresh)) return last;
                try
                {
                    string first, forChats;
                    List<Output> all = CoreAudio.Outputs(out first, out forChats);
                    known.RemoveWhere(p => !all.Exists(o => o.Players.ContainsKey(p)));
                    last = Choose(all, first, forChats, NameOf, (process, above) => Desktop.IsBelow(running, process, above));
                }
                catch (Exception e)
                {
                    // Then only the usual one is heard.
                    last = new Choice();
                    CrashLog.Write(e);
                }
                lookedAt = now;
                return last;
            }
        }

        /// <summary>Windows plays on another output now: the last answer is not good any more.</summary>
        public static void Forget()
        {
            lock (gate) lookedAt = long.MinValue;
        }

        /// <summary>
        /// The long list of all processes is only read for somebody new, and once at most after each Look. Whoever has gone is forgotten:
        /// Windows gives his number to somebody else.
        /// </summary>
        static string NameOf(uint process)
        {
            if (!known.Contains(process))
            {
                if (!isRead) running = Desktop.Processes();
                isRead = true;
                if (running.Count > 0) known.Add(process);
            }
            Desktop.ProcessEntry e;
            return running.TryGetValue(process, out e) ? e.Name : null;
        }

        /// <summary>A program that plays the voice of the user: as one of the programs it would be heard although the microphone is off. Call Look before.</summary>
        public static bool IsVoice(uint process)
        {
            lock (gate)
            {
                string name = NameOf(process);
                return name != null && Voice.IsMatch(name);
            }
        }

        /// <summary>Whether this computer has more than one output at all: else nobody has to be asked about it. MTA threads.</summary>
        internal static Func<bool> HasOthers = delegate
        {
            string first, forChats;
            return CoreAudio.Outputs(out first, out forChats).Count(o => !IsMicrophone(o)) > 1;
        };
    }
}
