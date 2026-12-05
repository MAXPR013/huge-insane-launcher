// HugeLauncher - 兼容性检测：真实系统版本 / Java 主版本 / 版本支持规则
//
// 背景：HIL 之前没有 app.manifest，Environment.OSVersion 永远返回 6.2.9200（Vista 兼容值），
// 分不清 Win7 / 8 / 8.1 / 10 / 11，所以“系统太旧导致启动失败”这类问题只能靠猜。
// 这里用 RtlGetVersion（最准）+ 注册表（交叉校验）拿真实版本。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HugeLauncher
{
    static class OsInfo
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OsVersionInfoEx
        {
            public int dwOSVersionInfoSize;
            public int dwMajorVersion;
            public int dwMinorVersion;
            public int dwBuildNumber;
            public int dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
        }

        [DllImport("ntdll.dll", CharSet = CharSet.Unicode)]
        static extern int RtlGetVersion(ref OsVersionInfoEx info);

        public static int Major, Minor, Build;
        public static string Family = "Unknown";     // Win11 / Win10 / Win81 / Win8 / Win7 / Server / Unknown
        public static string ProductName = "";
        public static bool Loaded;

        public static void Load()
        {
            if (Loaded) return;
            Loaded = true;
            try { ReadRtl(); } catch { }
            if (Build <= 0) { try { ReadRegistry(); } catch { } }
            if (Build <= 0)
            {
                // 两个都没成：退回 Environment（有 manifest 时是真实值）
                try
                {
                    var v = Environment.OSVersion.Version;
                    Major = v.Major; Minor = v.Minor; Build = v.Build;
                }
                catch { }
            }
            Family = Classify();
        }

        static void ReadRtl()
        {
            var info = new OsVersionInfoEx();
            info.dwOSVersionInfoSize = Marshal.SizeOf(typeof(OsVersionInfoEx));
            if (RtlGetVersion(ref info) != 0) return;
            Major = info.dwMajorVersion;
            Minor = info.dwMinorVersion;
            Build = info.dwBuildNumber;
        }

        static void ReadRegistry()
        {
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                       @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (key == null) return;
                string pn = key.GetValue("ProductName") as string;
                if (!string.IsNullOrEmpty(pn)) ProductName = pn;
                string cb = key.GetValue("CurrentBuildNumber") as string;
                int b;
                if (cb != null && int.TryParse(cb, NumberStyles.Integer, CultureInfo.InvariantCulture, out b)) Build = b;
                if (Build > 0) { Major = 10; Minor = 0; }
                if (Build >= 9200 && Build < 10240) { Major = 6; Minor = 2; }
                if (Build >= 9600 && Build < 10240) { Major = 6; Minor = 3; }
            }
        }

        static string Classify()
        {
            if (Build >= 22000) return "Win11";
            if (Build >= 10240) return "Win10";
            if (Build >= 9600) return "Win81";
            if (Build >= 9200) return "Win8";
            if (Build >= 7601 || Build == 7600) return "Win7";
            return "Unknown";
        }

        // 一行给日志/诊断用
        public static string Describe()
        {
            Load();
            var sb = new StringBuilder();
            sb.Append(Family);
            if (Build > 0) sb.Append(' ').Append(Major).Append('.').Append(Minor).Append('.').Append(Build);
            if (!string.IsNullOrEmpty(ProductName)) sb.Append(" (").Append(ProductName).Append(')');
            try { sb.Append(' ').Append(Environment.Is64BitOperatingSystem ? "x64" : "x86"); } catch { }
            return sb.ToString();
        }
    }

    // Java 主版本探测：只跑一次 java -version，结果缓存
    static class JavaProbe
    {
        static readonly Dictionary<string, int> cache = new Dictionary<string, int>();

        public static int Major(string javawPath)
        {
            if (string.IsNullOrEmpty(javawPath)) return 0;
            lock (cache)
            {
                int v;
                if (cache.TryGetValue(javawPath, out v)) return v;
            }
            int major = 0;
            try
            {
                string javaExe = javawPath.Replace("javaw.exe", "java.exe");
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = File.Exists(javaExe) ? javaExe : javawPath,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    string text = (p.StandardError.ReadToEnd() + "\n" + p.StandardOutput.ReadToEnd());
                    p.WaitForExit(4000);
                    major = ParseMajor(text);
                }
            }
            catch { }
            lock (cache) { cache[javawPath] = major; }
            return major;
        }

        public static int ParseMajor(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var m = Regex.Match(text, "version\\s+\"([^\"]+)\"");
            if (!m.Success) return 0;
            string ver = m.Groups[1].Value;
            var parts = ver.Split('.');
            if (parts.Length == 0) return 0;
            int first;
            if (!int.TryParse(parts[0], out first)) return 0;
            if (first == 1 && parts.Length > 1)
            {
                int second;
                if (int.TryParse(parts[1], out second)) return second;
                return 0;
            }
            return first;
        }
    }

    // 版本兼容规则：某 Java 主版本要求的最低 Windows build
    static class Compat
    {
        public struct Verdict
        {
            public bool Block;        // 明确不支持 → 拦下并给原因
            public bool Warn;         // 能跑但不理想
            public string Reason;     // 给用户看的一句话
            public string Detail;     // 给“详情”用
        }

        // Java 8 是最后一个支持 Win7/8 的大版本；Java 11+ 官方只支持 Win10 1809+
        public const int MinBuildJava8 = 7600;      // Win7
        public const int MinBuildModern = 17763;    // Win10 1809

        public static int MinBuildFor(int javaMajor)
        {
            return javaMajor > 0 && javaMajor <= 8 ? MinBuildJava8 : MinBuildJava;
        }
        const int MinBuildJava = MinBuildModern;

        public static Verdict Check(int javaMajor, string versionId)
        {
            OsInfo.Load();
            var v = new Verdict();
            if (javaMajor <= 0) javaMajor = 8;
            int need = MinBuildFor(javaMajor);

            if (OsInfo.Build > 0 && OsInfo.Build < need)
            {
                v.Block = true;
                v.Reason = "这个版本需要 Java " + javaMajor + "，而你的系统是 " + OsInfo.Family +
                           "（" + OsInfo.Major + "." + OsInfo.Minor + "." + OsInfo.Build + "）";
                var sb = new StringBuilder();
                sb.AppendLine("Java " + javaMajor + " 需要 Windows 10 1809（10.0." + MinBuildModern + "）或更高。");
                sb.AppendLine();
                sb.AppendLine("你可以：");
                sb.AppendLine("· 升级到 Windows 10 / 11（推荐，之后的版本都能玩）");
                if (javaMajor > 8)
                    sb.AppendLine("· 留在这台机器：装 Java 8，玩 1.16.5 及更低的版本");
                sb.AppendLine("· 换一台电脑");
                v.Detail = sb.ToString();
                return v;
            }

            if (OsInfo.Build > 0 && OsInfo.Build < 19045 && javaMajor >= 21)
            {
                v.Warn = true;
                v.Reason = "系统较旧（" + OsInfo.Family + "），建议尽快升级以免后续版本不可用";
            }
            return v;
        }

        // 按 JVM 主版本裁剪它不认识的参数，避免 “Unrecognized VM option” 秒退
        public static List<string> FilterJvmArgs(List<string> args, int javaMajor)
        {
            var outp = new List<string>(args == null ? 0 : args.Count);
            if (args == null) return outp;
            if (javaMajor <= 0) javaMajor = 8;

            for (int i = 0; i < args.Count; i++)
            {
                string a = args[i];
                if (a == null) continue;

                // Java 24+ 才有
                if (javaMajor < 24 && a.StartsWith("-XX:+UseCompactObjectHeaders", StringComparison.Ordinal)) continue;
                // Java 22+ 才有（--enable-native-access[=...]）
                if (javaMajor < 22 && a.StartsWith("--enable-native-access", StringComparison.Ordinal)) continue;
                // Java 9+ 才有 --add-exports / --add-opens（带一个参数值）
                if (javaMajor < 9 && (a == "--add-exports" || a == "--add-opens"))
                {
                    i++; continue;
                }
                if (javaMajor < 9 && (a.StartsWith("--add-exports=", StringComparison.Ordinal) ||
                                      a.StartsWith("--add-opens=", StringComparison.Ordinal))) continue;
                outp.Add(a);
            }
            return outp;
        }
    }
}
