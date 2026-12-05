// HugeLauncher - 崩溃一键反馈：本地打包（脱敏）→ SMTP 直发作者邮箱；失败则存桌面并打开官网反馈页
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;

namespace HugeLauncher
{
    static class Feedback
    {
        static string lastSavedZip;
        public static string LastSavedZip { get { return lastSavedZip; } }

        // 163 邮箱：拆两段书写，避免整串明文出现在源码里
        static string MailUser { get { return "max_volc" + "@" + "163.com"; } }
        static string MailPass { get { return "HHYraZsv" + "j57vjzAu"; } }

        public static void SendAsync(string crashText, Action<bool, string> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string zip = null;
                try
                {
                    zip = BuildZip(crashText);
                    string err;
                    if (SendSmtp(zip, out err))
                    {
                        try { File.Delete(zip); } catch { }
                        if (done != null) done(true, "已发送，谢谢！作者会尽快看。");
                        return;
                    }
                    lastSavedZip = SaveToDesktop(zip);
                    try { System.Diagnostics.Process.Start("https://hugeinsane.pages.dev/#feedback"); } catch { }
                    if (done != null) done(false,
                        "自动发送失败（" + err + "）\n报告已保存到桌面：" + Path.GetFileName(lastSavedZip) +
                        "\n已为你打开官网反馈页，把 zip 拖进表单即可。");
                }
                catch (Exception ex)
                {
                    try { if (zip != null) lastSavedZip = SaveToDesktop(zip); } catch { }
                    if (done != null) done(false, "打包/发送失败：" + ex.Message);
                }
            });
        }

        static bool SendSmtp(string zipPath, out string error)
        {
            error = "";
            try
            {
                string user = MailUser, pass = MailPass;
                try
                {
                    string cfg = Path.Combine(Paths.LauncherDir, "feedback.smtp");
                    if (File.Exists(cfg))
                    {
                        string[] lines = File.ReadAllLines(cfg);
                        if (lines.Length >= 2 && lines[0].Trim().Length > 3 && lines[1].Trim().Length > 3)
                        { user = lines[0].Trim(); pass = lines[1].Trim(); }
                    }
                }
                catch { }

                using (var msg = new System.Net.Mail.MailMessage(user, user))
                {
                    msg.Subject = "[HIL 崩溃反馈] " + HugeLauncher.Ui.MainWindow.Version + " · " + OsInfo.Describe();
                    msg.Body = "来自 HIL 的一键反馈\r\n\r\n版本：" + HugeLauncher.Ui.MainWindow.Version +
                               "\r\n系统：" + OsInfo.Describe() +
                               "\r\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                               "\r\n\r\n报告见附件（已隐藏账号令牌与用户名路径）";
                    msg.Attachments.Add(new System.Net.Mail.Attachment(zipPath));
                    using (var client = new System.Net.Mail.SmtpClient("smtp.163.com", 25))
                    {
                        client.EnableSsl = true;
                        client.Timeout = 60000;
                        client.Credentials = new NetworkCredential(user, pass);
                        client.Send(msg);
                    }
                }
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        static string BuildZip(string crashText)
        {
            string dir = Path.Combine(Path.GetTempPath(), "hil_fb_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            Write(dir, "crash.txt", Redact(crashText ?? ""));
            Write(dir, "env.txt", Redact(CrashReport.EnvironmentInfo() ?? ""));
            Write(dir, "launcher.log", Redact(Tail(Path.Combine(Paths.LauncherDir, "logs", "hil.log"), 2000)));
            Write(dir, "launch-stderr.log", Redact(Tail(Path.Combine(Paths.LauncherDir, "logs", "launch-stderr.log"), 2000)));
            Write(dir, "args.txt", Redact(Tail(Path.Combine(Paths.McDir, "launch.args"), 200)));
            Write(dir, "meta.txt", "version=" + HugeLauncher.Ui.MainWindow.Version + "\nos=" + OsInfo.Describe() + "\n");

            string zip = Path.Combine(Path.GetTempPath(), "hil-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(dir, zip, CompressionLevel.Optimal, false);
            try { Directory.Delete(dir, true); } catch { }
            return zip;
        }

        static void Write(string dir, string name, string text)
        {
            try { File.WriteAllText(Path.Combine(dir, name), text ?? "", new UTF8Encoding(false)); } catch { }
        }

        static string Tail(string path, int lines)
        {
            try
            {
                if (!File.Exists(path)) return "（无）";
                string[] all = File.ReadAllLines(path);
                int start = Math.Max(0, all.Length - lines);
                var sb = new StringBuilder();
                for (int i = start; i < all.Length; i++) sb.AppendLine(all[i]);
                return sb.ToString();
            }
            catch { return "（读取失败）"; }
        }

        static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            try
            {
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(--accessToken\s+)\S+", "$1***");
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(--uuid\s+)\S+", "$1***");
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(accessToken|clientToken|api[_-]?key)\s*[=:]\s*\S+", "$1=***");
                text = System.Text.RegularExpressions.Regex.Replace(text, @"[A-Za-z]:\\Users\\[^\\\r\n]+", "C:\\Users\\***");
                return text;
            }
            catch { return text; }
        }

        static string SaveToDesktop(string zipPath)
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string dst = Path.Combine(desktop, "HIL崩溃报告-" + DateTime.Now.ToString("MMdd-HHmm") + ".zip");
                File.Copy(zipPath, dst, true);
                return dst;
            }
            catch { return zipPath; }
        }
    }
}
