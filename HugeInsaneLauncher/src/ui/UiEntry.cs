using System;
// HugeLauncher.Ui - GUI 入口（Program.cs 的 GUI 分支调用）
namespace HugeLauncher.Ui
{
    static class UiEntry
    {
        static string lastCrashSig;
        static DateTime lastCrashAt;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        public static void Run()
        {
            HilLog.Init();
            HilLog.WriteEnvironment();

            // 启动屏要在 Application 之后、主窗之前出现：先给用户反馈，再干重活
            Splash.Begin();
            Warmup.CheckLastHang(HilLog.Write);
            Splash.Step("正在预热资源…", 6);
            Warmup.Run(HilLog.Write);
            Splash.Step("正在读取配置…", 8);

            var app = new System.Windows.Application();

            // 触屏 / 平板：输入框获得焦点时拉起系统屏幕键盘（无触摸设备时不受影响）
            try
            {
                if (GetSystemMetrics(94) > 0)   // SM_MAXIMUMTOUCHES
                {
                    System.Windows.EventManager.RegisterClassHandler(
                        typeof(System.Windows.Controls.TextBox),
                        System.Windows.UIElement.GotKeyboardFocusEvent,
                        new System.Windows.RoutedEventHandler(delegate(object s, System.Windows.RoutedEventArgs e)
                        {
                            try { System.Diagnostics.Process.Start("TabTip.exe"); } catch { }
                        }));
                }
            }
            catch { }
            // 启动器全局异常兜底：写日志 → 深色错误报告对话框
            app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                string detail = CrashReport.FormatException(e.Exception);
                // 连环异常（比如渲染里每帧抛一次）不要堆出几十个弹窗
                string sig = e.Exception.GetType().FullName + "|" + detail;
                if (sig == lastCrashSig && (DateTime.Now - lastCrashAt).TotalSeconds < 5) return;
                lastCrashSig = sig;
                lastCrashAt = DateTime.Now;
                HilLog.Write("未处理异常(UI): " + detail);
                e.Handled = true;
                try { new CrashDialog(detail, CrashReport.EnvironmentInfo()).ShowDialog(); } catch { }
            };

            Config cfg0;
            try
            {
                cfg0 = Config.Load();
                Splash.Mark("配置已读取");
            }
            catch (System.Exception ex)
            {
                Splash.Fail("读取配置失败：" + ex.Message);
                HilLog.Write("启动失败(配置): " + ex);
                return;
            }

            Splash.Step("正在检查运行环境…", 20);
            DarkScrollBar.Register(app, cfg0.Skin != "solid");   // 流光/霜面用细滚动条，素底用经典滚动条

            Splash.Step("正在初始化界面…", 34);
            MainWindow mw;
            try
            {
                mw = new MainWindow();
                Splash.Mark("主窗构造完成");
            }
            catch (System.Exception ex)
            {
                Splash.Fail("界面初始化失败：" + ex.Message);
                HilLog.Write("启动失败(界面): " + CrashReport.FormatException(ex));
                return;
            }

            Splash.Step("正在准备首页…", 88);
            app.Run(mw);
        }
    }
}
