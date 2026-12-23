using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Kadraj.Models;

namespace Kadraj.Assistant
{
    /// <summary>
    /// A conversation with a model of OpenAI over the Responses API: with the user's own key, or with what their ChatGPT
    /// plan includes. The latter accepts less, so both are asked in the way that it understands.
    /// </summary>
    sealed class OpenAiTalk : Talk
    {
        /// <summary>For one answer, with everything it thinks before. A plan does not accept such a limit.</summary>
        const int Longest = 24000;
        /// <summary>The functions have to stand in a group with a name.</summary>
        const string Group = "kadraj";

        public static readonly Mind[] Minds =
        {
            new Mind("gpt-6.2-sol", "GPT-6.2 Sol", new[] { 2, 0.1, 2.5, 10 }, 272000, 2, 1.5),
            new Mind("gpt-6.3-astra", "GPT-6.3 Astra", new[] { 8, 0.4, 10, 40 }, 272000, 2, 1.5),
            new Mind("gpt-6.1-terra", "GPT-6.1 Terra", new[] { 1, 0.05, 1.25, 5 }, 272000, 2, 1.5),
            new Mind("gpt-6-luna", "GPT-6 Luna", new[] { 0.1, 0.01, 0.125, 0.5 }, 272000, 2, 1.5)
        };

        /// <summary>The key, or a pass that is good for an hour. True: the last one was not accepted, another is needed.</summary>
        readonly Func<bool, CancellationToken, string> pass;

        public OpenAiTalk(Func<bool, CancellationToken, string> pass, Mind mind, string rules, List<object> tools) : base(mind, rules, tools)
        {
            this.pass = pass;
            history.Add(Object("type", "message", "role", "developer", "content", new List<object> { Object("type", "input_text", "text", rules) }));
        }

        static Uri Address(string path)
        {
            return new Uri(Question.Home("KADRAJ_OPENAI_URL", "https://api.openai.com"), path);
        }

        static Dictionary<string, string> Heads(string pass)
        {
            return new Dictionary<string, string> { { "Authorization", "Bearer " + pass } };
        }

        /// <summary>Asks which models there are. Costs nothing, so this is also how a key is tried.</summary>
        public static Dictionary<string, object> Try(string pass, CancellationToken cancel)
        {
            return Question.Get(Address("/v1/models"), Heads(pass), cancel);
        }

        /// <summary>Those that the plan of the user includes, the best first.</summary>
        public static List<Mind> MindsOf(Dictionary<string, object> answer)
        {
            List<Mind> all = new List<Mind>();
            foreach (object o in Question.List(answer, "models"))
            {
                Dictionary<string, object> model = o as Dictionary<string, object>;
                string id = Question.Word(model, "slug");
                if (string.IsNullOrEmpty(id) || Question.Word(model, "visibility") != "list") continue;
                string name = Question.Word(model, "display_name");
                all.Add(new Mind(id, string.IsNullOrEmpty(name) ? id : name));
            }
            return all;
        }

        public override void Say(string words)
        {
            history.Add(Object("type", "message", "role", "user", "content", new List<object> { Object("type", "input_text", "text", words) }));
        }

        public override void Give(List<Outcome> outcomes)
        {
            foreach (Outcome o in outcomes)
            {
                // There is no other sign for that here.
                List<object> content = new List<object> { Object("type", "input_text", "text", (o.HasFailed ? "Error: " : "") + o.Words) };
                foreach (byte[] picture in o.Pictures)
                    content.Add(Object("type", "input_image", "image_url", "data:image/jpeg;base64," + Convert.ToBase64String(picture), "detail", "high"));
                history.Add(Object("type", "function_call_output", "call_id", o.Id, "output", content));
            }
        }

        protected override Reply AskOnce(Action<string> writes, CancellationToken cancel)
        {
            string used = pass(false, cancel);
            try
            {
                return AskWith(used, writes, cancel);
            }
            catch (RefusedException e)
            {
                if (e.Status != 401) throw;
                // It may have run out a moment ago.
                string other = pass(true, cancel);
                if (other == used) throw;
                return AskWith(other, writes, cancel);
            }
        }

