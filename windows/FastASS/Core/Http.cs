using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace FastASS
{
    /// <summary>key=value&amp;key=value с percent-encoding.</summary>
    public static class FormData
    {
        public static string Encode(params string[] kv)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < kv.Length; i += 2)
            {
                if (i > 0) sb.Append('&');
                sb.Append(kv[i]).Append('=').Append(Uri.EscapeDataString(kv[i + 1] ?? ""));
            }
            return sb.ToString();
        }

        public static Dictionary<string, string> Decode(string s)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in s.Trim().Split('&'))
            {
                int i = part.IndexOf('=');
                if (i > 0) d[part.Substring(0, i)] = Uri.UnescapeDataString(part.Substring(i + 1));
            }
            return d;
        }

        public static string Get(this Dictionary<string, string> d, string key) =>
            d.TryGetValue(key, out var v) ? v : "";
    }

    public sealed class HttpMessage
    {
        public string StartLine;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public long Length;
        public Stream Body;

        /// <summary>Читает заголовки. Поток должен быть буферизован.</summary>
        public static HttpMessage Read(Stream s)
        {
            var lines = new List<string>();
            var sb = new StringBuilder();
            int total = 0;
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                if (++total > 16384) throw new InvalidDataException("заголовки слишком длинные");
                if (b == '\r') continue;
                if (b != '\n') { sb.Append((char)b); continue; }
                if (sb.Length == 0) break;
                lines.Add(sb.ToString());
                sb.Clear();
            }
            if (lines.Count == 0) throw new InvalidDataException("пустой запрос");
            var m = new HttpMessage { StartLine = lines[0], Body = s };
            for (int i = 1; i < lines.Count; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c > 0) m.Headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
            }
            if (!long.TryParse(m.Headers.Get("Content-Length"), out m.Length) || m.Length < 0)
                throw new InvalidDataException("нет Content-Length");
            return m;
        }

        public string ReadSmallBody()
        {
            if (Length > 16384) throw new InvalidDataException("тело слишком большое");
            var buf = new byte[Length];
            int got = 0;
            while (got < buf.Length)
            {
                int n = Body.Read(buf, got, buf.Length - got);
                if (n <= 0) throw new EndOfStreamException();
                got += n;
            }
            return Encoding.UTF8.GetString(buf);
        }
    }

    public sealed class HttpResult
    {
        public int Status;
        public Dictionary<string, string> Fields;
    }

    public static class HttpClientLite
    {
        /// <summary>POST по TLS. Если отпечаток сертификата не совпал, соединение рвётся до отправки данных.</summary>
        public static HttpResult Post(string host, int port, string fingerprint, string path,
            string[] headers, Stream body, long length, int connectMs, Action<long> progress = null)
        {
            using (var tcp = new TcpClient(AddressFamily.InterNetwork))
            {
                var connect = tcp.BeginConnect(host, port, null, null);
                if (!connect.AsyncWaitHandle.WaitOne(connectMs)) throw new IOException("нет ответа");
                tcp.EndConnect(connect);
                tcp.NoDelay = true;
                tcp.ReceiveTimeout = 10000;
                tcp.SendTimeout = 30000;
                using (var ssl = new SslStream(tcp.GetStream(), false,
                    (s, cert, chain, err) => cert != null && Crypto.Same(Crypto.Fingerprint(cert), fingerprint)))
                {
                    ssl.AuthenticateAsClient("device", null, SslProtocols.Tls12, false);
                    var head = new StringBuilder("POST ").Append(path).Append(" HTTP/1.1\r\nHost: device\r\nConnection: close\r\n");
                    for (int i = 0; i < headers.Length; i += 2) head.Append(headers[i]).Append(": ").Append(headers[i + 1]).Append("\r\n");
                    head.Append("Content-Length: ").Append(length).Append("\r\n\r\n");
                    var hb = Encoding.ASCII.GetBytes(head.ToString());
                    ssl.Write(hb, 0, hb.Length);

                    var buf = new byte[65536];
                    long sent = 0;
                    while (sent < length)
                    {
                        int n = body.Read(buf, 0, (int)Math.Min(buf.Length, length - sent));
                        if (n <= 0) throw new EndOfStreamException("файл изменился во время отправки");
                        ssl.Write(buf, 0, n);
                        sent += n;
                        progress?.Invoke(sent);
                    }
                    ssl.Flush();
                    tcp.ReceiveTimeout = 30000;
                    var r = HttpMessage.Read(new BufferedStream(ssl));
                    var status = r.StartLine.Split(' ');
                    if (status.Length < 2 || !int.TryParse(status[1], out var code)) throw new InvalidDataException("плохой ответ");
                    return new HttpResult { Status = code, Fields = FormData.Decode(r.ReadSmallBody()) };
                }
            }
        }
    }
}
