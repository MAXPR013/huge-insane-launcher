// HugeLauncher - 更新说明：读 exe 内嵌的 changelog.json，联网时用官网最新版覆盖缓存
// 说明文字一律是“用户语言”，不写版本号细节、不写实现术语。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace HugeLauncher
{
    static class ChangeLog
    {
        public class Entry
        {
            public string Version = "";
            public string Date = "";
            public List<string> Notes = new List<string>();
        }

        static List<Entry> cache;
        static readonly object sync = new object();
        static bool fetching;

        const string Url = "https://hugeinsane.pages.dev/changelog.json";

        static string CachePath
        {
            get { return Path.Combine(Paths.LauncherDir, "cache", "changelog.json"); }
        }

        public static List<Entry> All()
        {
            lock (sync)
            {
                if (cache != null) return cache;
                cache = new List<Entry>();

                // 1) 本地缓存（1 天内有效）
                try
                {
                    var fi = new FileInfo(CachePath);
                    if (fi.Exists && (DateTime.Now - fi.LastWriteTime).TotalHours < 24)
                        Parse(File.ReadAllText(CachePath, Encoding.UTF8), cache);
                }
                catch { }

                // 2) 内嵌兜底（离线也能看到本版说明）
                if (cache.Count == 0)
                {
                    try
                    {
                        var asm = System.Reflection.Assembly.GetExecutingAssembly();
                        using (var s = asm.GetManifestResourceStream("img.changelog.json"))
                        {
                            if (s != null)
                            {
                                using (var sr = new StreamReader(s, Encoding.UTF8))
                                    Parse(sr.ReadToEnd(), cache);
                            }
                        }
                    }
                    catch { }
                }
                return cache;
            }
        }

        public static List<string> NotesFor(string version)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(version)) return list;
            var all = All();
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Version, version, StringComparison.OrdinalIgnoreCase))
                    return new List<string>(all[i].Notes);
            return list;
        }

        // 汇总所有比 current 新的版本说明（跨版本更新时用）
        public static List<string> NotesNewerThan(string current)
        {
            var result = new List<string>();
            var all = All();
            for (int i = 0; i < all.Count; i++)
            {
                if (!Updater.IsNewer(all[i].Version, current)) continue;
                for (int k = 0; k < all[i].Notes.Count; k++) result.Add(all[i].Notes[k]);
                if (result.Count >= 10) break;
            }
            return result;
        }

        // 后台拉一次最新说明（失败静默）
        public static void FetchAsync()
        {
            lock (sync) { if (fetching) return; fetching = true; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string txt = Net.GetString(Url + "?t=" + DateTime.Now.Ticks);
                    var tmp = new List<Entry>();
                    Parse(txt, tmp);
                    if (tmp.Count == 0) return;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                        File.WriteAllText(CachePath, txt, new UTF8Encoding(false));
                    }
                    catch { }
                    lock (sync) { cache = tmp; }
                }
                catch { }
                finally { lock (sync) { fetching = false; } }
            });
        }

        static void Parse(string text, List<Entry> into)
        {
            try
            {
                var root = Json.Parse(text);
                var arr = Json.Arr(root == null ? null : (root.ContainsKey("versions") ? root["versions"] : null));
                if (arr == null) return;
                foreach (object o in arr)
                {
                    var d = Json.Obj(o);
                    if (d == null) continue;
                    var e = new Entry();
                    e.Version = Json.Str(d, "version") ?? "";
                    e.Date = Json.Str(d, "date") ?? "";
                    var notes = Json.Arr(d.ContainsKey("notes") ? d["notes"] : null);
                    if (notes != null)
                        foreach (object n in notes)
                            if (n != null) e.Notes.Add(n.ToString());
                    if (e.Version.Length > 0) into.Add(e);
                }
            }
            catch { }
        }
    }
}