        Reply AskWith(string used, Action<string> writes, CancellationToken cancel)
        {
            List<object> functions = new List<object>();
            // What is optional stays optional, and Kadraj checks every field itself.
            foreach (Dictionary<string, object> tool in tools)
                functions.Add(Object("type", "function", "name", tool["name"], "description", tool["description"], "parameters", tool["inputSchema"], "strict", false));
            Dictionary<string, object> body = Object("model", Mind.Id, "store", false, "stream", true, "input", history, "parallel_tool_calls", false,
                "reasoning", Object("effort", "low"), "tools", new List<object>
                {
                    Object("type", "namespace", "name", Group, "description", "The recording that is open in the editor of Kadraj", "tools", functions)
                });
            if (Mind.HasPrice) body["max_output_tokens"] = (double)Longest;

            SortedDictionary<double, Dictionary<string, object>> items = new SortedDictionary<double, Dictionary<string, object>>();
            StringBuilder said = new StringBuilder();
            Dictionary<string, object> whole = null;
            string how = null;
            Question.Stream(Address("/v1/responses"), Heads(used), Json.Write(body, false), delegate(Dictionary<string, object> e)
            {
                string type = Question.Word(e, "type");
                switch (type)
                {
                    case "response.output_text.delta":
                    case "response.refusal.delta":
                        said.Append(Question.Word(e, "delta"));
                        if (writes != null) writes(said.ToString());
                        break;
                    case "response.output_item.done":
                        Dictionary<string, object> item = Question.Part(e, "item");
                        if (item == null) break;
                        // This field is only told, it is not accepted.
                        item.Remove("created_by");
                        items[Question.Number(e, "output_index")] = item;
                        if (said.Length > 0 && Question.Word(item, "type") == "message") said.Append("\n\n");
                        break;
                    case "response.completed":
                    case "response.incomplete":
                    case "response.failed":
                        whole = Question.Part(e, "response");
                        how = type;
                        Count(Question.Part(whole, "usage"));
                        break;
                    case "error":
                        // Here the code stands at the top.
                        throw new RefusedException(0, null, Question.Word(e, "code") ?? Question.Word(Question.Part(e, "error"), "code"), Question.Word(e, "message"));
                }
            }, cancel);
            if (how == null) throw new NoAnswerException();
            if (how == "response.failed")
            {
                Dictionary<string, object> error = Question.Part(whole, "error");
                throw new RefusedException(0, null, Question.Word(error, "code") ?? "server_error", Question.Word(error, "message"));
            }

            Reply reply = new Reply { Words = said.ToString().Trim() };
            if (how == "response.incomplete")
            {
                string why = Question.Word(Question.Part(whole, "incomplete_details"), "reason");
                reply.End = why == "content_filter" ? ReplyEnd.Refused : ReplyEnd.Cut;
                return reply;
            }
            foreach (Dictionary<string, object> item in items.Values)
            {
                history.Add(item);
                if (Question.Word(item, "type") != "function_call") continue;
                reply.Calls.Add(new Call { Id = Question.Word(item, "call_id") ?? "", Name = Question.Word(item, "name") ?? "", Fields = Fields(Question.Word(item, "arguments")) });
            }
            reply.End = reply.Calls.Count > 0 ? ReplyEnd.Calls : ReplyEnd.Done;
            return reply;
        }

        void Count(Dictionary<string, object> usage)
        {
            if (usage == null) return;
            Dictionary<string, object> parts = Question.Part(usage, "input_tokens_details");
            double all = Question.Number(usage, "input_tokens"), known = Question.Number(parts, "cached_tokens"), remembered = Question.Number(parts, "cache_write_tokens");
            Cost += Mind.Cost(Math.Max(0, all - known - remembered), known, remembered, Question.Number(usage, "output_tokens"));
        }
    }
}
