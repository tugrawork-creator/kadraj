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
    /// Nothing may be heard twice. Such a mixer plays everything once more on the real headphones, and the voice of the user into
    /// an output that only serves as a microphone for others: neither of them is listened to.
    /// </summary>
    static class OtherOutputs
    {
        /// <summary>Something that Windows can play on.</summary>
        internal sealed class Output
        {
            public string Id, Name = "", Card = "";
            /// <summary>Who has opened it, and whether that one plays right now.</summary>
            public Dictionary<uint, bool> Players = new Dictionary<uint, bool>();
        }

        internal sealed class Choice
        {
            /// <summary>Everything that is played there</summary>
            public List<string> Devices = new List<string>();
            /// <summary>Chats that play somewhere else: only they are heard there.</summary>
            public List<uint> Chats = new List<uint>();
            /// <summary>Who has opened one of the outputs that are heard, the usual one as well.</summary>
            public List<uint> Players = new List<uint>();
        }

        /// <summary>They play what others have played, or the voice of the user.</summary>
        static readonly Regex Mixer = new Regex("^audiodg\\b|sonar|voicemeeter|wavelink|goxlr|voicemod|nahimic|krisp|audiorelay", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>Outputs that are a microphone for others</summary>
        static readonly Regex Microphone = new Regex("mi[ck]ro(ph|f)|\\bmic\\b|^cable|voicemod", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Chat = new Regex("^(discord|vesktop|ts3client|teamspeak|mumble|guilded|ventrilo)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <param name="first">What Windows plays on by default</param>
        /// <param name="forChats">What it has for communication</param>
        /// <param name="nameOf">The file name of the program of a process; null: nobody knows</param>
        internal static Choice Choose(List<Output> all, string first, string forChats, Func<uint, string> nameOf)
        {
            Choice c = new Choice();
            Output usual = all.Find(o => o.Id == first);
            if (usual == null) return c;
            c.Players.AddRange(usual.Players.Keys);
            Func<uint, Regex, bool> isOne = delegate(uint process, Regex kind)
            {
                string name = nameOf(process);
                return name != null && kind.IsMatch(name);
            };
            Func<Output, bool> isMixed = o => o.Players.Any(p => p.Value && isOne(p.Key, Mixer));
            // What the others play is in there already.
            if (isMixed(usual)) return c;
            foreach (Output o in all)
            {
                if (o == usual || o.Id != forChats && (o.Card.Length == 0 || o.Card != usual.Card) || Microphone.IsMatch(o.Name) || isMixed(o)) continue;
                c.Devices.Add(o.Id);
                foreach (uint process in o.Players.Keys) if (!c.Players.Contains(process)) c.Players.Add(process);
            }
            // The user may have chosen any device in the chat itself.
            foreach (Output o in all)
            {
                if (o == usual || c.Devices.Contains(o.Id) || Microphone.IsMatch(o.Name)) continue;
                foreach (KeyValuePair<uint, bool> p in o.Players)
                {
                    if (!p.Value || c.Chats.Contains(p.Key) || !isOne(p.Key, Chat)) continue;
                    uint process = p.Key;
                    bool isThere;
                    if (all.Exists(x => (x == usual || c.Devices.Contains(x.Id)) && x.Players.TryGetValue(process, out isThere) && isThere)) continue;
                    c.Chats.Add(process);
                    if (!c.Players.Contains(process)) c.Players.Add(process);
                }
            }
            return c;
        }

        // ------------------------------------------------------------------ Windows

        /// <summary>For tests: another computer</summary>
        internal static Func<Choice> Look = Now;
        /// <summary>So long an answer is good (100 ns units): two ask for it, again and again, behind a game.</summary>
        const long Fresh = RecordingClock.Second * 2;
        static readonly object gate = new object();
        static readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        static Choice last = new Choice();
        static long lookedAt = long.MinValue;

        /// <summary>MTA threads.</summary>
        static Choice Now()
        {
            lock (gate)
            {
                long now = RecordingClock.Now;
                if (lookedAt != long.MinValue && now - lookedAt < Fresh) return last;
                try
                {
                    string first, forChats;
                    List<Output> all = CoreAudio.Outputs(out first, out forChats);
                    last = Choose(all, first, forChats, NameOf);
                    foreach (uint gone in names.Keys.Where(p => !all.Exists(o => o.Players.ContainsKey(p))).ToList()) names.Remove(gone);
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

        /// <summary>The long list of all processes is only read for somebody new.</summary>
        static string NameOf(uint process)
        {
            string name;
            if (names.TryGetValue(process, out name)) return name;
            Desktop.ProcessEntry e;
            name = Desktop.Processes().TryGetValue(process, out e) ? e.Name : null;
            names[process] = name;
            return name;
        }
    }
}
