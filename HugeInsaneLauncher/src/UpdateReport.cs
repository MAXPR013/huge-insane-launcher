// HugeLauncher - 更新完成报告：更新器写 pending，重启后由新版本弹一次
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;

namespace HugeLauncher
{
    static class UpdateReport
    {
        public static string PendingPath
        {
            get { return Path.Combine(Paths.StateDir, "update", "pending-report.json"); }
        }

        // 已经展示过的版本号。即使 pending 被别的路径/旧版本重新写出来，同一版本也只弹一次。
        public static string SeenPath
        {
            get { return Path.Combine(Paths.StateDir, "update", "seen.txt"); }
        }

        static string SeenVersion()
        {
            try
            {
                if (!File.Exists(SeenPath)) return "";
                return File.ReadAllText(SeenPath, Encoding.UTF8).Trim();
            }
            catch { return ""; }
        }

        static void MarkSeen(string version)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SeenPath));
                File.WriteAllText(SeenPath, version ?? "", new UTF8Encoding(false));
            }
            catch { }
        }

        // 更新器调用：把“从哪来、到哪去、改了什么”写下来，供新版本启动后展示
        public static void WritePending(string from, string to, List<string> notes)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PendingPath));
                var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
                var d = new Dictionary<string, object>();
                d["from"] = from ?? "";
                d["to"] = to ?? "";
                d["notes"] = notes ?? new List<string>();
                File.WriteAllText(PendingPath, ser.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        // 主窗首帧后调用：命中当前版本就弹一次，弹完删除
        public static void MaybeShow(Window owner, string currentVersion, Action<string> log)
        {
            try
            {
                if (!File.Exists(PendingPath)) return;
                string txt = File.ReadAllText(PendingPath, Encoding.UTF8);
                var d = Json.Parse(txt);
                string from = Json.Str(d, "from") ?? "";
                string to = Json.Str(d, "to") ?? "";
                var notes = new List<string>();
                var arr = Json.Arr(d == null || !d.ContainsKey("notes") ? null : d["notes"]);
                if (arr != null) foreach (object o in arr) if (o != null) notes.Add(o.ToString());

                // 版本不符（更新失败/降级/手动覆盖）→ 清理，不打扰
                if (!string.Equals(to, currentVersion, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(PendingPath); } catch { }
                    return;
                }

                if (notes.Count == 0) notes.AddRange(ChangeLog.NotesFor(currentVersion));

                // 这个版本已经弹过（pending 又被搬/写回来了）→ 只清理，不再打扰
                if (string.Equals(SeenVersion(), currentVersion, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(PendingPath); } catch { }
                    return;
                }

                try { File.Delete(PendingPath); } catch { }
                MarkSeen(currentVersion);

                var dlg = new HugeLauncher.Ui.UpdateReportDialog(currentVersion, from, notes);
                dlg.Owner = owner;
                dlg.Topmost = true;          // 主窗可能是置顶的玻璃窗，报告必须压在上面
                dlg.ShowInTaskbar = false;
                dlg.ShowDialog();
                dlg.Activate();
                if (log != null) log("已展示更新报告 " + currentVersion);
            }
            catch (Exception ex)
            {
                if (log != null) log("更新报告展示失败：" + ex.Message);
                try { File.Delete(PendingPath); } catch { }
            }
        }
    }
}
