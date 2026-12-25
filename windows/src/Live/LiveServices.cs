using System;
using System.Collections.Generic;
using Kadraj.App;
using Kadraj.Interop;

namespace Kadraj.Live
{
    /// <summary>
    /// The services a recording can be streamed to, where their keys are kept, and what the user has to fill in for each.
    /// Addresses come only from the services themselves: Twitch names one for anywhere; YouTube and Kick show each user
    /// the address in their own settings, so it is pasted together with the key.
    /// </summary>
    static class LiveServices
    {
        public const string Twitch = "twitch", YouTube = "youtube", Kick = "kick", Other = "other";
        public static readonly string[] All = { Twitch, YouTube, Kick, Other };

        /// <summary>The server for anywhere of Twitch's own list (ingest.twitch.tv/ingests, read on 21 December 2026).</summary>
        public const string TwitchAddress = "rtmps://ingest.global-contribute.live-video.net/app";

        public static string Name(string service)
        {
            switch (service)
            {
                case Twitch: return "Twitch";
                case YouTube: return "YouTube";
                case Kick: return "Kick";
                // Not "Diğer": in English that is "More", the tip of the "..." buttons.
                default: return Text.Get("Özel");
            }
        }

        /// <summary>Only Twitch has an address that is the same for everybody.</summary>
        public static bool NeedsAddress(string service)
        {
            return service != Twitch;
        }

        /// <summary>
        /// The page on which a service shows its users their key, and the address where there is one; null = not known. Those
        /// that the services name themselves, or that OBS Studio leads to (checked on 22 December 2026).
        /// </summary>
        public static string Page(string service)
        {
            switch (service)
            {
                case Twitch: return "https://dashboard.twitch.tv/settings/stream";
                case YouTube: return "https://www.youtube.com/live_dashboard";
                case Kick: return "https://dashboard.kick.com/stream";
                default: return null;
            }
        }

        /// <summary>Where the user finds what has to be pasted.</summary>
        public static string Where(string service)
        {
            switch (service)
            {
                case Twitch: return Text.Get("Yayın anahtarını Twitch'in yayın ayarlarından kopyala. Kadraj, Twitch'in her yer için önerdiği sunucuya bağlanır.");
                case YouTube: return Text.Get("Yayın URL'sini ve yayın anahtarını YouTube Studio'nun canlı yayın sayfasından kopyala.");
                case Kick: return Text.Get("Sunucu adresini ve yayın anahtarını Kick'in yayın ayarlarından kopyala.");
                default: return Text.Get("Servisin verdiği rtmp:// ya da rtmps:// adresini ve yayın anahtarını yapıştır.");
            }
        }

        public static string Address(Settings settings, string service)
        {
            switch (service)
            {
                case Twitch: return TwitchAddress;
                case YouTube: return settings.LiveYouTube;
                case Kick: return settings.LiveKick;
                default: return settings.LiveOther;
            }
        }

        public static void SetAddress(Settings settings, string service, string address)
        {
            address = (address ?? "").Trim();
            switch (service)
            {
                case YouTube: settings.LiveYouTube = address; break;
                case Kick: settings.LiveKick = address; break;
                case Other: settings.LiveOther = address; break;
            }
        }

        /// <summary>
        /// Where a service takes the stream; null: its address or its key is missing, or the address is none.
        /// The bar says where it streams to: another service by its server, not by the name of its button.
        /// </summary>
        public static LiveTarget TargetOf(Settings settings, string service)
        {
            string url = Address(settings, service), secret = Key(service), pastedAddress, pastedKey;
            // Some services give the address with the key at its end.
            if (secret == null && Split(url, out pastedAddress, out pastedKey))
            {
                url = pastedAddress;
                secret = pastedKey;
            }
            if (string.IsNullOrEmpty(url) || secret == null) return null;
            try
            {
                string host = RtmpAddress.Parse(url).Host;
                return new LiveTarget { Url = url, Key = secret, Name = service == Other ? host : Name(service) };
            }
            catch (FormatException)
            {
                return null;
            }
        }

        static string Target(string service)
        {
            return "Kadraj/live/" + service;
        }

