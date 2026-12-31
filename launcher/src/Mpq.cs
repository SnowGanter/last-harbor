// The player's own tables plus our differences, and the small archive that carries them into the client.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Waystone {
/// Writes a version 0 archive: every member in one zlib piece. Only Latin names, as the client itself has.
class MpqWriter : IDisposable {
    static readonly uint[] T = Table();
    readonly FileStream f; readonly List<string> names = new List<string>(); readonly List<uint[]> blocks = new List<uint[]>();
    static uint[] Table() {
        var t = new uint[0x500]; uint s = 0x100001;
        for (int i = 0; i < 256; i++) for (int j = 0; j < 5; j++) { s = (s * 125 + 3) % 0x2AAAAB; uint a = (s & 0xFFFF) << 16; s = (s * 125 + 3) % 0x2AAAAB; t[i + j * 256] = a | s & 0xFFFF; }
        return t;
    }
    static uint Hash(string n, int kind) {
        uint a = 0x7FED7FED, b = 0xEEEEEEEE;
        foreach (char x in n.ToUpperInvariant()) { a = T[kind * 256 + x] ^ (a + b); b = x + a + b + (b << 5) + 3; }
        return a;
    }
    static byte[] Lock(uint[] d, uint key) {
        uint s = 0xEEEEEEEE; var o = new byte[d.Length * 4];
        for (int i = 0; i < d.Length; i++) { uint v = d[i]; s += T[0x400 + (key & 255)]; BitConverter.GetBytes(v ^ (key + s)).CopyTo(o, i * 4); key = ((~key << 21) + 0x11111111) | (key >> 11); s = v + s + (s << 5) + 3; }
        return o;
    }
    public MpqWriter(string path) { f = new FileStream(path, FileMode.Create, FileAccess.ReadWrite); f.Write(new byte[32], 0, 32); }
    static byte[] Zip(byte[] b) {
        var m = new MemoryStream(); m.WriteByte(2); m.WriteByte(0x78); m.WriteByte(0x9C);
        using (var d = new DeflateStream(m, CompressionLevel.Optimal, true)) d.Write(b, 0, b.Length);
        uint x = 1, y = 0; for (int i = 0; i < b.Length;) { int e = Math.Min(b.Length, i + 3000); for (; i < e; i++) { x += b[i]; y += x; } x %= 65521; y %= 65521; }
        uint a = y << 16 | x; for (int i = 3; i >= 0; i--) m.WriteByte((byte)(a >> i * 8));
        return m.ToArray();
    }
    public void Add(string name, byte[] b) {
        name = name.Replace('/', '\\'); if (name.Any(c => c > 126 || c < 32)) throw new PlainError("Недопустимое имя в пакете клиента.");
        var z = Zip(b); bool small = z.Length < b.Length; if (!small) z = b;
        blocks.Add(new[] { (uint)f.Position, (uint)z.Length, (uint)b.Length, small ? 0x81000200u : 0x81000000u }); names.Add(name); f.Write(z, 0, z.Length);
    }
    public void Finish() {
        Add("(listfile)", Encoding.ASCII.GetBytes(string.Join("\r\n", names) + "\r\n"));
        int n = 16; while (n < names.Count * 2) n *= 2;
        var h = Enumerable.Repeat(0xFFFFFFFFu, n * 4).ToArray();
        for (int i = 0; i < names.Count; i++) { int k = (int)(Hash(names[i], 0) % (uint)n); while (h[k * 4 + 3] != 0xFFFFFFFF) k = (k + 1) % n; h[k * 4] = Hash(names[i], 1); h[k * 4 + 1] = Hash(names[i], 2); h[k * 4 + 2] = 0; h[k * 4 + 3] = (uint)i; }
        uint hp = (uint)f.Position; var b = Lock(h, Hash("(hash table)", 3)); f.Write(b, 0, b.Length);
        uint bp = (uint)f.Position; b = Lock(blocks.SelectMany(x => x).ToArray(), Hash("(block table)", 3)); f.Write(b, 0, b.Length);
        uint size = (uint)f.Position; f.Seek(0, SeekOrigin.Begin);
        var w = new BinaryWriter(f); w.Write(0x1A51504D); w.Write(32); w.Write(size); w.Write((ushort)0); w.Write((ushort)3); w.Write(hp); w.Write(bp); w.Write(n); w.Write(blocks.Count); w.Flush(); f.Flush(true);
    }
    public void Dispose() { f.Dispose(); }
}

