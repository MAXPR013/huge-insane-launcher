// HugeLauncher.Ui - UI 卡顿哨兵：后台线程监测 UI 心跳，卡死 >500ms 记录到 hil.log，
// 卡死超过 3 秒额外写 hang.log（本地盘）并留"上次卡死"标记，下次启动自动低 I/O 模式。
// 只观测，不改任何现有行为。
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using HugeLauncher;

namespace HugeLauncher.Ui
{
    static class UiWatchdog
    {
        // 当前页面 key，主窗口 Navigate 时更新；哨兵日志里带上它
        public static string Context = "";

        static DateTime lastPong = DateTime.UtcNow;
        static bool started, stalled;
        static DateTime stallStart;

        const double StallMs = 500;     // 超过即判定卡顿
        const double HangMs = 3000;     // 超过即判定"卡死"，写现场 + 下次低 I/O
        const int BeatMs = 100;         // UI 心跳间隔
        const int PatrolMs = 200;       // 哨兵巡查间隔

        public static void Start(Dispatcher uiDispatcher)
        {
            if (started) return;
            started = true;

            // 心跳：Background 优先级，UI 线程被占死或长期繁忙都会体现为心跳中断
            var timer = new DispatcherTimer(DispatcherPriority.Background, uiDispatcher);
            timer.Interval = TimeSpan.FromMilliseconds(BeatMs);
            timer.Tick += delegate { lastPong = DateTime.UtcNow; };
            timer.Start();

            var th = new Thread(new ThreadStart(delegate
            {
                while (true)
                {
                    Thread.Sleep(PatrolMs);
                    var gap = DateTime.UtcNow - lastPong;
                    if (!stalled && gap.TotalMilliseconds > StallMs)
                    {
                        stalled = true;
                        stallStart = lastPong;
                        HilLog.Write("[哨兵] UI 无响应开始（页面: " + Context + "）");
                    }
                    else if (stalled && gap.TotalMilliseconds <= StallMs)
                    {
                        stalled = false;
                        double ms = (DateTime.UtcNow - stallStart).TotalMilliseconds;
                        HilLog.Write("[哨兵] UI 恢复，本次卡顿 " + (ms / 1000.0).ToString("0.0") +
                                     " 秒（页面: " + Context + "）");
                        if (ms >= HangMs) DumpHang(ms);
                    }
                }
            }));
            th.IsBackground = true;
            th.Start();
        }

        // 卡死现场：只写本地盘（%LOCALAPPDATA%），绝不碰启动器所在盘
        static void DumpHang(double ms)
        {
            try
            {
                Directory.CreateDirectory(Paths.LogDir);
                var p = System.Diagnostics.Process.GetCurrentProcess();
                var sb = new StringBuilder();
                sb.AppendLine("=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  UI 卡死 ===");
                sb.AppendLine("卡死时长: " + (ms / 1000.0).ToString("0.0") + " 秒   页面: " + Context);
                sb.AppendLine("启动器路径: " + Paths.Root + "   可移动盘: " + Paths.Removable + "   低IO: " + Paths.LowIo);
                sb.AppendLine("工作集: " + (p.WorkingSet64 / 1048576) + "MB  线程: " + p.Threads.Count +
                              "  句柄: " + p.HandleCount + "  CPU: " + p.TotalProcessorTime.TotalSeconds.ToString("0.0") + "s");
                sb.AppendLine("日志目录: " + Paths.LogDir);
                File.AppendAllText(Path.Combine(Paths.LogDir, "hang.log"), sb.ToString());
                File.WriteAllText(Path.Combine(Paths.StateDir, "last-hang.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch { }
        }
    }
}
