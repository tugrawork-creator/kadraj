using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Assistant;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Interop;
using Kadraj.Library;
using Kadraj.Models;

namespace Kadraj.App
{
    /// <summary>
    /// --ui-assistant: somebody else edits. OpenAI, the sign-in and Anthropic are a small server on this computer (FakeMinds):
    /// nothing leaves it, nothing costs anything, and no key is a real one.
    /// </summary>
    static partial class UiTest
    {
        static FakeMinds minds;

        public static int AssistantFlow(string output)
        {
            Start(output);
            if (File.Exists(Settings.FileName)) File.Delete(Settings.FileName);
            Kadraj.Assistant.Talk.Hurry = true;
            List<string> questions = new List<string>();
            int answer = 0;
            Dialog.Robot = delegate(string title, string[] buttons)
            {
                questions.Add(title);
                return answer;
            };
            using (minds = new FakeMinds())
            using (FakeSpeech speech = new FakeSpeech("tr", "en"))
            {
                foreach (string name in new[] { "KADRAJ_CLAUDE_URL", "KADRAJ_OPENAI_URL", "KADRAJ_CHATGPT_URL" }) Environment.SetEnvironmentVariable(name, minds.Address);
                TalkingTo(true);
                TalkingTo(false);
                SigningIn();
                KeepingIt();
                Covering();
                KadrajApp.OpenEditor(DirectedSample());
                EditorWindow w = Open<EditorWindow>();
                Check(WaitFor(() => !w.Player.IsLoading, 20000) && w.Player.LoadError == null, "düzenleyici açıldı " + w.Player.LoadError);
                w.Inspector.Tab = InspectorTab.Assistant;
                Wait(300);
                Connecting(w);
                Wishing(w);
                Clipping(w);
                GoingWrong(w);
                OwnKeys(w, a => answer = a, questions);
                ByItself(w, speech);
                Closing(w, a => answer = a, questions);
            }
            return Finish();
        }

        static FakeMinds.Turn Says(string words, params string[] tools)
        {
            return new FakeMinds.Turn { Words = words, Tools = tools };
        }

        static FakeMinds.Turn Refuses(int status, string code)
        {
            return new FakeMinds.Turn { Status = status, Code = code };
        }

        static Exception ProblemOf(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        // ------------------------------------------------------------------ Without a window

        static void TalkingTo(bool isClaude)
        {
            Way way = isClaude ? Way.Claude : Way.OpenAi;
            string key = isClaude ? FakeMinds.ClaudeKey : FakeMinds.OpenAiKey;
            Console.WriteLine("Konuşma: " + Accounts.NameOf(way));
            CancellationToken never = CancellationToken.None;
            Func<Talk> begin = delegate
            {
                minds.Forget();
                return isClaude ? (Talk)new ClaudeTalk(key, ClaudeTalk.Minds[0], "Rules", Workbench.Tools()) : new OpenAiTalk((again, cancel) => key, OpenAiTalk.Minds[0], "Rules", Workbench.Tools());
            };
            minds.Plan();
            Check(ProblemOf(() => Accounts.Try(way, key, never)) == null, "doğru anahtar tanınıyor");
            RefusedException refusal = ProblemOf(() => Accounts.Try(way, key + "x", never)) as RefusedException;
            Check(refusal != null && refusal.Status == 401 && Trouble.Of(refusal, way).Page == (isClaude ? Accounts.ClaudeKeys : Accounts.OpenAiKeys), "yanlış anahtar: " + (refusal == null ? "?" : Trouble.Of(refusal, way).Words));

            // Two tools in one answer, one of them with nonsense; then busy, broken off, and well again.
            minds.Plan(Says("Bakıyorum.", "look", "{\"times\":[1,2]}", "edit_recording", "{\"keep\":\"}{\"}"), Refuses(isClaude ? 529 : 503, isClaude ? "overloaded_error" : "server_is_overloaded"),
                Refuses(429, isClaude ? "rate_limit_error" : "rate_limit_exceeded"), new FakeMinds.Turn { Words = "Yarım kalan", IsBroken = true }, Says("Hazır: ilk bölüm kesildi."));
            Talk talk = begin();
            List<string> written = new List<string>();
            talk.Say("Kısalt");
            Reply reply = talk.Ask(written.Add, never);
            Check(reply.End == ReplyEnd.Calls && reply.Calls.Count == 2 && reply.Calls[0].Name == "look" && reply.Calls[0].Fields != null && reply.Words == "Bakıyorum." && written.Count > 1, "iki araç istedi, yazarken görünüyor");
            talk.Give(reply.Calls.ConvertAll(c => new Outcome { Id = c.Id, Words = "Tamam", HasFailed = c.Name != "look" }));
            written.Clear();
            reply = talk.Ask(written.Add, never);
            Check(reply.End == ReplyEnd.Done && reply.Words == "Hazır: ilk bölüm kesildi." && minds.Left == 0, "yoğunluk, sınır ve kopan bağlantıdan sonra yanıt tam geldi: " + reply.Words);
            Check(minds.Complaints.Length == 0 && !talk.IsBroken, "sunucunun bir itirazı yok " + minds.Complaints);
            double wanted = isClaude ? 5000 * 4e-6 + 15000 * 0.2e-6 + 1000 * 20e-6 : 5000 * 2e-6 + 15000 * 0.1e-6 + 1000 * 10e-6;
            Check(talk.Cost >= 2 * wanted - 1e-9 && talk.Cost < 3 * wanted + 1e-9, "tutar " + talk.Cost.ToString("0.0000") + " $, bir soru " + wanted.ToString("0.0000") + " $");
            string body = minds.Questions[0].Body;
            Check(body.Contains("\"make_clip\"") && !body.Contains("\"new_version\"") && !body.Contains("\"export_video\"") && !body.Contains("list_recordings"), "araçlar bu kayda göre");

            // What does not get better by waiting is asked once.
            foreach (FakeMinds.Turn no in new[] { isClaude ? Refuses(402, "billing_error") : Refuses(429, "credit_balance_exhausted"), Refuses(404, isClaude ? "not_found_error" : "model_not_found"), Refuses(413, "request_too_large") })
            {
                minds.Plan(no, Says("olmaz"));
                talk = begin();
                talk.Say("Kısalt");
                Exception e = ProblemOf(() => talk.Ask(null, never));
                Trouble t = Trouble.Of(e, way);
                Check(e is RefusedException && minds.Left == 1 && talk.IsBroken && t.Words.Length > 0 && (no.Status == 404 || no.Status == 413 || t.Page != null), no.Code + ": " + t.Words);
            }
            // A limit that somebody has set: neither money nor patience helps.
            FakeMinds.Turn[] limits = isClaude ? new[] { new FakeMinds.Turn { Status = 429, Code = "rate_limit_error", Detail = "enforced_spend_limit_reached" },
                    new FakeMinds.Turn { Status = 400, Code = "invalid_request_error", Words = "You have reached your specified workspace API usage limits. (Made up)" } }
                : new[] { "organization_spend_limit_exceeded", "project_spend_limit_exceeded", "api_key_spend_limit_exceeded", "organization_usage_limit_exceeded" }
                    .Select(code => new FakeMinds.Turn { Status = 429, Code = code, Type = "insufficient_quota" }).ToArray();
            foreach (FakeMinds.Turn no in limits)
            {
                minds.Plan(no, Says("olmaz"));
                talk = begin();
                talk.Say("Kısalt");
                Trouble t = Trouble.Of(ProblemOf(() => talk.Ask(null, never)), way);
                Check(minds.Left == 1 && t.Page == (isClaude ? no.Status == 400 ? Accounts.ClaudeOwnLimits : Accounts.ClaudeLimits : no.Code.StartsWith("api_key") ? Accounts.OpenAiKeys : Accounts.OpenAiLimits) && t.Words.Contains("Made up"), (no.Detail ?? no.Code) + ": " + t.Words);
            }
            minds.Plan(new FakeMinds.Turn { Status = 503, Code = isClaude ? "overloaded_error" : "server_is_overloaded", Heads = "x-should-retry: false\r\n" }, Says("olmaz"));
            talk = begin();
            talk.Say("Kısalt");
            Check(ProblemOf(() => talk.Ask(null, never)) is RefusedException && minds.Left == 1, "“yeniden sorma” diyene yeniden sorulmuyor");
            double? date = Question.Pause(null, DateTimeOffset.UtcNow.AddSeconds(30).ToString("r"));
            Check(Question.Pause("1500", "9") == 1.5 && Question.Pause(null, "7") == 7 && Question.Pause("?", null) == null && Question.Pause(null, "-3") == null && date > 27 && date < 31, "ne kadar bekleneceği her biçimde anlaşılıyor");
            if (isClaude) Succeeding(begin);
            minds.Plan(Refuses(500, "server_error"), Refuses(500, "server_error"), Refuses(500, "server_error"), Refuses(500, "server_error"), Says("olmaz"));
            talk = begin();
            talk.Say("Kısalt");
            Check(ProblemOf(() => talk.Ask(null, never)) is RefusedException && minds.Left == 1, "dört denemeden sonra bırakıyor");
            foreach (bool isRefused in new[] { true, false })
            {
                minds.Plan(new FakeMinds.Turn { Words = "Yok", IsRefused = isRefused, IsCut = !isRefused });
                talk = begin();
                talk.Say("Kısalt");
                reply = talk.Ask(null, never);
                Check(reply.End == (isRefused ? ReplyEnd.Refused : ReplyEnd.Cut) && talk.IsBroken, isRefused ? "yapmak istemedi" : "yarıda kesildi");
            }
            // Given up while it is writing
            using (CancellationTokenSource stop = new CancellationTokenSource())
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                minds.Plan(new FakeMinds.Turn { Words = "Uzun uzun anlatıyor", Until = until });
                talk = begin();
                talk.Say("Kısalt");
                Exception e = ProblemOf(() => talk.Ask(delegate { stop.Cancel(); }, stop.Token));
                Check(e is OperationCanceledException && talk.IsBroken, "vazgeçince hemen duruyor " + (e == null ? "?" : e.GetType().Name));
                until.Set();
            }
        }

