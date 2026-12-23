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
            string end = null;
            bool isDone = false;
            double fresh = 0, cached = 0, remembered = 0, written = 0;
            Action<Dictionary<string, object>> count = delegate(Dictionary<string, object> usage)
            {
                if (usage == null) return;
                fresh = Math.Max(fresh, Question.Number(usage, "input_tokens"));
                cached = Math.Max(cached, Question.Number(usage, "cache_read_input_tokens"));
                remembered = Math.Max(remembered, Question.Number(usage, "cache_creation_input_tokens"));
                written = Math.Max(written, Question.Number(usage, "output_tokens"));
            };
            try
            {
                Question.Stream(Address("/v1/messages"), heads, Json.Write(body, false), delegate(Dictionary<string, object> e)
                {
                    Dictionary<string, object> block = blocks.Count > 0 ? (Dictionary<string, object>)blocks[blocks.Count - 1] : null;
                    switch (Question.Word(e, "type"))
                    {
                        case "message_start":
                            count(Question.Part(Question.Part(e, "message"), "usage"));
                            break;
                        case "content_block_start":
                            // It is given back as it came, whatever it is.
                            blocks.Add(Question.Part(e, "content_block") ?? new Dictionary<string, object>());
                            json.Clear();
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
                Cost += Mind.Cost(fresh, cached, remembered, written);
            }
            if (!isDone || end == null) throw new NoAnswerException();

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
            if (reply.End == ReplyEnd.Done || reply.End == ReplyEnd.Calls) history.Add(Object("role", "assistant", "content", blocks));
            return reply;
        }
    }
}
