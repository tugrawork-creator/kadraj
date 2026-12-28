using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.Claude
{
    /// <summary>A request that cannot be carried out at all: the protocol has numbers for that.</summary>
    sealed class McpError : Exception
    {
        public readonly int Code;
        public readonly Dictionary<string, object> Details;

        public McpError(int code, string message, Dictionary<string, object> details = null) : base(message)
        {
            Code = code;
            Details = details;
        }
    }

    /// <summary>
    /// Lets Claude work with the recordings, or any other program that speaks MCP (Model Context Protocol). That program
    /// starts "Kadraj mcp", writes its requests to the standard input and reads the answers from the standard output, one
    /// JSON text per line. The server ends when the input ends. It listens to nobody else, and nothing goes over the network.
    /// </summary>
    sealed class McpServer
    {
        /// <summary>Without dashes: PowerShell and the "claude" command keep those for themselves.</summary>
        public const string Command = "mcp";

        /// <summary>Since this version every request stands for itself and says which version it speaks.</summary>
        const string Current = "2026-07-28";
        /// <summary>Before, both sides agreed on one at the beginning ("initialize"). Newest first.</summary>
        static readonly string[] Older = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
        const string Field = "io.modelcontextprotocol/";

        const int NotJson = -32700, NotARequest = -32600, UnknownMethod = -32601, WrongParameters = -32602, OwnFault = -32603, UnsupportedVersion = -32022;
        /// <summary>How long others may keep what was said about the server and its tools: they only change with an update (milliseconds).</summary>
        const int Keeps = 3600000;
        /// <summary>Between two messages about the progress of something (milliseconds).</summary>
        const int ProgressInterval = 300;

        readonly Stream output;
        readonly object writing = new object();
        readonly string instructions = Resources.Text("claude.instructions.txt").Replace("\r\n", "\n").Trim();
        readonly List<object> tools = Tools();
        readonly Toolbox toolbox = new Toolbox();
        /// <summary>What is being worked on, by the id of the request.</summary>
        readonly Dictionary<string, CancellationTokenSource> running = new Dictionary<string, CancellationTokenSource>();

        McpServer(Stream output)
        {
            this.output = output;
        }

        /// <summary>What Claude is told about the tools. The Mac has the same ones; what only this program can do is added here.</summary>
        public static List<object> Tools()
        {
            List<object> tools = (List<object>)Json.Parse(Resources.Text("claude.tools.json"));
            foreach (Dictionary<string, object> tool in tools)
                if ((string)tool["name"] == "edit_recording")
                {
                    Dictionary<string, object> properties = (Dictionary<string, object>)((Dictionary<string, object>)tool["inputSchema"])["properties"];
                    properties["character"] = new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object>(EditPlan.Characters()) },
                        { "description", "An animated figure in place of the camera, for somebody who does not want to show their face: it speaks with the recorded voice and looks at the mouse. "
                            + EditPlan.DescribeCharacters() + ". own, own 2 ... are those that the user has drawn, list_recordings tells which ones there are. none: the camera again, or nobody. "
                            + "camera says where it is seen, as with a real one. Only if the user wants one." }
                    };
                    ((Dictionary<string, object>)((Dictionary<string, object>)properties["subtitles"])["properties"])["style"] = StylesOfSubtitles();
                    properties["character_card"] = new Dictionary<string, object>
                    {
                        { "type", "boolean" },
                        { "description", "false: the character has no coloured card behind it. It then stands in front of the recording itself, in a lower corner on the edge of the video, as in many streams. "
                            + "Beside the recording, or where it fills the picture, it has its card in any case. true at first." }
                    };
                }
            return tools;
        }

        static object StylesOfSubtitles()
        {
            return new Dictionary<string, object>
            {
                { "type", "string" }, { "enum", new List<object>(SubtitleDesign.All.Select(d => d.Id)) },
                { "description", "A finished look: letters, edge, colours, movement, and how much is shown at once. classic, plain: two calm lines. highlighted, lively: the spoken word in another colour. "
                    + "pop: large capitals, each word jumps out as it is said. karaoke: the words fill with colour. boxed: the spoken word in a coloured box. one word: one at a time, large. "
                    + "esports: slanted with a hard shadow. comic: comic letters with a thick edge, words hop. typewriter: words come as they are said. headline: dark capitals on a yellow plate. "
                    + "For short vertical clips lively, pop, boxed or one word; for lessons classic or highlighted. look and length change that of the style." }
            };
        }

        /// <summary>The sign that a process only answers questions here. It may go on for days, also when Kadraj was renewed meanwhile.</summary>
        static string SignOf(int process)
        {
            return @"Local\Kadraj.Claude." + process;
        }

        public static bool IsServer(int process)
        {
            EventWaitHandle sign;
            if (!EventWaitHandle.TryOpenExisting(SignOf(process), out sign)) return false;
            sign.Dispose();
            return true;
        }

        /// <summary>Answers until the input ends.</summary>
        public static int Run()
        {
            using (Process me = Process.GetCurrentProcess())
            using (new EventWaitHandle(false, EventResetMode.ManualReset, SignOf(me.Id))) return Answer();
        }

        static int Answer()
        {
            Encoding plain = new UTF8Encoding(false);
            // Only messages may go to the standard output. Whatever else the program prints goes to the other one.
            Console.SetOut(new StreamWriter(Console.OpenStandardError(), plain) { AutoFlush = true });
            McpServer server = new McpServer(Console.OpenStandardOutput());
            using (StreamReader input = new StreamReader(Console.OpenStandardInput(), plain))
            {
                string line;
                while ((line = input.ReadLine()) != null) if (line.Trim().Length > 0) server.Receive(line);
            }
            server.Stop();
            return 0;
        }

        // ------------------------------------------------------------------ Receiving

        void Receive(string line)
        {
            object json;
            try
            {
                json = Json.Parse(line);
            }
            catch (FormatException)
            {
                Send(Failure(null, new McpError(NotJson, "This line is not JSON.")));
                return;
            }
            // For a while several messages could come at once.
            List<object> several = json as List<object>;
            if (several == null) Receive(json as Dictionary<string, object>);
            else foreach (object one in several) Receive(one as Dictionary<string, object>);
        }

        void Receive(Dictionary<string, object> message)
        {
            object id = Get(message, "id");
            string method = Get(message, "method") as string;
            if (method == null)
            {
                // An answer is nothing to worry about, though this server never asks.
                if (Get(message, "result") == null && Get(message, "error") == null) Send(Failure(id, new McpError(NotARequest, "This is not a request.")));
                return;
            }
            Dictionary<string, object> parameters = Get(message, "params") as Dictionary<string, object> ?? new Dictionary<string, object>();
            if (id == null)
            {
                if (method == "notifications/cancelled") Cancel(Get(parameters, "requestId"));
                return;
            }
            try
            {
                Dictionary<string, object> meta = Get(parameters, "_meta") as Dictionary<string, object>;
                bool isCurrent = IsCurrent(method, meta);
                if (method == "tools/call") Begin(id, parameters, Get(meta, "progressToken"), isCurrent);
                else Send(Success(id, Answer(method, parameters, isCurrent), isCurrent));
            }
            catch (McpError e)
            {
                Send(Failure(id, e));
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                Send(Failure(id, new McpError(OwnFault, "Kadraj ran into a problem: " + e.Message)));
            }
        }

        static object Get(Dictionary<string, object> from, string key)
        {
            object value;
            return from != null && from.TryGetValue(key, out value) ? value : null;
        }

        /// <summary>Whether a request comes from a program of the present kind, which says so in each of them.</summary>
        static bool IsCurrent(string method, Dictionary<string, object> meta)
        {
            object version = Get(meta, Field + "protocolVersion");
            if (version == null)
            {
                if (method != "server/discover") return false;
                throw new McpError(WrongParameters, "_meta has to contain " + Field + "protocolVersion.");
            }
            if (version as string != Current)
                throw new McpError(UnsupportedVersion, "Unsupported protocol version", new Dictionary<string, object> { { "supported", new List<object> { Current } }, { "requested", version } });
            if (!(Get(meta, Field + "clientCapabilities") is Dictionary<string, object>))
                throw new McpError(WrongParameters, "_meta has to contain " + Field + "clientCapabilities.");
            return true;
        }

        // ------------------------------------------------------------------ Answering

        static Dictionary<string, object> Myself
        {
            get { return new Dictionary<string, object> { { "name", "kadraj" }, { "title", "Kadraj" }, { "version", UpdateChecker.CurrentVersion } }; }
        }

        Dictionary<string, object> Answer(string method, Dictionary<string, object> parameters, bool isCurrent)
        {
            Dictionary<string, object> answer = new Dictionary<string, object>(), abilities = new Dictionary<string, object> { { "tools", new Dictionary<string, object>() } };
            if (method == "tools/list") answer["tools"] = tools;
            else if (isCurrent && method == "server/discover")
            {
                answer["supportedVersions"] = new List<object> { Current };
                answer["capabilities"] = abilities;
                answer["instructions"] = instructions;
            }
            else if (!isCurrent && method == "initialize")
            {
                string asked = Get(parameters, "protocolVersion") as string;
                answer["protocolVersion"] = Array.IndexOf(Older, asked) >= 0 ? asked : Older[0];
                answer["capabilities"] = abilities;
                answer["serverInfo"] = Myself;
                answer["instructions"] = instructions;
            }
            else if (isCurrent || method != "ping") throw new McpError(UnknownMethod, "Unknown method: " + method);
            if (!isCurrent) return answer;
            answer["ttlMs"] = Keeps;
            answer["cacheScope"] = "public";
            return answer;
        }

        static Dictionary<string, object> Success(object id, Dictionary<string, object> result, bool isCurrent)
        {
            if (isCurrent)
            {
                result["resultType"] = "complete";
                result["_meta"] = new Dictionary<string, object> { { Field + "serverInfo", Myself } };
            }
            return new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "result", result } };
        }

        /// <param name="id">Null if it could not be read; then it is left out.</param>
        static Dictionary<string, object> Failure(object id, McpError e)
        {
            Dictionary<string, object> error = new Dictionary<string, object> { { "code", e.Code }, { "message", e.Message }, { "data", e.Details } };
            return new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "error", error } };
        }

        void Send(Dictionary<string, object> message)
        {
            byte[] line = new UTF8Encoding(false).GetBytes(Json.Write(message, false) + "\n");
            lock (writing)
            {
                try
                {
                    output.Write(line, 0, line.Length);
                    output.Flush();
                }
                catch (IOException) { }         // nobody is there any more; then the input ends as well
            }
        }

        // ------------------------------------------------------------------ Working

        static string KeyOf(object id)
        {
            return (id is string ? "s" : "n") + Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Tools take their time, and meanwhile others can be called.</summary>
        void Begin(object id, Dictionary<string, object> parameters, object progressToken, bool isCurrent)
        {
            string name = Get(parameters, "name") as string, key = KeyOf(id);
            if (!toolbox.Has(name)) throw new McpError(WrongParameters, "Unknown tool: " + name);
            object given = Get(parameters, "arguments") ?? new Dictionary<string, object>();
            Dictionary<string, object> arguments = given as Dictionary<string, object>;
            if (arguments == null) throw new McpError(WrongParameters, "arguments has to be an object.");
            CancellationTokenSource cancel = new CancellationTokenSource();
            lock (running) running[key] = cancel;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> result = Work(name, arguments, ProgressFor(progressToken), cancel.Token);
                lock (running) running.Remove(key);
                // Whoever has cancelled a request does not want to hear of it again.
                if (!cancel.IsCancellationRequested) Send(Success(id, result, isCurrent));
            });
        }

        Dictionary<string, object> Work(string name, Dictionary<string, object> arguments, Action<double, string> progress, CancellationToken cancel)
        {
            string problem;
            try
            {
                return new Dictionary<string, object> { { "content", toolbox.Call(name, arguments, progress, cancel) }, { "isError", false } };
            }
            catch (OperationCanceledException)
            {
                problem = "This was cancelled.";
            }
            catch (UserException e)
            {
                problem = e.Message;
            }
            catch (Exception e)
            {
                CrashLog.Write(e);
                problem = "Kadraj ran into a problem: " + e.Message;
            }
            return new Dictionary<string, object> { { "content", new List<object> { Toolbox.Words(problem) } }, { "isError", true } };
        }

        /// <summary>Says how far something is, if somebody wants to know, and not more often than is useful.</summary>
        Action<double, string> ProgressFor(object token)
        {
            if (token == null) return delegate { };
            Stopwatch last = new Stopwatch();
            double told = -1;
            return delegate(double part, string what)
            {
                lock (last)
                {
                    double percent = Math.Floor(Maths.Clamp(part, 0, 1) * 100);
                    if (percent <= told || last.IsRunning && last.ElapsedMilliseconds < ProgressInterval) return;
                    told = percent;
                    last.Restart();
                    Send(new Dictionary<string, object>
                    {
                        { "jsonrpc", "2.0" }, { "method", "notifications/progress" },
                        { "params", new Dictionary<string, object> { { "progressToken", token }, { "progress", percent }, { "total", 100 }, { "message", what } } }
                    });
                }
            };
        }

        void Cancel(object id)
        {
            if (id == null) return;
            CancellationTokenSource cancel;
            lock (running) if (running.TryGetValue(KeyOf(id), out cancel)) cancel.Cancel();
        }

        /// <summary>Nobody reads the answers any more: what is under way ends, and puts away what it has begun.</summary>
        void Stop()
        {
            lock (running) foreach (CancellationTokenSource cancel in running.Values) cancel.Cancel();
            toolbox.Dispose();
            for (Stopwatch waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < 5000; Thread.Sleep(20)) lock (running) if (running.Count == 0) return;
        }
    }
}