        /// <summary>Another model goes on where the first one was stopped: only what that one wants counts, and each is paid at its own price.</summary>
        static void Succeeding(Func<Talk> begin)
        {
            CancellationToken never = CancellationToken.None;
            const double First = 5000 * 4e-6 + 15000 * 0.2e-6, Second = 6000 * 5e-6 + 15000 * 6.25e-6 + 1000 * 25e-6;
            minds.Plan(new FakeMinds.Turn { Stopped = "cyber", Void = new[] { "edit_recording", "{\"keep\":[{\"from\":1,\"to\":2}]}" }, Words = "Devralıyorum.", Tools = new[] { "look", "{\"times\":[3]}" } }, Says("Bitti."), Says("Yine bitti."));
            Talk talk = begin();
            talk.Say("Kısalt");
            Reply reply = talk.Ask(null, never);
            Check(reply.End == ReplyEnd.Calls && reply.Calls.Count == 1 && reply.Calls[0].Name == "look", "yarıda bırakılanın istediği araç kullanılmıyor");
            Check(Math.Abs(talk.Cost - (First + 300 * 20e-6 + Second)) < 1e-9, "ikisi de kendi fiyatıyla sayılıyor: " + talk.Cost.ToString("0.0000") + " $");
            talk.Give(reply.Calls.ConvertAll(c => new Outcome { Id = c.Id, Words = "Tamam" }));
            Check(talk.Ask(null, never).End == ReplyEnd.Done && minds.Complaints.Length == 0, "sohbet sürüyor " + minds.Complaints);
            foreach (string reason in new[] { "cyber", "bio" })
            {
                minds.Plan(new FakeMinds.Turn { Stopped = reason, Words = "Tamam." });
                talk = begin();
                talk.Say("Kısalt");
                talk.Ask(null, never);
                Check(Math.Abs(talk.Cost - (reason == "bio" ? First + Second : Second)) < 1e-9, "ilk sözden önce durdurulan (" + reason + "): " + talk.Cost.ToString("0.0000") + " $");
            }
            // An answer without a single letter must not stand in the way of the next question.
            minds.Plan(new FakeMinds.Turn { IsBlank = true, Words = "" }, new FakeMinds.Turn { IsBlank = true, Words = "Şimdi oldu." }, Says("Tamam."));
            talk = begin();
            foreach (string wish in new[] { "Bir", "İki", "Üç" })
            {
                talk.Say(wish);
                reply = talk.Ask(null, never);
            }
            Check(reply.Words == "Tamam." && minds.Complaints.Length == 0, "boş yanıttan sonra da konuşuluyor " + minds.Complaints);
        }

        static void SigningIn()
        {
            Console.WriteLine("ChatGPT ile giriş");
            CancellationToken never = CancellationToken.None;
            Func<Func<string, int>, Exception> signIn = browser => ProblemOf(() => ChatGpt.SignIn(page => Task.Run(() => browser(page)), never));
            minds.Plan();
            Check(!ChatGpt.IsConnected && ProblemOf(() => ChatGpt.Pass(false, never)) is SignedOutException, "başta kimse yok");
            Check(signIn(page => minds.Agree(page, false)) is OperationCanceledException && !ChatGpt.IsConnected, "izin vermeyen bağlanmıyor");
            int stranger = 0;
            Exception e = signIn(delegate(string page)
            {
                stranger = minds.Agree(page, true, "somebody-else");
                return minds.Agree(page);
            });
            Check(e == null && stranger == 404 && ChatGpt.IsConnected && ChatGpt.Account == "o•••@example.com", "başkasının yanıtı sayılmıyor, doğrusu bağlıyor: " + ChatGpt.Account + " " + e);
            string first = ChatGpt.Pass(false, never);
            Check(first == ChatGpt.Pass(false, never) && ChatGpt.Pass(true, never) != first && minds.Complaints.Length == 0, "geçiş saklanıyor, kabul edilmeyince yenisi alınıyor " + minds.Complaints);

            minds.Account = "user-example-2";
            Check(signIn(page => minds.Agree(page)) is UserException, "başka bir hesapla sessizce değişmiyor");
            minds.Account = "user-example-1";
            minds.Nonce = "wrong";
            Check(signIn(page => minds.Agree(page)) is UserException, "bu soruya verilmemiş kimlik kabul edilmiyor");
            minds.Nonce = "";
            minds.Audience = "app_someone_else";
            Check(signIn(page => minds.Agree(page)) is UserException, "başka bir uygulamaya verilmiş kimlik kabul edilmiyor");
            minds.Audience = FakeMinds.Client;
            string scope = minds.Scope;
            minds.Scope = "openid profile email offline_access";
            Check(ChatGpt.IsConnected, "olmayan girişler eskisini bozmadı");
            ChatGpt.SignOut();
            // The three that came to nothing, and this one
            Check(WaitFor(() => minds.Revoked.Count == 4, 5000), "olmayan girişler de OpenAI'da kapatılıyor");
            minds.Revoked.Clear();
            Check(!minds.SignedInWith.ContainsKey("prompt") && signIn(page => minds.Agree(page)) is UserException && !ChatGpt.IsConnected && ChatGpt.KnowsAccount, "plan izni yoksa bağlı sayılmıyor");
            Check(WaitFor(() => minds.Revoked.Count == 1, 5000), "kullanılmayan giriş kapatılıyor");
            minds.Scope = scope;
            Check(signIn(page => minds.Agree(page)) == null && ChatGpt.IsConnected && minds.SignedInWith["prompt"] == "consent" && minds.SignedInWith["client_id"] == FakeMinds.Client, "yeniden girince izin yeniden soruluyor, bağlı");
            string host = minds.SignedInWith["ext_agent_host_id"];
            minds.IsSignedOut = true;
            Check(ProblemOf(() => ChatGpt.Pass(true, never)) is SignedOutException && !ChatGpt.IsConnected, "girişi biten yeniden girmek zorunda");
            minds.IsSignedOut = false;

            // Another account: not by mistake, but whoever wants it gets it.
            minds.Account = "user-example-2";
            Check(signIn(page => minds.Agree(page)) is UserException && !ChatGpt.IsConnected, "girişi bitince de başka hesap sessizce geçmiyor");
            Check(ProblemOf(() => ChatGpt.SignIn(page => Task.Run(() => minds.Agree(page)), never, true)) == null && ChatGpt.IsConnected && minds.SignedInWith["client_id"] == "dynamic_agent_client"
                && minds.SignedInWith["ext_agent_host_id"] == host && !minds.SignedInWith.ContainsKey("prompt"), "isteyince başka hesapla giriliyor");
            minds.Revoked.Clear();
            Check(ChatGpt.SignOut() && !ChatGpt.IsConnected && ChatGpt.Account.Length == 0 && WaitFor(() => minds.Revoked.Count == 1, 5000), "çıkınca OpenAI'a da söyleniyor");
            Check(signIn(page => minds.Agree(page)) == null && minds.SignedInWith["client_id"] == FakeMinds.Client && !minds.SignedInWith.ContainsKey("login_hint"), "çıktıktan sonra aynı hesap yeniden tanıtılmıyor");
            bool isUnsure = false;
            minds.RevokeStatus = 500;
            minds.Revoked.Clear();
            ChatGpt.SignOut(delegate { isUnsure = true; });
            Check(!ChatGpt.IsConnected && WaitFor(() => isUnsure, 5000) && minds.Revoked.Count == 3, "OpenAI doğrulamazsa üç kez deneyip söylüyor");
            minds.RevokeStatus = 200;

            // Given up at the last moment, and two at the same time
            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                minds.Revoked.Clear();
                minds.Between = stop.Cancel;
                e = ProblemOf(() => ChatGpt.SignIn(page => Task.Run(() => minds.Agree(page)), stop.Token));
                minds.Between = null;
                Check(e is OperationCanceledException && !ChatGpt.IsConnected && WaitFor(() => minds.Revoked.Count == 1, 5000), "son anda vazgeçen bağlı kalmıyor, girişi de kapatılıyor");
            }
            using (CancellationTokenSource stop = new CancellationTokenSource())
            using (ManualResetEvent isOpen = new ManualResetEvent(false))
            {
                Task<Exception> waiting = Task.Run(() => ProblemOf(() => ChatGpt.SignIn(page => isOpen.Set(), stop.Token)));
                isOpen.WaitOne(5000);
                Check(signIn(page => minds.Agree(page)) is UserException, "aynı anda tek giriş");
                stop.Cancel();
                Check(waiting.Wait(5000) && waiting.Result is OperationCanceledException, "ilki vazgeçilince bitiyor");
            }
            minds.Account = "user-example-1";
            Check(ProblemOf(() => ChatGpt.SignIn(page => Task.Run(() => minds.Agree(page)), never, true)) == null, "ilk hesaba dönülüyor");
            ChatGpt.SignOut();
            Check(minds.Complaints.Length == 0, "sunucunun bir itirazı yok " + minds.Complaints);
        }

