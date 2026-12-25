using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kadraj.App;
using Kadraj.Interop;
using Kadraj.Models;

namespace Kadraj.Assistant
{
    /// <summary>Who can be asked: the user's ChatGPT plan, or a model paid with a key of their own.</summary>
    enum Way { None, ChatGpt, OpenAi, Claude }

    /// <summary>
    /// The accounts of the user that edits can be asked of. Kadraj has none itself: nothing goes through a server of ours,
    /// and nobody pays us. The keys lie in the credential store of Windows and nowhere else. Thread of the interface.
    /// </summary>
    static class Accounts
    {
        public const string ClaudeKeys = "https://platform.claude.com/keys/api-keys", ClaudeMoney = "https://platform.claude.com/settings/billing", ClaudeLimits = "https://platform.claude.com/spending/rate-limits",
            ClaudeOwnLimits = "https://platform.claude.com/spending/spend-limits",
            OpenAiKeys = "https://platform.openai.com/api-keys", OpenAiMoney = "https://platform.openai.com/settings/organization/billing/overview",
            OpenAiLimits = "https://platform.openai.com/settings/organization/limits";

        static readonly Dictionary<Way, string> trial = new Dictionary<Way, string>();
        /// <summary>What the plan of the user includes was asked since Kadraj began. Until then what was known last counts.</summary>
        static bool isLearnt;
        static readonly int[] turns = new int[Enum.GetValues(typeof(Way)).Length];

        /// <summary>Connected, not connected any more, or another model. It outlives the windows: they must let go of it.</summary>
        public static event Action Changed;

