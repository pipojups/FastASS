using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FastASS
{
    public sealed class Item
    {
        public string Id, Kind, Name, From, Dir;
        public DateTime Time;
        public long Size;
        public string DataPath => Path.Combine(Dir, "data");
        public string ReadText() => File.ReadAllText(DataPath, Encoding.UTF8);
    }

    public sealed class HistoryEntry
    {
        public DateTime Time;
        public bool Outgoing;
        public string Kind, Name, Peer;
    }

    /// <summary>Несохранённое: максимум 5 элементов, шестой вытесняет самый старый.</summary>
    public sealed class Inbox
    {
        public const int Max = 5;
        readonly string root;
        readonly List<Item> items = new List<Item>(); // от старых к новым

        public Inbox(string root)
        {
            this.root = root;
            Directory.CreateDirectory(root);
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
            {
                var meta = Path.Combine(dir, "meta");
                var data = Path.Combine(dir, "data");
                if (!File.Exists(meta) || !File.Exists(data)) { TryDelete(dir); continue; } // недокачанное
                var f = FormData.Decode(File.ReadAllText(meta));
                items.Add(new Item
                {
                    Id = Path.GetFileName(dir), Dir = dir,
                    Kind = f.Get("kind"), Name = f.Get("name"), From = f.Get("from"),
                    Time = File.GetLastWriteTime(meta), Size = new FileInfo(data).Length
                });
            }
            Trim();
        }

        public Item[] Newest() { lock (items) return items.AsEnumerable().Reverse().ToArray(); }

        /// <summary>Принимает ровно size байт. При обрыве ничего не остаётся.</summary>
        public Item Receive(Stream body, long size, string kind, string name, string from)
        {
            var id = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + "_" + Crypto.RandomHex(4);
            var it = new Item
            {
                Id = id, Dir = Path.Combine(root, id), Kind = kind, Name = SafeName(name),
                From = from, Time = DateTime.Now, Size = size
            };
            Directory.CreateDirectory(it.Dir);
            try
            {
                using (var f = File.Create(it.DataPath))
                {
                    var buf = new byte[81920];
                    long left = size;
                    while (left > 0)
                    {
                        int n = body.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) throw new EndOfStreamException();
                        f.Write(buf, 0, n);
                        left -= n;
                    }
                }
                File.WriteAllText(Path.Combine(it.Dir, "meta"),
                    FormData.Encode("kind", it.Kind, "name", it.Name, "from", it.From));
            }
            catch { TryDelete(it.Dir); throw; }
            lock (items) items.Add(it);
            Trim();
            return it;
        }

        void Trim()
        {
            lock (items)
                while (items.Count > Max) { TryDelete(items[0].Dir); items.RemoveAt(0); }
        }

        /// <summary>Переносит элемент в папку сохранения и убирает из кэша.</summary>
        public string Save(Item it, string folder)
        {
            Directory.CreateDirectory(folder);
            var name = it.Kind == "text" ? L.T("Текст ", "Text ") + it.Time.ToString("yyyy-MM-dd HH-mm-ss") + ".txt" : it.Name;
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            var target = Path.Combine(folder, name);
            for (int i = 2; File.Exists(target); i++) target = Path.Combine(folder, stem + " (" + i + ")" + ext);
            File.Move(it.DataPath, target);
            Remove(it);
            return target;
        }

        /// <summary>Удаляет несохранённый элемент из кэша.</summary>
        public void Remove(Item it)
        {
            lock (items) items.Remove(it);
            TryDelete(it.Dir);
        }

        public static string SafeName(string name)
        {
            name = (name ?? "").Replace('\\', '/');
            name = name.Substring(name.LastIndexOf('/') + 1);
            var bad = Path.GetInvalidFileNameChars();
            name = new string(name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
            if (name.Length > 120)
            {
                var ext = Path.GetExtension(name);
                if (ext.Length > 20) ext = "";
                name = name.Substring(0, 120 - ext.Length) + ext;
            }
            var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            var reserved = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
            if (reserved) name = "_" + name;
            return name.Length == 0 ? "file" : name;
        }

        static void TryDelete(string dir)
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
