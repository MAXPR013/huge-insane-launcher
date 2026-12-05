// HugeLauncher.Ui - 启动屏：双击后先给反馈，再在主窗构建过程中报告进度
//
// 目的：HIL 主窗要等配置、环境、玻璃、壁纸取色、首页小部件全做完才显示，
// 用户双击后有 2~4 秒“没反应”。启动屏只画纯色 + 文字 + 一根进度条，150ms 内就能出现。
// 不做任何特效，避免自己成为新的启动负担。
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace HugeLauncher.Ui
{
    static class Splash
    {
        static Window win;
        static TextBlock caption;
        static Border barFill;
        static TextBlock icon;
        static TextBlock iconSub;
        static DateTime started;
        static System.Diagnostics.Stopwatch watch;
        static bool closed;
        static double lastPct = -1;
        const double BarWidth = 208;

        public static bool Enabled
        {
            get
            {
                if (Environment.GetEnvironmentVariable("HIL_NO_SPLASH") == "1") return false;
                return true;
            }
        }

        public static void Begin()
        {
            if (!Enabled) return;
            try
            {
                started = DateTime.Now;
                watch = System.Diagnostics.Stopwatch.StartNew();
                Mark("启动屏显示");
                win = new Window();
                win.WindowStyle = WindowStyle.None;
                win.ResizeMode = ResizeMode.NoResize;
                win.AllowsTransparency = false;       // 透明窗在 WPF 上很贵，启动屏不用
                win.Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0C, 0x10));
                win.Width = 260;
                win.Height = 300;
                win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                win.ShowInTaskbar = false;
                win.Topmost = true;
                try { win.Icon = null; } catch { }

                var root = new Grid();
                root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(72) });

                var mid = new StackPanel();
                mid.VerticalAlignment = VerticalAlignment.Center;
                mid.HorizontalAlignment = HorizontalAlignment.Center;

                icon = new TextBlock();
                icon.Text = "HIL";
                icon.FontSize = 44;
                icon.FontWeight = FontWeights.Bold;
                icon.Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0xC4, 0x5A));
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                mid.Children.Add(icon);

                iconSub = new TextBlock();
                iconSub.Text = "Huge Insane Launcher";
                iconSub.FontSize = 11.5;
                iconSub.Margin = new Thickness(0, 6, 0, 0);
                iconSub.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x90, 0xA0));
                iconSub.HorizontalAlignment = HorizontalAlignment.Center;
                mid.Children.Add(iconSub);

                Grid.SetRow(mid, 0);
                root.Children.Add(mid);

                var barWrap = new Border();
                barWrap.Width = BarWidth;
                barWrap.Height = 2;
                barWrap.CornerRadius = new CornerRadius(1);
                barWrap.Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x3A));
                barWrap.HorizontalAlignment = HorizontalAlignment.Center;
                barWrap.VerticalAlignment = VerticalAlignment.Center;

                barFill = new Border();
                barFill.Width = 0;
                barFill.Height = 2;
                barFill.CornerRadius = new CornerRadius(1);
                barFill.Background = new SolidColorBrush(Color.FromRgb(0x55, 0xC4, 0x5A));
                barFill.HorizontalAlignment = HorizontalAlignment.Left;
                barWrap.Child = barFill;

                Grid.SetRow(barWrap, 1);
                root.Children.Add(barWrap);

                caption = new TextBlock();
                caption.Text = "正在启动…";
                caption.FontSize = 11.5;
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.Margin = new Thickness(0, 14, 0, 0);
                caption.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x90, 0xA0));
                Grid.SetRow(caption, 2);
                root.Children.Add(caption);

                win.Content = root;
                win.Show();
                Pump();
            }
            catch { win = null; }
        }

        // 启动耗时埋点：每次报告一步都记一条，用于校准真实瓶颈
        public static void Mark(string what)
        {
            try
            {
                long ms = watch == null ? 0 : watch.ElapsedMilliseconds;
                HilLog.Write("[启动] " + ms + "ms  " + what);
            }
            catch { }
        }
        // 报告一步：文案 + 百分比（0~100）
        public static void Step(string text, double percent)
        {
            if (win == null || closed) return;
            try
            {
                if (percent < lastPct) percent = lastPct;   // 只前进不后退
                lastPct = percent;
                if (caption != null && text != null) caption.Text = text;
                if (barFill != null) barFill.Width = BarWidth * Math.Max(0, Math.Min(100, percent)) / 100.0;
                Pump();
            }
            catch { }
        }

        // 失败：留在屏幕上把原因说清楚（不再静默退出）
        public static void Fail(string reason)
        {
            if (win == null || closed) return;
            try
            {
                if (icon != null) { icon.Text = "!"; icon.Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x53, 0x4F)); }
                if (iconSub != null) { iconSub.Text = "启动失败"; iconSub.Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x53, 0x4F)); }
                if (caption != null) { caption.Text = reason; caption.TextWrapping = TextWrapping.Wrap; caption.TextAlignment = TextAlignment.Center; caption.Margin = new Thickness(16, 14, 16, 0); }
                if (barFill != null) barFill.Background = new SolidColorBrush(Color.FromRgb(0xD9, 0x53, 0x4F));
                Pump();
            }
            catch { }
        }

        // 主窗首帧就绪后调用；不足 400ms 则等够再关，避免一闪而过
        public static void Close()
        {
            if (win == null || closed) return;
            closed = true;
            try
            {
                double elapsed = (DateTime.Now - started).TotalMilliseconds;
                double wait = elapsed < 400 ? 400 - elapsed : 0;
                if (wait <= 0) { DoClose(); return; }
                var timer = new DispatcherTimer();
                timer.Interval = TimeSpan.FromMilliseconds(wait);
                timer.Tick += delegate { timer.Stop(); DoClose(); };
                timer.Start();
            }
            catch { try { win.Close(); } catch { } }
        }

        static void DoClose()
        {
            try
            {
                if (win == null) return;
                var w = win;
                win = null;
                // 简单淡出，不做合成动画（150ms）
                w.Opacity = 0;
                var t = new DispatcherTimer();
                t.Interval = TimeSpan.FromMilliseconds(150);
                t.Tick += delegate { t.Stop(); try { w.Close(); } catch { } };
                t.Start();
            }
            catch { }
        }

        static void Pump()
        {
            try { Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Render, new Action(delegate { })); }
            catch { }
        }
    }
}