        /// <summary>
        /// Whoever tries out Kadraj with other settings (like the tests) gets a store that ends with the program, as for the keys
        /// of Accounts: the keys of the user are neither read nor written nor taken away then.
        /// </summary>
        static bool IsTrial { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")); } }
        static readonly Dictionary<string, string> trial = new Dictionary<string, string>();

        /// <summary>The key kept for a service; null when there is none.</summary>
        public static string Key(string service)
        {
            string key;
            if (IsTrial) trial.TryGetValue(Target(service), out key);
            else key = Credentials.Read(Target(service));
            return string.IsNullOrEmpty(key) ? null : key;
        }

        /// <summary>Keeps a key in Windows' store of passwords, for this user on this computer. Throws Win32Exception.</summary>
        public static void SaveKey(string service, string key)
        {
            if (IsTrial) trial[Target(service)] = key.Trim();
            else Credentials.Write(Target(service), Name(service), key.Trim());
        }

        public static bool ForgetKey(string service)
        {
            if (!IsTrial) return Credentials.Delete(Target(service));
            trial.Remove(Target(service));
            return true;
        }

        /// <summary>
        /// A key at the end of an address, and the address without it; null when there is none. A last part is taken for a key
        /// when it is as long as keys are (YouTube's have 24 letters, Twitch's more than 40): "app/instance" of a server of
        /// one's own is not one.
        /// </summary>
        public static string KeyAtEnd(string address, out string rest)
        {
            string key;
            if (Split(address, out rest, out key) && key.Length >= 16) return key;
            rest = address;
            return null;
        }

        /// <summary>
        /// Takes a key off the end of the address into Windows' store of passwords (see KeyAtEnd): the settings are a file that
        /// any program of the user can read, and a streamer's screen is seen by many. True when it took one; throws
        /// Win32Exception when the key cannot be kept, and then the address stays as it is.
        /// </summary>
        public static bool TakeKey(string service, ref string address)
        {
            string rest, key = KeyAtEnd(address, out rest);
            if (key == null) return false;
            SaveKey(service, key);
            address = rest;
            return true;
        }

        /// <summary>
        /// An address without encryption to another computer: the key goes over the network as it is, readable for anybody on
        /// the way. One to this computer stays on it.
        /// </summary>
        public static bool IsPlain(string address)
        {
            address = (address ?? "").Trim();
            if (!address.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                string host = RtmpAddress.Parse(address).Host.Trim('[', ']');
                return !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "::1" || host.StartsWith("127."));
            }
            catch (FormatException)
            {
                return true;
            }
        }

        /// <summary>
        /// YouTube shows its address without encryption first. The same servers take the same key with encryption, on port 443
        /// (a.rtmps.youtube.com and b.rtmps.youtube.com, as OBS Studio's list of services names them for one and the same key;
        /// read on 21 December 2026). Kadraj takes the encrypted one.
        /// </summary>
        public static string Encrypted(string address)
        {
            const string plain = "rtmp://", youTube = ".rtmp.youtube.com";
            if (!IsPlain(address)) return address;
            string rest = address.Trim().Substring(plain.Length);
            int slash = rest.IndexOf('/');
            string authority = slash < 0 ? rest : rest.Substring(0, slash), path = slash < 0 ? "" : rest.Substring(slash);
            int colon = authority.IndexOf(':');
            string host = colon < 0 ? authority : authority.Substring(0, colon);
            if (!host.EndsWith(youTube, StringComparison.OrdinalIgnoreCase)) return address;
            return "rtmps://" + host.Substring(0, host.Length - youTube.Length) + ".rtmps.youtube.com" + path;
        }

        /// <summary>Some services give the address with the key at its end: both halves, or null when it is not one.</summary>
        public static bool Split(string pasted, out string address, out string key)
        {
            address = key = null;
            pasted = (pasted ?? "").Trim();
            RtmpAddress a;
            try
            {
                a = RtmpAddress.Parse(pasted);
            }
            catch (FormatException)
            {
                return false;
            }
            int slash = a.App.IndexOf('/');
            if (slash <= 0 || slash == a.App.Length - 1) return false;
            key = a.App.Substring(slash + 1);
            address = pasted.Substring(0, pasted.Length - key.Length).TrimEnd('/');
            return true;
        }
    }
}
