using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Kadraj.Models;

namespace Kadraj.Assistant
{
    /// <summary>A conversation with Claude over the Messages API of Anthropic, with the user's own key.</summary>
    sealed class ClaudeTalk : Talk
    {
        /// <summary>For one answer, with everything it thinks before</summary>
        const int Longest = 32000;

        public static readonly Mind[] Minds =
        {
            new Mind("claude-opus-5-6", "Claude Opus 5.6", new[] { 4, 0.2, 5, 20 }),
            new Mind("claude-sonnet-5-6", "Claude Sonnet 5.6", new[] { 2, 0.1, 2.5, 10 }),
            new Mind("claude-haiku-5-5", "Claude Haiku 5.5", new[] { 0.1, 0.01, 0.125, 0.5 }, 100000, 5, 5)
        };

        /// <summary>
        /// What another model costs that has answered in the place of the one that was asked: Anthropic chooses it, and it is paid at
        /// its own price. One that is not known here counts like the dearest of these.
        /// </summary>
        static readonly Mind[] Substitutes =
        {
            new Mind("claude-opus-5-5", "", new[] { 4, 0.2, 5, 20 }), new Mind("claude-opus-5", "", new[] { 5, 0.5, 6.25, 25 }), new Mind("claude-opus-4-8", "", new[] { 5, 0.5, 6.25, 25 }),
            new Mind("claude-sonnet-5-5", "", new[] { 2, 0.1, 2.5, 10 }), new Mind("claude-sonnet-5", "", new[] { 2, 0.2, 2.5, 10 })
        };

        static double CostOf(string model, Dictionary<string, object> usage)
        {
            Mind mind = Array.Find(Minds, m => m.Id == model) ?? Array.Find(Substitutes, m => m.Id == model) ?? Substitutes[2];
            return mind.Cost(Question.Number(usage, "input_tokens"), Question.Number(usage, "cache_read_input_tokens"), Question.Number(usage, "cache_creation_input_tokens"),
                Question.Number(usage, "output_tokens"));
        }

        /// <summary>
        /// What one question has cost (US dollars). If several models had a try, each of them is told by itself. One that has
        /// refused before its first word is told as well, but only for some reasons it is paid.
        /// </summary>
        /// <param name="tries">usage.iterations</param>
        /// <param name="reasons">Why each of those that gave up did so, in order</param>
        static double CostOf(List<object> tries, List<string> reasons)
        {
            double all = 0;
            for (int i = 0; i < tries.Count; i++)
            {
                Dictionary<string, object> one = tries[i] as Dictionary<string, object>;
                if (one == null) continue;
                string reason = i < reasons.Count ? reasons[i] : "";
                bool isPaid = i >= reasons.Count || Question.Number(one, "output_tokens") > 0 || reason == "bio" || reason == "frontier_llm" || reason == "reasoning_extraction";
                if (isPaid) all += CostOf(Question.Word(one, "model"), one);
            }
            return all;
        }

        readonly string key;

        public ClaudeTalk(string key, Mind mind, string rules, List<object> tools) : base(mind, rules, tools)
        {
            this.key = key;
        }

        static Uri Address(string path)
        {
            return new Uri(Question.Home("KADRAJ_CLAUDE_URL", "https://api.anthropic.com"), path);
        }

        static Dictionary<string, string> Heads(string key)
        {
            return new Dictionary<string, string> { { "x-api-key", key }, { "anthropic-version", "2026-10-21" } };
        }

        /// <summary>Costs nothing, so this is how a key is tried.</summary>
        public static void Try(string key, CancellationToken cancel)
        {
            Question.Get(Address("/v1/models?limit=1"), Heads(key), cancel);
        }

        public override void Say(string words)
        {
            history.Add(Object("role", "user", "content", new List<object> { Object("type", "text", "text", words) }));
        }