        /// <summary>Whoever tries out Kadraj with other settings (like the tests) gets a store that ends with the program.</summary>
        static bool IsTrial { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")); } }

        static string Target(Way way)
        {
            return way == Way.Claude ? "Kadraj/Claude" : "Kadraj/OpenAI";
        }

        /// <summary>Null: there is none.</summary>
        static string KeyOf(Way way)
        {
            if (way != Way.OpenAi && way != Way.Claude) return null;
            string key;
            if (!IsTrial) key = Credentials.Read(Target(way));
            else trial.TryGetValue(way, out key);
            return string.IsNullOrEmpty(key) ? null : key;
        }

        public static bool Has(Way way)
        {
            return way == Way.ChatGpt ? ChatGpt.IsConnected : KeyOf(way) != null;
        }

        /// <summary>Another number: this way has got another account or key since, or none. What was begun with the old one must end.</summary>
        public static int Turn(Way way)
        {
            return turns[(int)way];
        }

        /// <summary>
        /// The one the user has chosen last. If it is not connected any more, that is nobody: another company, or a key that has to
        /// be paid, never takes its place without being asked for. Only who has never chosen gets any that there is.
        /// </summary>
        public static Way Current
        {
            get
            {
                Way chosen;
                if (Enum.TryParse(Settings.Shared.Assistant, out chosen) && Enum.IsDefined(typeof(Way), chosen) && chosen != Way.None) return Has(chosen) ? chosen : Way.None;
                foreach (Way way in new[] { Way.ChatGpt, Way.Claude, Way.OpenAi }) if (Has(way)) return way;
                return Way.None;
            }
        }

        public static void Choose(Way way)
        {
            Settings.Shared.Assistant = way.ToString();
            Settings.Shared.Save();
            Tell();
        }

        public static string NameOf(Way way)
        {
            return way == Way.ChatGpt ? "ChatGPT" : way == Way.OpenAi ? "OpenAI" : "Claude";
        }

        /// <summary>Whoever gets to see what is sent</summary>
        public static string CompanyOf(Way way)
        {
            return way == Way.Claude ? "Anthropic" : "OpenAI";
        }

        // ------------------------------------------------------------------ Connecting

        /// <summary>What was pasted without what often comes along: spaces, line breaks, quotes. Null if it cannot be a key.</summary>
        public static string Clean(string pasted)
        {
            string s = (pasted ?? "").Trim().Trim('"', '\'', '“', '”', '`').Trim();
            if (s.Length < 8 || s.Length > 300) return null;
            foreach (char c in s) if (c <= ' ' || c > '~') return null;
            return s;
        }

        /// <summary>Whose key that is. They begin differently, so nobody's key ever gets to somebody else.</summary>
        public static Way Owner(string key, Way field)
        {
            return key.StartsWith("sk-ant-", StringComparison.Ordinal) ? Way.Claude : key.StartsWith("sk-", StringComparison.Ordinal) ? Way.OpenAi : field;
        }

        /// <summary>Asks whether the key works. Costs nothing. Any thread; throws what the question throws.</summary>
        public static void Try(Way way, string key, CancellationToken cancel)
        {
            try
            {
                if (way == Way.Claude) ClaudeTalk.Try(key, cancel);
                else OpenAiTalk.Try(key, cancel);
            }
            catch (RefusedException e)
            {
                // It works, but may not be asked which models there are.
                if (e.Status != 403 || way != Way.OpenAi) throw;
            }
        }

        /// <summary>The key works. Throws Win32Exception if Windows cannot store it; then nothing has changed.</summary>
        public static void Connect(Way way, string key)
        {
            if (IsTrial) trial[way] = key;
            else Credentials.Write(Target(way), way == Way.Claude ? "claude.com" : "openai.com", key);
            turns[(int)way]++;
            Choose(way);
        }

        /// <summary>The user has signed in with ChatGPT.</summary>
        /// <param name="minds">The models of their plan; null: not known yet</param>
        public static void ConnectPlan(List<Mind> minds)
        {
            turns[(int)Way.ChatGpt]++;
            Learn(minds);
            Choose(Way.ChatGpt);
        }

        /// <summary>The models that the plan includes now.</summary>
        public static void Learn(List<Mind> minds)
        {
            if (minds == null || minds.Count == 0) return;
            isLearnt = true;
            string all = string.Join("\n", minds.Select(m => m.Id + "\t" + m.Name));
            if (all == Settings.Shared.AssistantPlanModels) return;
            Settings.Shared.AssistantPlanModels = all;
            Settings.Shared.Save();
            Tell();
        }

        /// <summary>What was chosen stays chosen: nobody else takes its place (see Current).</summary>
        /// <param name="unsure">OpenAI has not confirmed that the sign-in is over. Any thread.</param>
        /// <returns>False: the sign-in with ChatGPT is still in a file on this computer.</returns>
        public static bool Disconnect(Way way, Action unsure = null)
        {
            bool isGone = true;
            turns[(int)way]++;
            if (way == Way.ChatGpt)
            {
                isGone = ChatGpt.SignOut(unsure);
                isLearnt = false;
                Settings.Shared.AssistantPlanModels = "";
                Settings.Shared.KnowsPlan = false;
                Settings.Shared.Save();
            }
            else if (IsTrial) trial.Remove(way);
            else Credentials.Delete(Target(way));
            Tell();
            return isGone;
        }

        /// <summary>Kadraj 2 kept a key for wiro.ai. Nobody needs it any more, so it is not kept.</summary>
        public static void ForgetWiro()
        {
            if (!IsTrial) Credentials.Delete("Kadraj/Wiro");
        }

        /// <summary>Kadraj is being removed from this computer: nothing of all this stays behind.</summary>
        public static void Forget()
        {
            ForgetWiro();
            foreach (Way way in new[] { Way.OpenAi, Way.Claude })
            {
                if (IsTrial) trial.Remove(way);
                else Credentials.Delete(Target(way));
            }
            ChatGpt.Forget();
        }

        /// <summary>Something has changed that is not seen from here, like a sign-in that has run out.</summary>
        public static void Tell()
        {
            if (Changed != null) Changed();
        }

        // ------------------------------------------------------------------ Models

        public static bool KnowsMinds(Way way)
        {
            return way != Way.ChatGpt || isLearnt;
        }

        /// <summary>Those that can be chosen, the usual one first.</summary>
        public static IList<Mind> Minds(Way way)
        {
            if (way == Way.Claude) return ClaudeTalk.Minds;
            if (way == Way.OpenAi) return OpenAiTalk.Minds;
            List<Mind> planned = new List<Mind>();
            foreach (string line in Settings.Shared.AssistantPlanModels.Split('\n'))
            {
                string[] parts = line.Split('\t');
                if (parts.Length == 2 && parts[0].Length > 0) planned.Add(new Mind(parts[0], parts[1]));
            }
            // Until it is known what the plan includes: the one that all of them have.
            if (planned.Count == 0) planned.Add(new Mind(OpenAiTalk.Minds[0].Id, OpenAiTalk.Minds[0].Name));
            return planned;
        }

        static string ChosenMind(Way way)
        {
            Settings s = Settings.Shared;
            return way == Way.Claude ? s.AssistantClaude : way == Way.OpenAi ? s.AssistantOpenAi : s.AssistantPlan;
        }

        public static Mind MindOf(Way way)
        {
            IList<Mind> all = Minds(way);
            string chosen = ChosenMind(way);
            return all.FirstOrDefault(m => m.Id == chosen) ?? (way == Way.ChatGpt ? all.FirstOrDefault(m => m.Id == OpenAiTalk.Minds[0].Id) : null) ?? all[0];
        }

        public static void Choose(Way way, Mind mind)
        {
            Settings s = Settings.Shared;
            if (way == Way.Claude) s.AssistantClaude = mind.Id;
            else if (way == Way.OpenAi) s.AssistantOpenAi = mind.Id;
            else s.AssistantPlan = mind.Id;
            s.Save();
            Tell();
        }

        // ------------------------------------------------------------------ Talking

        /// <summary>A new conversation; null: nobody is connected.</summary>
        public static Talk Begin(Way way, string rules, List<object> tools)
        {
            if (way == Way.ChatGpt) return ChatGpt.IsConnected ? new OpenAiTalk(ChatGpt.Pass, MindOf(way), rules, tools) : null;
            string key = KeyOf(way);
            if (key == null) return null;
            return way == Way.Claude ? (Talk)new ClaudeTalk(key, MindOf(way), rules, tools) : new OpenAiTalk((isRefused, cancel) => key, MindOf(way), rules, tools);
        }
    }

