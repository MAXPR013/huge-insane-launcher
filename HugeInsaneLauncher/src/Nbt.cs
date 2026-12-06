// HugeLauncher - 极简 NBT 读取：只为了从 level.dat 里挖出世界种子
// 支持 gzip 压缩的 level.dat；解析成 Dictionary/List 树，够用就行。
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace HugeLauncher
{
    static class Nbt
    {
        public static Dictionary<string, object> ReadFile(string path)
        {
            using (var fs = File.OpenRead(path))
            {
                // 1f 8b = gzip
                int b0 = fs.ReadByte(), b1 = fs.ReadByte();
                fs.Position = 0;
                if (b0 == 0x1f && b1 == 0x8b)
                {
                    using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                    using (var ms = new MemoryStream())
                    {
                        gz.CopyTo(ms);
                        return ReadBytes(ms.ToArray());
                    }
                }
                using (var ms = new MemoryStream())
                {
                    fs.CopyTo(ms);
                    return ReadBytes(ms.ToArray());
                }
            }
        }

        public static Dictionary<string, object> ReadBytes(byte[] data)
        {
            int pos = 0;
            byte type = data[pos++];
            if (type != 10) return null;      // 根必须是 compound
            ReadString(data, ref pos);        // 根名（通常空）
            return ReadCompound(data, ref pos);
        }

        static Dictionary<string, object> ReadCompound(byte[] d, ref int p)
        {
            var map = new Dictionary<string, object>();
            while (p < d.Length)
            {
                byte t = d[p++];
                if (t == 0) break;            // TAG_End
                string name = ReadString(d, ref p);
                map[name] = ReadPayload(d, ref p, t);
            }
            return map;
        }

        static List<object> ReadList(byte[] d, ref int p)
        {
            byte elem = d[p++];
            int len = ReadInt(d, ref p);
            var list = new List<object>();
            for (int i = 0; i < len; i++) list.Add(ReadPayload(d, ref p, elem));
            return list;
        }

        static object ReadPayload(byte[] d, ref int p, byte t)
        {
            switch (t)
            {
                case 1: return (sbyte)d[p++];
                case 2: { short v = (short)((d[p] << 8) | d[p + 1]); p += 2; return v; }
                case 3: { int v = ReadInt(d, ref p); return v; }
                case 4: { long v = ReadLong(d, ref p); return v; }
                case 5: { float v = BitConverter.ToSingle(Flip(d, p, 4), 0); p += 4; return v; }
                case 6: { double v = BitConverter.ToDouble(Flip(d, p, 8), 0); p += 8; return v; }
                case 7: { int n = ReadInt(d, ref p); var arr = new byte[n]; Array.Copy(d, p, arr, 0, n); p += n; return arr; }
                case 8: return ReadString(d, ref p);
                case 9: return ReadList(d, ref p);
                case 10: return ReadCompound(d, ref p);
                case 11: { int n = ReadInt(d, ref p); var arr = new int[n]; for (int i = 0; i < n; i++) arr[i] = ReadInt(d, ref p); return arr; }
                case 12: { int n = ReadInt(d, ref p); var arr = new long[n]; for (int i = 0; i < n; i++) arr[i] = ReadLong(d, ref p); return arr; }
                default: throw new InvalidDataException("未知 NBT 类型 " + t);
            }
        }

        static byte[] Flip(byte[] d, int p, int n)
        {
            var tmp = new byte[n];
            for (int i = 0; i < n; i++) tmp[i] = d[p + n - 1 - i];
            return tmp;
        }

        static int ReadInt(byte[] d, ref int p)
        {
            int v = (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3];
            p += 4;
            return v;
        }

        static long ReadLong(byte[] d, ref int p)
        {
            long v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | d[p + i];
            p += 8;
            return v;
        }

        static string ReadString(byte[] d, ref int p)
        {
            int len = (d[p] << 8) | d[p + 1];
            p += 2;
            string s = Encoding.UTF8.GetString(d, p, len);
            p += len;
            return s;
        }

        // ---------- 业务入口 ----------

        // 读一个存档的种子；失败返回 null
        public static long? ReadWorldSeed(string levelDatPath)
        {
            try
            {
                var root = ReadFile(levelDatPath);
                if (root == null) { LogFail(levelDatPath, "根节点不是 compound"); return null; }
                object dataObj;
                if (!root.TryGetValue("Data", out dataObj)) { LogFail(levelDatPath, "没有 Data 节点"); return null; }
                var data = dataObj as Dictionary<string, object>;
                if (data == null) { LogFail(levelDatPath, "Data 不是 compound"); return null; }

                // 1) 1.16 以前的写法
                object rs;
                if (data.TryGetValue("RandomSeed", out rs) && (rs is long || rs is int))
                    return Convert.ToInt64(rs);

                // 2) 1.16+ 的 Data.WorldGenSettings.seed
                object wgsObj;
                if (data.TryGetValue("WorldGenSettings", out wgsObj))
                {
                    var wgs = wgsObj as Dictionary<string, object>;
                    if (wgs != null)
                    {
                        object sd;
                        if (wgs.TryGetValue("seed", out sd) && (sd is long || sd is int))
                            return Convert.ToInt64(sd);
                        // 3) 1.19+：种子可能藏在 dimensions.<维度>.generator.seed 里，递归找一次
                        long? deep = FindSeed(wgs, 0);
                        if (deep.HasValue) return deep;
                    }
                }

                // 4) 兜底：整个 Data 子树里递归找 seed / Seed
                long? any = FindSeed(data, 0);
                if (any.HasValue) return any;

                LogFail(levelDatPath, "没找到 seed 字段，Data 键: " + Keys(data));
                return null;
            }
            catch (Exception ex)
            {
                LogFail(levelDatPath, ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        // 深度优先找 seed：不同版本的世界生成结构一直在挪，硬编码路径必然漏
        static long? FindSeed(object node, int depth)
        {
            if (node == null || depth > 12) return null;
            var map = node as Dictionary<string, object>;
            if (map != null)
            {
                foreach (var kv in map)
                    if ((kv.Key == "seed" || kv.Key == "Seed") && (kv.Value is long || kv.Value is int))
                        return Convert.ToInt64(kv.Value);
                foreach (var kv in map)
                {
                    long? r = FindSeed(kv.Value, depth + 1);
                    if (r.HasValue) return r;
                }
                return null;
            }
            var list = node as List<object>;
            if (list != null)
                foreach (var v in list)
                {
                    long? r = FindSeed(v, depth + 1);
                    if (r.HasValue) return r;
                }
            return null;
        }

        static string Keys(Dictionary<string, object> d)
        {
            var sb = new StringBuilder();
            foreach (string k in d.Keys)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(k);
                if (sb.Length > 200) break;
            }
            return sb.ToString();
        }

        // 读失败要留证据：下次远程只看日志就知道是路径问题还是文件坏了
        static void LogFail(string path, string why)
        {
            try
            {
                var fi = new FileInfo(path);
                string world = Path.GetFileName(Path.GetDirectoryName(path));
                HilLog.Write("[种子] 读不出 " + world + " -> " + why + "（level.dat " + (fi.Exists ? fi.Length : 0) + " 字节）");
            }
            catch { }
        }
        // 列出存档目录（名字 + level.dat 路径）
        public static List<string[]> ListSaves()
        {
            var list = new List<string[]>();
            try
            {
                // 根目录 .minecraft/saves
                AddSavesFrom(Path.Combine(Paths.McDir, "saves"), null, list);
                // 实例目录 .minecraft/instances/<实例>/saves —— HIL 启动单个版本时 gameDir 就是实例目录，
                // 单人存档会落在这里，只看根目录永远找不到
                string instRoot = Paths.InstancesDir;
                if (!string.IsNullOrEmpty(instRoot) && Directory.Exists(instRoot))
                {
                    foreach (string inst in Directory.GetDirectories(instRoot))
                        AddSavesFrom(Path.Combine(inst, "saves"), Path.GetFileName(inst), list);
                }
            }
            catch { }
            return list;
        }

        static void AddSavesFrom(string savesDir, string instance, List<string[]> list)
        {
            try
            {
                if (!Directory.Exists(savesDir)) return;
                foreach (string dir in Directory.GetDirectories(savesDir))
                {
                    string lv = Path.Combine(dir, "level.dat");
                    if (!File.Exists(lv)) continue;               // 存档文件夹也可能是备份/缓存
                    string world = Path.GetFileName(dir);
                    string label = string.IsNullOrEmpty(instance) ? world : instance + " / " + world;
                    list.Add(new string[] { label, lv });
                }
            }
            catch { }
        }    }
}