        public override void Give(List<Outcome> outcomes)
        {
            List<object> all = new List<object>();
            foreach (Outcome o in outcomes)
            {
                List<object> content = new List<object> { Object("type", "text", "text", o.Words) };
                foreach (byte[] picture in o.Pictures)
                    content.Add(Object("type", "image", "source", Object("type", "base64", "media_type", "image/jpeg", "data", Convert.ToBase64String(picture))));
                Dictionary<string, object> result = Object("type", "tool_result", "tool_use_id", o.Id, "content", content);
                if (o.HasFailed) result["is_error"] = true;
                all.Add(result);
            }
            history.Add(Object("role", "user", "content", all));
        }

        protected override Reply AskOnce(Action<string> writes, CancellationToken cancel)
        {
            List<object> known = new List<object>();
            foreach (Dictionary<string, object> tool in tools)
                known.Add(Object("name", tool["name"], "description", tool["description"], "input_schema", tool["inputSchema"]));
            Dictionary<string, object> body = Object("model", Mind.Id, "max_tokens", (double)Longest, "stream", true, "tools", known, "messages", history,
                "system", new List<object> { Object("type", "text", "text", rules, "cache_control", Object("type", "ephemeral")) },
                // What was said so far is remembered for a few minutes, so that it need not be paid in full with each question.
                "cache_control", Object("type", "ephemeral"), "output_config", Object("effort", "medium"));
            Dictionary<string, string> heads = Heads(key);
            if (!Mind.Id.Contains("haiku"))
            {
                // If the model takes a question for something forbidden by mistake, another one answers it.
                heads["anthropic-beta"] = "server-side-fallback-2026-07-01";
                body["fallbacks"] = "default";
            }

            List<object> blocks = new List<object>();
            StringBuilder json = new StringBuilder(), said = new StringBuilder();
            string end = null, model = null;
            bool isDone = false;
            // What the last word on it says counts; it need not repeat everything that the first one has said.
            Dictionary<string, object> used = new Dictionary<string, object>();
            List<object> tries = new List<object>();
            List<string> reasons = new List<string>();
            Action<Dictionary<string, object>> count = delegate(Dictionary<string, object> usage)
            {
                if (usage == null) return;
                foreach (string name in new[] { "input_tokens", "cache_read_input_tokens", "cache_creation_input_tokens", "output_tokens" })
                {
                    object told;
                    if (usage.TryGetValue(name, out told) && told is double) used[name] = told;
                }
                if (Question.List(usage, "iterations").Count > 0) tries = Question.List(usage, "iterations");
            };
            try
            {
                Question.Stream(Address("/v1/messages"), heads, Json.Write(body, false), delegate(Dictionary<string, object> e)
                {
                    Dictionary<string, object> block = blocks.Count > 0 ? (Dictionary<string, object>)blocks[blocks.Count - 1] : null;
                    switch (Question.Word(e, "type"))
                    {
                        case "message_start":
                            model = Question.Word(Question.Part(e, "message"), "model");
                            count(Question.Part(Question.Part(e, "message"), "usage"));
                            break;
                        case "content_block_start":
                            // It is given back as it came, whatever it is.
                            block = Question.Part(e, "content_block") ?? new Dictionary<string, object>();
                            blocks.Add(block);
                            json.Clear();
                            if (Question.Word(block, "type") == "fallback") reasons.Add(Question.Word(Question.Part(block, "trigger"), "category") ?? "");
                            break;
                        case "content_block_delta":
                            Dictionary<string, object> delta = Question.Part(e, "delta");
                            if (block == null || delta == null) break;
                            switch (Question.Word(delta, "type"))
                            {
                                case "text_delta":
                                    block["text"] = (Question.Word(block, "text") ?? "") + Question.Word(delta, "text");
                                    said.Append(Question.Word(delta, "text"));
                                    if (writes != null) writes(said.ToString());
                                    break;
                                case "thinking_delta":
                                    block["thinking"] = (Question.Word(block, "thinking") ?? "") + Question.Word(delta, "thinking");
                                    break;
                                case "signature_delta":
                                    block["signature"] = Question.Word(delta, "signature");
                                    break;
                                case "input_json_delta":
                                    json.Append(Question.Word(delta, "partial_json"));
                                    break;
                            }
                            break;
                        case "content_block_stop":
                            if (block != null && Question.Word(block, "type") == "tool_use" && json.Length > 0) block["input"] = Fields(json.ToString());
                            // Between two paragraphs
                            if (block != null && Question.Word(block, "type") == "text" && said.Length > 0) said.Append("\n\n");
                            json.Clear();
                            break;
                        case "message_delta":
                            end = Question.Word(Question.Part(e, "delta"), "stop_reason") ?? end;
                            // Nobody was left who would have done it.
                            if (end == "refusal") reasons.Add(Question.Word(Question.Part(Question.Part(e, "delta"), "stop_details"), "category") ?? "");
                            count(Question.Part(e, "usage"));
                            break;
                        case "message_stop":
                            isDone = true;
                            break;
                        case "error":
                            throw RefusedException.From(0, e);
                    }
                }, cancel);
            }
            finally
            {
                // What broke off is paid as well.
                if (tries.Count == 0 && used.Count > 0)
                {
                    used["model"] = model ?? Mind.Id;
                    tries.Add(used);
                    if (reasons.Count > 0) reasons = end == "refusal" ? reasons.GetRange(reasons.Count - 1, 1) : new List<string>();
                }
                Cost += CostOf(tries, reasons);
            }
            if (!isDone || end == null) throw new NoAnswerException();
            Clean(blocks);

            Reply reply = new Reply { Words = said.ToString().Trim() };
            bool isWhole = true;
            foreach (Dictionary<string, object> block in blocks)
            {
                if (Question.Word(block, "type") != "tool_use") continue;
                Call call = new Call { Id = Question.Word(block, "id") ?? "", Name = Question.Word(block, "name") ?? "", Fields = Question.Part(block, "input") };
                if (call.Fields == null) isWhole = false;
                reply.Calls.Add(call);
            }
            // Only this tells that the calls are meant: an answer that breaks off may contain half of one.
            reply.End = end == "tool_use" && reply.Calls.Count > 0 ? ReplyEnd.Calls : end == "refusal" ? ReplyEnd.Refused
                : end == "end_turn" || end == "stop_sequence" ? ReplyEnd.Done : ReplyEnd.Cut;
            if (reply.End == ReplyEnd.Calls && !isWhole) throw new NoAnswerException();
            if (reply.End != ReplyEnd.Calls) reply.Calls.Clear();
            // One that has nothing to say has said nothing: an empty message would not be accepted the next time.
            if ((reply.End == ReplyEnd.Done || reply.End == ReplyEnd.Calls) && blocks.Count > 0) history.Add(Object("role", "assistant", "content", blocks));
            return reply;
        }

        /// <summary>
        /// Takes out of an answer what must not be sent back, and what is not to be done. If another model had to go on in the
        /// middle, it has only seen the text that was there: the tools the first one wanted, and its thoughts, are void. Nothing
        /// else may be touched. (platform.claude.com, Server-side fallback responses, "Send the turn back")
        /// </summary>
        static void Clean(List<object> blocks)
        {
            int last = blocks.FindLastIndex(b => TypeOf(b) == "fallback");
            for (int i = last - 1; i >= 0; i--)
                if (Array.IndexOf(new[] { "tool_use", "thinking", "redacted_thinking", "connector_text" }, TypeOf(blocks[i])) >= 0) blocks.RemoveAt(i);
            blocks.RemoveAll(b => TypeOf(b) == "text" && string.IsNullOrEmpty(Question.Word((Dictionary<string, object>)b, "text")));
        }

        static string TypeOf(object block)
        {
            return Question.Word((Dictionary<string, object>)block, "type");
        }
    }
}