/// tables.wsd: per table the changed fields only, against the player's stock table. Text is kept as text and appended to its string block.
static class Tables {
    class Row { public uint Id; public uint From; public List<KeyValuePair<int, object>> Set; }
    /// Returns name -> finished table. The stock table must be the one of build 12340: its hash is written in the differences.
    public static Dictionary<string, byte[]> Build(string deltas, string stock) {
        var done = new Dictionary<string, byte[]>();
        using (var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(deltas)), Encoding.UTF8)) {
            if (r.ReadUInt32() != 0x31445357) throw new PlainError("Файл изменений таблиц повреждён.");
            for (int n = r.ReadInt32(); n > 0; n--) {
                string name = Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16())); int fields = r.ReadInt32(), width = r.ReadInt32(), count = r.ReadInt32(); string sha = Files.Hex(r.ReadBytes(32));
                string p = Path.Combine(stock, name + ".dbc"); if (!File.Exists(p)) throw new PlainError("В клиенте нет таблицы " + name + ". Нужен полный клиент 3.3.5a (12340) с русским языком.");
                if (Files.Hash(p) != sha) throw new PlainError("Таблица " + name + " в клиенте изменена чужим патчем. Нужен клиент 3.3.5a (12340) ruRU без посторонних патчей в Data\\ruRU.");
                byte[] b = File.ReadAllBytes(p); if (BitConverter.ToInt32(b, 4) != count || BitConverter.ToInt32(b, 12) != width) throw new PlainError("Таблица " + name + " другой сборки.");
                int text = 20 + count * width; var where = new Dictionary<uint, int>(); for (int i = 0; i < count; i++) where[BitConverter.ToUInt32(b, 20 + i * width)] = 20 + i * width;
                int gone = r.ReadInt32(), rows = r.ReadInt32(); var off = new HashSet<uint>(); for (int i = 0; i < gone; i++) off.Add(r.ReadUInt32());
                var strings = new MemoryStream(); strings.Write(b, text, b.Length - text); var known = new Dictionary<string, uint> { { "", 0 } };
                var main = new List<byte[]>(); var changed = new Dictionary<uint, byte[]>(); var fresh = new List<byte[]>();
                for (int i = 0; i < rows; i++) {
                    uint id = r.ReadUInt32(), from = r.ReadUInt32(); int k = r.ReadUInt16(); var row = new byte[width]; Buffer.BlockCopy(b, where[from], row, 0, width); BitConverter.GetBytes(id).CopyTo(row, 0);
                    for (; k > 0; k--) {
                        int f = r.ReadUInt16(); bool words = r.ReadByte() == 1; uint v = r.ReadUInt32();
                        if (f >= fields) throw new PlainError("Файл изменений таблиц повреждён.");
                        if (words) { var raw = r.ReadBytes((int)v); string s = Convert.ToBase64String(raw); if (raw.Length == 0) v = 0; else if (!known.TryGetValue(s, out v)) { v = known[s] = (uint)strings.Length; strings.Write(raw, 0, raw.Length); strings.WriteByte(0); } }
                        BitConverter.GetBytes(v).CopyTo(row, f * 4);
                    }
                    if (where.ContainsKey(id)) changed[id] = row; else fresh.Add(row);
                }
                var o = new MemoryStream(); o.Write(b, 0, 20); int all = 0;
                for (int i = 0; i < count; i++) { uint id = BitConverter.ToUInt32(b, 20 + i * width); if (off.Contains(id)) continue; byte[] c; if (changed.TryGetValue(id, out c)) o.Write(c, 0, width); else o.Write(b, 20 + i * width, width); all++; }
                foreach (var x in fresh) { o.Write(x, 0, width); all++; }
                strings.WriteTo(o); var z = o.ToArray(); BitConverter.GetBytes(all).CopyTo(z, 4); BitConverter.GetBytes((int)strings.Length).CopyTo(z, 16); done[name] = z;
            }
        }
        return done;
    }
}
}
