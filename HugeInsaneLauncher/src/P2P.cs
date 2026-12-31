// HugeLauncher - P2P 直连（内嵌 EasyTier，无 TUN 模式，免管理员）
// 思路：房主在虚拟网 10.144.144.1 上把 MC 端口放进 tcp/udp 白名单；
//       玩家连进同一个虚拟网，用 port-forward 把本机 25565 接到房主虚拟 IP:MC端口。
//       两条规则都走 EasyTier 数据面，能 P2P 打洞就直连，打不通由共享节点中转。
//       EasyTier 本体首次使用时从官网下载（约 13 MB，一次），失败自动回退旧中继。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace HugeLauncher
{
    static class P2P
    {
        // 房主固定虚拟 IP，玩家据此填 port-forward 的 dst
        public const string HostVirtIp = "10.144.144.1";
        // 房主本地"端口探针"服务：把当前 MC 端口告诉玩家（玩家先连它拿端口）
        public const int HostProbePort = 39311;
        // 玩家本地探针转发端口（避免和房主本机探针端口撞车，也方便同机测试）
        public const int GuestProbeLocalPort = 39312;

        static readonly string[] PublicNodes = new string[]
        {
            "tcp://public.easytier.top:11010",
            "tcp://public2.easytier.cn:54321",
            "https://etnode.zkitefly.eu.org/node1",
            "https://etnode.zkitefly.eu.org/node2",
        };

        static readonly string[] NeedFiles = new string[]
        {
            "easytier-core.exe", "easytier-cli.exe", "wintun.dll", "WinDivert64.sys", "Packet.dll"
        };

        // ---------- 组件释放 ----------
        public static string Dir { get { return Path.Combine(Paths.StateDir, "p2p"); } }
        static string CoreExe { get { return Path.Combine(Dir, "easytier-core.exe"); } }
        static string CliExe { get { return Path.Combine(Dir, "easytier-cli.exe"); } }
        static string ZipPath { get { return Path.Combine(Dir, "easytier.zip"); } }
        static string StampPath { get { return Path.Combine(Dir, "easytier.ok"); } }

        public static bool Ready
        {
            get { return File.Exists(CoreExe) && File.Exists(CliExe) && File.Exists(StampPath); }
        }

        // 确保 core/cli 就绪；首次会下载 zip 并解压。失败抛异常（调用方回退中继）
        public static void Ensure(Action<string> log)
        {
            if (Ready) return;
            Directory.CreateDirectory(Dir);
            if (!File.Exists(ZipPath) || new FileInfo(ZipPath).Length < 5L * 1024 * 1024)
            {
                if (log != null) log("正在下载 P2P 组件（首次一次性，约 13 MB）…");
                string[] urls = new string[]
                {
                    "https://hugeinsane.pages.dev/p2p/easytier.zip",
                    "https://github.com/EasyTier/EasyTier/releases/download/v2.7.2/easytier-windows-x86_64-v2.7.2.zip",
                };
                Exception last = null;
                foreach (string u in urls)
                {
                    try
                    {
                        try { if (File.Exists(ZipPath)) File.Delete(ZipPath); } catch { }
                        Net.DownloadFile(new DownloadTask(u, ZipPath, null, 0), null);
                        if (File.Exists(ZipPath) && new FileInfo(ZipPath).Length > 5L * 1024 * 1024) { last = null; break; }
                        last = new Exception("下载后文件不完整");
                    }
                    catch (Exception ex) { last = ex; }
                }
                if (last != null) throw new Exception("P2P 组件下载失败：" + last.Message);
            }
            try
            {
                using (var zip = ZipFile.OpenRead(ZipPath))
                {
                    foreach (var e in zip.Entries)
                    {
                        string name = Path.GetFileName(e.FullName);
                        bool need = false;
                        foreach (string n in NeedFiles) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) { need = true; break; }
                        if (!need) continue;
                        string dst = Path.Combine(Dir, name);
                        e.ExtractToFile(dst, true);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Exception("P2P 组件解压失败：" + ex.Message);
            }
            if (!File.Exists(CoreExe) || !File.Exists(CliExe)) throw new Exception("P2P 组件缺失");
            try { File.WriteAllText(StampPath, "ok", new UTF8Encoding(false)); } catch { }
            HilLog.Write("P2P 组件已释放: " + Dir);
        }

        // ---------- 房主端 ----------
        static Process hostProc;
        static TcpListener hostProbe;
        static Thread hostProbeThread;
        static volatile bool hostRun;
        static int hostRpc;
        static int hostMcPort;
        static string hostRoom;

        public static bool IsHostOn { get { return hostRun; } }

        public static void StartHost(string room, int mcPort, Action<string> log)
        {
            StopHost();
            try
            {
                Ensure(log);
                hostRoom = room;
                hostMcPort = mcPort;
                hostRpc = FreePort(15888);
                File.WriteAllText(Path.Combine(Dir, "host.toml"), BuildHostToml(room, mcPort), new UTF8Encoding(false));
                hostRun = true;
                // 端口探针：玩家先连过来问"MC 端口是多少"
                hostProbe = new TcpListener(IPAddress.Loopback, HostProbePort);
                hostProbe.Start();
                hostProbeThread = new Thread(HostProbeLoop);
                hostProbeThread.IsBackground = true;
                hostProbeThread.Start();
                hostProc = StartCore("host.toml", hostRpc, "p2p-host.log");
                HilLog.Write("P2P 房主启动: 房间 " + room + " → 端口 " + mcPort + " (rpc " + hostRpc + ")");
                if (log != null) log("P2P 直连已就绪（房主）");
            }
            catch (Exception ex)
            {
                HilLog.Write("P2P 房主启动失败: " + ex.Message);
                if (log != null) log("P2P 直连启动失败，仍可用中继：" + ex.Message);
                StopHost();
            }
        }

        static void HostProbeLoop()
        {
            while (hostRun && hostProbe != null)
            {
                TcpClient c = null;
                try
                {
                    c = hostProbe.AcceptTcpClient();
                    c.NoDelay = true;
                    byte[] msg = Encoding.UTF8.GetBytes("port=" + hostMcPort + "\n");
                    c.GetStream().Write(msg, 0, msg.Length);
                }
                catch { if (!hostRun) break; }
                finally { try { if (c != null) c.Close(); } catch { } }
            }
        }

        public static void StopHost()
        {
            hostRun = false;
            var p = hostProc; hostProc = null;
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
            try { if (hostProbe != null) hostProbe.Stop(); } catch { }
            hostProbe = null;
            hostProbeThread = null;
            hostRoom = null;
        }

        // ---------- 玩家端 ----------
        static Process guestProc;
        static volatile bool guestRun;
        static int guestRpc;

        public static bool IsGuestOn { get { return guestRun; } }

        // 成功返回 true 并给出房主的 MC 端口；失败返回 false（调用方回退中继）
        public static bool TryJoin(string room, int localPort, Action<string> log, out int mcPort)
        {
            mcPort = 0;
            StopGuest();
            try
            {
                Ensure(log);
                guestRpc = FreePort(15890);
                File.WriteAllText(Path.Combine(Dir, "guest.toml"), BuildGuestToml(room), new UTF8Encoding(false));
                guestRun = true;
                guestProc = StartCore("guest.toml", guestRpc, "p2p-guest.log");
                if (log != null) log("正在建立 P2P 连接…");
                DateTime until = DateTime.Now.AddSeconds(16);
                while (guestRun && DateTime.Now < until)
                {
                    int p = ProbeHostPort();
                    if (p > 0)
                    {
                        // 找到了房主：再加一条"本机端口 → 房主 MC 端口"的转发
                        bool okTcp = AddForward(guestRpc, "tcp", "0.0.0.0:" + localPort, HostVirtIp + ":" + p);
                        if (okTcp)
                        {
                            AddForward(guestRpc, "udp", "0.0.0.0:" + localPort, HostVirtIp + ":" + p);
                            mcPort = p;
                            HilLog.Write("P2P 玩家端就绪: 房间 " + room + " → " + HostVirtIp + ":" + p + " (本机 " + localPort + ")");
                            return true;
                        }
                    }
                    Thread.Sleep(400);
                }
                HilLog.Write("P2P 玩家端超时: 房间 " + room);
            }
            catch (Exception ex)
            {
                HilLog.Write("P2P 玩家端失败: " + ex.Message);
                if (log != null) log("P2P 直连失败：" + ex.Message);
            }
            StopGuest();
            return false;
        }

        static int ProbeHostPort()
        {
            TcpClient c = null;
            try
            {
                c = new TcpClient();
                var ar = c.BeginConnect(IPAddress.Loopback, GuestProbeLocalPort, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(600)) { try { c.Close(); } catch { } return 0; }
                c.EndConnect(ar);
                c.ReceiveTimeout = 1000;
                c.SendTimeout = 1000;
                using (var sr = new StreamReader(c.GetStream(), Encoding.UTF8))
                {
                    string line = sr.ReadLine();
                    if (line == null) return 0;
                    line = line.Trim();
                    if (line.StartsWith("port="))
                    {
                        int p;
                        if (int.TryParse(line.Substring(5), out p) && p > 0 && p <= 65535) return p;
                    }
                }
                return 0;
            }
            catch { return 0; }
            finally { try { if (c != null) c.Close(); } catch { } }
        }

        static bool AddForward(int rpc, string proto, string bind, string dst)
        {
            try
            {
                string outText, errText;
                int code = RunAndWait(CliExe, new string[]
                {
                    "-p", "127.0.0.1:" + rpc, "port-forward", "add", proto, bind, dst
                }, 8000, out outText, out errText);
                if (code != 0) HilLog.Write("P2P 加转发失败(" + proto + " " + bind + "→" + dst + "): " + errText);
                return code == 0;
            }
            catch (Exception ex)
            {
                HilLog.Write("P2P 加转发异常: " + ex.Message);
                return false;
            }
        }

        public static void StopGuest()
        {
            guestRun = false;
            var p = guestProc; guestProc = null;
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
        }

        public static void StopAll()
        {
            StopHost();
            StopGuest();
        }

        // ---------- 配置生成 ----------
        static string BuildHostToml(string room, int mcPort)
        {
            var sb = new StringBuilder();
            sb.AppendLine("hostname = \"hil-host-" + mcPort + "\"");
            sb.AppendLine("ipv4 = \"" + HostVirtIp + "\"");
            sb.AppendLine("listeners = [\"udp://0.0.0.0:0\", \"tcp://0.0.0.0:0\"]");
            sb.AppendLine("tcp_whitelist = [\"" + mcPort + "\", \"" + HostProbePort + "\"]");
            sb.AppendLine("udp_whitelist = [\"" + mcPort + "\"]");
            sb.AppendLine();
            sb.AppendLine("[network_identity]");
            sb.AppendLine("network_name = \"" + NetworkName(room) + "\"");
            sb.AppendLine("network_secret = \"" + NetworkSecret(room) + "\"");
            sb.AppendLine();
            AppendPeers(sb);
            sb.AppendLine("[flags]");
            sb.AppendLine("no_tun = true");
            sb.AppendLine("latency_first = true");
            sb.AppendLine("multi_thread = true");
            sb.AppendLine("data_compress_algo = \"Zstd\"");
            sb.AppendLine("enable_kcp_proxy = true");
            sb.AppendLine("p2p_only = true");
            return sb.ToString();
        }

        static string BuildGuestToml(string room)
        {
            var sb = new StringBuilder();
            sb.AppendLine("hostname = \"hil-guest-" + Guid.NewGuid().ToString("N").Substring(0, 6) + "\"");
            sb.AppendLine("dhcp = true");
            sb.AppendLine("listeners = [\"udp://0.0.0.0:0\", \"tcp://0.0.0.0:0\"]");
            sb.AppendLine();
            sb.AppendLine("[network_identity]");
            sb.AppendLine("network_name = \"" + NetworkName(room) + "\"");
            sb.AppendLine("network_secret = \"" + NetworkSecret(room) + "\"");
            sb.AppendLine();
            AppendPeers(sb);
            // 探针：本机 39312 → 房主虚拟 IP 39311（拿到 MC 端口后再加真正那条）
            sb.AppendLine("[[port_forward]]");
            sb.AppendLine("bind_addr = \"127.0.0.1:" + GuestProbeLocalPort + "\"");
            sb.AppendLine("dst_addr = \"" + HostVirtIp + ":" + HostProbePort + "\"");
            sb.AppendLine("proto = \"tcp\"");
            sb.AppendLine();
            sb.AppendLine("[flags]");
            sb.AppendLine("no_tun = true");
            sb.AppendLine("latency_first = true");
            sb.AppendLine("multi_thread = true");
            sb.AppendLine("data_compress_algo = \"Zstd\"");
            sb.AppendLine("enable_kcp_proxy = true");
            sb.AppendLine("p2p_only = true");
            return sb.ToString();
        }

        static void AppendPeers(StringBuilder sb)
        {
            foreach (string n in PublicNodes)
            {
                sb.AppendLine("[[peer]]");
                sb.AppendLine("uri = \"" + n + "\"");
            }
            sb.AppendLine();
        }

        static string NetworkName(string room) { return "hil-" + room; }
        static string NetworkSecret(string room) { return "hil-" + room + "-p2p"; }

        // ---------- 进程工具 ----------
        static int FreePort(int start)
        {
            for (int p = start; p < start + 100; p++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    l.Stop();
                    return p;
                }
                catch { }
            }
            return start;
        }

        static Process StartCore(string cfgName, int rpc, string logName)
        {
            var psi = new ProcessStartInfo();
            psi.FileName = CoreExe;
            psi.Arguments = "-c \"" + Path.Combine(Dir, cfgName) + "\" -r 127.0.0.1:" + rpc;
            psi.WorkingDirectory = Dir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            string logPath = Path.Combine(Dir, logName);
            var proc = new Process();
            proc.StartInfo = psi;
            proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data != null) try { File.AppendAllText(logPath, e.Data + "\n", new UTF8Encoding(false)); } catch { }
            };
            proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data != null) try { File.AppendAllText(logPath, e.Data + "\n", new UTF8Encoding(false)); } catch { }
            };
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            return proc;
        }

        static int RunAndWait(string exe, string[] args, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = ""; stderr = "";
            var psi = new ProcessStartInfo();
            psi.FileName = exe;
            var sb = new StringBuilder();
            foreach (string a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (a.IndexOf(' ') >= 0) sb.Append('"').Append(a).Append('"'); else sb.Append(a);
            }
            psi.Arguments = sb.ToString();
            psi.WorkingDirectory = Dir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (var p = Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync();
                var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -1; }
                stdout = o.Result; stderr = e.Result;
                return p.ExitCode;
            }
        }
    }
}
