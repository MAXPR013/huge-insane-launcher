// HugeLauncher - 启动预热：可移动盘上先把 exe 的镜像页顺序读进文件缓存，并把嵌入资源走一遍。
// 目的：交互（悬停/点击）时不要再从 U 盘随机换页 —— 那是真实卡死事故的触发点
// （System 日志 disk/51 "error during a paging operation" + 卷挂起 + 全桌面卡死）。
using System;
using System.IO;
using System.Reflection;

namespace HugeLauncher
{
    static class Warmup
    {
        public static void Run(Action<string> log)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                long bytes = 0;
                using (var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 * 1024))
                {
                    var buf = new byte[128 * 1024];
                    int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0) bytes += n;
                }
                // 可移动盘：把嵌入资源（图标/素材 zip）也顺序读一遍，之后解码命中缓存
                if (Paths.Removable)
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    foreach (string name in asm.GetManifestResourceNames())
                    {
                        try
                        {
                            using (Stream s = asm.GetManifestResourceStream(name))
                            {
                                if (s == null) continue;
                                var b = new byte[16 * 1024];
                                while (s.Read(b, 0, b.Length) > 0) { }
                            }
                        }
                        catch { }
                    }
                }
                if (log != null)
                    log("[预热] exe " + (bytes / 1024) + "KB，用时 " + sw.ElapsedMilliseconds + "ms（可移动盘=" + Paths.Removable + "）");
            }
            catch (Exception ex)
            {
                if (log != null) log("[预热] 跳过（" + ex.Message + "）");
            }
        }

        // 上次运行卡死过（看门狗留了标记）→ 本次自动低 I/O 模式，启动后手动可在设置里改回来
        public static void CheckLastHang(Action<string> log)
        {
            try
            {
                Directory.CreateDirectory(Paths.StateDir);
                string marker = Path.Combine(Paths.StateDir, "last-hang.txt");
                if (!File.Exists(marker)) return;
                Paths.LowIo = true;
                string when = File.ReadAllText(marker);
                try { File.Delete(marker); } catch { }
                if (log != null)
                    log("[低IO] 上次运行出现过卡死（" + when.Trim() + "），本次启用低 I/O 模式：关模糊/3D/壁纸取色");
            }
            catch { }
        }
    }
}
