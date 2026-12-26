using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Authentication;
using System.Text;

namespace FastASS.Tests
{
    /// <summary>Два узла в одном процессе обмениваются по настоящему TLS через loopback.</summary>
    static class Program
    {
        static int failed;

        static void Check(string name, bool ok)
        {
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
            if (!ok) failed++;
        }

        static string SendError(Action a)
        {
            try { a(); return null; } catch (SendException e) { return e.Message; }
        }

        static HttpResult Post(Node to, string path, string[] headers, string body)
        {
            var b = Encoding.UTF8.GetBytes(body);
            return HttpClientLite.Post("127.0.0.1", to.Port, to.Config.Fingerprint, path, headers, new MemoryStream(b), b.Length, 2000);
        }

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            var root = Path.Combine(Path.GetTempPath(), "fastass-test-" + Guid.NewGuid().ToString("N"));
            try { Run(root); }
            finally { try { Directory.Delete(root, true); } catch (IOException) { } }
            Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
            return failed == 0 ? 0 : 1;
        }

        static void Run(string root)
        {
            // разные UDP-порты, потому что оба узла на одной машине
            var pc = new Node(Path.Combine(root, "pc"), 47921);
            var phone = new Node(Path.Combine(root, "phone"), 47922);
            pc.Start(0);
            phone.Start(0);

            // сопряжение
            var qr = pc.BeginPairing();
            var q = FormData.Decode(qr.Substring(qr.IndexOf('?') + 1));
            Check("QR содержит отпечаток и порт", q["f"] == pc.Config.Fingerprint && q["p"] == pc.Port.ToString());
            string PairBody(string code) => FormData.Encode("code", code, "id", phone.Config.Id, "name", "Тест & Телефон",
                "port", phone.Port.ToString(), "fp", phone.Config.Fingerprint);
            Check("неверный код отклонён", Post(pc, "/v1/pair", new string[0], PairBody("0000")).Status == 401);
            var r = Post(pc, "/v1/pair", new string[0], PairBody(q["c"]));
            Check("сопряжение", r.Status == 200 && r.Fields.Get("token").Length == 64);
            Check("код одноразовый", Post(pc, "/v1/pair", new string[0], PairBody(q["c"])).Status == 401);
            phone.Config.PutPeer(new Peer
            {
                Id = r.Fields["id"], Name = r.Fields["name"], Token = r.Fields["token"],
                Fingerprint = pc.Config.Fingerprint, Host = "127.0.0.1", Port = pc.Port
            });
            var toPhone = pc.Config.Peers.Single();
            var toPc = phone.Config.Peers.Single();
            Check("имя с кириллицей и &", toPhone.Name == "Тест & Телефон");

            var q2 = FormData.Decode(pc.BeginPairing().Split('?')[1]);
            for (int i = 0; i < 5; i++) Post(pc, "/v1/pair", new string[0], PairBody("bad"));
            Check("после 5 ошибок код сгорает", Post(pc, "/v1/pair", new string[0], PairBody(q2["c"])).Status == 401);

            // обмен
            var text = "Привет 👋\nстрока 2 + & = %";
            pc.SendText(toPhone, text);
            Check("текст ПК -> телефон", phone.Inbox.Newest()[0].ReadText() == text);
            phone.SendText(toPc, text);
            Check("текст телефон -> ПК", pc.Inbox.Newest()[0].ReadText() == text);

            var big = new byte[30 * 1024 * 1024 + 123];
            new Random(1).NextBytes(big);
            var file = Path.Combine(root, "Отчёт №1 (финал).pdf");
            File.WriteAllBytes(file, big);
            double last = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            phone.SendFile(toPc, file, p => last = p);
            var got = pc.Inbox.Newest()[0];
            Check("файл 30 МБ без искажений (" + sw.ElapsedMilliseconds + " мс)",
                got.Name == "Отчёт №1 (финал).pdf" && File.ReadAllBytes(got.DataPath).SequenceEqual(big) && last == 1);

            var saved = pc.Inbox.Save(got, Path.Combine(root, "saved"));
            Check("сохранение переносит из кэша", File.Exists(saved) && !pc.Inbox.Newest().Contains(got) && !Directory.Exists(got.Dir));

            // кэш
            for (int i = 1; i <= 7; i++) phone.SendText(toPc, "n" + i);
            Check("в кэше последние 5", string.Join(",", pc.Inbox.Newest().Select(x => x.ReadText())) == "n7,n6,n5,n4,n3");
            Check("на диске тоже 5", Directory.GetDirectories(Path.Combine(root, "pc", "inbox")).Length == 5);
            Check("сохранённое не удалено", File.Exists(saved));
            Check("кэш переживает перезапуск", new Inbox(Path.Combine(root, "pc", "inbox")).Newest().Select(x => x.ReadText()).First() == "n7");
            Check("история не длиннее 10", pc.History().Length == 10);

            var gone = pc.Inbox.Newest()[1];
            pc.Inbox.Remove(gone);
            Check("удаление убирает только выбранное", !Directory.Exists(gone.Dir) && pc.Inbox.Newest().Length == 4 && File.Exists(saved));

            // безопасность
            var auth = new[] { "X-From", phone.Config.Id, "Authorization", "Bearer wrong", "X-Kind", "text", "X-Name", "t" };
            Check("чужой токен отклонён", Post(pc, "/v1/item", auth, "x").Status == 401);
            Check("без токена отклонён", Post(pc, "/v1/item", new string[0], "x").Status == 401);
            var pinned = false;
            try { HttpClientLite.Post("127.0.0.1", pc.Port, new string('0', 64), "/v1/hello", new string[0], Stream.Null, 0, 2000); }
            catch (AuthenticationException) { pinned = true; }
            Check("подменённый сертификат отклонён", pinned);
            Check("пути в имени вырезаны", Inbox.SafeName("..\\..\\Windows\\a.exe") == "a.exe" && Inbox.SafeName("../../x") == "x");
            Check("служебные имена", Inbox.SafeName("CON.txt") == "_CON.txt" && Inbox.SafeName("..") == "file" && Inbox.SafeName("a:b?.txt") == "a_b_.txt");

            // смена порта/адреса
            Check("поиск находит устройство", new Node(Path.Combine(root, "x"), 47921).Discover(pc.Config.Id, 2000)?.Port == pc.Port);
            int asked = 0; // узел отвечает с нескольких адресов ПК: первый ответ отвергаем, второй должен подойти
            Check("поиск не сдаётся на плохом ответе", new Node(Path.Combine(root, "y"), 47922).Discover(phone.Config.Id, 2000, ep => ++asked == 2) != null);
            Check("поиск чужого id молчит", pc.Discover(new string('a', 32), 400) == null);

            // перезапуск и отвязка
            var again = Config.Load(Path.Combine(root, "pc"));
            Check("настройки и сертификат сохраняются", again.Fingerprint == pc.Config.Fingerprint && again.Peers.Length == 1);
            pc.Config.RemovePeer(phone.Config.Id);
            Check("отвязанный получает понятную ошибку", (SendError(() => phone.SendText(toPc, "x")) ?? "").Contains("отвязано"));
            pc.Dispose();
            L.Use("en");
            Check("ошибка по-английски", (SendError(() => phone.SendText(toPc, "x")) ?? "").EndsWith("is offline"));
            L.Use("ru");
            Check("выключенный: не в сети", (SendError(() => phone.SendText(toPc, "x")) ?? "").Contains("не в сети"));
            phone.Dispose();
        }
    }
}
