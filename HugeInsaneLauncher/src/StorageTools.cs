// HugeLauncher - 存储与还原点：路径可视化、缓存/日志清理、配置备份与恢复
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace HugeLauncher
{
    static class StorageTools
    {
        public static string Human(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1073741824.0).ToString("0.0") + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " B";
        }

        public static long DirSize(string dir)
        {
            long n = 0;
            try
            {
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { n += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return n;
        }

        public static long CleanDir(string dir)
        {
            long freed = 0;
            try
            {
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { freed += new FileInfo(f).Length; File.Delete(f); } catch { }
                }
            }
            catch { }
            return freed;
        }

        // 三类提示要分开讲，不能混成一句"U 盘提示"
        public static List<string> EnvironmentHints()
        {
            var list = new List<string>();
            try
            {
                var di = new DriveInfo(Path.GetPathRoot(Paths.Root));
                if (di.DriveType == DriveType.Removable)
                    list.Add("你正在使用 U 盘运行本启动器：交互会变慢，建议把启动器复制到本地磁盘，游戏数据仍可留在 U 盘。");
                if (di.IsReady && di.AvailableFreeSpace < 2L * 1024 * 1024 * 1024)
                    list.Add("启动器所在磁盘剩余空间不足 2GB（当前 " + Human(di.AvailableFreeSpace) + "），下载/安装可能失败。");
            }
            catch { }
            bool nonAscii = false;
            foreach (char c in Paths.Root) if (c > 127) { nonAscii = true; break; }
            if (nonAscii)
                list.Add("启动器路径含中文等非 ASCII 字符：启动参数已做兼容，但少数整合包/组件仍可能出问题，建议移到纯英文目录。");
            return list;
        }

        public static string BackupDir { get { return Path.Combine(Paths.StateDir, "backups"); } }

        static readonly string[] StateFiles = { "checkin.dat", "dashboard.dat", "fun.dat", "ideas.dat", "stats.dat", "installed-mods.txt" };

        public static string CreateBackup(string tag)
        {
            try
            {
                Directory.CreateDirectory(BackupDir);
                string name = DateTime.Now.ToString("yyyyMMdd-HHmmss") + (string.IsNullOrEmpty(tag) ? "" : "-" + tag) + ".zip";
                string path = Path.Combine(BackupDir, name);
                using (var fs = new FileStream(path, FileMode.Create))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    AddIfExists(zip, Paths.ConfigFile, "config.ini");
                    AddIfExists(zip, Path.Combine(Paths.LauncherDir, "accounts.json"), "accounts.json");
                    foreach (string f in StateFiles)
                        AddIfExists(zip, Path.Combine(Paths.StateDir, f), f);
                }
                Trim();
                return path;
            }
            catch { return null; }
        }

        static void AddIfExists(ZipArchive zip, string file, string entry)
        {
            try
            {
                if (!File.Exists(file)) return;
                var e = zip.CreateEntry(entry, CompressionLevel.Optimal);
                using (var es = e.Open())
                using (var fs = File.OpenRead(file))
                    fs.CopyTo(es);
            }
            catch { }
        }

        static void Trim()
        {
            try
            {
                var files = new List<string>(Directory.GetFiles(BackupDir, "*.zip"));
                files.Sort();
                while (files.Count > 5) { try { File.Delete(files[0]); } catch { } files.RemoveAt(0); }
            }
            catch { }
        }

        public static List<string> ListBackups()
        {
            var list = new List<string>();
            try
            {
                if (!Directory.Exists(BackupDir)) return list;
                list.AddRange(Directory.GetFiles(BackupDir, "*.zip"));
                list.Sort();
                list.Reverse();
            }
            catch { }
            return list;
        }

        // 恢复前的自动备份：固定路径、每次覆盖、不出现在用户列表里
        public static void CreateAutoBackup()
        {
            try
            {
                string dir = Path.Combine(BackupDir, ".auto");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "pre-restore.zip");
                if (File.Exists(path)) File.Delete(path);
                using (var fs = new FileStream(path, FileMode.Create))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    AddIfExists(zip, Paths.ConfigFile, "config.ini");
                    AddIfExists(zip, Path.Combine(Paths.LauncherDir, "accounts.json"), "accounts.json");
                    foreach (string f in StateFiles)
                        AddIfExists(zip, Path.Combine(Paths.StateDir, f), f);
                }
            }
            catch { }
        }
        public static string Restore(string zipPath)
        {
            try
            {
                if (!File.Exists(zipPath)) return "还原点不存在";
                // 先把当前状态备份一份（固定文件名、覆盖、不进列表），恢复本身也能反悔
                CreateAutoBackup();
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var e in zip.Entries)
                    {
                        string target;
                        if (e.FullName == "config.ini") target = Paths.ConfigFile;
                        else if (e.FullName == "accounts.json") target = Path.Combine(Paths.LauncherDir, "accounts.json");
                        else target = Path.Combine(Paths.StateDir, e.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        e.ExtractToFile(target, true);
                    }
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
