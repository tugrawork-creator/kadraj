using System;
using System.Collections.Generic;
using System.Threading;
using Kadraj.Models;

namespace Kadraj.Assistant
{
    /// <summary>One of the models that can be asked, and what it costs its user.</summary>
    sealed class Mind
    {
        public readonly string Id, Name;
        /// <summary>US dollars for a million tokens: new ones, those it still knows, those it is to remember, and its own. Null: it costs nothing extra.</summary>
        readonly double[] prices;
        /// <summary>A question with more tokens than this costs more: so many times the price of what is sent, and of what is answered.</summary>
        readonly double longFrom, longIn, longOut;

        public Mind(string id, string name, double[] prices = null, double longFrom = double.PositiveInfinity, double longIn = 1, double longOut = 1)
        {
            Id = id;
            Name = name;
            this.prices = prices;
            this.longFrom = longFrom;
            this.longIn = longIn;
            this.longOut = longOut;
        }

        public bool HasPrice { get { return prices != null; } }

        /// <summary>US dollars</summary>
        public double Cost(double fresh, double known, double remembered, double written)
        {
            if (prices == null) return 0;
            bool isLong = fresh + known + remembered > longFrom;
            return ((fresh * prices[0] + known * prices[1] + remembered * prices[2]) * (isLong ? longIn : 1) + written * prices[3] * (isLong ? longOut : 1)) / 1e6;
        }
    }

    /// <summary>What a model wants to have done</summary>
    sealed class Call
    {
        public string Id = "", Name = "";
        /// <summary>Null: what it wrote is no JSON.</summary>
        public Dictionary<string, object> Fields;
    }

    /// <summary>What came of it</summary>
    sealed class Outcome
    {
        public string Id = "", Words = "";
        /// <summary>JPEG files</summary>
        public readonly List<byte[]> Pictures = new List<byte[]>();
        /// <summary>What was covered in the open video when these were begun; null: there are none.</summary>
        public List<Models.Mask> Covers;
        public bool HasFailed;
    }

    /// <summary>Cut: the answer became too long and breaks off. Refused: the model does not want to do that.</summary>
    enum ReplyEnd { Done, Calls, Cut, Refused }

    sealed class Reply
    {
        public string Words = "";
        public readonly List<Call> Calls = new List<Call>();
        public ReplyEnd End;
    }

    /// <summary>
    /// A conversation with a model. The services remember nothing: each question carries everything that was said before, and
    /// what was said once must stay as it is, down to the letter. So things are only ever added at the end. Any thread but
    /// that of the interface, one at a time.
    /// </summary>
    abstract class Talk
    {
        /// <summary>A service that is too busy is asked again so many times.</summary>
        const int Tries = 4;
        /// <summary>Nobody waits longer than that for it (seconds).</summary>
        const double Patience = 60;

        protected readonly List<object> history = new List<object>();
        protected readonly string rules;
        protected readonly List<object> tools;
        public readonly Mind Mind;
        /// <summary>US dollars so far; 0 if it costs nothing extra</summary>
        public double Cost { get; protected set; }
        /// <summary>It has ended in the middle: the next wish needs a new conversation.</summary>
        public bool IsBroken { get; private set; }

        /// <param name="tools">As claude.tools.json has them: name, description, inputSchema</param>
        protected Talk(Mind mind, string rules, List<object> tools)
        {
            Mind = mind;
            this.rules = rules;
            this.tools = tools;
        }

        /// <summary>What the user wishes, or something that is to be known for it</summary>
        public abstract void Say(string words);

        /// <summary>What came of the calls in the last reply: all of them, in the same order.</summary>
        public abstract void Give(List<Outcome> outcomes);

        protected abstract Reply AskOnce(Action<string> writes, CancellationToken cancel);

        /// <summary>Throws RefusedException, NoAnswerException or OperationCanceledException; then the conversation is over.</summary>
        /// <param name="writes">What it has written so far; it begins again if the connection was lost.</param>
        public Reply Ask(Action<string> writes, CancellationToken cancel)
        {
            if (IsBroken) throw new InvalidOperationException("this conversation is over");
            IsBroken = true;
            for (int tried = 1; ; tried++)
            {
                double wait = 1 << tried;
                try
                {
                    Reply reply = AskOnce(writes, cancel);
                    IsBroken = reply.End == ReplyEnd.Cut || reply.End == ReplyEnd.Refused;
                    return reply;
                }
                catch (NoAnswerException)
                {
                    if (tried >= Tries) throw;
                }
                catch (RefusedException e)
                {
                    if (tried >= Tries || !IsBusy(e) || e.Wait > Patience) throw;
                    wait = Math.Max(wait, e.Wait ?? 0);
                }
                if (cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(Hurry ? 0 : wait))) cancel.ThrowIfCancellationRequested();
            }
        }

        /// <summary>For tests: they do not wait.</summary>
        internal static bool Hurry;

        /// <summary>Whether it may work in a moment. Who has no money left does not get any by asking again.</summary>
        static bool IsBusy(RefusedException e)
        {
            if (e.IsFinal || e.IsLimit) return false;
            switch (e.Code)
            {
                case "credit_balance_exhausted": case "insufficient_quota": case "billing_not_active":
                case "subscription_sharing_usage_limit_exceeded": return false;
                case "server_is_overloaded": case "server_error": case "slow_down": case "rate_limit_exceeded": return true;
            }
            if (e.Type == "insufficient_quota") return false;
            return e.Is("overloaded_error") || e.Is("api_error") || e.Is("rate_limit_error") || e.Is("timeout_error")
                || e.Status == 408 || e.Status == 429 || e.Status >= 500;
        }

        protected static Dictionary<string, object> Object(params object[] namesAndValues)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < namesAndValues.Length; i += 2) d[(string)namesAndValues[i]] = namesAndValues[i + 1];
            return d;
        }

        protected static Dictionary<string, object> Fields(string json)
        {
            try
            {
                // Without any fields some write nothing at all.
                return string.IsNullOrWhiteSpace(json) ? new Dictionary<string, object>() : Json.Parse(json) as Dictionary<string, object>;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
