// HugeLauncher - 基础设施：路?配置/JSON/网络/下载?进度模型
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace HugeLauncher
{
    static class Paths
    {
        public static string Root;
        public static string McDir;
        public static string LauncherDir;
        public static string ConfigFile;
        public static string CliLogFile;
        // 本地状态目录：日志/缓存/临时状态一律写这里，不写启动器所在的 U 盘。
        // U 盘随机小写极慢，交互时写日志会把卷拖到超时（真实卡死事故）。
        public static string RootId;
        public static string StateDir;
        public static string CacheDir;
        public static string LogDir;
        public static bool Removable;   // 启动器是否跑在可移动盘上
        public static bool LowIo;       // 低 I/O 模式：少读少写、关掉重渲染

        static Paths()
        {
            Root = AppDomain.CurrentDomain.BaseDirectory;
            McDir = Path.Combine(Root, ".minecraft");
            LauncherDir = Path.Combine(Root, "HugeInsaneLauncher");
            ConfigFile = Path.Combine(LauncherDir, "config.ini");
            CliLogFile = Path.Combine(LauncherDir, "cli.log");
            // 状态目录按「启动器所在路径」分开放：拷到别的目录就是另一份数据，
            // 不会出现"换个位置打开却显示昨天的签到/上周的启动记录"。
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HugeInsaneLauncher");
            RootId = RootIdOf(Root);
            StateDir = Path.Combine(baseDir, RootId);
            CacheDir = Path.Combine(StateDir, "cache");
            LogDir = Path.Combine(baseDir, "logs");      // 日志保持全局一份，方便排查
            try
            {
                var di = new DriveInfo(Path.GetPathRoot(Root));
                Removable = di.DriveType == DriveType.Removable;
            }
            catch { Removable = false; }
            string lowIoEnv = Environment.GetEnvironmentVariable("HIL_LOW_IO");
            LowIo = lowIoEnv == "1" ? true : (lowIoEnv == "0" ? false : Removable);   // U 盘默认低 I/O，可用 HIL_LOW_IO=0 强制关掉
        }

        // 路径 → 稳定的短 ID（SHA1 前 10 位），同一个目录永远同一份状态
        static string RootIdOf(string root)
        {
            try
            {
                using (var sha = System.Security.Cryptography.SHA1.Create())
                {
                    byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes((root ?? "").TrimEnd('\\').ToLowerInvariant()));
                    var sb = new StringBuilder();
                    for (int i = 0; i < 5; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "default"; }
        }

        public static void EnsureDirs()
        {
            // 品牌改名迁移：旧配置目录 HugeGoingLauncher ?HugeInsaneLauncher（老用户首次升级时整体搬走。
        string oldDir = Path.Combine(Root, "HugeGoingLauncher");
            if (!Directory.Exists(LauncherDir) && Directory.Exists(oldDir))
            {
                try { Directory.Move(oldDir, LauncherDir); } catch { }
            }
            Directory.CreateDirectory(McDir);
            Directory.CreateDirectory(LauncherDir);
            Directory.CreateDirectory(StateDir);
            Directory.CreateDirectory(CacheDir);
            Directory.CreateDirectory(LogDir);
            MigrateStateOnce();
            EnsureImages();
        }

        // 一次性迁移的总闸：以前 EnsureDirs 每次被调（启动 + 每次存配置都会调）都重跑一遍迁移，
        // 结果老位置 update\pending-report.json 被反复搬回来 → 每次开启动器都弹更新报告。
        // 现在迁移跑完就落一个标记，之后直接跳过；update 这类临时目录也不再搬。
        static string MigratedFlag
        {
            get { return Path.Combine(StateDir, "migrated.v2"); }
        }

        static void MigrateStateOnce()
        {
            try
            {
                if (File.Exists(MigratedFlag)) return;
                MigrateState();
                MigrateLegacyState();
                File.WriteAllText(MigratedFlag, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), new UTF8Encoding(false));
            }
            catch { }
        }

        // 一次性迁移：老版本把日志/缓存/状态写在启动器目录（可能就是 U 盘）。
        // 新版统一搬到本地 %LOCALAPPDATA%；搬不动的留在原处也不影响使用。
        // 26.12.3~26.12.11 用的是全局 StateDir：那批文件搬到当前路径专属目录（只搬一次）
        static void MigrateLegacyState()
        {
            try
            {
                string legacy = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HugeInsaneLauncher");
                if (string.Equals(legacy, StateDir, StringComparison.OrdinalIgnoreCase)) return;
                string[] files = { "checkin.dat", "ideas.dat", "stats.dat", "dashboard.dat", "fun.dat" };
                foreach (string f in files)
                {
                    string a = Path.Combine(legacy, f), b = Path.Combine(StateDir, f);
                    if (File.Exists(a) && !File.Exists(b)) { try { File.Copy(a, b, false); } catch { } }
                }
                foreach (string d in new string[] { "cache" })
                {
                    string a = Path.Combine(legacy, d), b = Path.Combine(StateDir, d);
                    if (!Directory.Exists(a)) continue;
                    try
                    {
                        Directory.CreateDirectory(b);
                        foreach (string f in Directory.GetFiles(a))
                        {
                            string dst = Path.Combine(b, Path.GetFileName(f));
                            if (!File.Exists(dst)) File.Copy(f, dst, false);
                        }
                    }
                    catch { }
                }
                // 老位置 update 里的临时状态（更新报告、接力 bat）不该留也不该搬，直接清掉
                try { File.Delete(Path.Combine(legacy, "update", "pending-report.json")); } catch { }
                try { File.Delete(Path.Combine(legacy, "update", "hil_update.bat")); } catch { }
            }
            catch { }
        }

        static void MigrateState()
        {
            try
            {
                string[] files = { "checkin.dat", "ideas.dat", "stats.dat", "dashboard.dat", "fun.dat" };
                foreach (string f in files)
                {
                    string a = Path.Combine(LauncherDir, f), b = Path.Combine(StateDir, f);
                    if (File.Exists(a) && !File.Exists(b)) { try { File.Move(a, b); } catch { } }
                }
                string[] dirs = { "cache", "logs" };
                foreach (string d in dirs)
                {
                    string a = Path.Combine(LauncherDir, d), b = Path.Combine(StateDir, d);
                    if (!Directory.Exists(a)) continue;
                    try
                    {
                        Directory.CreateDirectory(b);
                        foreach (string f in Directory.GetFiles(a))
                        {
                            string dst = Path.Combine(b, Path.GetFileName(f));
                            if (!File.Exists(dst)) File.Copy(f, dst, false);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // 内嵌界面贴图：单文件 exe 分发时（旁边没有 Images/），启动时从 exe 资源释放到配置目录。
        // 资源名规则见 build.bat：img.<相对路径的点号形式>，例如 img.Blocks.Grass.png
        // 已存在的文件一律跳过：老用户目录里的图不会被覆盖，删掉某张也会自动补回。
        static readonly string[] ImageFiles = new string[]
        {
            "Blocks/Anvil.png", "Blocks/CobbleStone.png", "Blocks/CommandBlock.png",
            "Blocks/CraftingTable.png", "Blocks/Egg.png", "Blocks/Furnace.png",
            "Blocks/GoldBlock.png", "Blocks/Grass.png", "Blocks/GrassPath.png",
            "Blocks/RedstoneBlock.png", "Loaders/Fabric.png", "Loaders/NeoForge.png"
        };

        public static void EnsureImages()
        {
            try
            {
                string imgRoot = Path.Combine(LauncherDir, "Images");
                Assembly asm = Assembly.GetExecutingAssembly();
                for (int i = 0; i < ImageFiles.Length; i++)
                {
                    string rel = ImageFiles[i];
                    string dst = Path.Combine(imgRoot, rel.Replace('/', '\\'));
                    if (File.Exists(dst)) continue;
                    string res = "img." + rel.Replace('/', '.');
                    using (Stream s = asm.GetManifestResourceStream(res))
                    {
                        if (s == null) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        using (FileStream fs = new FileStream(dst, FileMode.Create, FileAccess.Write))
                            s.CopyTo(fs);
                    }
                }
                EnsureItems(imgRoot, asm);
                EnsureBlocks3D(imgRoot, asm);
                // 调试：HIL_ICON_DUMP=oak_fence,stone_stairs 启动时把方块模型图标渲染出来，便于离线验收
                string dump = Environment.GetEnvironmentVariable("HIL_ICON_DUMP");
                if (!string.IsNullOrEmpty(dump))
                {
                    string[] ids = dump.Split(',');
                    for (int i = 0; i < ids.Length; i++)
                    {
                        string id = ids[i].Trim();
                        if (id.Length > 0) { try { BlockIcon.Get(id); } catch { } }
                    }
                }
            }
            catch { }   // 只读目录等异常不影响启动
        }

        // 3D 方块图标：内嵌 blocks3d.zip（预渲染好的等距图标），首次运行解到 Images\Blocks3D。
        // 没有它的话，把 exe 拷到没有 .minecraft 的机器上，合成查询会退回平面贴图（2D）。
        static void EnsureBlocks3D(string imgRoot, Assembly asm)
        {
            try
            {
                string dir = Path.Combine(imgRoot, "Blocks3D");
                string marker = Path.Combine(dir, ".v");
                if (File.Exists(marker)) return;
                using (Stream s = asm.GetManifestResourceStream("img.blocks3d.zip"))
                {
                    if (s == null) return;
                    string tmp = Path.Combine(imgRoot, "blocks3d.tmp.zip");
                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        s.CopyTo(fs);
                    try
                    {
                        System.IO.Compression.ZipFile.ExtractToDirectory(tmp, dir);
                        File.WriteAllText(marker, "1");
                    }
                    catch { }
                    finally { try { File.Delete(tmp); } catch { } }
                }
            }
            catch { }
        }
        // 物品贴图：内嵌 items.zip（从游戏 jar 抽的 item/block PNG），首次运行整体解到 Images\Items。
        // 用 .v 标记版本：贴图集更新后改版本号，老目录会自动重解（否则新加的图标永远不出现）。
        const string ItemsVersion = "3";

        static void EnsureItems(string imgRoot, Assembly asm)
        {
            try
            {
                string itemsDir = Path.Combine(imgRoot, "Items");
                string marker = Path.Combine(itemsDir, ".v");
                if (File.Exists(marker))
                {
                    try { if (File.ReadAllText(marker).Trim() == ItemsVersion) return; } catch { }
                }
                using (Stream s = asm.GetManifestResourceStream("img.items.zip"))
                {
                    if (s == null) return;
                    string tmp = Path.Combine(imgRoot, "items.tmp.zip");
                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        s.CopyTo(fs);
                    try
                    {
                        if (Directory.Exists(itemsDir)) Directory.Delete(itemsDir, true);
                        System.IO.Compression.ZipFile.ExtractToDirectory(tmp, itemsDir);
                        File.WriteAllText(marker, ItemsVersion);
                    }
                    catch { }
                    finally { try { File.Delete(tmp); } catch { } }
                }
            }
            catch { }
        }

        public static string Fwd(string p) { return p.Replace('\\', '/'); }
        public static string VersionsDir { get { return Path.Combine(McDir, "versions"); } }
        public static string VersionDir(string id) { return Path.Combine(VersionsDir, id); }
        public static string LibrariesDir { get { return Path.Combine(McDir, "libraries"); } }
        public static string AssetsDir { get { return Path.Combine(McDir, "assets"); } }
        public static string RuntimeDir { get { return Path.Combine(McDir, "runtime", "jre"); } }
        public static string JavawExe { get { return Path.Combine(RuntimeDir, "bin", "javaw.exe"); } }
        public static string JavaExe { get { return Path.Combine(RuntimeDir, "bin", "java.exe"); } }
        public static string InstancesDir { get { return Path.Combine(McDir, "instances"); } }
        public static string InstanceDir(string name) { return Path.Combine(InstancesDir, name); }
        // 多运行时：按 Mojang 组件名分目录（如 java-runtime-gamma=17 / delta=21），老版本不再被强行塞新 Java
        public static string RuntimeDirFor(string component)
        {
            return Path.Combine(McDir, "runtime", string.IsNullOrEmpty(component) ? "jre" : component);
        }
        public static string JavawExeFor(string component)
        {
            return Path.Combine(RuntimeDirFor(component), "bin", "javaw.exe");
        }
        // 任意可用?java.exe：旧 jre 优先，否则第一个组件运行时（Forge/NeoForge 安装器用，不挑版本）
        public static string AnyJavaExe
        {
            get
            {
                if (File.Exists(JavaExe)) return JavaExe;
                try
                {
                    string rtRoot = Path.Combine(McDir, "runtime");
                    if (Directory.Exists(rtRoot))
                        foreach (var dir in Directory.GetDirectories(rtRoot))
                        {
                            string p = Path.Combine(dir, "bin", "java.exe");
                            if (File.Exists(p)) return p;
                        }
                }
                catch { }
                return JavaExe;   // 全没有就返回默认路径，让调用方得?找不到文?的明确错。
        }
        }
    }

    class Config
    {
        public string Username = "Player";
        public List<string> UserHistory = new List<string>();
        public List<string> RecentLaunches = new List<string>();   // 最近启动的版本（新→旧，悬浮球快速启动用。
        public List<string> RecentServers = new List<string>();    // 最近碰过的服务器地址（首页小部件用）
        public string VersionId = "";
        public bool ShowSnapshots = false;
        public string NavOrder = "";          // 左侧导航顺序（逗号分隔 key；空=默认）
        public string NavHidden = "";         // 被删掉的导航项（逗号分隔 key）
        public string CollapsedGroups = "";     // 下载页折叠状态（release,snapshot,fool,old 逗号分隔）
        public bool Onboarded = false;          // 新手引导是否已完。
        public int OnboardStep = 0;             // 引导断点（中途关掉下次接着看）
        public int MemoryMb = 2048;
        public string Priority = "正常";       // ?/ 高于正常 / 正常
        public double AnimSpeed = 1.0;          // 0 - 2
        public string Theme = "绿";             // 绿/蓝/紫/粉/白
        public bool InstallJavaToSystemAsked = false;
        public bool LogExpanded = false;        // 底部日志面板是否展开
        public bool DefenderTipShown = false;   // 是否已提示过 Defender 排除项建议
        public bool AiEnabled = true;           // 开启 AI 史蒂夫（H史），默认开
        public string AiApiKey = "";            // DeepSeek API Key（选填；空 = 内置免费通道 AiClient.BuiltinRelay。
        public string AiEndpoint = "https://api.deepseek.com/v1";   // 仅自?Key 时生。
        public bool AiAnim = true;              // H史拟人动画（ACTING 演戏开关）
        public bool LiquidGlass = true;         // 液态玻璃（兼容旧字段；true=流光。
        public string Skin = "liquid";          // liquid=流光 / frost=霜面 / solid=素底
        public string Layout = "vertical";       // classic=经典横排 / vertical=纵向舞台
        public bool GcBoost = true;             // JVM GC 优化参数（治卡顿，默认开。
        public string ModrinthMirror = "";      // Modrinth 反代基址（空=官方直连。
        public bool FloatBallOn = true;         // 桌面悬浮球（H?下载/服务?极简面板。
        public double FloatBallX = -1;          // 球心屏幕坐标?1 = 默认右下。
        public double FloatBallY = -1;
        public bool LightMode = false;          // 亮色模式（白底深字；渐变罩切换）
        public bool AutoDayNight = true;        // 自动调色?:00-19:00 亮色，其余暗色（开着时手动开关被托管。
        public bool AutoUpdate = true;          // 启动时自动检查新版本（先问再更）
        public bool SlimeOn = true;             // 流动史莱姆背景（壁纸取色?metaball 色块。
        public bool SlimeUserSet;               // 用户是否手动动过史莱姆开关（首次按主题给默认值）
        public double SlimeBlurBg = 8;          // 背景模糊半径 px
        public int SlimeFrostMid = 60;          // [已废弃] 中层不透明度调节已砍，启动时锁?60；字段仅为读旧配置不报错
        public double SlimeBlurFore = 0;        // [已废弃] 前景柔化已砍，启动时锁定 0

        public void PushUserHistory(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            UserHistory.Remove(name);
            UserHistory.Insert(0, name);
            while (UserHistory.Count > 10) UserHistory.RemoveAt(UserHistory.Count - 1);
        }

        public void PushRecentLaunch(string ver)
        {
            if (string.IsNullOrEmpty(ver)) return;
            RecentLaunches.Remove(ver);
            RecentLaunches.Insert(0, ver);
            while (RecentLaunches.Count > 10) RecentLaunches.RemoveAt(RecentLaunches.Count - 1);
            try { Stats.OnLaunch(ver); } catch { }
        }

        // 最近碰过的服务器：从联机页复制地址时记一笔，最多留 5 。
        public void PushRecentServer(string addr)
        {
            if (string.IsNullOrEmpty(addr)) return;
            RecentServers.Remove(addr);
            RecentServers.Insert(0, addr);
            while (RecentServers.Count > 5) RecentServers.RemoveAt(RecentServers.Count - 1);
            try { Save(); } catch { }
        }

        static string JoinCsv(List<string> l) { return string.Join(",", l.ToArray()); }

        // 从磁盘重新读一遍并覆盖到当前实例（还原点恢复后用，避免内存旧值再写回去）
        public void ReloadFromDisk()
        {
            try
            {
                var c = Load();
                if (c == null) return;
                var fields = typeof(Config).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                foreach (var f in fields)
                {
                    if (f.IsLiteral || f.IsInitOnly) continue;
                    f.SetValue(this, f.GetValue(c));
                }
            }
            catch { }
        }
        public static Config Load()
        {
            var c = new Config();
            bool hasSkin = false;
            try
            {
                if (!File.Exists(Paths.ConfigFile)) return c;
                foreach (var line in File.ReadAllLines(Paths.ConfigFile, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    int n; double d;
                    switch (k)
                    {
                        case "Username": c.Username = v; break;
                        case "UserHistory":
                            c.UserHistory.Clear();
                            foreach (var s in v.Split(',')) if (s.Length > 0) c.UserHistory.Add(s);
                            break;
                        case "RecentLaunches":
                            c.RecentLaunches.Clear();
                            foreach (var s in v.Split(',')) if (s.Length > 0) c.RecentLaunches.Add(s);
                            break;
                        case "RecentServers":
                            c.RecentServers.Clear();
                            foreach (var s in v.Split(',')) if (s.Length > 0) c.RecentServers.Add(s);
                            break;
                        case "VersionId": c.VersionId = v; break;
                        case "ShowSnapshots": c.ShowSnapshots = (v == "1"); break;
                        case "NavOrder": c.NavOrder = v; break;
                        case "NavHidden": c.NavHidden = v; break;
                        case "CollapsedGroups": c.CollapsedGroups = v; break;
                        case "Onboarded": c.Onboarded = (v == "1"); break;
                        case "OnboardStep": if (int.TryParse(v, out n)) c.OnboardStep = n; break;
                        case "MemoryMb": if (int.TryParse(v, out n)) c.MemoryMb = n; break;
                        case "Priority": c.Priority = v; break;
                        case "AnimSpeed": if (double.TryParse(v, out d)) c.AnimSpeed = d; break;
                        case "Theme": c.Theme = v; break;
                        case "InstallJavaToSystemAsked": c.InstallJavaToSystemAsked = (v == "1"); break;
                        case "LogExpanded": c.LogExpanded = (v == "1"); break;
                        case "DefenderTipShown": c.DefenderTipShown = (v == "1"); break;
                        case "AiEnabled": c.AiEnabled = (v == "1"); break;
                        case "AiApiKey": c.AiApiKey = v; break;
                        case "AiEndpoint": c.AiEndpoint = v; break;
                        case "AiAnim": c.AiAnim = (v == "1"); break;
                        case "LiquidGlass": c.LiquidGlass = (v == "1"); break;
                        case "Skin": c.Skin = v; hasSkin = true; break;
                        case "Layout": c.Layout = v; break;
                        case "GcBoost": c.GcBoost = (v == "1"); break;
                        case "ModrinthMirror": c.ModrinthMirror = v; break;
                        case "FloatBallOn": c.FloatBallOn = (v == "1"); break;
                        case "FloatBallX": if (double.TryParse(v, out d)) c.FloatBallX = d; break;
                        case "FloatBallY": if (double.TryParse(v, out d)) c.FloatBallY = d; break;
                        case "LightMode": c.LightMode = (v == "1"); break;
                        case "AutoDayNight": c.AutoDayNight = (v == "1"); break;
                        case "AutoUpdate": c.AutoUpdate = (v == "1"); break;
                        case "SlimeOn": c.SlimeOn = (v == "1"); break;
                        case "SlimeUserSet": c.SlimeUserSet = (v == "1"); break;
                        case "SlimeBlurBg": if (double.TryParse(v, out d)) c.SlimeBlurBg = d; break;
                        case "SlimeFrostMid": if (int.TryParse(v, out n)) c.SlimeFrostMid = n; break;
                        case "SlimeBlurFore": if (double.TryParse(v, out d)) c.SlimeBlurFore = d; break;
                    }
                }
            }
            catch { }
            if (!hasSkin) c.Skin = c.LiquidGlass ? "liquid" : "solid";
            if (c.Skin != "liquid" && c.Skin != "frost" && c.Skin != "solid") c.Skin = "liquid";
            if (c.Layout != "classic" && c.Layout != "vertical") c.Layout = "classic";
            if (!c.SlimeUserSet) c.SlimeOn = (c.Skin != "frost");   // 史莱姆默认：霜面关，其余开
            c.LiquidGlass = (c.Skin == "liquid");
            return c;
        }

        public void Save()
        {
            try
            {
                LiquidGlass = (Skin == "liquid");
                Paths.EnsureDirs();
                var lines = new List<string>
                {
                    "Username=" + Username,
                    "UserHistory=" + JoinCsv(UserHistory),
                    "RecentLaunches=" + JoinCsv(RecentLaunches),
                    "RecentServers=" + JoinCsv(RecentServers),
                    "VersionId=" + VersionId,
                    "ShowSnapshots=" + (ShowSnapshots ? "1" : "0"),
                    "NavOrder=" + (NavOrder ?? ""),
                    "NavHidden=" + (NavHidden ?? ""),
                    "CollapsedGroups=" + (CollapsedGroups ?? ""),
                    "Onboarded=" + (Onboarded ? "1" : "0"),
                    "OnboardStep=" + OnboardStep,
                    "MemoryMb=" + MemoryMb,
                    "Priority=" + Priority,
                    "AnimSpeed=" + AnimSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "Theme=" + Theme,
                    "InstallJavaToSystemAsked=" + (InstallJavaToSystemAsked ? "1" : "0"),
                    "LogExpanded=" + (LogExpanded ? "1" : "0"),
                    "DefenderTipShown=" + (DefenderTipShown ? "1" : "0"),
                    "AiEnabled=" + (AiEnabled ? "1" : "0"),
                    "AiApiKey=" + AiApiKey,
                    "AiEndpoint=" + AiEndpoint,
                    "AiAnim=" + (AiAnim ? "1" : "0"),
                    "LiquidGlass=" + (LiquidGlass ? "1" : "0"),
                    "Skin=" + Skin,
                    "Layout=" + Layout,
                    "GcBoost=" + (GcBoost ? "1" : "0"),
                    "ModrinthMirror=" + ModrinthMirror,
                    "FloatBallOn=" + (FloatBallOn ? "1" : "0"),
                    "FloatBallX=" + FloatBallX.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "FloatBallY=" + FloatBallY.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "LightMode=" + (LightMode ? "1" : "0"),
                    "AutoDayNight=" + (AutoDayNight ? "1" : "0"),
                    "AutoUpdate=" + (AutoUpdate ? "1" : "0"),
                    "SlimeOn=" + (SlimeOn ? "1" : "0"),
                    "SlimeUserSet=" + (SlimeUserSet ? "1" : "0"),
                    "SlimeBlurBg=" + SlimeBlurBg.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "SlimeFrostMid=" + SlimeFrostMid,
                    "SlimeBlurFore=" + SlimeBlurFore.ToString(System.Globalization.CultureInfo.InvariantCulture),
                };
                File.WriteAllLines(Paths.ConfigFile, lines.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // ---------- JSON (JavaScriptSerializer 封装) ----------

    class Json
    {
        static JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static Dictionary<string, object> Parse(string text) { return ser.Deserialize<Dictionary<string, object>>(text); }
        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        public static System.Collections.ArrayList Arr(object o) { return o as System.Collections.ArrayList; }
        public static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return v.ToString();
            return null;
        }
        public static long Long(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            { long n; if (long.TryParse(v.ToString(), out n)) return n; }
            return 0;
        }
        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            { bool b; if (bool.TryParse(v.ToString(), out b)) return b; }
            return def;
        }
    }

    // ---------- 进度模型 ----------

    class StepEvent
    {
        public enum Kind { StepStart, StepProgress, StepDone, Log }
        public Kind EventKind;
        public int StepIndex;
        public string StepName = "";
        public long Current, Total;      // 文件。
        public double MbPerSec;          // 当前速度
        public bool Success;
        public string Message = "";

        public static StepEvent Start(int idx, string name) { return new StepEvent { EventKind = Kind.StepStart, StepIndex = idx, StepName = name }; }
        public static StepEvent Prog(int idx, long cur, long tot, double mbps) { return new StepEvent { EventKind = Kind.StepProgress, StepIndex = idx, Current = cur, Total = tot, MbPerSec = mbps }; }
        public static StepEvent Done(int idx, bool ok, string err) { return new StepEvent { EventKind = Kind.StepDone, StepIndex = idx, Success = ok, Message = err ?? "" }; }
        public static StepEvent LogLine(string msg) { return new StepEvent { EventKind = Kind.Log, Message = msg }; }
    }

    // ---------- 网络 ----------

    // 全局网络/磁盘速度统计 + 取消标志（下载池、任务中心共享）
    // 全局连接闸门：worker×chunks 会成倍放大连接数（最多几百个），
    // 前几秒跑满带宽后触发源站/代理限流，速度直接塌到 0.x 上不来。
    // 这里把总并发压在 32 以内：稳定 15MB/s 比"30 秒 30MB/s 然后 1MB/s"好得多。
    static class NetGate
    {
        public const int Max = 32;
        static int used;
        public static int Used { get { return used; } }
        public static bool TryEnter(int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                int cur = System.Threading.Interlocked.CompareExchange(ref used, 0, 0);
                if (cur < Max && System.Threading.Interlocked.CompareExchange(ref used, cur + 1, cur) == cur) return true;
                if (sw.ElapsedMilliseconds >= timeoutMs) return false;
                System.Threading.Thread.Sleep(12);
            }
        }
        public static void Leave() { System.Threading.Interlocked.Decrement(ref used); }
    }

    // 429/403 的 host 冷却：冷却期内优先换镜像，而不是全局降速
    static class HostCool
    {
        static readonly Dictionary<string, DateTime> until = new Dictionary<string, DateTime>();
        static readonly object sync = new object();
        static string HostOf(string url)
        {
            try { return new Uri(url).Host; } catch { return url ?? ""; }
        }
        public static bool Cooling(string url)
        {
            lock (sync)
            {
                DateTime t;
                if (!until.TryGetValue(HostOf(url), out t)) return false;
                return DateTime.UtcNow < t;
            }
        }
        public static void Block(string url, int seconds)
        {
            lock (sync) until[HostOf(url)] = DateTime.UtcNow.AddSeconds(seconds);
        }
    }

    static class NetStats
    {
        public static long NetBytes, DiskBytes;
        public static volatile bool Cancel;
        public static Action CancelHook;      // 取消时调用（比如杀掉正在跑的 Forge 安装器进程）
        public static void RaiseCancel()
        {
            Cancel = true;
            var h = CancelHook;
            if (h != null) { try { h(); } catch { } }
        }
        public static void Begin() { Cancel = false; Interlocked.Exchange(ref NetBytes, 0); Interlocked.Exchange(ref DiskBytes, 0); }
    }

    class DownloadTask
    {
        public string Url, Dest, Sha1;
        public long Size;
        public string Mirror = null;   // 镜像 URL，可?null（接线前保持 null。
        public DownloadTask(string url, string dest, string sha1, long size)
        { Url = url; Dest = dest; Sha1 = sha1; Size = size; }
    }

    static class Net
    {
        static Net()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
            ServicePointManager.DefaultConnectionLimit = 64;
        }

        public static string GetString(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 60000;
            req.UserAgent = "HugeInsaneLauncher/3.0";
            using (var resp = req.GetResponse())
            using (var s = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return s.ReadToEnd();
        }

        static string Sha1Of(string path)
        {
            using (var sha = SHA1.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        // 杀毒软?索引器会短暂锁住刚落盘的文件：IO 操作带退避重试，重试?12 秒才放弃
        static T RetryIo<T>(Func<T> f)
        {
            int wait = 400;
            for (int i = 0; ; i++)
            {
                try { return f(); }
                catch (IOException) { if (i >= 7) throw; Thread.Sleep(wait); wait = Math.Min(wait * 2, 2000); }
                catch (UnauthorizedAccessException) { if (i >= 7) throw; Thread.Sleep(wait); wait = Math.Min(wait * 2, 2000); }
            }
        }

        public static bool Verify(string path, string sha1, long size)
        {
            if (!File.Exists(path)) return false;
            var fi = new FileInfo(path);
            if (fi.Length == 0) return false;
            if (size > 0 && fi.Length != size) return false;
            if (!string.IsNullOrEmpty(sha1)) return RetryIo(() => Sha1Of(path) == sha1);
            return true;
        }

        // 只读 1 字节就断开：用来测"谁先出第一个字节"，代价极小
        public static long TimeToFirstByte(string url, int timeoutMs)
        {
            try
            {
                var req = NewRequest(url);
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var resp = req.GetResponse())
                using (var rs = resp.GetResponseStream())
                {
                    var one = new byte[1];
                    rs.Read(one, 0, 1);
                }
                return sw.ElapsedMilliseconds;
            }
            catch { return -1; }
        }
        const long ChunkThreshold = 2L * 1024 * 1024;    // >=2MB 尝试分块下载
        const long BigFileThreshold = 16L * 1024 * 1024; // >=16MB ?8 。
        const int MaxAttempts = 4;                       // 每文?每分块最大尝试次。
        static HttpWebRequest NewRequest(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 30000;            // 30 秒无响应直接判失败，避免"最后几个文件卡死"
            req.ReadWriteTimeout = 30000;
            req.UserAgent = "HugeInsaneLauncher/3.0";
            req.KeepAlive = true;
            return req;
        }

        // 收到 429/403 时通知下载池降低全局并发
        static void ReportIfThrottled(WebException we)
        {
            var resp = we.Response as HttpWebResponse;
            if (resp != null && ((int)resp.StatusCode == 429 || resp.StatusCode == HttpStatusCode.Forbidden))
            {
                try { HostCool.Block(resp.ResponseUri.AbsoluteUri, 30 + new Random().Next(0, 10)); } catch { }
                DownloadPool.OnThrottled();
            }
        }

        // 返回本次实际下载字节数（已存在跳过返?0，失败返?-1。
        public static long DownloadFile(DownloadTask t, Action<long> bytesCallback)
        {
            if (NetStats.Cancel) return -1;
            if (Verify(t.Dest, t.Sha1, t.Size)) { ResumeClear(t); return 0; }
            // 主源在冷却 → 临时和镜像互换（下次重试再换回来）
            if (!string.IsNullOrEmpty(t.Mirror) && HostCool.Cooling(t.Url) && !HostCool.Cooling(t.Mirror))
            {
                string tmp = t.Url; t.Url = t.Mirror; t.Mirror = tmp;
            }
            bool gated = NetGate.TryEnter(4000);
            Directory.CreateDirectory(Path.GetDirectoryName(t.Dest));
            long r;
            bool chunked = false;
            try
            {
                chunked = t.Size >= ChunkThreshold && ProbeRange(t.Url);
                if (chunked)
                    r = DownloadChunked(t, bytesCallback);
                else
                    r = DownloadStreamed(t, bytesCallback);
            }
            finally { if (gated) NetGate.Leave(); }
            if (r < 0)
            {
                // 分块下载保留现场（dest + .hilpart）供断点续传；整文件下载删掉残留的不完整文件，避免半截文件留盘
                if (!chunked) { try { if (File.Exists(t.Dest)) File.Delete(t.Dest); } catch { } }
            }
            return r;
        }

        // ---------- 分块断点续传：sidecar 记录每块已收字节 ----------

        static string SidecarPath(string dest) { return dest + ".hilpart"; }

        static readonly object resumeLock = new object();

        // 读取续传现场；现场与本次任务不符（大?哈希/块数/文件缺失）返回全零数。
        static long[] ResumeLoad(DownloadTask t, int chunks)
        {
            var zero = new long[chunks];
            try
            {
                string sc = SidecarPath(t.Dest);
                if (!File.Exists(sc) || !File.Exists(t.Dest)) return zero;
                if (new FileInfo(t.Dest).Length != t.Size) return zero;
                var lines = File.ReadAllLines(sc);
                if (lines.Length != chunks + 3) return zero;
                if (long.Parse(lines[0]) != t.Size) return zero;
                string sha = string.IsNullOrEmpty(t.Sha1) ? "-" : t.Sha1;
                if (lines[1] != sha) return zero;
                if (int.Parse(lines[2]) != chunks) return zero;
                var r = new long[chunks];
                long chunkLen = (t.Size + chunks - 1) / chunks;
                for (int i = 0; i < chunks; i++)
                {
                    long v = long.Parse(lines[3 + i]);
                    long maxLen = Math.Min(chunkLen, t.Size - (long)i * chunkLen);
                    r[i] = (v >= 0 && v <= maxLen) ? v : 0;
                }
                return r;
            }
            catch { return zero; }
        }

        // 落盘续传现场（多线程调用，lock 串行化；崩溃顶多损失一点进度）
        static void ResumeSave(DownloadTask t, long[] received)
        {
            lock (resumeLock)
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine(t.Size.ToString());
                    sb.AppendLine(string.IsNullOrEmpty(t.Sha1) ? "-" : t.Sha1);
                    sb.AppendLine(received.Length.ToString());
                    foreach (var r in received) sb.AppendLine(r.ToString());
                    File.WriteAllText(SidecarPath(t.Dest), sb.ToString());
                }
                catch { }
            }
        }

        static void ResumeClear(DownloadTask t)
        {
            try { File.Delete(SidecarPath(t.Dest)); } catch { }
        }

        // 探测服务器是否支?Range（发 bytes=0-0 看是否回 206。
        static bool ProbeRange(string url)
        {
            try
            {
                var req = NewRequest(url);
                req.AddRange(0, 0);
                using (var resp = (HttpWebResponse)req.GetResponse())
                    return resp.StatusCode == HttpStatusCode.PartialContent;
            }
            catch (WebException we) { ReportIfThrottled(we); return false; }
            catch { return false; }
        }

        // 整文件下载：边下边算 SHA1，失败按 300/600/1200ms 退避并换源重试
        static long DownloadStreamed(DownloadTask t, Action<long> bytesCallback)
        {
            bool hasMirror = !string.IsNullOrEmpty(t.Mirror);
            int backoff = 300;
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                string url = (hasMirror && attempt % 2 == 1) ? t.Mirror : t.Url;
                try
                {
                    long bytes = 0;
                    string hash;
                    using (var resp = NewRequest(url).GetResponse())
                    using (var rs = resp.GetResponseStream())
                    using (var fs = new FileStream(t.Dest, FileMode.Create))
                    using (var sha = SHA1.Create())
                    {
                        var buf = new byte[81920];
                        int n;
                        var softSw = System.Diagnostics.Stopwatch.StartNew();
                        while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (NetStats.Cancel) { bytes = -1; break; }
                            // 单连接软上限 3MB/s：让流量"看起来温和"，避免触发链路限速
                            if (softSw.Elapsed.TotalSeconds > 0.5 && bytes / softSw.Elapsed.TotalSeconds > 3.0 * 1024 * 1024)
                                Thread.Sleep(15);
                            fs.Write(buf, 0, n);
                            sha.TransformBlock(buf, 0, n, null, 0); // 流式喂给 SHA1
                            bytes += n;
                            if (bytesCallback != null) bytesCallback(n);
                        }
                        sha.TransformFinalBlock(buf, 0, 0);
                        hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    }
                    if (NetStats.Cancel) return -1;
                    bool ok = bytes > 0
                        && (t.Size <= 0 || bytes == t.Size)
                        && (string.IsNullOrEmpty(t.Sha1) || hash == t.Sha1);
                    if (ok) return bytes;
                    // 校验失败同样视为本次失败，继续换源重。
        }
                catch (WebException we) { ReportIfThrottled(we); }
                catch { }
                if (attempt < MaxAttempts - 1) { Thread.Sleep(backoff); backoff *= 2; }
            }
            return -1;
        }

        // 大文件分块并行下载（前提?ProbeRange 已确认支?Range。
        static long DownloadChunked(DownloadTask t, Action<long> bytesCallback)
        {
            // 镜像不一定支持 Range（BMCLAPI 分流节点常直接回 200）：先探测，不支持就移出轮换，
            // 免得每个轮到镜像的分块都白跑一次完整请求。
            string mirror = t.Mirror;
            if (!string.IsNullOrEmpty(mirror) && !ProbeRange(mirror)) mirror = null;
            int chunks = t.Size >= 64L * 1024 * 1024 ? 8 : 4;
            int room = NetGate.Max - NetGate.Used;          // 别把闸门之外的连接也铺满
            if (room > 0 && chunks > room) chunks = Math.Max(1, room);
            long chunkLen = (t.Size + chunks - 1) / chunks;
            // 断点续传：有现场则跳过已下完的分块、半拉子分块从断点续（resumed 可能为全零）
            long[] resumed = ResumeLoad(t, chunks);
            using (var fs = RetryIo(() => new FileStream(t.Dest, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite)))
                fs.SetLength(t.Size);

            var results = new bool[chunks];
            var threads = new Thread[chunks];
            for (int i = 0; i < chunks; i++)
            {
                int idx = i;
                long start = i * chunkLen;
                long end = Math.Min(t.Size, start + chunkLen) - 1;   // 含端点
                threads[i] = new Thread(delegate() { results[idx] = DownloadChunk(t, mirror, idx, start, end, resumed, bytesCallback); });
                threads[i].IsBackground = true;
                threads[i].Start();
            }
            for (int i = 0; i < chunks; i++) threads[i].Join();
            for (int i = 0; i < chunks; i++) if (!results[i]) return -1;   // 保留现场等下次续传

            // 并行乱序写没法边下边校验，最后一次性读盘校验。
            if (Verify(t.Dest, t.Sha1, t.Size)) { ResumeClear(t); return t.Size; }
            // 校验失败说明内容不可信：连现场一起清掉重下。
            ResumeClear(t);
            try { RetryIo(() => { File.Delete(t.Dest); return 0; }); } catch { }
            return -1;
        }

        // 单分块下载：重试?Range ?块起?已收 继续，且每次换源（主↔镜像交替）
        // resumed：断点续传进度数组（可为 null），每收 512KB 或完成时落盘一。
        static bool DownloadChunk(DownloadTask t, string mirror, int index, long start, long end, long[] resumed, Action<long> bytesCallback)
        {
            bool hasMirror = !string.IsNullOrEmpty(mirror);
            long len = end - start + 1;
            long received = resumed != null ? resumed[index] : 0;
            if (received >= len) return true;   // 续传：该块此前已下完
            long lastSaved = received;
            int backoff = 300;
            for (int attempt = 0; attempt < MaxAttempts && received < len; attempt++)
            {
                // 相邻分块轮流用主/镜像（分?用主?用镜像……），重试再换一次源
                string url = t.Url;
                if (hasMirror && (index + attempt) % 2 == 1) url = mirror;
                try
                {
                    var req = NewRequest(url);
                    req.AddRange(start + received, end);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        if (resp.StatusCode != HttpStatusCode.PartialContent)
                            throw new WebException("服务器未?Range 返回 206");
                        using (var rs = resp.GetResponseStream())
                        using (var fs = new FileStream(t.Dest, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                        {
                            fs.Seek(start + received, SeekOrigin.Begin);
                            var buf = new byte[81920];
                            int n;
                            while (received < len && (n = rs.Read(buf, 0, buf.Length)) > 0)
                            {
                                if (NetStats.Cancel) break;
                                // 钳位：服务器多吐也不许越过分块边。
        int w = (int)Math.Min((long)n, len - received);
                                fs.Write(buf, 0, w);
                                received += w;
                                if (bytesCallback != null) bytesCallback(w);
                                if (resumed != null)
                                {
                                    resumed[index] = received;
                                    if (received - lastSaved >= 524288 || received >= len)
                                    {
                                        lastSaved = received;
                                        ResumeSave(t, resumed);
                                    }
                                }
                                if (w < n) break;
                            }
                        }
                    }
                }
                catch (WebException we) { ReportIfThrottled(we); }
                catch { }
                if (received < len && attempt < MaxAttempts - 1) { Thread.Sleep(backoff); backoff *= 2; }
            }
            return received >= len;
        }
    }

    class DownloadPool
    {
        Queue<DownloadTask> queue = new Queue<DownloadTask>();
        List<string> failures = new List<string>();
        int done, total;
        long bytesTotal;
        Stopwatch watch = Stopwatch.StartNew();
        double lastMb;
        Action<long, long, double> progress; // done, total, MB/s
        int maxWorkers;                      // 本次 Run ?workers，作为动态上限的天花?
        // 自适应并发：全局动态上限（429/403 减半、最少 4；成功后每个文件 +1 缓慢回升）。
        static int dynLimit = 6;    // 温和模式：起步 6 个连接，每秒 +1，最多 16，不追瞬时峰值
        static int active;                 // 当前活跃下载。
        static long lastThrottleTicks;     // 上次限流时间

        public DownloadPool(List<DownloadTask> tasks, Action<long, long, double> progress)
        {
            foreach (var t in tasks) queue.Enqueue(t);
            total = tasks.Count;
            this.progress = progress;
        }

        // 收到 429/403 时调用：动态并发上限减半（下限 4。
        public static void OnThrottled()
        {
            Interlocked.Exchange(ref lastThrottleTicks, DateTime.UtcNow.Ticks);
            while (true)
            {
                int cur = dynLimit;
                int next = Math.Max(6, cur / 2);    // 地板 6：温和模式，失败也别塌到 1
                if (Interlocked.CompareExchange(ref dynLimit, next, cur) == cur) return;
            }
        }

        // 文件成功完成后调用：距上次限流超 10 秒则上限 +1（不超过本次 workers。
        void OnFileSuccess()
        {
            if (DateTime.UtcNow.Ticks - Interlocked.Read(ref lastThrottleTicks) <= 10L * TimeSpan.TicksPerSecond) return;
            while (true)
            {
                int cur = dynLimit;
                int next = Math.Min(maxWorkers, cur + 1);
                if (next == cur) return;
                if (Interlocked.CompareExchange(ref dynLimit, next, cur) == cur) return;
            }
        }

        volatile bool runDone;

        // 监控：吞吐塌方自动降速 + 每 5 秒写一行遥测（谁在拖后腿，日志里能看出来）
        void StartMonitor()
        {
            var th = new Thread(new ThreadStart(delegate
            {
                long last = NetStats.NetBytes;
                double peak = 0; int lowStreak = 0; int tick = 0;
                while (!runDone)
                {
                    Thread.Sleep(1000);
                    if (runDone) break;
                    long now = NetStats.NetBytes;
                    double bps = (now - last) / 1048576.0;
                    last = now;
                    if (bps > peak) peak = bps;
                    if (peak > 8 && bps < peak * 0.3) lowStreak++; else lowStreak = 0;
                    if (lowStreak >= 3)
                    {
                        int cur = dynLimit;
                        int next = Math.Max(8, cur / 2);
                        if (next < cur) Interlocked.Exchange(ref dynLimit, next);
                        lowStreak = 0;
                        try { HilLog.Write("[下载] 吞吐塌方，降到 " + dynLimit + " 并发，暂停 2 秒再爬升（峰值 " + Math.Round(peak, 1) + "MB/s）"); } catch { }
                        Thread.Sleep(2000);
                    }
                    // 温和爬升：每秒 +1，封顶 16（稳定 15 比 30 之后 1 好）
                    if (dynLimit < 16 && dynLimit < maxWorkers)
                    {
                        int cur2 = dynLimit;
                        if (Interlocked.CompareExchange(ref dynLimit, cur2 + 1, cur2) == cur2) { }
                    }
                    if (++tick % 5 == 0)
                    {
                        try
                        {
                            HilLog.Write("[下载] 活跃=" + active + " 上限=" + dynLimit + " 闸门=" + NetGate.Used + "/" + NetGate.Max +
                                         " 速率=" + Math.Round(bps, 1) + "MB/s 峰值=" + Math.Round(peak, 1) + "MB/s 待下=" +
                                         (queue.Count) + " 失败=" + failures.Count);
                        }
                        catch { }
                    }
                }
            }));
            th.IsBackground = true;
            th.Start();
        }

        public List<string> Run(int workers)
        {
            maxWorkers = workers;
            runDone = false;
            StartMonitor();
            var threads = new List<Thread>();
            for (int i = 0; i < workers; i++)
            {
                var th = new Thread(new ThreadStart(Worker));
                th.IsBackground = true;
                th.Start();
                threads.Add(th);
            }
            foreach (var th in threads) th.Join();
            runDone = true;
            return failures;
        }

        void Worker()
        {
            while (true)
            {
                // 活跃下载数达到动态上限时，等 100ms 再取任务（int 读本身原子，直接读即可）
                while (active >= dynLimit) Thread.Sleep(100);
                if (NetStats.Cancel) return;
                DownloadTask t;
                lock (queue)
                {
                    if (queue.Count == 0) return;
                    t = queue.Dequeue();
                }
                Interlocked.Increment(ref active);
                long r;
                try
                {
                    if (NetStats.Cancel) return;
                    r = Net.DownloadFile(t, delegate(long n) { Interlocked.Add(ref bytesTotal, n); Interlocked.Add(ref NetStats.NetBytes, n); });
                }
                catch (Exception ex)
                {
                    // 任何异常都不许把工作线程打死：标记这个文件失败，继续下一个。
                    // 之前这里是 try/finally，异常逃出线程 → 整个下载队列卡死（日志里的 NRE 就是这么来的）。
                    r = -1;
                    try { HilLog.Write("[下载] 失败 " + t.Url + " : " + ex.GetType().Name + " " + ex.Message); } catch { }
                }
                finally { Interlocked.Decrement(ref active); }
                if (r < 0) lock (failures) failures.Add(t.Url);
                else
                {
                    OnFileSuccess();
                    // 磁盘写入统计：按落盘文件大小累加（用于"磁盘速度"）
                    long sz = 0;
                    try { sz = new FileInfo(t.Dest).Length; } catch { }
                    if (sz <= 0) sz = t.Size;
                    Interlocked.Add(ref NetStats.DiskBytes, sz);
                }
                int d = Interlocked.Increment(ref done);
                if (progress != null)   // 每个文件都上报：剩余文件数不再 10 个 10 个跳
                {
                    double sec = watch.Elapsed.TotalSeconds;
                    if (sec > 0.5) lastMb = bytesTotal / 1048576.0 / sec;
                    progress(d, total, lastMb);
                }
            }
        }
    }

    static class Env
    {
        // 检测系?Java（PATH 或常见目录）
        public static bool SystemJavaPresent()
        {
            try
            {
                var psi = new ProcessStartInfo("java.exe", "-version")
                {
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                var p = Process.Start(psi);
                p.WaitForExit(5000);
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        class MemStatus
        {
            public uint Length; public uint MemoryLoad;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
            public MemStatus() { Length = 64; }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(MemStatus ms);

        // 物理内存总量（MB），读不到时?8192 兜底
        public static long TotalPhysMb()
        {
            var ms = new MemStatus();
            if (GlobalMemoryStatusEx(ms)) return (long)(ms.TotalPhys / 1048576);
            return 8192;
        }

        // 当前可用物理内存（MB）；读不到返回 -1（调用方按「不知道」处理，不弹提示）
        public static long AvailPhysMb()
        {
            var ms = new MemStatus();
            if (GlobalMemoryStatusEx(ms)) return (long)(ms.AvailPhys / 1048576);
            return -1;
        }
    }
}

