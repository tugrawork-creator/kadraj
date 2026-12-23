using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Kadraj.App;

namespace Kadraj.Assistant
{
    /// <summary>
    /// Waits for the browser to come back after somebody has signed in there. It can only be reached from this computer, and
    /// takes nothing but the one answer that it waits for.
    /// </summary>
    sealed class Callback : IDisposable
    {
        const string Place = "/auth/callback";
        /// <summary>No browser asks for more (bytes).</summary>
        const int Longest = 32768;

        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly string state;
        readonly ManualResetEvent hasCome = new ManualResetEvent(false);
        readonly object closing = new object();
        bool isClosed;
        Dictionary<string, string> answer;

        /// <param name="state">Only an answer that knows this word is the right one.</param>
        public Callback(string state)
        {
            this.state = state;
            listener.Start();
            Expect();
        }

        public string Address { get { return "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + Place; } }

        public void Dispose()
        {
            lock (closing)
            {
                isClosed = true;
                listener.Stop();
            }
        }

        /// <summary>Lets the next one in.</summary>
        void Expect()
        {
            lock (closing)
            {
                if (isClosed) return;
                try
                {
                    listener.BeginAcceptTcpClient(Accept, null);
                }
                catch (SocketException) { }         // then nobody comes any more, and the user can begin again
            }
        }

        /// <summary>What the browser has brought along; null: nobody came in this time (milliseconds).</summary>
        public Dictionary<string, string> Wait(int patience, CancellationToken cancel)
        {
            if (WaitHandle.WaitAny(new[] { hasCome, cancel.WaitHandle }, patience) == 1) cancel.ThrowIfCancellationRequested();
            return answer;
        }

        void Accept(IAsyncResult result)
        {
            TcpClient client = null;
            try
            {
                client = listener.EndAcceptTcpClient(result);
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { }             // this one has gone again already; the right one may still come
            // Browsers like to open a second connection and say nothing on it. The next one need not wait for that.
            Expect();
            if (client == null) return;
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = client.SendTimeout = 5000;
                    using (NetworkStream s = client.GetStream()) Answer(s, FirstLine(s));
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
        }

        /// <summary>The first line of what the browser asks, read together with all the others; null: it asks for nothing.</summary>
        static string FirstLine(Stream s)
        {
            StringBuilder b = new StringBuilder();
            byte[] block = new byte[4096];
            while (b.Length < Longest)
            {
                int n = s.Read(block, 0, block.Length);
                if (n == 0) break;
                b.Append(Encoding.ASCII.GetString(block, 0, n));
                string all = b.ToString();
                if (all.Contains("\r\n\r\n")) return all.Substring(0, all.IndexOf("\r\n", StringComparison.Ordinal));
            }
            return null;
        }

        void Answer(Stream s, string line)
        {
            if (line == null) return;
            string[] parts = line.Split(' ');
            string wanted = parts.Length == 3 && parts[0] == "GET" ? parts[1] : "";
            int question = wanted.IndexOf('?');
            Dictionary<string, string> fields = question < 0 || wanted.Substring(0, question) != Place ? null : Fields(wanted.Substring(question + 1));
            string known;
            bool isRight = fields != null && fields.TryGetValue("state", out known) && known == state;
            bool isYes = isRight && fields.ContainsKey("code");
            string title = !isRight ? Text.Get("Bu sayfa artık geçerli değil") : isYes ? Text.Get("Tamam, Kadraj'a dönebilirsin") : Text.Get("Giriş yapılmadı"),
                text = !isRight ? Text.Get("Bağlanmak için Kadraj'da yeniden başla.") : Text.Get("Bu sekmeyi kapatabilirsin.");
            byte[] page = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><meta name=color-scheme content=\"dark light\"><title>Kadraj</title>"
                + "<style>body{font:17px/1.5 'Segoe UI',sans-serif;display:grid;place-content:center;min-height:90vh;text-align:center}h1{font-size:28px;margin:0}</style>"
                + "<h1>" + WebUtility.HtmlEncode(title) + "</h1><p>" + WebUtility.HtmlEncode(text) + "</p>");
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (isRight ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + page.Length
                + "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\n"
                + "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nConnection: close\r\n\r\n");
            try
            {
                s.Write(head, 0, head.Length);
                s.Write(page, 0, page.Length);
            }
            finally
            {
                // Whoever has already closed the tab has signed in nevertheless.
                if (isRight && Interlocked.CompareExchange(ref answer, fields, null) == null) hasCome.Set();
            }
        }

        static Dictionary<string, string> Fields(string query)
        {
            Dictionary<string, string> fields = new Dictionary<string, string>();
            foreach (string part in query.Split('&'))
            {
                int middle = part.IndexOf('=');
                if (middle > 0) fields[Uri.UnescapeDataString(part.Substring(0, middle))] = Uri.UnescapeDataString(part.Substring(middle + 1).Replace('+', ' '));
            }
            return fields;
        }
    }
}