        /// <summary>The file with the sign-in, beside the settings of this test: two Kadraj share it, and it is not always writable.</summary>
        static void KeepingIt()
        {
            Console.WriteLine("ChatGPT girişinin dosyası");
            CancellationToken never = CancellationToken.None;
            string file = ChatGpt.FileName;
            Check(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KADRAJ_SETTINGS")) && !File.Exists(file), "yalnızca bu denemenin klasöründe");
            ChatGpt.IsKept = true;
            try
            {
                minds.Plan();
                Check(ProblemOf(() => ChatGpt.SignIn(page => Task.Run(() => minds.Agree(page)), never, true)) == null && File.Exists(file), "giriş dosyada");
                byte[] kept = File.ReadAllBytes(file);
                Check(!Encoding.UTF8.GetString(kept).Contains("refresh-"), "okunur halde değil");

                // Another Kadraj was faster: its word is the one that counts.
                Dictionary<string, object> all = (Dictionary<string, object>)Json.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(kept, null, DataProtectionScope.CurrentUser)));
                Dictionary<string, object> given = Question.Post(new Uri(minds.Address + "/api/accounts/oauth/token"),
                    new Dictionary<string, string> { { "grant_type", "refresh_token" }, { "client_id", FakeMinds.Client }, { "refresh_token", Question.Word(all, "refresh") } }, never);
                all["refresh"] = Question.Word(given, "refresh_token");
                File.WriteAllBytes(file, ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Write(all, false)), null, DataProtectionScope.CurrentUser));
                Check(ProblemOf(() => ChatGpt.Pass(true, never)) == null && ChatGpt.IsConnected, "öteki Kadraj'ın yenilediği giriş kullanılıyor");

                // The file cannot be written once. It is older then than what is known here.
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                    Check(ProblemOf(() => ChatGpt.Pass(true, never)) is UserException && ChatGpt.IsConnected, "yazılamayınca söylüyor");
                Check(ProblemOf(() => ChatGpt.Pass(false, never)) == null && ProblemOf(() => ChatGpt.Pass(true, never)) == null && ChatGpt.IsConnected, "eski dosya yenisinin yerine geçmiyor");
                kept = File.ReadAllBytes(file);
                Check(ProblemOf(() => ChatGpt.Pass(true, never)) == null && !kept.SequenceEqual(File.ReadAllBytes(file)), "sonra yeniden yazılıyor");
                Check(ChatGpt.SignOut() && !Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser)).Contains("ornek@"), "çıkınca adres dosyada kalmıyor");
                ChatGpt.Forget();
                Check(!File.Exists(file) && !File.Exists(file + ".new") && !ChatGpt.KnowsAccount, "kaldırınca dosya da gidiyor");
            }
            finally
            {
                ChatGpt.IsKept = false;
            }
        }

        /// <summary>What becomes of a place that is covered in the open video, in an edit that was begun before</summary>
        static void Covering()
        {
            Console.WriteLine("Kapatılan yerler");
            Func<double, Mask> mask = width => new Mask { Start = 1, End = 2, Width = width, Height = 0.1 };
            Mask first = mask(0.1), second = mask(0.2), third = mask(0.3), larger = Json.Copy(first);
            larger.Width = 0.6;
            Func<List<Mask>, List<Mask>, List<Mask>, string> covered = delegate(List<Mask> inEdit, List<Mask> now, List<Mask> known)
            {
                Project p = new Project { Masks = Json.Copy(inEdit) };
                Session.KeepCovered(p, now, known);
                return string.Join(" ", p.Masks.Select(m => Math.Round(m.Width * 10)));
            };
            Func<Mask[], List<Mask>> list = all => new List<Mask>(all);
            Check(covered(list(new[] { first }), list(new[] { first, second }), list(new[] { first })) == "1 2", "sonradan kapatılan ekleniyor");
            Check(covered(list(new[] { third }), list(new[] { first }), list(new[] { first })) == "3", "yapay zekânın bilerek kaldırdığı geri gelmiyor");
            Check(covered(list(new[] { third }), list(new[] { larger }), list(new[] { first })) == "3 6", "ama kullanıcı onu sonradan büyüttüyse geliyor");
            Check(covered(list(new[] { first }), list(new[] { larger }), list(new[] { first })) == "6", "büyütülen, büyük haliyle");
            Check(covered(list(new[] { first }), list(new Mask[0]), list(new[] { first })) == "1", "açık videoda silinen burada duruyor");
        }

        // ------------------------------------------------------------------ In the editor

        static AssistantSheet SheetOf(EditorWindow w)
        {
            return w.Inspector.Assistant.Sheet;
        }

        static void ShootAssistant(EditorWindow w, string name)
        {
            Wait(120);
            ShootPart((FrameworkElement)SheetOf(w).Content, "assistant-" + name);
            ShootPart(w.Inspector.Assistant, "assistant-" + name + "-panel");
        }

        static bool Tells(EditorWindow w, string beginning)
        {
            return All<TextBlock>(w.Inspector.Assistant).Any(t => t.IsVisible && t.Text.StartsWith(beginning, StringComparison.Ordinal));
        }

        static TextBox WishOf(EditorWindow w)
        {
            return All<TextBox>(w.Inspector.Assistant).Single(t => t.IsVisible);
        }

        static void Wish(EditorWindow w, string words)
        {
            WishOf(w).Text = words;
            Press(Button(w.Inspector, "Yaptır"));
        }

        static bool IsDone(EditorWindow w)
        {
            bool isOver = WaitFor(() => !Has(w.Inspector.Assistant, "Vazgeç"), 60000);
            Wait(120);
            return isOver;
        }

        static void Connecting(EditorWindow w)
        {
            Console.WriteLine("Panel: bağlanmak");
            AssistantPage page = w.Inspector.Assistant;
            Check(Has(page, "Bana Hazır Klip Yap") && Has(page, "Altyazı Ekle") && Has(page, "Boş Yerleri Kes") && Has(page, "Hesap Bağla") && !Has(page, "ChatGPT ile Devam Et") && !Has(page, "Yaptır"),
                "hesap yokken Kadraj'ın kendi yaptıkları önde");
            Shoot(w, "assistant-window");
            ShootAssistant(w, "start");
            Press(Button(page, "Hesap Bağla"));
            Wait(100);
            Check(Has(page, "ChatGPT ile Devam Et") && Has(page, "Claude Anahtarı Kullan") && Has(page, "Geri Dön") && minds.All.Count(a => a.Path == "/v1/models") == 0, "bağlanma yolları görünüyor, hiçbir şey sorulmuyor");
            ShootAssistant(w, "ways");
            minds.Plan();
            Outside.Opened.Clear();
            minds.IsEligible = false;
            Press(Button(page, "ChatGPT ile Devam Et"));
            Check(WaitFor(() => Outside.Opened.Count == 1, 5000) && Has(page, "Vazgeç"), "tarayıcı açıldı, bekliyor");
            ShootAssistant(w, "signing-in");
            string opened = Outside.Opened[0];
            Task.Run(() => minds.Agree(opened));
            Check(WaitFor(() => Tells(w, Text.Get("OpenAI, bu ChatGPT hesabının planını başka uygulamalarda kullanmasına izin vermiyor. Kendi anahtarınla ya da Claude ile devam edebilirsin.")), 10000) && !ChatGpt.IsConnected && !Has(page, "Yaptır"),
                "izin verilmeyen hesap: nedenini söylüyor");
            ShootAssistant(w, "not-eligible");
            minds.IsEligible = true;
            Press(Button(page, "ChatGPT ile Devam Et"));
            Check(WaitFor(() => Outside.Opened.Count == 2, 5000), "yeniden deneniyor");
            opened = Outside.Opened[1];
            Task.Run(() => minds.Agree(opened));
            Check(WaitFor(() => Has(page, "Yaptır"), 10000) && Has(page, "Tamam") && Tells(w, Text.Get("ChatGPT planın kullanılıyor")) && Has(page, "Kullanımı Yönet"), "bağlandı, neyin kullanıldığı yazıyor");
            ShootAssistant(w, "connected");
            Shoot(w, "assistant-window-connected");
            Press(Button(page, "Tamam"));
            Check(!Has(page, "Tamam") && minds.Complaints.Length == 0, "bir kere söyleniyor " + minds.Complaints);
            RingsAreWhole(w, page, "yapay zekâ sayfası");
        }

        static void Wishing(EditorWindow w)
        {
            Console.WriteLine("Panel: kurgulatmak");
            EditorModel m = w.Model;
            AssistantPage page = w.Inspector.Assistant;
            Project before = Json.Copy(m.Project);
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                minds.Forget();
                minds.Plan(Says("", "look", "{\"times\":[2,14,30]}"), Says("", "edit_recording", "{\"keep\":[{\"from\":3,\"to\":2}]}"),
                    Says("", "edit_recording", "{\"recording\":\"last\",\"name\":\"Başka ad\",\"keep\":[{\"from\":10,\"to\":20},{\"from\":25,\"to\":42}],\"zooms\":[{\"from\":26,\"to\":28,\"scale\":1.6,\"x\":0.4,\"y\":0.5}]}"),
                    Says("", "look", "{\"view\":\"video\",\"times\":[12,27]}"),
                    new FakeMinds.Turn { Words = "Başındaki ve sonundaki boşluğu attım, bağırdığın yere yakınlaştım. 25. saniyeye bir bak.", Until = until });
                Press(Button(page, "Baştan Sona Düzenle"));
                Check(Has(page, "Vazgeç") && !Has(page, "Dikey Yap") && Tells(w, "“" + Text.Get("Baştan Sona Düzenle")), "çalışıyor, ne istendiği yazıyor");
                Check(WaitFor(() => Tells(w, "Başındaki ve sonundaki"), 60000), "yazdığı geldikçe görünüyor");
                Check(Json.Same(m.Project.Clips, before.Clips), "bitene kadar kurguya dokunmuyor");
                ShootAssistant(w, "running");
                until.Set();
            }
            Check(IsDone(w) && minds.Left == 0 && minds.Complaints.Length == 0, "bitti " + minds.Complaints);
            List<FakeMinds.Asked> asked = minds.Questions;
            Check(asked.Count == 5 && asked[0].Body.Contains("WHAT HAPPENS") && asked[0].Body.Contains("HOW IT IS EDITED NOW") && asked[0].Head("authorization").StartsWith("Bearer pass-"), "kaydın anlatımı ilk soruda, planın geçişiyle");
            Check(asked[1].Body.Contains("data:image/jpeg;base64,") && !asked[0].Body.Contains("data:image"), "resim yalnızca istenince gidiyor");
            Check(m.Project.Clips.Count == 2 && Math.Abs(m.Project.Clips[0].SourceStart - 10) < 0.7 && m.Project.Zooms.Count == 1 && m.Project.Name == before.Name && m.UndoTitle == Text.Format("Geri Al: %@", Text.Get("Yapay Zekâ Kurgusu")),
                "kurgu uygulandı, adı değişmedi: " + string.Join(", ", m.Project.Clips.Select(c => Say(c.SourceStart) + "-" + Say(c.SourceEnd))));
            Check(Has(page, "Geri Al") && !Tells(w, Text.Get("Bu iş yaklaşık %@ tuttu.").Split('%')[0]), "geri alınabiliyor, planda tutar yazmıyor");
            ShootAssistant(w, "done");
            Shoot(w, "assistant-window-done");
            Press(Button(page, "Geri Al"));
            Wait(80);
            Check(Session.IsSame(m.Project, before) && !Has(page, "Geri Al"), "tek adımda geri alındı");
            m.Redo();
            Wait(80);
            Check(m.Project.Clips.Count == 2, "yinelendi");

            // It remembers what was said, and hears that the user has changed something.
            m.Update("Sınama", p => p.Zooms.Clear(), false);
            minds.Plan(Says("", "edit_recording", "{\"shape\":\"9:16\",\"fill\":true}"), Says("Dikey oldu."));
            Wish(w, "Şimdi dikey yap");
            Check(WishOf(w).Text.Length == 0 && IsDone(w) && minds.Complaints.Length == 0, "aynı sohbet sürüyor " + minds.Complaints);
            string news = minds.Questions[0].Body;
            Check(news.Contains("The user has changed the edit since") && news.Contains("Şimdi dikey yap") && m.Project.Style.Aspect == AspectRatio.Portrait9x16 && m.Project.Clips.Count == 2 && m.Project.Zooms.Count == 0,
                "değişikliği duydu, kendi yaptığını bozmadı");
            m.Undo();

            // The user goes on editing meanwhile.
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                minds.Plan(Says("", "edit_recording", "{\"keep\":[{\"from\":12,\"to\":18}]}"), new FakeMinds.Turn { Words = "Kısalttım.", Until = until });
                Wish(w, "Daha da kısalt");
                WaitFor(() => Tells(w, "Kısalttım"), 30000);
                m.Update("Sınama", delegate(Project p)
                {
                    p.CameraStyle.Corner = ScreenCorner.TopLeft;
                    p.Masks.Add(new Mask { Start = 12, End = 14, X = 0.1, Y = 0.1, Width = 0.2, Height = 0.1 });
                }, false);
                Project mine = m.Project;
                until.Set();
                Check(IsDone(w) && m.Project == mine && Has(page, "Yine de Uygula") && !Has(page, "Geri Al"), "kullanıcı bu sırada düzenlediyse üstüne yazmıyor");
                ShootAssistant(w, "meanwhile");
                Press(Button(page, "Yine de Uygula"));
                Wait(80);
                Check(m.Project.Clips.Count == 1 && Has(page, "Geri Al") && !Has(page, "Yine de Uygula"), "isteyince uyguluyor");
                Check(m.Project.Masks.Count == 1 && Json.Same(m.Project.Masks, mine.Masks), "bu sırada kapatılan yer kapalı kalıyor");
                m.Undo();
                m.Undo();
            }

            // Only words
            minds.Plan(Says("1. Kaleyi son anda kurtardık\n2. Bu nasıl oldu?\n3. Kale savunması\n\nKaleyi üç kişi savunduk."));
            Project same = m.Project;
            Press(Button(page, "Başlık ve Açıklama Yaz"));
            Check(IsDone(w) && m.Project == same && Has(page, "Kopyala") && !Has(page, "Geri Al"), "yalnızca metin: kurgu değişmedi");
            Outside.Opened.Clear();
            Func<string, string[], int> usual = Dialog.Robot;
            Dialog.Robot = (title, buttons) => title == Text.Get("Bildirimin herkese açık olur") ? 0 : buttons.Length - 1;
            Press(Button(page, "Sonucu Bildir…"));
            Dialog.Robot = usual;
            string form = Outside.Opened.Count == 1 ? Uri.UnescapeDataString(Outside.Opened[0]) : "";
            Check(Tells(w, Text.Get("Yapay zekâ yanılabilir, paylaşmadan önce bak.")) && form.StartsWith("https://github.com/tugrawork-creator/kadraj/issues/new?title=") && form.Contains(Text.Get("Yapay Zekâ ile Düzenle")),
                "sonuç bildirilebiliyor");
            Ui.Copied = null;
            Press(Button(page, "Kopyala"));
            Check(Ui.Copied != null && Ui.Copied.StartsWith("1. Kaleyi"), "kopyalandı");
            ShootAssistant(w, "words");
        }

        static void Clipping(EditorWindow w)
        {
            Console.WriteLine("Panel: klipler");
            EditorModel m = w.Model;
            AssistantPage page = w.Inspector.Assistant;
            ProjectStore store = ProjectStore.Shared;
            int before = store.Projects.Count;
            HashSet<Guid> known = new HashSet<Guid>(store.Projects.Select(p => p.Id));
            Project same = m.Project;
            string clip = "{\"name\":\"Kale savunması\",\"why\":\"Son anda gelen kurtarış ve bağırış\",\"keep\":[{\"from\":24,\"to\":31}],\"shape\":\"9:16\",\"fill\":true}";
            minds.Plan(Says("", "make_clip", clip, "make_clip", "{\"name\":\"Giriş\",\"keep\":[{\"from\":10,\"to\":19}]}"), Says("", "make_clip", "{\"name\":\"\",\"why\":\"?\"}"),
                Says("", "make_clip", "{\"name\":\"Kapanış\",\"why\":\"Vedalaşma\",\"keep\":[{\"from\":33,\"to\":41}]}", "make_clip", "{\"name\":\"Girişteki plan\",\"why\":\"Ne yapacağını anlatıyor\",\"replaces\":2,\"keep\":[{\"from\":11,\"to\":18}]}"),
                Says("", "look", "{\"clip\":1,\"view\":\"video\",\"times\":[26]}"), Says("Üç klip önerdim, en iyisi kaledeki."));
            Press(Button(page, "Kısa Klipler Çıkar"));
            Check(IsDone(w) && minds.Left == 0 && minds.Complaints.Length == 0, "bitti " + minds.Complaints);
            Check(minds.Questions[2].Body.Contains("is missing") && minds.Questions[4].Body.Contains("Clip 1."), "yanlış isteneni düzeltmesi için söyledi, kendi klibine baktı");
            ToggleButton[] rows = All<ToggleButton>(page).Where(t => t.IsVisible).ToArray();
            Check(m.Project == same && store.Projects.Count == before && rows.Length == 3 && rows.All(r => r.IsChecked == true) && Has(page, "3 Klibi Yap") || Tells(w, Text.Format("%lld klip önerisi", 3)), "üç öneri, seçilmeden hiçbiri yapılmadı: " + rows.Length);
            ShootAssistant(w, "clips");
            Press(rows[2]);
            Wait(80);
            ButtonBase make = All<Button>(page).FirstOrDefault(b => b.IsVisible && TextOf(b) == Text.Format("%lld Klibi Yap", 2));
            Check(make != null, "seçilmeyen sayılmıyor");
            if (make == null) return;
            Press(make);
            // If Windows stands still for a moment, they are finished by now.
            Check(Kadraj.Highlights.HighlightClips.Making == 1 || store.Projects.Count == before + 2, "Kadraj bu sırada kapanmaz");
            Check(WaitFor(() => store.Projects.Count == before + 2 && Kadraj.Highlights.HighlightClips.Making == 0, 30000), "iki klip kütüphanede");
            Wait(200);
            Project made = store.Projects.Find(p => !known.Contains(p.Id) && p.Name.StartsWith("Kale savunması")), second = store.Projects.Find(p => !known.Contains(p.Id) && p.Name.StartsWith("Girişteki plan"));
            Check(made != null && second != null && made.Style.Aspect == AspectRatio.Portrait9x16 && Math.Abs(made.OutputDuration - 7) < 1 && File.Exists(Path.Combine(store.FolderOf(made), made.Screen.File)) && store.Projects.All(p => known.Contains(p.Id) || p.Name != "Kapanış"),
                "ikisi de kendi kurgusuyla: " + (made == null ? "?" : Say(made.OutputDuration)));
            Check(All<Button>(page).Count(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(Text.Get("Klibi Aç"))) == 2 && Has(page, "Klibi Yap") && m.Project == same, "yapılanlar açılabiliyor, kalan hâlâ yapılabiliyor");
            ShootAssistant(w, "clips-made");

            // The next wish is about one of them.
            minds.Plan(Says("", "look", "{\"clip\":2,\"view\":\"video\",\"times\":[12]}", "make_clip", "{\"name\":\"Kapanış, uzun\",\"why\":\"Vedalaşma\",\"replaces\":3,\"keep\":[{\"from\":31,\"to\":42}]}"), Says("Üçüncüyü uzattım."));
            Wish(w, "Üçüncü klibi uzat");
            Check(IsDone(w) && minds.Complaints.Length == 0 && !minds.Questions[1].Body.Contains("there is no clip"), "önceki önerileri biliyor " + minds.Complaints);
            Func<string, int> named = what => All<ButtonBase>(page).Count(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(Text.Get(what)));
            Check(named("Klibi Aç") == 2 && All<ToggleButton>(page).Count(t => t.IsVisible) == 1 && Tells(w, "Kapanış, uzun") && Tells(w, Text.Format("%lld klip önerisi", 3)), "öteki öneriler duruyor, düzeltilen değişti");
            ShootAssistant(w, "clips-again");
            store.Delete(second, true);
            Press(All<Button>(page).Where(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(Text.Get("Klibi Aç"))).ElementAt(1));
            Wait(80);
            Check(named("Klibi Aç") == 1 && All<ToggleButton>(page).Count(t => t.IsVisible) == 2 && Tells(w, Text.Get("Bu klip kütüphanende artık yok. İstersen yeniden yapabilirsin.")), "silinmiş klip açılmıyor, yeniden yapılabiliyor");
            minds.Plan(Refuses(429, "subscription_sharing_usage_limit_exceeded"));
            Wish(w, "Dördüncü bir klip");
            Check(IsDone(w) && named("Klibi Aç") == 1 && All<ToggleButton>(page).Count(t => t.IsVisible) == 2, "olmayan bir istek önerileri götürmüyor");
            // That conversation is over. The next one has to know what the user still sees.
            minds.Forget();
            minds.Plan(Says("", "look", "{\"clip\":3,\"view\":\"video\",\"times\":[33]}", "make_clip", "{\"name\":\"Kapanış, kısa\",\"why\":\"Vedalaşma\",\"replaces\":3,\"keep\":[{\"from\":34,\"to\":40}]}"), Says("Üçüncüyü kısalttım."), Says("Başlık: Kale savunması"));
            Wish(w, "Üçüncüyü kısalt");
            Check(IsDone(w) && minds.Questions[0].Body.Contains("WHAT HAPPENS") && minds.Questions[0].Body.Contains("Clip 2 \\\"Girişteki plan") && !minds.Questions[1].Body.Contains("there is no clip") && minds.Complaints.Length == 0,
                "yeni sohbet de önceki önerileri biliyor " + minds.Complaints);
            Check(named("Klibi Aç") == 1 && All<ToggleButton>(page).Count(t => t.IsVisible) == 2 && Tells(w, "Kapanış, kısa") && !Tells(w, "Kapanış, uzun") && Tells(w, Text.Format("%lld klip önerisi", 3)), "hiçbiri iki kez listede değil");
            Press(Button(page, "Başlık ve Açıklama Yaz"));
            Check(IsDone(w) && Has(page, "Kopyala") && Tells(w, Text.Format("%lld klip önerisi", 3)), "klip önerileri dururken de metin kopyalanabiliyor");
            ShootAssistant(w, "clips-words");

            // What the user covers now is covered in the clips from before as well: in the pictures for the model, and once they are made.
            Mask secret = new Mask { Start = 0, End = m.Project.Duration, X = 0, Y = 0, Width = 1, Height = 1, Kind = MaskKind.Cover };
            for (int round = 0; round < 2; round++)
            {
                if (round == 1) m.Update("Sınama", p => p.Masks.Add(Json.Copy(secret)), false);
                minds.Plan(Says("", "look", "{\"clip\":2,\"view\":\"screen\",\"times\":[14]}"), Says("Baktım."));
                Wish(w, "İkinci klibe bak");
                IsDone(w);
                double plain = PlainShare(minds.Questions[1].Body);
                Check(round == 0 ? plain < 0.5 : plain > 0.8, (round == 0 ? "klibin resminde ekran görünüyor: " : "sonradan kapatılan yer eski klibin resminde de kapalı: ") + (plain * 100).ToString("0") + " % tek renk");
            }
            // Covered while the wish is being fulfilled: the next picture knows it already.
            m.Undo();
            foreach (string which in new[] { "", "\"clip\":2," })
                using (ManualResetEvent until = new ManualResetEvent(false))
                {
                    minds.Plan(new FakeMinds.Turn { Words = "Şimdi bakacağım", Tools = new[] { "look", "{" + which + "\"view\":\"screen\",\"times\":[14]}" }, Until = until }, Says("Baktım."));
                    Wish(w, "Bir bak");
                    WaitFor(() => Tells(w, "Şimdi"), 30000);
                    m.Update("Sınama", p => p.Masks.Add(Json.Copy(secret)), false);
                    until.Set();
                    IsDone(w);
                    double plain = PlainShare(minds.Questions[1].Body);
                    Check(plain > 0.8 && minds.Complaints.Length == 0, "iş sürerken kapatılan yer " + (which.Length > 0 ? "klibin" : "videonun") + " resminde de kapalı: " + (plain * 100).ToString("0") + " % tek renk");
                    m.Undo();
                }
            // Covered while the pictures are being drawn: one of them is finished by then, or has just been begun.
            string many = "\"view\":\"screen\",\"times\":[5,7,9,11,13,14,15,17,19,21,23,25,27,29,31,33]}";
            bool wasLooking = false;
            double one = 0, other = 0, ahead = 0;
            for (int round = 0; round < 5; round++)
            {
                minds.Plan(Says("", "look", "{" + many, "look", "{\"clip\":2," + many), Says("Baktım."));
                Wish(w, "İyice bak");
                wasLooking = WaitFor(() => Tells(w, Text.Get("Görüntülere bakıyor…")), 30000);
                Wait(60);
                m.Update("Sınama", p => p.Masks.Add(Json.Copy(secret)), false);
                long coveredAt = RecordingClock.Now;
                IsDone(w);
                // Between so many small pictures there is more that is not covered. Two sheets with nothing but covers look the same.
                one = PlainShare(minds.Questions[1].Body, 1, "covered-1");
                other = PlainShare(minds.Questions[1].Body, 0, "covered-2");
                // Windows can stand still for seconds, this test with it. If the pictures were gone by then, this round says nothing.
                ahead = (minds.Questions[1].At - coveredAt) / (double)RecordingClock.Second;
                if (one > 0.3 || ahead > 0.2) break;
                Console.WriteLine("  (kapatıldığında resimler gitmişti, " + ahead.ToString("0.00") + " sn: bir daha)");
                m.Undo();
            }
            Check(wasLooking && minds.Complaints.Length == 0 && one > 0.3 && Math.Abs(one - other) < 0.02,
                "resimler çizilirken kapatılan yer hepsinde kapalı: " + (one * 100).ToString("0") + " ve " + (other * 100).ToString("0") + " % tek renk, gitmelerinden " + ahead.ToString("0.0") + " sn önce");
            Press(Button(page, Text.Format("%lld Klibi Yap", 2)));
            WaitFor(() => Kadraj.Highlights.HighlightClips.Making == 0 && named("Klibi Aç") == 3, 30000);
            foreach (string clipName in new[] { "Girişteki plan", "Kapanış, kısa" })
            {
                Project covered = store.Projects.Find(p => !known.Contains(p.Id) && p.Name.StartsWith(clipName));
                Check(covered != null && covered.Masks.Count == 1 && covered.Masks[0].Id == secret.Id, "yapılan klipte de kapalı: " + clipName);
            }
            m.Undo();
            Wait(80);
            Check(m.Project.Masks.Count == 0, "kapatılan yer geri açıldı");
        }

        /// <summary>How much of a picture in this question has one and the same colour (0 ... 1)</summary>
        /// <param name="back">0: the last one, 1: the one before that ...</param>
        static double PlainShare(string body, int back = 0, string name = null)
        {
            const string Before = "data:image/jpeg;base64,";
            int from = body.LastIndexOf(Before, StringComparison.Ordinal);
            while (back-- > 0 && from > 0) from = body.LastIndexOf(Before, from - 1, StringComparison.Ordinal);
            if (from < 0) return -1;
            from += Before.Length;
            byte[] data = Convert.FromBase64String(body.Substring(from, body.IndexOf('"', from) - from).Replace("\\/", "/"));
            if (name != null) File.WriteAllBytes(Path.Combine(folder, "assistant-" + name + ".jpg"), data);
            BitmapSource picture = new FormatConvertedBitmap(BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Gray8, null, 0);
            byte[] grey = new byte[picture.PixelWidth * picture.PixelHeight];
            picture.CopyPixels(grey, picture.PixelWidth, 0);
            int[] counts = new int[256 / 8 + 1];
            foreach (byte b in grey) counts[b / 8]++;
            return counts.Max() / (double)grey.Length;
        }

        static void GoingWrong(EditorWindow w)
        {
            Console.WriteLine("Panel: olmayınca");
            EditorModel m = w.Model;
            AssistantPage page = w.Inspector.Assistant;
            Project same = m.Project;
            minds.Plan(Refuses(429, "subscription_sharing_usage_limit_exceeded"));
            Wish(w, "Bunu kısalt");
            Check(IsDone(w) && Tells(w, Text.Get("ChatGPT planının kullanım sınırına ulaşıldı.")) && WishOf(w).Text == "Bunu kısalt" && All<Button>(page).Count(b => b.IsVisible && TextOf(b) == Text.Get("Kullanımı Yönet")) == 2,
                "sınır: nereye bakılacağı ve yazılan duruyor");
            ShootAssistant(w, "limit");
            // The pass has run out in the middle: another one is fetched, and nobody notices.
            minds.Forget();
            minds.Plan(Says("Tamam."));
            ChatGpt.Pass(true, CancellationToken.None);
            Press(Button(page, "Yaptır"));
            Check(IsDone(w) && Tells(w, "Tamam."), "yeni bir sohbetle sürüyor");
            // A text that was written down meanwhile: the old conversation knows nothing of it.
            SpokenText spoken = m.Events.Spoken;
            minds.Forget();
            minds.Plan(Says("Şimdi okudum."));
            m.Events.Spoken = new SpokenText(spoken != null ? spoken.Transcript : new Transcript { Words = new SpokenWord[0] }, m.Project.Duration);
            Wish(w, "Bir de metne bak");
            Check(IsDone(w) && minds.Questions[0].Body.Contains("WHAT HAPPENS"), "yeni metinle yeniden okuyor");
            m.Events.Spoken = spoken;

            // The sign-in ends in the middle of a wish.
            minds.Forget();
            minds.Plan(Says("", "edit_recording", "{\"keep\":[{\"from\":10,\"to\":20}]}"), Refuses(401, "token_expired"));
            minds.IsSignedOut = true;
            Wish(w, "Ortasını bırak");
            string over = Text.Get("ChatGPT bağlantısının süresi dolmuş. Yeniden bağlan.");
            Check(IsDone(w) && Tells(w, over) && Has(page, "Buraya Kadarını Uygula") && Has(page, "ChatGPT ile Devam Et") && m.Project == same, "iş sürerken girişi bitti: o ana kadarki duruyor");
            minds.IsSignedOut = false;
            Outside.Opened.Clear();
            Press(Button(page, "ChatGPT ile Devam Et"));
            WaitFor(() => Outside.Opened.Count == 1, 5000);
            // Only one window at a time
            KadrajApp.OpenEditor(ProjectStore.Shared.Projects.First(p => p.Id != m.Project.Id));
            EditorWindow second = Application.Current.Windows.OfType<EditorWindow>().First(x => x != w);
            second.Inspector.Tab = InspectorTab.Assistant;
            Wait(300);
            Press(Button(second.Inspector.Assistant, "Hesap Bağla"));
            Wait(80);
            Press(Button(second.Inspector.Assistant, "ChatGPT ile Devam Et"));
            Wait(100);
            Check(Tells(second, Text.Get("ChatGPT girişi başka bir pencerede zaten açık. Onu tamamla ya da vazgeç.")) && Outside.Opened.Count == 1 && !Has(second.Inspector.Assistant, "Vazgeç"), "başka pencere ikinci bir giriş açmıyor");
            string opened = Outside.Opened[0];
            Task.Run(() => minds.Agree(opened));
            Check(WaitFor(() => Has(page, "Yaptır") && Has(second.Inspector.Assistant, "Yaptır"), 10000) && !Tells(w, over) && Tells(w, Text.Get("ChatGPT bağlantısı o sırada kapandığı için iş yarıda kaldı.")) && Has(page, "Buraya Kadarını Uygula"),
                "yeniden bağlanınca iki pencere de biliyor, “yeniden bağlan” demiyor");
            second.Close();
            Wait(200);
            // It outlives the next wish, and says so if it would take the place of something.
            minds.Forget();
            minds.Plan(Refuses(429, "subscription_sharing_usage_limit_exceeded"));
            Press(Button(page, "Yaptır"));
            Check(IsDone(w) && Tells(w, Text.Get("ChatGPT planının kullanım sınırına ulaşıldı.")) && Has(page, "Buraya Kadarını Uygula") && Tells(w, Text.Get("Yapay zekâ yanılabilir, paylaşmadan önce bak.")), "yeniden denemek yarım kurguyu götürmüyor");
            m.Update("Sınama", p => p.CameraStyle.Corner = p.CameraStyle.Corner == ScreenCorner.TopLeft ? ScreenCorner.TopRight : ScreenCorner.TopLeft, false);
            Wait(100);
            Check(Tells(w, Text.Get("Yarıda kalan işin o ana kadarki kurgusu duruyor, ama sen kurguyu sonradan değiştirdin. Uygularsan seninkinin yerine geçer; geri alabilirsin.")), "kullanıcının kurgusunun yerine geçecekse söylüyor");
            ShootAssistant(w, "half-later");
            Press(Button(page, "Buraya Kadarını Uygula"));
            Wait(100);
            Check(m.Project.Clips.Count == 1 && Math.Abs(m.Project.OutputDuration - 10) < 1.5 && Has(page, "Geri Al") && !Has(page, "Buraya Kadarını Uygula") && Tells(w, Text.Get("Yapay zekâ yanılabilir, paylaşmadan önce bak.")), "isteyince uygulanıyor, geri alınabiliyor");
            Press(Button(page, "Geri Al"));
            m.Undo();
            Wait(80);
            Check(Session.IsSame(m.Project, same) && !Has(page, "Geri Al") && !Has(page, "Buraya Kadarını Uygula"), "geri alındı");
            same = m.Project;

            // Somebody else is connected as well, and has to be paid: not without a question.
            Accounts.Connect(Way.Claude, FakeMinds.ClaudeKey);
            Accounts.Choose(Way.ChatGpt);
            minds.IsSignedOut = true;
            minds.Forget();
            minds.PassFor = 60;
            ProblemOf(() => ChatGpt.Pass(true, CancellationToken.None));
            Wait(100);
            minds.IsSignedOut = false;
            minds.PassFor = 3600;
            Accounts.Tell();
            Wait(100);
            Check(Has(page, "Hesap Bağla") && !Has(page, "Yaptır") && Accounts.Current == Way.None, "girişi bitince yazılacak yer de gidiyor");
            Press(Button(page, "Hesap Bağla"));
            Wait(100);
            Check(Has(page, "ChatGPT ile Devam Et") && !Has(page, "Yaptır") && Has(page, "Bununla Devam Et") && Accounts.Current == Way.None, "girişi bitince yeniden bağlanmak isteniyor, anahtara sessizce geçmiyor");
            ShootAssistant(w, "signed-out");
            Press(Button(page, "Bununla Devam Et"));
            Wait(100);
            Check(Accounts.Current == Way.Claude && Has(page, "Yaptır") && Tells(w, Text.Format("Kendi %@ anahtarın kullanılıyor", "Claude")), "isteyince anahtarla sürüyor");
            Accounts.Disconnect(Way.Claude);
            Wait(100);
            Press(Button(page, "Hesap Bağla"));
            Wait(100);
            Check(Has(page, "Başka Bir Hesapla Gir") && Has(page, "ChatGPT ile Devam Et"), "başka hesapla da girilebiliyor");
            Outside.Opened.Clear();
            Press(Button(page, "ChatGPT ile Devam Et"));
            WaitFor(() => Outside.Opened.Count == 1, 5000);
            Press(Button(page, "Vazgeç"));
            Wait(150);
            Check(Has(page, "ChatGPT ile Devam Et") && !ChatGpt.IsConnected, "girişten vazgeçiliyor");
            Check(m.Project == same, "kurguya dokunulmadı");
        }

        static void OwnKeys(EditorWindow w, Action<int> answerWith, List<string> questions)
        {
            Console.WriteLine("Panel: kendi anahtarın");
            EditorModel m = w.Model;
            AssistantPage page = w.Inspector.Assistant;
            minds.Plan();
            Press(Button(page, "OpenAI Anahtarı Kullan"));
            Wait(100);
            ShootAssistant(w, "key");
            PasswordBox box = All<PasswordBox>(page).Single(b => b.IsVisible);
            box.Password = "kısa";
            Press(Button(page, "Bağla"));
            Check(minds.All.Count == 0 && Tells(w, Text.Get("Bu bir API anahtarına benzemiyor. Anahtarı oluşturduğun sayfadan kopyalayıp olduğu gibi yapıştır.")), "anahtara benzemeyen gönderilmiyor");
            box.Password = "sk-proj-unknown-0000";
            Press(Button(page, "Bağla"));
            Check(WaitFor(() => Tells(w, Text.Format("%@ bu anahtarı tanımadı. Eksik kopyalanmış, silinmiş ya da süresi dolmuş olabilir.", "OpenAI")), 10000), "bilinmeyen anahtar: nedenini söylüyor");
            ShootAssistant(w, "key-refused");
            minds.Plan();
            box.Password = " " + FakeMinds.ClaudeKey + "\r\n";
            Press(Button(page, "Bağla"));
            Check(WaitFor(() => Has(page, "Yaptır"), 10000) && Accounts.Current == Way.Claude && minds.All.TrueForAll(a => a.Head("authorization").Length == 0) && box.Password.Length == 0, "Claude anahtarı yanlış kutuya yapıştırılsa da yalnızca Anthropic'e gidiyor");

            minds.Forget();
            minds.Plan(Says("Bakıyorum.", "look", "{\"times\":[14]}"), Says("", "edit_recording", "{\"keep\":[{\"from\":10,\"to\":30}]}"), Says("Kısalttım."));
            Project before = m.Project;
            Wish(w, "Kısalt");
            Check(IsDone(w) && minds.Complaints.Length == 0 && m.Project != before && Tells(w, Text.Get("Bu iş yaklaşık %@ tuttu.").Split('%')[0]), "Claude da aynı araçlarla kurguluyor, tutarı yazıyor " + minds.Complaints);
            ShootAssistant(w, "claude");
            m.Undo();

            // Given up in the middle
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                before = m.Project;
                minds.Plan(Says("", "edit_recording", "{\"keep\":[{\"from\":10,\"to\":12}]}"), new FakeMinds.Turn { Words = "Uzun bir yanıt", Until = until });
                Wish(w, "Çok kısalt");
                WaitFor(() => Tells(w, "Uzun bir"), 30000);
                Press(Button(page, "Vazgeç"));
                until.Set();
                Wait(300);
                Check(m.Project == before && Has(page, "Dikey Yap") && !Has(page, "Geri Al"), "vazgeçince hiçbir şey değişmiyor");
                Check(WishOf(w).Text == "Çok kısalt" && Tells(w, Text.Get("Vazgeçtin, kurgun olduğu gibi duruyor. O ana kadarki kısım en az %@ tuttu.").Split('%')[0]), "yazdığı duruyor, ne tuttuğu yazıyor");
                ShootAssistant(w, "given-up");
            }
            // Nothing came of it, but it has cost something.
            minds.Forget();
            minds.Plan(Says("", "look", "{\"times\":[14]}"), Refuses(402, "billing_error"));
            Wish(w, "Bir bak");
            Check(IsDone(w) && Tells(w, Text.Get("Bu deneme yaklaşık %@ tuttu.").Split('%')[0]) && Has(page, "Bakiye Sayfasını Aç") && WishOf(w).Text == "Bir bak", "olmayan işin tutarı da yazıyor");
            ShootAssistant(w, "failed-cost");
            // The end was not possible, but what was done until then is there.
            minds.Forget();
            minds.Plan(Says("", "edit_recording", "{\"keep\":[{\"from\":10,\"to\":25}]}"), Refuses(402, "billing_error"));
            before = m.Project;
            Wish(w, "Yarıya indir");
            Check(IsDone(w) && m.Project == before && Has(page, "Buraya Kadarını Uygula") && Has(page, "Bakiye Sayfasını Aç") && !Has(page, "Geri Al") && WishOf(w).Text == "Yarıya indir", "yarıda kalan kurgu kaybolmuyor, sormadan da uygulanmıyor");
            ShootAssistant(w, "half");
            Press(Button(page, "Buraya Kadarını Uygula"));
            Wait(80);
            Check(m.Project != before && Has(page, "Geri Al") && !Has(page, "Buraya Kadarını Uygula"), "isteyince uygulanıyor");
            Press(Button(page, "Geri Al"));
            Wait(80);
            Check(Session.IsSame(m.Project, before), "geri alındı");
            Button who = All<Button>(page).First(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(Text.Get("Kim yapsın?")));
            who.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Wait(150);
            ContextMenu menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).Where(v => v != null).SelectMany(v => All<ContextMenu>(v)).FirstOrDefault();
            Check(menu != null && menu.Items.OfType<MenuItem>().Count() >= 4, "modeller menüde");
            if (menu != null)
            {
                MenuItem other = menu.Items.OfType<MenuItem>().ElementAt(1);
                other.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                Wait(100);
                Check(Accounts.MindOf(Way.Claude).Id == ClaudeTalk.Minds[1].Id, "seçilen model: " + Accounts.MindOf(Way.Claude).Name);
                minds.Forget();
                minds.Plan(Says("Tamam."));
                Wish(w, "Bak");
                Check(IsDone(w) && minds.Questions.Count == 1 && Question.Word(minds.Questions[0].Json, "model") == ClaudeTalk.Minds[1].Id && minds.Questions[0].Body.Contains("WHAT HAPPENS"), "yeni modelle yeni sohbet");
                who.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Wait(100);
                menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).Where(v => v != null).SelectMany(v => All<ContextMenu>(v)).First();
                menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                Wait(150);
            }
            Check(Has(page, "Geri Dön") && Has(page, "Bağlantıyı Kaldır") && !Has(page, "Kopyala"), "hesaplar yönetiliyor");
            ShootAssistant(w, "accounts");
            questions.Clear();
            answerWith(1);
            Press(Button(page, "Bağlantıyı Kaldır"));
            Check(questions.Count == 1 && Accounts.Has(Way.Claude), "sormadan kaldırmıyor");
            answerWith(0);
            Press(Button(page, "Bağlantıyı Kaldır"));
            Wait(100);
            Check(!Accounts.Has(Way.Claude) && Accounts.Current == Way.None && Has(page, "ChatGPT ile Devam Et"), "kaldırıldı");
            if (Has(page, "Geri Dön")) Press(Button(page, "Geri Dön"));
            Wait(80);
            Check(Has(page, "Bana Hazır Klip Yap") && Has(page, "Hesap Bağla") && !Has(page, "ChatGPT ile Devam Et"), "hesapsız sayfaya dönüldü");
        }

        static void ByItself(EditorWindow w, FakeSpeech speech)
        {
            Console.WriteLine("Panel: hesap gerektirmeyenler");
            EditorModel m = w.Model;
            AssistantPage page = w.Inspector.Assistant;
            minds.Plan();
            minds.Forget();
            Reset(m);
            m.Update("Sınama", p => p.Audio.MicMuted = p.Audio.SystemMuted = false, false);
            double whole = m.Duration;
            Press(Button(page, "Boş Yerleri Kes"));
            Check(WaitFor(() => m.Idle.Parts != null, 60000), "arandı");
            Wait(150);
            int parts = m.IdleInVideo().Count;
            Check(Tells(w, Text.Get("Kesilecek boş yer yok: görüntü ya da ses hep hareketli.")) ? m.Duration == whole : m.Duration < whole && Has(page, "Geri Al"), "boş yerler: " + Say(whole) + " saniyeden " + Say(m.Duration) + ", kalan " + parts);
            ShootAssistant(w, "idle");
            Reset(m);

            Console.WriteLine("Panel: hazır klip");
            // Somebody speaks where the made-up recording has a voice.
            for (int i = 0; i < 120; i++) if (DirectedVoice(i * 0.4 + 0.05) != DirectedVoice(i * 0.4 + 0.33) && (i >= 30 && i < 45 || i >= 65 && i < 68 || i >= 85 && i < 100))
                    speech.Words.Add(new SpokenWord { Text = "söz" + i, Start = i * 0.4, End = i * 0.4 + 0.32 });
            Settings.Shared.SpeechLanguage = "tr";
            // The user has marked the shout, and nothing else.
            RecordingEvents events = RecordingEvents.Of(m.Project, m.Folder);
            events.Marks.Clear();
            events.Marks.Add(28);
            events.Save(Path.Combine(m.Folder, Project.EventsFileName));
            Project before = Json.Copy(m.Project);
            Func<List<Project>> clips = () => ProjectStore.Shared.Projects.FindAll(p => p.Id != before.Id && Kadraj.Highlights.HighlightClips.IsOfSameFilm(p, before));
            // Claude has already made a clip of that moment, and nobody wants the same one twice.
            foreach (Project p in clips()) ProjectStore.Shared.Delete(p);
            int count = clips().Count;
            speech.Mode = FakeSpeech.Mood.Slow;
            Press(Button(page, "Bana Hazır Klip Yap"));
            Check(Has(page, "Vazgeç") && !Has(page, "Altyazı Ekle") && Tells(w, Text.Get("En iyi an aranıyor…")), "arıyor");
            Check(WaitFor(() => Tells(w, Text.Get("Konuşma dosyası iniyor, bu yalnızca bir kez olur…")), 60000), "konuşma dosyası iniyor");
            Wait(500);
            ShootAssistant(w, "clip-fetching");
            Press(Button(page, "Vazgeç"));
            Wait(300);
            Check(Has(page, "Bana Hazır Klip Yap") && clips().Count == count, "vazgeçildi, klip yok");

            speech.Mode = FakeSpeech.Mood.Gone;
            Press(Button(page, "Bana Hazır Klip Yap"));
            Check(IsDone(w) && Has(page, "Klibi Aç") && clips().Count == count + 1 && !clips()[0].Subtitles.Visible && Tells(w, Text.Get("Klibin hazır: %@. Kütüphanende ayrı bir kayıt olarak duruyor.").Split('%')[0]), "inmezse klip altyazısız, nedeni yazıyor");
            ShootAssistant(w, "clip-without");
            ProjectStore.Shared.Delete(clips()[0]);

            speech.Mode = FakeSpeech.Mood.Good;
            Tile look = All<Tile>(page).First(t => t.IsVisible && System.Windows.Automation.AutomationProperties.GetName(t) == Text.Get("Espor"));
            Press(look);
            Check(Settings.Shared.ClipLook == "Espor" && Json.Same(m.Project, before), "stil seçildi, kayda dokunmadı");
            Func<string, string[], int> robot = Dialog.Robot;
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                speech.Until = until;
                Press(All<Button>(page).First(b => b.IsVisible && (TextOf(b) == Text.Get("Bana Hazır Klip Yap") || TextOf(b) == Text.Get("Bir Klip Daha Yap"))));
                Check(WaitFor(() => Tells(w, Text.Get("Konuşma yazıya dökülüyor…")), 60000) && Kadraj.Highlights.HighlightClips.Making == 0, "dinliyor, Kadraj'ın kapanmasını bekletmiyor");
                string asked = "";
                Dialog.Robot = delegate(string title, string[] buttons)
                {
                    asked += title;
                    return 1;
                };
                w.Close();
                Wait(80);
                Dialog.Robot = robot;
                Check(asked == Text.Get("Klip hazırlanıyor") && Open<EditorWindow>() == w && Has(page, "Vazgeç"), "klip hazırlanırken sormadan kapanmıyor: " + asked);
                m.Update("Sınama", p => p.Masks.Add(new Mask { Start = 26, End = 28, X = 0.1, Y = 0.1, Width = 0.2, Height = 0.1 }), false);
                until.Set();
                Check(IsDone(w) && Has(page, "Klibi Aç") && clips().Count == count + 1, "klip yapıldı");
                speech.Until = null;
            }
            Project clip = clips()[0];
            Check(clip.Masks.Count == before.Masks.Count + 1 && Json.Same(clip.Masks, m.Project.Masks), "bu sırada kapatılan yer klipte de kapalı");
            m.Undo();
            Wait(80);
            bool isBusy;
            Transcript said = Transcript.Load(Path.Combine(ProjectStore.Shared.FolderOf(clip), Project.TranscriptFileName), out isBusy);
            double from = clip.Clips.Min(c => c.SourceStart), to = clip.Clips.Max(c => c.SourceEnd);
            Console.WriteLine("  " + clip.Name + ": " + Say(from) + "-" + Say(to) + ", " + (said == null ? 0 : said.Words.Length) + " söz, " + speech.Silent + " sessiz, altyazı " + clip.Subtitles.Visible + ", stil " + SubtitleDesign.All.Find(d => d.Key == "Espor").Matches(clip.Subtitles)
                + (said == null ? "" : ", " + string.Join(" ", said.Words.Select(x => x.Text + "@" + Say(x.Start) + "-" + Say(x.End)).ToArray())));
            Check(clip.Style.Aspect == AspectRatio.Portrait9x16 && from < 26 && to > 27.4 && to - from < 40, "en iyi an, dikey");
            Check(clip.Subtitles.Visible && SubtitleDesign.All.Find(d => d.Key == "Espor").Matches(clip.Subtitles) && said != null && said.Words.Length > 0 && said.Words.All(x => x.Middle > from - 0.1 && x.Middle < to + 0.1) && speech.Silent == 0, "altyazısı seçilen stilde");
            Check(Json.Same(m.Project, before) && m.Speech.Spoken == null, "kayıt olduğu gibi kaldı");
            ShootAssistant(w, "clip-ready");
            Shoot(w, "assistant-window-clip");
            for (int i = 0; i < 6 && Has(page, "Bir Klip Daha Yap"); i++)
            {
                Press(Button(page, "Bir Klip Daha Yap"));
                IsDone(w);
            }
            Check(!Has(page, "Klibi Aç") && Tells(w, Text.Get("Olmadı")) && Tells(w, Text.Get("Klip yapılacak başka bir an bulamadım. Kendin seçmek istersen “En İyi Anları Bul”a bas.")), "aynı an ikinci kez yapılmıyor: " + (clips().Count - count) + " klip");
            ShootAssistant(w, "clip-none");
            foreach (Project p in clips()) ProjectStore.Shared.Delete(p);
            // A text of Kadraj 2 in another language, and nobody has listened to this moment.
            string words = Path.Combine(m.Folder, Project.TranscriptFileName);
            new Transcript { Language = "de", Covered = { new Passage { Start = 0, End = 2 } }, Sentences = { new SpokenSentence { Words = { new SpokenWord { Text = "Hallo", Start = 0.5, End = 1 } } } } }.Save(words);
            m.Events.LoadText(m.Project, m.Folder);
            Press(All<Button>(page).First(b => b.IsVisible && (TextOf(b) == Text.Get("Bana Hazır Klip Yap") || TextOf(b) == Text.Get("Bir Klip Daha Yap"))));
            Check(IsDone(w) && Has(page, "Klibi Aç") && !clips()[0].Subtitles.Visible && All<TextBlock>(page).Any(t => t.IsVisible && t.Text.Contains(Text.Get("Bu bilgisayar bu dildeki konuşmayı yazıya dökemiyor, o yüzden altyazı koymadım. Kayıtta Türkçe ya da İngilizce konuşuluyorsa dili Yazı sekmesinde seç."))),
                "dinlenmemiş yer için konuşma yok demiyor");
            File.Delete(words);
            m.Speech.Pretend((SpokenText)null);
            foreach (Project p in clips()) ProjectStore.Shared.Delete(p);

            Console.WriteLine("Panel: altyazı");
            Press(Button(page, "Altyazı Ekle"));
            Check(IsDone(w) && m.Project.Subtitles.Visible && m.Speech.Spoken != null && m.Speech.Spoken.Words.Length == speech.Words.Count && Tells(w, Text.Get("Altyazı eklendi. Yanlış yazılan sözleri Yazı sekmesinde düzeltebilirsin.")),
                "eklendi " + m.Speech.Problem);
            Check(SubtitleDesign.All.Find(d => d.Key == "Espor").Matches(m.Project.Subtitles) && w.Inspector.Tab == InspectorTab.Assistant, "seçilen stilde");
            ShootAssistant(w, "subtitled");
            Shoot(w, "assistant-window-subtitled");
            Press(All<Tile>(page).First(t => t.IsVisible && System.Windows.Automation.AutomationProperties.GetName(t) == Text.Get("Karaoke")));
            Check(SubtitleDesign.All.Find(d => d.Key == "Karaoke").Matches(m.Project.Subtitles), "videodaki altyazının stili de hemen değişiyor");
            m.Undo();
            m.Undo();
            Wait(80);
            Check(!m.Project.Subtitles.Visible, "geri alındı");

            // The page of the text writes it down already: whoever gives up the subtitles still gets the text.
            m.Speech.Pretend((SpokenText)null);
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                speech.Until = until;
                m.Speech.Start("tr", Passage.Of(m.Project.Clips));
                Press(Button(page, "Altyazı Ekle"));
                Check(WaitFor(() => Tells(w, Text.Get("Konuşma yazıya dökülüyor…")), 20000), "yazı sekmesinde başlayan işe katıldı");
                Press(Button(page, "Vazgeç"));
                Check(m.Speech.IsRunning && Tells(w, Text.Get("Altyazıdan vazgeçildi. Yazıya dökme sürüyor, metni bitince Yazı sekmesinde bulursun.")), "vazgeçince yazıya dökme sürüyor");
                until.Set();
                Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Spoken != null && !m.Project.Subtitles.Visible, "metin geldi, altyazı eklenmedi");
                speech.Until = null;
            }
            // Behind the question whether the window may close nothing is added.
            m.Speech.Pretend((SpokenText)null);
            page.Hold();
            Press(Button(page, "Altyazı Ekle"));
            Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Spoken != null && !m.Project.Subtitles.Visible, "pencere sorarken altyazı eklenmiyor");
            page.Release();
            Check(m.Project.Subtitles.Visible, "pencere kalınca ekleniyor");
            m.Undo();
            Wait(80);
            AddingWithGaps(w);
            Check(minds.All.Count == 0, "bunlar için kimseye bir şey sorulmadı");
        }

        /// <summary>Subtitles for a video of which a part was never written down, or in which nobody speaks. The text is there already.</summary>
        static void AddingWithGaps(EditorWindow w)
        {
            Console.WriteLine("Panel: altyazı, metni eksik ya da sözsüz videoda");
            EditorModel m = w.Model;
            AssistantPage page = w.Inspector.Assistant;
            SpokenText whole = m.Speech.Spoken;
            Action<double, double, double, bool> keep = delegate(double from, double to, double speed, bool isShown)
            {
                m.Update("Sınama", delegate(Project p)
                {
                    p.Clips = new List<Clip> { new Clip { SourceStart = from, SourceEnd = to, Speed = speed } };
                    p.Subtitles.Visible = isShown;
                }, false);
                Wait(80);
            };
            string added = Text.Get("Altyazı eklendi. Yanlış yazılan sözleri Yazı sekmesinde düzeltebilirsin."), already = Text.Get("Altyazı zaten videoda."),
                rest = " " + Text.Get("Videonun bir bölümü henüz yazıya dökülmedi, orada altyazı çıkmaz. Yazı sekmesinde Metin'i aç, “Eksikleri Yazıya Dök”e bas."),
                nothing = Text.Get("Şimdilik gösterilecek altyazı yok.") + rest, again = " " + Text.Get("Sonra yeniden “Altyazı Ekle”ye bas."),
                silent = Text.Get("Videonun bu bölümünde konuşma duyulmadı, o yüzden gösterilecek altyazı yok."), fast = Text.Get("Videodaki sözlerin hepsi kesilmiş ya da iki kattan hızlı oynatılıyor.");
            Func<string, bool> says = words => All<TextBlock>(page).Any(t => t.IsVisible && t.Text == words);
            // Presses the button; true if that has changed nothing and left nothing for undo.
            Func<bool> leavesAlone = delegate
            {
                Project before = m.Project;
                string step = m.UndoTitle;
                Press(Button(page, "Altyazı Ekle"));
                Wait(80);
                return m.Project == before && m.UndoTitle == step && !Has(page, "Geri Al") && Tells(w, Text.Get("Olmadı"));
            };

            // Somebody speaks at 12, 26 and 34 seconds; until 20 the text knows about it.
            keep(0, m.Project.Duration, 1, false);
            Transcript part = new Transcript { Language = "tr", Covered = { new Passage { Start = 0, End = 20 } }, Sentences = { new SpokenSentence { Words = { new SpokenWord { Text = "Merhaba", Start = 12, End = 12.4 } } } } };
            part.WasRead();
            m.Speech.Pretend(new SpokenText(part, m.Project.Duration));
            Press(Button(page, "Altyazı Ekle"));
            Wait(80);
            Check(m.Project.Subtitles.Visible && says(added + rest) && Has(page, "Geri Al") && !m.Speech.IsRunning, "eklendi, dökülmemiş bölüm söyleniyor");
            ShootAssistant(w, "subtitled-partly");
            Press(Button(page, "Altyazı Ekle"));
            Wait(80);
            Check(m.Project.Subtitles.Visible && says(already + rest), "zaten videoda, dökülmemiş bölüm yine söyleniyor");
            keep(22, 30, 1, false);
            Check(leavesAlone() && !m.Project.Subtitles.Visible && says(nothing + again), "yalnızca dökülmemiş bölüm: konuşma yok demiyor, altyazıyı açmıyor");
            ShootAssistant(w, "subtitled-nothing-yet");
            keep(22, 30, 1, true);
            Check(leavesAlone() && m.Project.Subtitles.Visible && says(nothing), "altyazı açıksa açık kalıyor");
            m.Speech.Start("tr", m.Speech.Missing);
            Check(WaitFor(() => !m.Speech.IsRunning, 30000) && m.Speech.Missing.Count == 0 && m.Speech.Spoken.Words.Length > 1, "eksik bölüm döküldü " + m.Speech.Problem);
            Wait(80);
            Check(!says(nothing) && Has(page, "Bana Hazır Klip Yap"), "dökülünce artık eksik demiyor");
            Press(Button(page, "Altyazı Ekle"));
            Wait(80);
            Check(says(already), "eksik kalmayınca yalnızca zaten videoda");

            m.Speech.Pretend(whole);
            keep(2, 10, 1, false);
            Check(m.Speech.Missing.Count == 0 && leavesAlone() && !m.Project.Subtitles.Visible && says(silent), "konuşma olmayan bölümde altyazı eklendi demiyor");
            ShootAssistant(w, "subtitled-silent");
            keep(2, 10, 1, true);
            Check(leavesAlone() && m.Project.Subtitles.Visible && says(silent), "orada altyazı açıksa açık kalıyor");
            keep(10, 20, 4, false);
            Check(leavesAlone() && !m.Project.Subtitles.Visible && says(fast), "okunamayacak kadar hızlıysa nedeni o");
            // A finished clip of a moment without speech has a text without a word.
            Transcript empty = new Transcript { Language = "tr", Covered = { new Passage { Start = 0, End = m.Project.Duration } } };
            empty.WasRead();
            m.Speech.Pretend(new SpokenText(empty, m.Project.Duration));
            keep(0, m.Project.Duration, 1, false);
            Check(leavesAlone() && !m.Project.Subtitles.Visible && says(silent), "tek sözü olmayan metinle de");
            m.Speech.Pretend(whole);
            Wait(80);
        }

        static void Closing(EditorWindow w, Action<int> answerWith, List<string> questions)
        {
            Console.WriteLine("Panel: pencere kapanırken");
            Accounts.Connect(Way.OpenAi, FakeMinds.OpenAiKey);
            Wait(100);
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                minds.Forget();
                minds.Plan(new FakeMinds.Turn { Words = "Hâlâ yazıyor", Until = until });
                Wish(w, "Kısalt");
                WaitFor(() => Tells(w, "Hâlâ"), 30000);
                // Another key, in whatever window: what goes over the old one ends.
                Accounts.Connect(Way.OpenAi, FakeMinds.OpenAiKey);
                Wait(100);
                Check(!Has(w.Inspector.Assistant, "Vazgeç") && WishOf(w).Text == "Kısalt", "anahtar değişince eskisiyle süren iş duruyor");
                until.Set();
            }
            Project recording = w.Model.Project;
            StayingOpen(w);
            w = FinishingBehindTheQuestion(w);
            for (int round = 0; round < 2; round++)
                using (ManualResetEvent until = new ManualResetEvent(false))
                {
                    minds.Forget();
                    minds.Plan(new FakeMinds.Turn { Words = "Hâlâ yazıyor", Until = until });
                    Wish(w, "Kısalt");
                    WaitFor(() => Tells(w, "Hâlâ"), 30000);
                    questions.Clear();
                    if (round == 0)
                    {
                        answerWith(1);
                        w.Close();
                        Wait(100);
                        Check(questions.SequenceEqual(new[] { Text.Get("Yapay zekâ hâlâ çalışıyor") }) && Open<EditorWindow>() == w && Has(w.Inspector.Assistant, "Vazgeç"), "iş sürerken sormadan kapanmıyor");
                        answerWith(0);
                        w.Close();
                        Wait(200);
                        Check(Open<EditorWindow>() == null && questions.Count == 2, "iş sürerken kapandı");
                        w = Reopened(recording.Id);
                    }
                    else
                    {
                        System.Diagnostics.Stopwatch time = System.Diagnostics.Stopwatch.StartNew();
                        Check(ProjectStore.Shared.Delete(recording, true) && time.ElapsedMilliseconds < 4000 && Open<EditorWindow>() == null && questions.Count == 0, "iş sürerken silinebiliyor: " + time.ElapsedMilliseconds + " ms");
                    }
                    until.Set();
                    Wait(300);
                }
            Accounts.Disconnect(Way.OpenAi);
        }

        static EditorWindow Reopened(Guid id)
        {
            KadrajApp.OpenEditor(ProjectStore.Shared.Projects.Find(p => p.Id == id));
            EditorWindow w = Open<EditorWindow>();
            WaitFor(() => !w.Player.IsLoading, 20000);
            w.Inspector.Tab = InspectorTab.Assistant;
            Wait(200);
            return w;
        }

        /// <summary>The first question is answered with yes, the second one with no: then nothing has been stopped yet.</summary>
        static void StayingOpen(EditorWindow w)
        {
            Func<string, string[], int> robot = Dialog.Robot;
            List<string> asked = new List<string>();
            string file = Path.Combine(folder, "yarım.mp4");
            Kadraj.Export.ExportPanel.Robot = () => file;
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                minds.Forget();
                minds.Plan(new FakeMinds.Turn { Words = "Hâlâ yazıyor", Until = until });
                w.Model.Update("Sınama", delegate(Project p)
                {
                    p.Export.Quality = ExportQuality.Uhd2160;
                    p.Export.Fps = 60;
                }, false);
                Wish(w, "Kısalt");
                WaitFor(() => Tells(w, "Hâlâ"), 30000);
                w.OpenExport();
                Wait(150);
                Press(Button(w.Export, "Dışa Aktar…"));
                Wait(100);
                bool wasRunning = false;
                Dialog.Robot = delegate(string title, string[] buttons)
                {
                    asked.Add(title);
                    if (title == Text.Get("Dışa aktarma sürüyor")) return 0;
                    wasRunning = w.Export != null && w.Export.IsRunning;
                    return 1;
                };
                w.Close();
                Check(asked.SequenceEqual(new[] { Text.Get("Dışa aktarma sürüyor"), Text.Get("Yapay zekâ hâlâ çalışıyor") }) && Open<EditorWindow>() == w && wasRunning, "iki soru, ikincisinde vazgeçildi: " + string.Join(", ", asked));
                Check(w.Export != null && (w.Export.IsRunning || w.Export.Result != null), "pencere açık kaldıysa dışa aktarma da sürüyor");
                if (w.Export.IsRunning) Press(Button(w.Export, "İptal"));
                WaitFor(() => !w.Export.IsRunning, 15000);
                Wait(100);
                w.Export.Close();
                Wait(100);
                Check(w.Export == null, "sayfa kapanabiliyor");
                Dialog.Robot = robot;
                Press(Button(w.Inspector.Assistant, "Vazgeç"));
                until.Set();
                Wait(200);
            }
            Kadraj.Export.ExportPanel.Robot = null;
        }

        /// <summary>
        /// The wish is fulfilled while the window asks. Whoever stays gets the edit; whoever closes the window all the same does not
        /// find one in the recording that they have never seen, also if it was another question.
        /// </summary>
        static EditorWindow FinishingBehindTheQuestion(EditorWindow w)
        {
            Func<string, string[], int> robot = Dialog.Robot;
            Project before = w.Model.Project;
            string file = Path.Combine(folder, "yarım.mp4");
            Kadraj.Export.ExportPanel.Robot = () => file;
            for (int round = 0; round < 4; round++)
            using (ManualResetEvent until = new ManualResetEvent(false))
            {
                List<string> asked = new List<string>();
                bool wasApplied = false, isStaying = round == 0;
                minds.Forget();
                // The last one brings no edit, but clips: they are paid as well.
                minds.Plan(round == 3 ? Says("", "make_clip", "{\"name\":\"Kale\",\"why\":\"Kurtarış\",\"keep\":[{\"from\":24,\"to\":31}]}") : Says("", "edit_recording", "{\"keep\":[{\"from\":12,\"to\":18}]}"),
                    new FakeMinds.Turn { Words = "Hâlâ yazıyor", Until = until });
                Wish(w, "Kısalt");
                WaitFor(() => Tells(w, "Hâlâ"), 30000);
                if (round >= 2)
                {
                    w.OpenExport();
                    Wait(150);
                    Press(Button(w.Export, "Dışa Aktar…"));
                    Wait(100);
                }
                Dialog.Robot = delegate(string title, string[] buttons)
                {
                    asked.Add(title);
                    until.Set();
                    WaitFor(() => !Has(w.Inspector.Assistant, "Vazgeç"), 20000);
                    Wait(700);      // long enough for it to be saved by itself
                    wasApplied |= w.Model.Project != before;
                    return isStaying ? 1 : 0;
                };
                w.Close();
                Wait(200);
                Dialog.Robot = robot;
                Check(!wasApplied && asked.Last() == Text.Get("Yapay zekâ hâlâ çalışıyor") && asked.Count == (round >= 2 ? 2 : 1), "iş, soru dururken bitti ve bekletildi: " + string.Join(", ", asked));
                if (isStaying)
                {
                    Check(Open<EditorWindow>() == w && w.Model.Project != before && Has(w.Inspector.Assistant, "Geri Al") && !Has(w.Inspector.Assistant, "Yine de Uygula"), "pencere kaldı, kurgu uygulandı");
                    w.Model.Undo();
                    before = w.Model.Project;
                    continue;
                }
                Check(Open<EditorWindow>() == null, "pencere kapandı");
                Project saved = new ProjectStore(ProjectStore.Shared.Root).Projects.Find(p => p.Id == before.Id);
                Check(saved != null && Session.IsSame(saved, before) && Session.IsSame(ProjectStore.Shared.Projects.Find(p => p.Id == before.Id), before), "istenmeyen kurgu kayıtta kalmadı");
                w = Reopened(before.Id);
                before = w.Model.Project;
            }
            Kadraj.Export.ExportPanel.Robot = null;
            return w;
        }
    }
}
