// HugeLauncher - 自动更新：官网版本号比对 → 下载 → bat 接力自替换重开
// 官网（Cloudflare Pages）是唯一的版本事实源：version.txt 一行版本号 + HugeInsaneLauncher.exe 本体
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace HugeLauncher
{
    static class Updater
    {
        const string VersionUrl = "https://hugeinsane.pages.dev/version.txt";
        const string ExeUrl = "https://hugeinsane.pages.dev/HugeInsaneLauncher.exe";

        public static Action<string> NewVersionHandler;

        public static void NotifyNewVersion(string newVer)
        {
            var h = NewVersionHandler;
            if (h != null) h(newVer);
        }

        public static void CheckAsync(string currentVer, Action<string> onNew, Action onLatest, Action<string> onFail)
        {
            var th = new Thread(new ThreadStart(delegate
            {
                try
                {
                    string txt = Net.GetString(VersionUrl + "?t=" + DateTime.Now.Ticks).Trim();
                    int nl = txt.IndexOfAny(new char[] { '\r', '\n' });
                    if (nl >= 0) txt = txt.Substring(0, nl).Trim();
                    if (txt.Length == 0)
                    {
                        if (onFail != null) onFail("官网版本号为空");
                        return;
                    }
                    if (IsNewer(txt, currentVer)) { if (onNew != null) onNew(txt); }
                    else if (onLatest != null) onLatest();
                }
                catch (Exception ex)
                {
                    if (onFail != null) onFail(ex.Message);
                }
            }));
            th.IsBackground = true;
            th.Start();
        }

        public static bool IsNewer(string remote, string current)
        {
            var r = (remote ?? "").Split('.');
            var c = (current ?? "").Split('.');
            for (int i = 0; i < Math.Max(r.Length, c.Length); i++)
            {
                int rv = i < r.Length ? ParseNum(r[i]) : 0;
                int cv = i < c.Length ? ParseNum(c[i]) : 0;
                if (rv != cv) return rv > cv;
            }
            return false;
        }

        static int ParseNum(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length && char.IsDigit(s[i]); i++)
                n = n * 10 + (s[i] - '0');
            return n;
        }

        // 下载新版 → 写 bat：等本进程退出 → 改成带版本号的新文件名 → 删旧文件 → 启动新文件
        // newVer 为空时退回"覆盖原路径"的旧行为；目录不可写时 bat 会自动走 fallback。
        public static void DownloadAndSwapAsync(string newVer, Action<long, long> onProgress, Action<string> onFail, Action onReady)
        {
            var th = new Thread(new ThreadStart(delegate
            {
                try
                {
                    string exePath = Assembly.GetExecutingAssembly().Location;
                    string updDir = Path.Combine(Paths.StateDir, "update");
                    Directory.CreateDirectory(updDir);
                    string newExe = Path.Combine(updDir, "HugeInsaneLauncher.new.exe");
                    try { if (File.Exists(newExe)) File.Delete(newExe); } catch { }

                    var task = new DownloadTask(ExeUrl + "?t=" + DateTime.Now.Ticks, newExe, null, 0);
                    long received = 0;
                    long r = Net.DownloadFile(task, delegate(long n)
                    {
                        Interlocked.Add(ref received, n);
                        if (onProgress != null) onProgress(Interlocked.Read(ref received), task.Size);
                    });
                    if (r < 0 || !File.Exists(newExe) || new FileInfo(newExe).Length < 2L * 1024 * 1024)
                    {
                        if (onFail != null) onFail("下载失败或文件不完整，请稍后重试");
                        return;
                    }

                    string dir = Path.GetDirectoryName(exePath);
                    string oldName = Path.GetFileName(exePath);
                    string target = exePath;
                    if (!string.IsNullOrEmpty(newVer))
                    {
                        string cand = Path.Combine(dir, "HugeInsaneLauncher-" + newVer + "-Release.exe");
                        if (!string.Equals(cand, exePath, StringComparison.OrdinalIgnoreCase)) target = cand;
                    }

                    int pid = Process.GetCurrentProcess().Id;
                    string bat = Path.Combine(updDir, "hil_update.bat");
                    var sb = new StringBuilder();
                    sb.AppendLine("@echo off");
                    sb.AppendLine(":wait");
                    sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" | find \"" + pid + "\" >nul");
                    sb.AppendLine("if %errorlevel%==0 (timeout /t 1 /nobreak >nul & goto wait)");
                    if (!string.Equals(target, exePath, StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine("if exist \"" + target + "\" del /f /q \"" + target + "\" >nul 2>nul");
                        sb.AppendLine("move /y \"" + newExe + "\" \"" + target + "\" >nul 2>nul");
                        sb.AppendLine("if errorlevel 1 goto fallback");
                        sb.AppendLine("del /f /q \"" + exePath + "\" >nul 2>nul");
                        sb.AppendLine("start \"\" \"" + target + "\"");
                        sb.AppendLine("goto cleanup");
                        sb.AppendLine(":fallback");
                    }
                    sb.AppendLine("move /y \"" + newExe + "\" \"" + exePath + "\" >nul 2>nul");
                    sb.AppendLine("start \"\" \"" + exePath + "\"");
                    sb.AppendLine(":cleanup");
                    sb.AppendLine("del /f /q \"%~f0\" >nul 2>nul");
                    File.WriteAllText(bat, sb.ToString(), Encoding.Default);

                    if (onReady != null) onReady();
                    var psi = new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    if (onFail != null) onFail(ex.Message);
                }
            }));
            th.IsBackground = true;
            th.Start();
        }
    }
}
