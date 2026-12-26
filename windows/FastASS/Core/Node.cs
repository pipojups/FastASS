using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FastASS
{
    public sealed class SendException : Exception { public SendException(string m) : base(m) { } }

    /// <summary>Сервер, клиент, сопряжение и поиск. Без интерфейса.</summary>
    public sealed class Node : IDisposable
    {
        public const int DefaultPort = 47820, DefaultUdp = 47821;
        const long MaxText = 1024 * 1024;

        public readonly Config Config;
        public readonly Inbox Inbox;
        readonly string dir;
        readonly int udpPort;
        readonly SemaphoreSlim slots = new SemaphoreSlim(16);
        readonly LinkedList<HistoryEntry> history = new LinkedList<HistoryEntry>();
        readonly object pairGate = new object();
        TcpListener tcp;
        UdpClient udp;
        volatile bool stopped;
        string pairCode;
        DateTime pairUntil;
        int pairFails;

        /// <summary>События приходят из фоновых потоков.</summary>
        public event Action<Item> Received;
        public event Action<Peer> Paired;

        public int Port { get; private set; }

        public readonly string Home;

        public Node(string dir, int udpPort = DefaultUdp)
        {
            this.dir = dir;
            this.udpPort = udpPort;
            Home = dir;
            Config = Config.Load(dir);
            Inbox = new Inbox(Path.Combine(dir, "inbox"));
        }

        public void Start(int port = DefaultPort)
        {
            try { tcp = new TcpListener(IPAddress.Any, port); tcp.Start(); }
            catch (SocketException) { tcp = new TcpListener(IPAddress.Any, 0); tcp.Start(); }
            Port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            Task.Run(AcceptLoop);
            try
            {
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.IOControl(unchecked((int)0x9800000C), new byte[4], null); // не падать от ICMP "порт недоступен"
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, udpPort));
                Task.Run(UdpLoop);
            }
            catch (SocketException) { udp = null; } // без поиска, но по известным адресам работает
        }

        public void Dispose()
        {
            stopped = true;
            tcp?.Stop();
            udp?.Close();
        }

        public HistoryEntry[] History() { lock (history) return history.ToArray(); }

        void AddHistory(bool outgoing, string kind, string name, string peer)
        {
            lock (history)
            {
                history.AddFirst(new HistoryEntry { Time = DateTime.Now, Outgoing = outgoing, Kind = kind, Name = name, Peer = peer });
                while (history.Count > 10) history.RemoveLast();
            }
        }

        // ---------- сервер ----------

        async Task AcceptLoop()
        {
            while (!stopped)
            {
                try
                {
                    await slots.WaitAsync();
                    TcpClient c;
                    try { c = await tcp.AcceptTcpClientAsync(); }
                    catch { slots.Release(); throw; }
                    _ = Task.Run(() =>
                    {
                        try { Serve(c); }
                        catch (Exception e) when (e is IOException || e is AuthenticationException || e is SocketException ||
                            e is ObjectDisposedException || e is UnauthorizedAccessException || e is InvalidOperationException ||
                            e is System.ComponentModel.Win32Exception) { }
                        finally { c.Close(); slots.Release(); }
                    });
                }
                catch (Exception e) when (e is ObjectDisposedException || e is SocketException || e is InvalidOperationException)
                {
                    if (!stopped) await Task.Delay(500);
                }
            }
        }

        void Serve(TcpClient c)
        {
            c.ReceiveTimeout = 15000;
            c.SendTimeout = 15000;
            var host = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString();
            using (var ssl = new SslStream(c.GetStream(), false))
            {
                ssl.AuthenticateAsServer(Config.Certificate, false, SslProtocols.Tls12, false);
                var req = HttpMessage.Read(new BufferedStream(ssl, 65536));
                int status;
                string body = "";
                try { status = Handle(req, host, out body); }
                catch (InvalidDataException) { status = 400; }
                var bytes = Encoding.UTF8.GetBytes(body ?? "");
                var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " X\r\nConnection: close\r\nContent-Length: " + bytes.Length + "\r\n\r\n");
                ssl.Write(head, 0, head.Length);
                ssl.Write(bytes, 0, bytes.Length);
                ssl.Flush();
            }
        }

        int Handle(HttpMessage req, string host, out string body)
        {
            body = "";
            if (req.StartLine.StartsWith("POST /v1/pair ")) return HandlePair(FormData.Decode(req.ReadSmallBody()), host, out body);

            var peer = Config.FindPeer(req.Headers.Get("X-From"));
            if (peer == null || !Crypto.Same(req.Headers.Get("Authorization"), "Bearer " + peer.Token)) return 401;

            if (req.StartLine.StartsWith("POST /v1/hello "))
            {
                if (!int.TryParse(FormData.Decode(req.ReadSmallBody()).Get("port"), out var port) || port < 1 || port > 65535) return 400;
                Config.SetAddress(peer, host, port);
                return 200;
            }
            if (req.StartLine.StartsWith("POST /v1/item "))
            {
                var kind = req.Headers.Get("X-Kind");
                if (kind != "text" && kind != "photo" && kind != "file") return 400;
                if (kind == "text" && req.Length > MaxText) return 413;
                var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace;
                if (req.Length > free - 200L * 1024 * 1024) return 507;
                var item = Inbox.Receive(req.Body, req.Length, kind, Uri.UnescapeDataString(req.Headers.Get("X-Name")), peer.Name);
                AddHistory(false, kind, kind == "text" ? Preview(item.ReadText()) : item.Name, peer.Name);
                Received?.Invoke(item);
                return 200;
            }
            return 404;
        }

        // ---------- сопряжение ----------

        /// <summary>Возвращает содержимое QR-кода.</summary>
        public string BeginPairing()
        {
            lock (pairGate)
            {
                pairCode = Crypto.RandomHex(16);
                pairUntil = DateTime.UtcNow.AddMinutes(2);
                pairFails = 0;
                return "fastass:1?" + FormData.Encode("h", string.Join(",", LocalAddresses()), "p", Port.ToString(),
                    "f", Config.Fingerprint, "c", pairCode);
            }
        }

        public void CancelPairing() { lock (pairGate) pairCode = null; }

        int HandlePair(Dictionary<string, string> f, string host, out string body)
        {
            body = "";
            var id = f.Get("id");
            var fp = f.Get("fp");
            if (!IsHex(id, 32) || !IsHex(fp, 64) || !int.TryParse(f.Get("port"), out var port) || port < 1 || port > 65535) return 400;
            lock (pairGate)
            {
                if (pairCode == null || DateTime.UtcNow > pairUntil) return 401;
                if (!Crypto.Same(f.Get("code"), pairCode))
                {
                    if (++pairFails >= 5) pairCode = null;
                    return 401;
                }
                pairCode = null;
            }
            var name = f.Get("name").Trim();
            if (name.Length == 0) name = L.T("Телефон", "Phone");
            if (name.Length > 40) name = name.Substring(0, 40);
            var peer = new Peer { Id = id, Name = name, Fingerprint = fp, Token = Crypto.RandomHex(32), Host = host, Port = port };
            Config.PutPeer(peer);
            body = FormData.Encode("id", Config.Id, "name", Config.Name, "token", peer.Token);
            Paired?.Invoke(peer);
            return 200;
        }

        static bool IsHex(string s, int len) => s.Length == len && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

        // ---------- отправка ----------

        public void SendText(Peer peer, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > MaxText) throw new SendException(L.T("Текст больше 1 МБ, отправь его файлом", "The text is over 1 MB, send it as a file"));
            using (var ms = new MemoryStream(bytes)) Send(peer, "text", "text", ms, bytes.Length, null, Preview(text));
        }

        public void SendFile(Peer peer, string path, Action<double> progress = null)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    Send(peer, IsPhoto(path) ? "photo" : "file", Path.GetFileName(path), f, f.Length, progress, Path.GetFileName(path));
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is FileNotFoundException || e is DirectoryNotFoundException)
            {
                throw new SendException(L.T("Не удалось открыть файл", "Couldn't open the file"));
            }
        }

        public static bool IsPhoto(string name) =>
            new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".heic" }.Contains(Path.GetExtension(name).ToLowerInvariant());

        public void Send(Peer peer, string kind, string name, Stream body, long length, Action<double> progress, string label)
        {
            EnsureReachable(peer);
            HttpResult r;
            try
            {
                r = HttpClientLite.Post(peer.Host, peer.Port, peer.Fingerprint, "/v1/item",
                    Auth(peer).Concat(new[] { "X-Kind", kind, "X-Name", Uri.EscapeDataString(name) }).ToArray(),
                    body, length, 3000, sent => progress?.Invoke(length == 0 ? 1 : (double)sent / length));
            }
            catch (Exception e) when (IsNetwork(e)) { throw new SendException(L.T("Связь оборвалась, файл не дошёл", "Connection lost, the file didn't arrive")); }
            Check(r, peer);
            Config.LastPeer = peer.Id;
            AddHistory(true, kind, label, peer.Name);
        }

        string[] Auth(Peer p) => new[] { "X-From", Config.Id, "Authorization", "Bearer " + p.Token };

        static bool IsNetwork(Exception e) => e is IOException || e is SocketException || e is AuthenticationException || e is ObjectDisposedException;

        static void Check(HttpResult r, Peer p)
        {
            if (r.Status == 200) return;
            if (r.Status == 401) throw new SendException(p.Name + L.T(": устройство отвязано, свяжи его заново", ": unlinked, link it again"));
            if (r.Status == 507) throw new SendException(p.Name + L.T(": не хватает места", ": not enough space"));
            throw new SendException(p.Name + L.T(": ошибка ", ": error ") + r.Status);
        }

        /// <summary>Проверяет связь по известному адресу, при неудаче ищет устройство в сети.</summary>
        public void EnsureReachable(Peer peer)
        {
            var r = Hello(peer, peer.Host, peer.Port);
            if (r == null)
            {
                // Перебираем ответы: ответить может и чужой, и недоступный адрес.
                Discover(peer.Id, 3000, ep => (r = Hello(peer, ep.Address.ToString(), ep.Port, 1000)) != null);
                if (r == null) throw new SendException(peer.Name + L.T(" не в сети", " is offline"));
            }
            Check(r, peer);
        }

        HttpResult Hello(Peer peer, string host, int port, int connectMs = 2500)
        {
            if (string.IsNullOrEmpty(host)) return null;
            try
            {
                var b = Encoding.ASCII.GetBytes("port=" + Port);
                var r = HttpClientLite.Post(host, port, peer.Fingerprint, "/v1/hello", Auth(peer), new MemoryStream(b), b.Length, connectMs);
                if (r.Status == 200) Config.SetAddress(peer, host, port);
                return r;
            }
            catch (Exception e) when (IsNetwork(e)) { return null; }
        }

        /// <summary>Сообщает всем связанным устройствам свой адрес: после запуска и смены сети.</summary>
        public void Announce()
        {
            foreach (var p in Config.Peers)
                try { EnsureReachable(p); } catch (SendException) { }
        }

        // ---------- поиск ----------

        async Task UdpLoop()
        {
            while (!stopped)
            {
                try
                {
                    var p = await udp.ReceiveAsync();
                    if (p.Buffer.Length > 100) continue;
                    if (Encoding.ASCII.GetString(p.Buffer) != "FASTASS1 Q " + Config.Id) continue;
                    var a = Encoding.ASCII.GetBytes("FASTASS1 A " + Config.Id + " " + Port);
                    await udp.SendAsync(a, a.Length, p.RemoteEndPoint);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (!stopped) await Task.Delay(200); }
            }
        }

        public IPEndPoint Discover(string id, int timeoutMs, Func<IPEndPoint, bool> accept = null)
        {
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                s.IOControl(unchecked((int)0x9800000C), new byte[4], null);
                s.EnableBroadcast = true;
                s.Bind(new IPEndPoint(IPAddress.Any, 0));
                var q = Encoding.ASCII.GetBytes("FASTASS1 Q " + id);
                var targets = new List<IPAddress> { IPAddress.Broadcast, IPAddress.Loopback };
                foreach (var ip in LocalAddresses().Take(3))
                {
                    var b = IPAddress.Parse(ip).GetAddressBytes();
                    for (int i = 1; i < 256; i++) targets.Add(new IPAddress(new[] { b[0], b[1], b[2], (byte)i }));
                }
                targets.Add(IPAddress.Broadcast);
                // Порциями: если отправить всё разом, сеть захлёбывается и теряет нужный ответ.
                Task.Run(() =>
                {
                    try
                    {
                        for (int i = 0; i < targets.Count; i++)
                        {
                            try { s.SendTo(q, new IPEndPoint(targets[i], udpPort)); } catch (SocketException) { }
                            if (i % 8 == 0) Thread.Sleep(25);
                        }
                    }
                    catch (ObjectDisposedException) { } // ответ уже получен
                });

                var prefix = "FASTASS1 A " + id + " ";
                var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                var buf = new byte[200];
                var tried = new HashSet<IPEndPoint>();
                while (true)
                {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) return null;
                    s.ReceiveTimeout = left;
                    EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    try
                    {
                        int n = s.ReceiveFrom(buf, ref from);
                        var a = Encoding.ASCII.GetString(buf, 0, n);
                        if (a.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(a.Substring(prefix.Length), out var port) && port > 0 && port < 65536)
                        {
                            var ep = new IPEndPoint(((IPEndPoint)from).Address, port);
                            if (tried.Count < 5 && tried.Add(ep) && (accept == null || accept(ep))) return ep;
                        }
                    }
                    catch (SocketException) { }
                }
            }
        }

        /// <summary>IPv4 этого ПК. Сначала сети со шлюзом: обычно это и есть Wi-Fi или кабель.</summary>
        public static string[] LocalAddresses() =>
            NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties())
                .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(p => p.UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254."))
                .Select(a => a.ToString()).Distinct().ToArray();

        static string Preview(string s)
        {
            s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > 60 ? s.Substring(0, 60) + "…" : s;
        }
    }
}