    /// <summary>What has gone wrong, for the user: a sentence, and where something can be done about it.</summary>
    sealed class Trouble
    {
        public string Words = "";
        /// <summary>A page that helps, and what the button to it says; null: there is none.</summary>
        public string Page, Button;

        public static Trouble Of(Exception e, Way way)
        {
            RefusedException refusal = e as RefusedException;
            if (e is SignedOutException) return new Trouble { Words = Text.Get("ChatGPT bağlantısının süresi dolmuş. Yeniden bağlan.") };
            if (refusal != null) return Of(refusal, way);
            if (e is NoAnswerException) return new Trouble { Words = Text.Format("%@ yanıt vermedi. İnternet bağlantına bakıp yeniden dene.", Accounts.CompanyOf(way)) };
            return new Trouble { Words = UserException.Describe(e, Text.Get("Beklenmedik bir sorun oluştu")) };
        }

        static Trouble Of(RefusedException e, Way way)
        {
            string company = Accounts.CompanyOf(way);
            // First of all: some of these also call themselves "no money left", but money does not help.
            if (e.Code == "enforced_spend_limit_reached")
                return new Trouble { Words = WithReason(Text.Get("Anthropic hesabın bu ayki harcama tavanına ulaştı. Bakiye yüklemek bunu açmaz."), e.Words), Page = Accounts.ClaudeLimits, Button = Text.Get("Sınırları Aç") };
            if (e.IsLimit || e.Is("spend_limit_exceeded"))
                return new Trouble { Words = WithReason(Text.Format("%@ hesabındaki harcama ya da kullanım sınırına ulaşıldı. Bakiye yüklemek bunu açmaz; sınırı yükseltmen ya da yenilenmesini beklemen gerekir.", company), e.Words),
                    Page = way == Way.Claude ? Accounts.ClaudeOwnLimits : e.Code == "api_key_spend_limit_exceeded" ? Accounts.OpenAiKeys : Accounts.OpenAiLimits, Button = Text.Get("Sınırları Aç") };
            switch (e.Code)
            {
                case "subscription_sharing_user_not_eligible":
                    return new Trouble { Words = Text.Get("OpenAI, bu ChatGPT hesabının planını başka uygulamalarda kullanmasına izin vermiyor. Kendi anahtarınla ya da Claude ile devam edebilirsin.") };
                case "subscription_sharing_usage_limit_exceeded":
                    return new Trouble { Words = Text.Get("ChatGPT planının kullanım sınırına ulaşıldı."), Page = ChatGpt.Usage, Button = Text.Get("Kullanımı Yönet") };
                case "model_not_found":
                    return new Trouble { Words = Text.Get("Hesabın bu modeli kullanamıyor. Başka bir model seç.") };
                case "context_length_exceeded":
                    return TooLong();
            }
            bool isOutOfMoney = e.Status == 402 || e.Is("billing_error") || e.Is("credit_balance_exhausted") || e.Is("insufficient_quota") || e.Is("billing_not_active");
            if (isOutOfMoney)
                return new Trouble { Words = Text.Format("%@ hesabında bu iş için bakiye yok. ChatGPT ya da Claude aboneliği bu bakiyeyi kendiliğinden doldurmaz.", company),
                    Page = way == Way.Claude ? Accounts.ClaudeMoney : Accounts.OpenAiMoney, Button = Text.Get("Bakiye Sayfasını Aç") };
            if (way == Way.ChatGpt && (e.Status == 401 || e.Status == 403))
                return new Trouble { Words = WithReason(Text.Get("OpenAI, ChatGPT planının burada kullanılmasını kabul etmedi."), e.Words) };
            if (e.Status == 401 || e.Is("authentication_error") || e.Is("invalid_api_key"))
                return new Trouble { Words = Text.Format("%@ bu anahtarı tanımadı. Eksik kopyalanmış, silinmiş ya da süresi dolmuş olabilir.", company),
                    Page = way == Way.Claude ? Accounts.ClaudeKeys : Accounts.OpenAiKeys, Button = Text.Get("Anahtar Sayfasını Aç") };
            if (e.Status == 403) return new Trouble { Words = WithReason(Text.Format("%@ hesabın ya da anahtarın buna izin vermiyor.", company), e.Words) };
            if (e.Status == 404) return new Trouble { Words = Text.Get("Hesabın bu modeli kullanamıyor. Başka bir model seç.") };
            if (e.Status == 413 || e.Is("request_too_large")) return TooLong();
            if (e.Status == 429 || e.Is("rate_limit_error") || e.Is("rate_limit_exceeded") || e.Is("slow_down"))
                return new Trouble { Words = Text.Format("%@ hesabının dakikalık sınırına takıldı. Birkaç dakika sonra yeniden dene.", company) };
            if (e.Status >= 500 || e.Status == 0) return new Trouble { Words = Text.Format("%@ şu an çok yoğun ya da çalışmıyor. Biraz sonra yeniden dene.", company) };
            return new Trouble { Words = WithReason(Text.Format("%@ isteği kabul etmedi.", company), e.Words) };
        }

        static Trouble TooLong()
        {
            return new Trouble { Words = Text.Get("Bu kayıt tek seferde gönderilemeyecek kadar uzun. İstediğin bölümün saatini yazarak yeniden dene.") };
        }

        /// <summary>Their own words help most, whatever language they are in.</summary>
        static string WithReason(string sentence, string reason)
        {
            reason = System.Text.RegularExpressions.Regex.Replace(reason ?? "", @"\s+", " ").Trim();
            if (reason.Length == 0) return sentence;
            return sentence + " (" + (reason.Length > 260 ? reason.Substring(0, 260) + "…" : reason) + ")";
        }
    }
}
