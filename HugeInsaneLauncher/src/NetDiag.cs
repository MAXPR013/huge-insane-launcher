// HugeLauncher - 网络诊断：依次测「镜像 / 官方 / 本站」三个源，各跑 5 秒，
// 记录每秒吞吐、峰值、平均，并判断是否出现"前快后慢"的限速特征。
// 只读测试，不改任何下载行为；结果写 hil.log，界面同步展示。
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace HugeLauncher
{
    class NetDiagResult
    {
        public string Name = "";
        public string Host = "";
        public bool ViaProxy;
        public double Peak, Avg;
        public List<double> PerSec = new List<double>();
        public string Error = "";
        public bool Throttled;   // 后 2 秒明显低于前 2 秒 → 疑似限速
        public double Bytes;
    }

    static class NetDiag
    {
        const int Seconds = 5;
        const double SoftCapBytesPerSec = 3.0 * 1024 * 1024;   // 单连接软上限，避免一上来把链路打满

        public static bool ProxyEnabled()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    object v = k == null ? null : k.GetValue("ProxyEnable");
                    return v is int && (int)v != 0;
                }
            }
            catch { return false; }
        }

        public static void RunAsync(Action<NetDiagResult> onOne, Action<List<NetDiagResult>, string> onDone)
        {
            var th = new Thread(new ThreadStart(delegate
            {
                var list = new List<NetDiagResult>();
                string proxy = ProxyEnabled() ? "系统代理" : "直连";
                try
                {
                    string obj = BiggestLocalAsset();   // 同一份资产，官方/镜像各测一次，最公平
                    string sub = null, hash = null;
                    if (obj != null)
                    {
                        hash = Path.GetFileName(obj);
                        sub = hash.Length >= 2 ? hash.Substring(0, 2) : "";
                    }
                    string mirrorUrl = hash != null
                        ? "https://bmclapi2.bangbang93.com/assets/" + sub + "/" + hash
                        : "https://bmclapi2.bangbang93.com/version/1.21.1/server";
                    string officialUrl = hash != null
                        ? "https://resources.download.minecraft.net/" + sub + "/" + hash
                        : "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
                    string siteUrl = "https://hugeinsane.pages.dev/HugeInsaneLauncher.exe";

                    var a = Measure("BMCLAPI 镜像", mirrorUrl, proxy);
                    list.Add(a); if (onOne != null) onOne(a);

                    var b = Measure("Mojang 官方", officialUrl, proxy);
                    list.Add(b); if (onOne != null) onOne(b);

                    var c = Measure("HIL 官网", siteUrl, proxy);
                    list.Add(c); if (onOne != null) onOne(c);

                    string verdict = Verdict(list);
                    try
                    {
                        var sb = new StringBuilder();
                        sb.AppendLine("[网络诊断] " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  代理=" + proxy);
                        foreach (var r in list)
                        {
                            sb.AppendLine("[网络诊断] " + r.Name + " " + HostOf(r) + " 峰值=" + r.Peak.ToString("0.0") +
                                          "MB/s 平均=" + r.Avg.ToString("0.0") + "MB/s 每秒=" +
                                          string.Join(",", r.PerSec.ConvertAll(x => x.ToString("0.0")).ToArray()) +
                                          (r.Error.Length > 0 ? " 错误=" + r.Error : ""));
                        }
                        sb.AppendLine("[网络诊断] 结论: " + verdict);
                        HilLog.Write(sb.ToString().TrimEnd());
                    }
                    catch { }
                    if (onDone != null) onDone(list, verdict);
                }
                catch (Exception ex)
                {
                    if (onDone != null) onDone(list, "诊断失败: " + ex.Message);
                }
            }));
            th.IsBackground = true;
            th.Start();
        }

        static string HostOf(NetDiagResult r) { return r.Host; }

        static NetDiagResult Measure(string name, string url, string proxyLabel)
        {
            var r = new NetDiagResult();
            r.Name = name;
            r.ViaProxy = proxyLabel == "系统代理";
            try { r.Host = new Uri(url).Host; } catch { r.Host = url; }
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.UserAgent = "HIL/" + HugeLauncher.Ui.MainWindow.Version;
                req.KeepAlive = false;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var resp = req.GetResponse())
                using (var s = resp.GetResponseStream())
                {
                    var buf = new byte[64 * 1024];
                    int[] sec = new int[Seconds + 1];
                    long total = 0;
                    DateTime last = DateTime.UtcNow;
                    while (sw.Elapsed.TotalSeconds < Seconds)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        total += n;
                        int k = (int)sw.Elapsed.TotalSeconds;
                        if (k >= 0 && k <= Seconds) sec[k] += n;
                        // 单连接软限速：别一上来就把链路打满，测出来才有参考意义
                        if (sw.Elapsed.TotalSeconds > 0.5)
                        {
                            double rate = total / sw.Elapsed.TotalSeconds;
                            if (rate > SoftCapBytesPerSec) Thread.Sleep(20);
                        }
                    }
                    r.Bytes = total;
                    for (int i = 0; i < Seconds; i++)
                        r.PerSec.Add(sec[i] / 1048576.0);
                    double sum = 0; double peak = 0;
                    for (int i = 0; i < r.PerSec.Count; i++) { sum += r.PerSec[i]; if (r.PerSec[i] > peak) peak = r.PerSec[i]; }
                    r.Peak = peak;
                    r.Avg = r.PerSec.Count > 0 ? sum / r.PerSec.Count : 0;
                    double head = r.PerSec.Count >= 2 ? r.PerSec[0] + r.PerSec[1] : 0;
                    double tail = r.PerSec.Count >= 4 ? r.PerSec[r.PerSec.Count - 2] + r.PerSec[r.PerSec.Count - 1] : head;
                    r.Throttled = head > 1 && tail < head * 0.35;   // 前 2 秒快、后 2 秒掉到 35% 以下
                }
            }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }

        static string Verdict(List<NetDiagResult> list)
        {
            if (list.Count < 3) return "数据不足，重试一次";
            NetDiagResult m = list[0], o = list[1], s = list[2];
            int fail = 0; foreach (var r in list) if (r.Error.Length > 0) fail++;
            if (fail == 3) return "三个源都连不上：检查网络/代理是否可用";
            if (fail == 2) return "多数源连不上：本地网络大概率有问题";
            if (m.Error.Length == 0 && o.Error.Length == 0 && m.Avg < 0.3 && o.Avg >= 0.8)
                return "镜像基本不可用（平均 " + m.Avg.ToString("0.0") + "MB/s），官方源正常（平均 " +
                       o.Avg.ToString("0.0") + "MB/s）：建议把下载切到官方源";
            var best = m.Avg >= o.Avg ? m : o;
            if (m.Throttled && o.Throttled)
                return "镜像与官方都出现「前快后慢」：更像是链路/运营商在限速，不是源站问题";
            if (m.Throttled && !o.Throttled && o.Error.Length == 0)
                return "只有镜像被限速，建议把下载切到官方源，或等冷却后重试";
            if (best.Avg < 0.8)
                return "可用源速度都低于 1MB/s：网络本身较慢，建议换网络或错峰";
            return "网络看起来正常，主源 " + best.Name + " 平均 " + best.Avg.ToString("0.0") + "MB/s";
        }

        // 找本地最大的 asset 对象：官方与镜像拿同一份文件测，最有可比性
        static string BiggestLocalAsset()
        {
            try
            {
                string root = Path.Combine(Paths.McDir, "assets", "objects");
                if (!Directory.Exists(root)) return null;
                string best = null; long bestLen = 0;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        long len = new FileInfo(f).Length;
                        if (len > bestLen && len > 1024 * 1024) { bestLen = len; best = f; }
                    }
                    if (bestLen > 8 * 1024 * 1024) break;
                }
                return best;
            }
            catch { return null; }
        }
    }
}
