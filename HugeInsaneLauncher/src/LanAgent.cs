// HugeLauncher - LAN 破墙 agent 释放器
// agent jar（tools/lan-agent 构建）内嵌在 exe 里，启动游戏前释放到 HugeLauncher/，
// 经 -javaagent 挂到 MC 客户端，把 LAN 世界的服务端侧会话验证放行（离线玩家可进）。
using System;
using System.IO;
using System.Reflection;

namespace HugeLauncher
{
    static class LanAgent
    {
        const string ResourceName = "hil-lan-agent.jar";
        static string prepared;   // 已释放的 jar 路径（null=未尝试，""=释放失败）

        // 返回可用的 agent jar 路径；释放失败返回 null（游戏照常启动，只是没破墙）
        public static string Ensure()
        {
            if (prepared != null) return prepared.Length > 0 ? prepared : null;
            prepared = "";
            try
            {
                string dir = Path.Combine(Paths.Root, "HugeLauncher");
                Directory.CreateDirectory(dir);
                string jar = Path.Combine(dir, ResourceName);
                using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
                {
                    if (rs == null) { HilLog.Write("LAN破墙 内嵌 agent 资源缺失"); return null; }
                    // 已存在、大小一致、而且真的是个 zip 才复用（被改坏/截断的会重写）
                    if (File.Exists(jar) && new FileInfo(jar).Length == rs.Length && IsJarOk(jar))
                    {
                        prepared = jar;
                        return prepared;
                    }
                    string tmp = jar + ".tmp";
                    using (var fs = File.Create(tmp)) rs.CopyTo(fs);
                    if (File.Exists(jar)) File.Delete(jar);
                    File.Move(tmp, jar);
                }
                prepared = jar;
                HilLog.Write("LAN破墙 agent 已释放: " + jar);
                // 品牌改名遗留清理：旧文件名的 agent jar 没用了
                try { string oldJar = Path.Combine(dir, "hgl-lan-agent.jar"); if (File.Exists(oldJar)) File.Delete(oldJar); } catch { }
            }
            catch (Exception ex)
            {
                HilLog.Write("LAN破墙 agent 释放失败（不影响启动）: " + ex.Message);
            }
            // 挂载前校验：被安全软件改坏 / 上次写入没写完的 jar 会让 JVM 直接
            // "Error opening zip file or JAR manifest missing" → 整个游戏秒退。
            // 这种时候宁可不破墙，也不能把游戏打死。
            if (prepared.Length > 0 && !IsJarOk(prepared))
            {
                HilLog.Write("LAN破墙 agent jar 校验失败（可能被杀软改写），本次跳过: " + prepared);
                prepared = "";
            }
            return prepared.Length > 0 ? prepared : null;
        }

        // 只做最基本的 zip 头校验：'PK\x03\x04' 且不是空壳文件。
        // 真正能不能加载交给 JVM，但截断/被替换成文本/0 字节这类问题能提前拦住。
        static bool IsJarOk(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length < 256) return false;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int a = fs.ReadByte(), b = fs.ReadByte(), c = fs.ReadByte(), d = fs.ReadByte();
                    return a == 'P' && b == 'K' && c == 3 && d == 4;
                }
            }
            catch { return false; }
        }
    }
}
