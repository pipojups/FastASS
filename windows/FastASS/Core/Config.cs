using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace FastASS
{
    [DataContract]
    public sealed class Peer
    {
        [DataMember] public string Id;
        [DataMember] public string Name;
        [DataMember] public string Fingerprint;
        [DataMember] public string Token;
        [DataMember] public string Host;
        [DataMember] public int Port;
        public override string ToString() => Name;
    }

    /// <summary>Настройки, связанные устройства и сертификат. На диске зашифрованы DPAPI текущего пользователя.</summary>
    [DataContract]
    public sealed class Config
    {
        [DataMember] public string Id;
        [DataMember] public string Name;
        [DataMember] public string LastPeer;
        [DataMember] public string Lang; // "ru", "en" или null: как в Windows
        [DataMember] public string Theme; // glass, black, white, clear, photo
        [DataMember] public int Accent;
        [DataMember] public bool AutoCopy;
        [DataMember] public string SaveDir; // null: Загрузки\FastASS
        [DataMember] List<Peer> peers = new List<Peer>();
        [DataMember] byte[] pfx;

        static readonly object Gate = new object(); // DataContract не вызывает инициализаторы полей, поэтому static
        string path;

        public X509Certificate2 Certificate { get; private set; }
        public string Fingerprint { get; private set; }

        public static Config Load(string dir)
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "config.bin");
            Config c = null;
            if (File.Exists(file))
            {
                try
                {
                    var json = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                    using (var ms = new MemoryStream(json))
                        c = (Config)new DataContractJsonSerializer(typeof(Config)).ReadObject(ms);
                }
                catch (Exception e) when (e is CryptographicException || e is SerializationException)
                {
                    File.Copy(file, file + ".bad", true); // повреждённый файл не затираем молча
                }
            }
            if (c == null)
                c = new Config { Id = Crypto.RandomHex(16), Name = Environment.MachineName, pfx = Crypto.NewCertificate() };
            c.path = file;
            c.Certificate = new X509Certificate2(c.pfx, "", X509KeyStorageFlags.UserKeySet);
            c.Fingerprint = Crypto.Fingerprint(c.Certificate);
            c.Save();
            return c;
        }

        public void Save()
        {
            lock (Gate)
                using (var ms = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(Config)).WriteObject(ms, this);
                    var tmp = path + ".tmp";
                    File.WriteAllBytes(tmp, ProtectedData.Protect(ms.ToArray(), null, DataProtectionScope.CurrentUser));
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                }
        }

        public Peer[] Peers { get { lock (Gate) return peers.ToArray(); } }
        public Peer FindPeer(string id) { lock (Gate) return peers.FirstOrDefault(p => p.Id == id); }

        public void PutPeer(Peer p)
        {
            lock (Gate) { peers.RemoveAll(x => x.Id == p.Id); peers.Add(p); LastPeer = p.Id; }
            Save();
        }

        public void RemovePeer(string id)
        {
            lock (Gate) peers.RemoveAll(x => x.Id == id);
            Save();
        }

        public void SetAddress(Peer p, string host, int port)
        {
            lock (Gate)
            {
                if (p.Host == host && p.Port == port) return;
                p.Host = host; p.Port = port;
            }
            Save();
        }
    }

    public static class Crypto
    {
        public static string RandomHex(int bytes)
        {
            var b = new byte[bytes];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Hex(b);
        }

        public static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static string Fingerprint(X509Certificate cert)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(cert.GetRawCertData()));
        }

        /// <summary>Сравнение за постоянное время.</summary>
        public static bool Same(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        public static byte[] NewCertificate()
        {
            using (var rsa = new RSACng(2048))
            {
                // Имя нейтральное: сертификат виден всем в сети.
                var req = new CertificateRequest("CN=device", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(30)))
                    return cert.Export(X509ContentType.Pfx, "");
            }
        }
    }
}
