// HugeLauncher.Ui - 启动屏
// 设计：主题底色（与启动器同深浅）+ 18px 大圆角；中间 logo，外面一圈正方形描边，
// 光点沿正方形边顺时针跑；下方一行“当前步骤”。
// 约束：必须在 Config.Load() 之前显示，所以主题靠“逐行读 config.ini”的轻量快照，不初始化主题系统。
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HugeLauncher.Ui
{
    static class Splash
    {
        const double Box = 132;
        const double CometLen = 26;
        const double CometThick = 3;
        const double DegPerTick = 3.2;
        const double Radius = 18;

        class Skin
        {
            public bool Light;
            public Color Bg;
            public Color Text;
            public Color Dim;
            public Color Accent;
            public Color Bad;
        }

        static Skin skin = new Skin();
        static Window win;
        static Canvas canvas;
        static Border comet;
        static RotateTransform cometRot;
        static TextBlock caption;
        static TextBlock iconText;
        static DispatcherTimer timer;
        static double angle;
        static DateTime started;
        static System.Diagnostics.Stopwatch watch;
        static bool closed;
        static double lastPct = -1;

        public static bool Enabled
        {
            get { return Environment.GetEnvironmentVariable("HIL_NO_SPLASH") != "1"; }
        }

        // 轻量主题快照：只匹配 config.ini 的几行，不建对象
        static void PeekTheme()
        {
            skin.Light = false;
            skin.Bg = Color.FromRgb(0x0B, 0x0C, 0x10);
            skin.Text = Color.FromRgb(0xE8, 0xE8, 0xE8);
            skin.Dim = Color.FromRgb(0x8A, 0x90, 0xA0);
            skin.Accent = Color.FromRgb(0x55, 0xC4, 0x5A);
            skin.Bad = Color.FromRgb(0xD9, 0x53, 0x4F);

            try
            {
                string cfg = Path.Combine(Paths.LauncherDir, "config.ini");
                if (!File.Exists(cfg)) return;
                bool light = false, auto = false;
                string accent = null;
                foreach (string raw in File.ReadAllLines(cfg))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (string.Equals(k, "LightMode", StringComparison.OrdinalIgnoreCase)) light = v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                    else if (string.Equals(k, "AutoDayNight", StringComparison.OrdinalIgnoreCase)) auto = v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                    else if (string.Equals(k, "ThemeColor", StringComparison.OrdinalIgnoreCase)) accent = v;
                }
                if (auto) light = DateTime.Now.Hour >= 6 && DateTime.Now.Hour < 18;
                skin.Light = light;
                if (!string.IsNullOrEmpty(accent) && accent.Length >= 7 && accent[0] == '#')
                {
                    try
                    {
                        skin.Accent = (Color)ColorConverter.ConvertFromString(accent);
                    }
                    catch { }
                }
                if (light)
                {
                    skin.Bg = Color.FromRgb(0xF7, 0xF8, 0xFB);
                    skin.Text = Color.FromRgb(0x23, 0x25, 0x2C);
                    skin.Dim = Color.FromRgb(0x6B, 0x72, 0x82);
                    skin.Bad = Color.FromRgb(0xC8, 0x3E, 0x3A);
                }
            }
            catch { }
        }

        static Color Alpha(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }

        public static void Begin()
        {
            if (!Enabled) return;
            try
            {
                PeekTheme();
                started = DateTime.Now;
                watch = System.Diagnostics.Stopwatch.StartNew();

                bool transparent = Environment.GetEnvironmentVariable("HIL_NO_TRANSPARENT") != "1";

                win = new Window();
                win.WindowStyle = WindowStyle.None;
                win.ResizeMode = ResizeMode.NoResize;
                win.AllowsTransparency = transparent;
                win.Background = transparent ? Brushes.Transparent : new SolidColorBrush(skin.Bg);
                win.Width = 280;
                win.Height = 344;
                win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                win.ShowInTaskbar = false;
                win.Topmost = true;

                var card = new Border();
                card.Background = new SolidColorBrush(skin.Bg);
                card.CornerRadius = transparent ? new CornerRadius(Radius) : new CornerRadius(0);
                card.Margin = transparent ? new Thickness(10) : new Thickness(0);
                if (transparent)
                {
                    var shadow = new System.Windows.Media.Effects.DropShadowEffect();
                    shadow.BlurRadius = 24;
                    shadow.ShadowDepth = 6;
                    shadow.Opacity = skin.Light ? 0.18 : 0.38;
                    card.Effect = shadow;
                }

                var root = new StackPanel();
                root.VerticalAlignment = VerticalAlignment.Center;
                root.HorizontalAlignment = HorizontalAlignment.Center;

                canvas = new Canvas();
                canvas.Width = Box + 24;
                canvas.Height = Box + 24;

                var frame = new Border();
                frame.Width = Box;
                frame.Height = Box;
                frame.BorderThickness = new Thickness(1.5);
                frame.BorderBrush = new SolidColorBrush(Alpha(skin.Accent, (byte)(skin.Light ? 60 : 46)));
                frame.CornerRadius = new CornerRadius(22);
                Canvas.SetLeft(frame, 12);
                Canvas.SetTop(frame, 12);
                canvas.Children.Add(frame);

                var logoHost = new Grid();
                logoHost.Width = Box - 44;
                logoHost.Height = Box - 44;
                Canvas.SetLeft(logoHost, 34);
                Canvas.SetTop(logoHost, 34);
                BitmapSource bmp = null;
                try { bmp = LoadExeIcon(); } catch { }
                if (bmp != null)
                {
                    var img = new Image();
                    img.Source = bmp;
                    img.Stretch = Stretch.Uniform;
                    logoHost.Children.Add(img);
                }
                else
                {
                    iconText = new TextBlock();
                    iconText.Text = "HIL";
                    iconText.FontSize = 40;
                    iconText.FontWeight = FontWeights.Bold;
                    iconText.Foreground = new SolidColorBrush(skin.Accent);
                    iconText.HorizontalAlignment = HorizontalAlignment.Center;
                    iconText.VerticalAlignment = VerticalAlignment.Center;
                    logoHost.Children.Add(iconText);
                }
                canvas.Children.Add(logoHost);

                comet = new Border();
                comet.Width = CometLen;
                comet.Height = CometThick;
                comet.CornerRadius = new CornerRadius(CometThick / 2);
                comet.Background = new SolidColorBrush(skin.Accent);
                comet.RenderTransformOrigin = new Point(0, 0.5);
                cometRot = new RotateTransform(0);
                comet.RenderTransform = cometRot;
                canvas.Children.Add(comet);

                root.Children.Add(canvas);

                caption = new TextBlock();
                caption.Text = "正在启动…";
                caption.FontSize = 12;
                caption.Margin = new Thickness(0, 22, 0, 0);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.TextAlignment = TextAlignment.Center;
                caption.TextWrapping = TextWrapping.Wrap;
                caption.MaxWidth = 220;
                caption.Foreground = new SolidColorBrush(skin.Dim);
                root.Children.Add(caption);

                card.Child = root;
                win.Content = card;
                win.Show();

                StartOrbit();
                Mark("启动屏显示");
                Pump();
            }
            catch { win = null; }
        }

        static void PlaceComet(double t)
        {
            double left = 12, top = 12;
            double s = t * 4.0;
            int seg = (int)Math.Floor(s) % 4;
            double f = s - Math.Floor(s);
            double x, y, ang;
            if (seg == 0) { x = left + Box * f; y = top; ang = 0; }
            else if (seg == 1) { x = left + Box; y = top + Box * f; ang = 90; }
            else if (seg == 2) { x = left + Box * (1 - f); y = top + Box; ang = 180; }
            else { x = left; y = top + Box * (1 - f); ang = 270; }
            Canvas.SetLeft(comet, x);
            Canvas.SetTop(comet, y - CometThick / 2);
            cometRot.Angle = ang;
        }

        static void StartOrbit()
        {
            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(16);
            timer.Tick += delegate
            {
                angle += DegPerTick;
                if (angle >= 360) angle -= 360;
                try { PlaceComet(angle / 360.0); } catch { }
            };
            timer.Start();
        }

        static BitmapSource LoadExeIcon()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetEntryAssembly().Location;
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    if (ico == null) return null;
                    using (var bmp = ico.ToBitmap())
                    {
                        var h = bmp.GetHbitmap();
                        try
                        {
                            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                                h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            return src;
                        }
                        finally { DeleteObject(h); }
                    }
                }
            }
            catch { return null; }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr hObject);

        public static void Step(string text, double percent)
        {
            if (win == null || closed) return;
            try
            {
                if (percent < lastPct) percent = lastPct;
                lastPct = percent;
                if (caption != null && text != null) caption.Text = text;
                Pump();
            }
            catch { }
        }

        public static void Fail(string reason)
        {
            if (win == null || closed) return;
            try
            {
                if (timer != null) timer.Stop();
                if (comet != null) comet.Background = new SolidColorBrush(skin.Bad);
                if (iconText != null) { iconText.Text = "!"; iconText.Foreground = new SolidColorBrush(skin.Bad); }
                if (caption != null) { caption.Text = reason; caption.Foreground = new SolidColorBrush(skin.Bad); }
                Pump();
            }
            catch { }
        }

        public static void Mark(string what)
        {
            try
            {
                long ms = watch == null ? 0 : watch.ElapsedMilliseconds;
                HilLog.Write("[启动] " + ms + "ms  " + what);
            }
            catch { }
        }

        public static void Close()
        {
            if (win == null || closed) return;
            closed = true;
            try
            {
                double elapsed = (DateTime.Now - started).TotalMilliseconds;
                double wait = elapsed < 500 ? 500 - elapsed : 0;
                if (wait <= 0) { DoClose(); return; }
                var t = new DispatcherTimer();
                t.Interval = TimeSpan.FromMilliseconds(wait);
                t.Tick += delegate { t.Stop(); DoClose(); };
                t.Start();
            }
            catch { try { win.Close(); } catch { } }
        }

        static void DoClose()
        {
            try
            {
                if (timer != null) timer.Stop();
                if (win == null) return;
                var w = win;
                win = null;
                w.Opacity = 0;
                var t = new DispatcherTimer();
                t.Interval = TimeSpan.FromMilliseconds(140);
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
