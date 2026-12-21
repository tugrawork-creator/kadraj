using System;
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
                default: return Text.Get("Diğer");
            }
        }

        /// <summary>Only Twitch has an address that is the same for everybody.</summary>
        public static bool NeedsAddress(string service)
        {
            return service != Twitch;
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

        static string Target(string service)
        {
            return "Kadraj/live/" + service;
        }

        /// <summary>The key kept for a service; null when there is none.</summary>
        public static string Key(string service)
        {
            string key = Credentials.Read(Target(service));
            return string.IsNullOrEmpty(key) ? null : key;
        }

        /// <summary>Keeps a key in Windows' store of passwords, for this user on this computer. Throws Win32Exception.</summary>
        public static void SaveKey(string service, string key)
        {
            Credentials.Write(Target(service), Name(service), key.Trim());
        }

        public static bool ForgetKey(string service)
        {
            return Credentials.Delete(Target(service));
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
