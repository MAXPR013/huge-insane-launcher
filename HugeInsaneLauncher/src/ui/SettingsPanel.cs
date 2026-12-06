// HugeLauncher.Ui - 设置页（一拆二）：游戏设置（内存/优先级/Java 检测）+ 启动器设置（动画速度/主题配色/AI 史蒂夫）
// 全部即时生效并保存；共享基类提供滚动骨架与样式助手
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HugeLauncher.Ai;
using HugeLauncher.Ui.Pages;

namespace HugeLauncher.Ui
{
    // 大瓷砖：圆角卡片（底色略浅于深背景/略深于亮背景），左上角主题色分类小字，内容加进 Body
    // helpId 非空时分类小字后跟一个「?」帮助点（瓷砖内不再铺与分类同名的白色标题）
    class SettingsTile : Border
    {
        public readonly StackPanel Body;
        public readonly Border Header;
        public SettingsTile(string category, string helpId = null)
        {
            if (Frost.On)
            {
                Background = Frost.Tile;
                BorderBrush = Frost.Edge;
                BorderThickness = new Thickness(1);
            }
            else if (ThemeManager.IsLiquid)
            {
                Background = Glass.SimulatedFace(0.05);
                BorderBrush = Glass.Edge();
                BorderThickness = new Thickness(1);
            }
            else
            {
                Background = Palette.B(Palette.Tile);
            }
            CornerRadius = new CornerRadius(10);
            Padding = new Thickness(0);
            Margin = new Thickness(0, 0, 0, 12);

            Header = new Border();
            Header.Background = null;
            Header.BorderThickness = new Thickness(0);
            Header.Padding = new Thickness(14, 10, 14, 4);
            FrameworkElement capEl = null;
            if (!string.IsNullOrEmpty(category))
            {
                var cap = new TextBlock();
                cap.Text = category;
                cap.FontSize = 11;
                cap.FontWeight = FontWeights.SemiBold;
                var brush = new SolidColorBrush(ThemeManager.CurrentColor);
                ThemeManager.ColorChanged += delegate { brush.Color = ThemeManager.CurrentColor; };
                cap.Foreground = brush;
                capEl = cap;
                if (!string.IsNullOrEmpty(helpId))
                {
                    var capRow = new StackPanel();
                    capRow.Orientation = Orientation.Horizontal;
                    capRow.Children.Add(cap);
                    var dot = HelpCatalog.Dot(helpId);
                    dot.Margin = new Thickness(5, 0, 0, 0);
                    capRow.Children.Add(dot);
                    capEl = capRow;
                }
                Header.Child = capEl;
            }
            else
            {
                Header.Visibility = Visibility.Collapsed;
            }
            Panel.SetZIndex(Header, 10);

            Body = new StackPanel();
            Body.Margin = new Thickness(14, string.IsNullOrEmpty(category) ? 10 : 0, 14, 12);

            var root = new Grid();
            root.RowDefinitions.Add(UiHelpers.AutoRow());
            root.RowDefinitions.Add(UiHelpers.AutoRow());
            root.Children.Add(Header);
            Grid.SetRow(Body, 1);
            root.Children.Add(Body);
            Child = root;
        }
    }

    abstract class SettingsBase : UserControl
    {
        protected Config cfg;
        protected bool loading = true;   // 初始化期间不触发保存
        protected StackPanel stack;
        SmoothScrollViewer scroll;
        readonly List<StickyCard> sticky = new List<StickyCard>();

        protected SettingsBase(Config c)
        {
            cfg = c;
            scroll = new SmoothScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            stack = new StackPanel();
            stack.Margin = new Thickness(16, 6, 16, 14);
            scroll.Content = stack;
            Content = scroll;
            scroll.ScrollChanged += delegate { StickyHeaders.Update(scroll, sticky); };
            // 调试：HIL_SETTINGS_BOTTOM=1 打开就滚到底（离屏截图验收用）
            if (Environment.GetEnvironmentVariable("HIL_SETTINGS_BOTTOM") == "1")
                Dispatcher.BeginInvoke(new Action(delegate { scroll.ScrollToEnd(); }), System.Windows.Threading.DispatcherPriority.Background);
            string scrollEnv = Environment.GetEnvironmentVariable("HIL_SETTINGS_SCROLL");
            double scrollTo;
            if (!string.IsNullOrEmpty(scrollEnv) && double.TryParse(scrollEnv, out scrollTo))
                Dispatcher.BeginInvoke(new Action(delegate { scroll.ScrollToVerticalOffset(scrollTo); }), System.Windows.Threading.DispatcherPriority.Background);

            scroll.SizeChanged += delegate { StickyHeaders.Update(scroll, sticky); };
            IsVisibleChanged += delegate { if (IsVisible) StickyHeaders.Update(scroll, sticky); };
        }

        // 开一块大瓷砖，返回内容面板（后续控件往里面加）；helpId 非空则分类小字后跟「?」
        protected StackPanel AddTile(string category, string helpId = null)
        {
            var t = new SettingsTile(category, helpId);
            stack.Children.Add(t);
            sticky.Add(StickyHeaders.Attach(scroll, t, t.Header, t.Body));
            Dispatcher.BeginInvoke(new Action(delegate { StickyHeaders.Update(scroll, sticky); }),
                System.Windows.Threading.DispatcherPriority.Background);
            return t.Body;
        }

        protected TextBlock MakeLabel(string text)
        {
            var t = new TextBlock();
            t.Text = text;
            t.Foreground = Palette.B(Palette.Text);
            t.FontSize = 13;
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, 14, 0, 6);
            return t;
        }

        // 带「?」帮助钮的标签行（说明文字收进气泡，不再铺灰字）
        protected FrameworkElement MakeLabel(string text, string helpId)
        {
            var t = MakeLabel(text);
            t.Margin = new Thickness(0);
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Margin = new Thickness(0, 14, 0, 6);
            row.Children.Add(t);
            row.Children.Add(HelpCatalog.Dot(helpId));
            return row;
        }

        protected TextBlock MakeValueText(string text)
        {
            var t = new TextBlock();
            t.Text = text;
            t.Foreground = Palette.B(Palette.Dim);
            t.FontSize = 11;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        // 复选框行：MiniCheckBox + 说明文字
        protected MiniCheckBox AddCheckRow(StackPanel parent, string text, bool isChecked)
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            var chk = new MiniCheckBox();
            chk.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(chk);
            if (!string.IsNullOrEmpty(text))   // 空文本 = 裸开关，不留解释文字占位
            {
                var t = new TextBlock();
                t.Text = text;
                t.Foreground = Palette.B(Palette.Text);
                t.FontSize = 12;
                t.VerticalAlignment = VerticalAlignment.Center;
                t.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(t);
            }
            parent.Children.Add(row);
            chk.SetChecked(isChecked, false);
            return chk;
        }

        // 深色输入框（黑底白字细边）
        protected static TextBox MakeInput(string text)
        {
            var box = new TextBox();
            box.Text = text ?? "";
            box.Background = Palette.B(Palette.Input);
            box.Foreground = Palette.B(Palette.Text);
            box.CaretBrush = Palette.B(Palette.Text);
            box.BorderBrush = Palette.B(Palette.Line);
            box.BorderThickness = new Thickness(1);
            box.Padding = new Thickness(8, 5, 8, 5);
            box.FontSize = 12;
            box.Margin = new Thickness(0, 4, 0, 0);
            return box;
        }
    }

    // 游戏设置：内存分配 / 进程优先级 / 系统 Java 检测
    class SettingsGamePanel : SettingsBase
    {
        TextBlock memText;
        TextBlock gpuStatus;
        GlassSlider memSlider;

        public SettingsGamePanel(Config c)
            : base(c)
        {
            // ===== 瓷砖零：游戏目录 / 迁移 =====
            var tileDir = AddTile("游戏目录");
            var dirText = new TextBlock();
            dirText.Text = Paths.McDir;
            dirText.FontSize = 12;
            dirText.Margin = new Thickness(0, 2, 0, 8);
            dirText.TextWrapping = TextWrapping.Wrap;
            dirText.Foreground = Palette.B(Palette.Dim);
            tileDir.Children.Add(dirText);
            var migBtn = new FlatButton("从其他启动器迁移…");
            migBtn.SetFontSize(12);
            migBtn.SetPadding(new Thickness(14, 5, 14, 5));
            migBtn.SetCornerRadius(new CornerRadius(6));
            migBtn.HorizontalAlignment = HorizontalAlignment.Left;
            migBtn.Click += delegate { Navigator.Go("settings:migrate"); };
            tileDir.Children.Add(migBtn);

            // ===== 瓷砖一：性能 =====
            var tilePerf = AddTile("性能");
            var lblMem = MakeLabel("内存分配", "setup:memory");
            lblMem.Margin = new Thickness(0, 2, 0, 6);
            tilePerf.Children.Add(lblMem);
            var memGrid = new Grid();
            memGrid.ColumnDefinitions.Add(UiHelpers.StarCol());
            memGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            memSlider = new GlassSlider();
            memSlider.Minimum = 1024;
            memSlider.Maximum = 16384;
            memSlider.TickFrequency = 512;
            memSlider.IsSnapToTickEnabled = true;
            memSlider.Value = cfg.MemoryMb;
            memSlider.VerticalAlignment = VerticalAlignment.Center;
            memText = MakeValueText(cfg.MemoryMb + " MB");
            memText.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(memText, 1);
            memGrid.Children.Add(memSlider);
            memGrid.Children.Add(memText);
            memSlider.ValueChanged += delegate
            {
                int v = (int)memSlider.Value;
                memText.Text = v + " MB";
                if (loading) return;
                cfg.MemoryMb = v;
                cfg.Save();
            };
            tilePerf.Children.Add(memGrid);

            // 进程优先级
            tilePerf.Children.Add(MakeLabel("进程优先级", "setup:priority"));
            var prioCombo = new DarkComboBox();
            prioCombo.Width = 160;
            prioCombo.HorizontalAlignment = HorizontalAlignment.Left;
            prioCombo.Items.Add("高");
            prioCombo.Items.Add("高于正常");
            prioCombo.Items.Add("正常");
            prioCombo.SelectedItem = cfg.Priority;
            if (prioCombo.SelectedIndex < 0) prioCombo.SelectedIndex = 2;
            prioCombo.SelectionChanged += delegate
            {
                if (loading) return;
                cfg.Priority = prioCombo.SelectedItem as string;
                cfg.Save();
            };
            tilePerf.Children.Add(prioCombo);

            // JVM GC 优化（全局默认；版本设置页可按版本覆盖）
            tilePerf.Children.Add(MakeLabel("垃圾回收（GC）优化", "setup:gc"));
            var chkGc = AddCheckRow(tilePerf, "启用 GC 优化参数（减少卡顿尖峰，推荐）", cfg.GcBoost);
            chkGc.Changed += delegate
            {
                if (loading) return;
                cfg.GcBoost = chkGc.IsChecked;
                cfg.Save();
            };

            // ===== 瓷砖二：显卡 =====
            var tileGpu = AddTile("显卡", "setup:gpu");
            var gpuRow = new StackPanel();
            gpuRow.Orientation = Orientation.Horizontal;
            var btnDgpu = new FlatButton("指定独显运行");
            btnDgpu.SetPadding(new Thickness(12, 6, 12, 6));
            btnDgpu.Click += delegate { SetGpuPreference(true); };
            var btnGpuReset = new FlatButton("恢复默认");
            btnGpuReset.SetPadding(new Thickness(12, 6, 12, 6));
            btnGpuReset.Margin = new Thickness(8, 0, 0, 0);
            btnGpuReset.Click += delegate { SetGpuPreference(false); };
            gpuRow.Children.Add(btnDgpu);
            gpuRow.Children.Add(btnGpuReset);
            tileGpu.Children.Add(gpuRow);
            // 状态只在「已指定独显」或设置失败时亮出；默认状态不铺灰字
            gpuStatus = MakeValueText("");
            gpuStatus.Margin = new Thickness(0, 4, 0, 0);
            gpuStatus.Visibility = Visibility.Collapsed;
            tileGpu.Children.Add(gpuStatus);
            RefreshGpuStatus();

            // ===== 瓦片三：网络诊断（只读测试，判断是镜像限速还是链路限速）=====
            var tileNet = AddTile("网络诊断", "setup:net");

            var netBtnRow = new StackPanel();
            netBtnRow.Orientation = Orientation.Horizontal;
            netBtnRow.Margin = new Thickness(0, 8, 0, 0);
            var btnNetDiag = new FlatButton("开始检测");
            btnNetDiag.SetPadding(new Thickness(14, 6, 14, 6));
            netBtnRow.Children.Add(btnNetDiag);
            // 说明收进"?"气泡：默认只留一个问号，别占版面
            var qDot = new Border();
            qDot.Width = 17;
            qDot.Height = 17;
            qDot.CornerRadius = new CornerRadius(9);
            qDot.Margin = new Thickness(8, 0, 0, 0);
            qDot.Background = Palette.B(Palette.GlassA(26));
            qDot.BorderBrush = Palette.B(Palette.GlassA(80));
            qDot.BorderThickness = new Thickness(1);
            qDot.Cursor = Cursors.Hand;
            qDot.VerticalAlignment = VerticalAlignment.Center;
            var qText = new TextBlock();
            qText.Text = "?";
            qText.FontSize = 10.5;
            qText.Foreground = Palette.B(Palette.GlassA(200));
            qText.HorizontalAlignment = HorizontalAlignment.Center;
            qText.VerticalAlignment = VerticalAlignment.Center;
            qDot.Child = qText;
            qDot.ToolTip = "依次测「BMCLAPI 镜像 / Mojang 官方 / HIL 官网」三个源各 5 秒。\n"
                         + "· 前 2 秒快、后 2 秒掉到 35% 以下 = 疑似被限速；\n"
                         + "· 只有镜像慢 = 镜像限流，建议切官方源；\n"
                         + "· 三个都慢 = 链路或运营商限速，换网络/错峰。\n"
                         + "结果会同时写进日志，方便反馈时排查。";
            ToolTipService.SetShowDuration(qDot, 20000);
            // 点击也能看：弹一个气泡（悬停提示 + 点击弹层，两种都行）
            var netPop = new System.Windows.Controls.Primitives.Popup();
            netPop.PlacementTarget = qDot;
            netPop.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            netPop.StaysOpen = false;
            netPop.AllowsTransparency = true;
            var popCard = new Border();
            popCard.MaxWidth = 420;
            popCard.Padding = new Thickness(12, 10, 12, 10);
            popCard.CornerRadius = new CornerRadius(10);
            popCard.Background = Palette.B(Palette.Panel);
            popCard.BorderBrush = Palette.B(Palette.Line);
            popCard.BorderThickness = new Thickness(1);
            var popText = new TextBlock();
            popText.Text = (string)qDot.ToolTip;
            popText.TextWrapping = TextWrapping.Wrap;
            popText.FontSize = 12;
            popText.Foreground = Palette.B(Palette.Text);
            popCard.Child = popText;
            netPop.Child = popCard;
            qDot.MouseEnter += delegate { qDot.Background = Palette.B(Palette.GlassA(64)); };
            qDot.MouseLeave += delegate { qDot.Background = Palette.B(Palette.GlassA(26)); };
            qDot.MouseLeftButtonUp += delegate(object s3, MouseButtonEventArgs e3)
            {
                e3.Handled = true;
                ToolTipService.SetIsEnabled(qDot, false);   // 点开时就别同时冒悬停提示
                netPop.IsOpen = !netPop.IsOpen;
                if (!netPop.IsOpen) ToolTipService.SetIsEnabled(qDot, true);
            };
            netBtnRow.Children.Add(qDot);
            tileNet.Children.Add(netBtnRow);
            var netOut = new StackPanel();
            netOut.Margin = new Thickness(0, 8, 0, 0);
            tileNet.Children.Add(netOut);
            btnNetDiag.Click += delegate
            {
                netOut.Children.Clear();
                btnNetDiag.SetEnabled(false);
                var running = MakeValueText("正在测速（约 15 秒）…");
                netOut.Children.Add(running);
                NetDiag.RunAsync(
                    delegate(NetDiagResult r)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            var row = new TextBlock();
                            row.FontSize = 12;
                            row.Margin = new Thickness(0, 2, 0, 0);
                            row.Foreground = Palette.B(r.Error.Length > 0 ? Palette.Red : Palette.Text);
                            string state = r.Error.Length > 0 ? "失败：" + r.Error
                                         : (r.Throttled ? "疑似被限速" : "正常");
                            row.Text = r.Name + "　峰值 " + UiHelpers.SpeedText(r.Peak) + "　平均 " +
                                       UiHelpers.SpeedText(r.Avg) + "　" + state;
                            netOut.Children.Add(row);
                        }));
                    },
                    delegate(List<NetDiagResult> all, string verdict)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            running.Visibility = Visibility.Collapsed;
                            var v = MakeValueText(verdict);
                            v.TextWrapping = TextWrapping.Wrap;
                            v.MaxWidth = 520;
                            v.Margin = new Thickness(0, 8, 0, 0);
                            netOut.Children.Add(v);
                            btnNetDiag.SetEnabled(true);
                        }));
                    });
            };

            loading = false;
            // H史 UiMap：内存滑条（set_memory 剧本 LookAt 目标）
            UiMap.Register("setup:memory", delegate { return memSlider; });
        }

        // H史剧本用：真实改滑条（ValueChanged 事件会即时生效并存配置）
        public void AiSetMemory(int mb)
        {
            if (mb < memSlider.Minimum || mb > memSlider.Maximum) return;
            memSlider.Value = mb;
        }

        // Windows 图形首选项：GpuPreference=2 = 高性能（独显）；删除值 = 恢复系统默认
        // 多运行时并存（runtime/<组件>/bin/javaw.exe），全部都要写，否则老组件的运行时吃不到独显
        void SetGpuPreference(bool dedicated)
        {
            try
            {
                const string key = @"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences";
                foreach (var javaw in AllJavawPaths())
                {
                    if (dedicated)
                        Microsoft.Win32.Registry.SetValue(key, javaw, "GpuPreference=2;");
                    else
                        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                            @"Software\Microsoft\DirectX\UserGpuPreferences", true))
                        {
                            if (k != null) k.DeleteValue(javaw, false);
                        }
                }
                RefreshGpuStatus();
            }
            catch (Exception ex)
            {
                gpuStatus.Text = "设置失败: " + ex.Message;
                gpuStatus.Foreground = Palette.B(Palette.Red);
                gpuStatus.Visibility = Visibility.Visible;
            }
        }

        // 所有已安装运行时的 javaw.exe（旧 jre 目录 + 各组件目录）
        static System.Collections.Generic.List<string> AllJavawPaths()
        {
            var list = new System.Collections.Generic.List<string>();
            try
            {
                string rtRoot = System.IO.Path.Combine(Paths.McDir, "runtime");
                if (System.IO.Directory.Exists(rtRoot))
                    foreach (var dir in System.IO.Directory.GetDirectories(rtRoot))
                    {
                        string p = System.IO.Path.Combine(dir, "bin", "javaw.exe");
                        if (System.IO.File.Exists(p)) list.Add(p);
                    }
            }
            catch { }
            if (list.Count == 0) list.Add(Paths.JavawExe);   // 还没装运行时也给默认路径写上，装完即生效
            return list;
        }

        void RefreshGpuStatus()
        {
            bool on = false;
            try
            {
                // 任一运行时被标记即视为已开（SetGpuPreference 会写全部）
                foreach (var javaw in AllJavawPaths())
                {
                    object v = Microsoft.Win32.Registry.GetValue(
                        @"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences", javaw, null);
                    if (v != null && v.ToString().IndexOf("GpuPreference=2") >= 0) { on = true; break; }
                }
            }
            catch { }
            gpuStatus.Text = on ? "当前：已指定独显（下次启动游戏生效）" : "";
            gpuStatus.Foreground = Palette.B(on ? Palette.Green : Palette.Dim);
            gpuStatus.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // 启动器设置：动画速度 / 主题配色 / AI 史蒂夫
    class SettingsLauncherPanel : SettingsBase
    {
        TextBlock animText;
        readonly List<Ellipse> swatches = new List<Ellipse>();
        readonly List<string> swatchNames = new List<string>();
        MiniCheckBox chkAiEnable, chkAiAnim;
        MiniCheckBox chkLight, chkDayNight, chkUpdate, chkSlime;
        TextBlock updStatus;
        TextBox apiKeyBox, apiEndpointBox, mirrorBox;
        bool apiKeyDirty;   // 掩码显示后用户是否改过 key 输入框

        public SettingsLauncherPanel(Config c)
            : base(c)
        {
            // ===== 瓷砖一：外观 =====
            var tileLook = AddTile("外观");
            var lblAnim = MakeLabel("动画速度", "setup:anim");
            lblAnim.Margin = new Thickness(0, 2, 0, 6);
            tileLook.Children.Add(lblAnim);
            var animGrid = new Grid();
            animGrid.ColumnDefinitions.Add(UiHelpers.StarCol());
            animGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            var animSlider = new GlassSlider();
            animSlider.Minimum = 0;
            animSlider.Maximum = 2;
            animSlider.TickFrequency = 0.25;
            animSlider.IsSnapToTickEnabled = true;
            animSlider.Value = cfg.AnimSpeed;
            animSlider.VerticalAlignment = VerticalAlignment.Center;
            animText = MakeValueText(AnimText(cfg.AnimSpeed));
            animText.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(animText, 1);
            animGrid.Children.Add(animSlider);
            animGrid.Children.Add(animText);
            animSlider.ValueChanged += delegate
            {
                double v = animSlider.Value;
                animText.Text = AnimText(v);
                if (loading) return;
                cfg.AnimSpeed = v;
                ThemeManager.Speed = v;
                cfg.Save();
            };
            tileLook.Children.Add(animGrid);

            // 主题配色：6 个圆形色块
            tileLook.Children.Add(MakeLabel("主题配色"));
            var themeStack = new StackPanel();
            themeStack.Orientation = Orientation.Horizontal;
            themeStack.Margin = new Thickness(0, 4, 0, 0);
            AddSwatch(themeStack, "绿", Color.FromRgb(0x55, 0xC4, 0x5A));
            AddSwatch(themeStack, "蓝", Color.FromRgb(0x4F, 0x8F, 0xDF));
            AddSwatch(themeStack, "紫", Color.FromRgb(0x9B, 0x6B, 0xD3));
            AddSwatch(themeStack, "橙", Color.FromRgb(0xE0, 0x8A, 0x3C));
            AddSwatch(themeStack, "红", Color.FromRgb(0xD9, 0x53, 0x4F));
            AddSwatch(themeStack, "白", Color.FromRgb(0xE8, 0xE8, 0xE8));
            tileLook.Children.Add(themeStack);
            UpdateSwatchSelection();
            // H史 UiMap：主题色块行（set_theme 剧本 LookAt 目标）
            UiMap.Register("setup:theme", delegate { return themeStack; });

            // 主题：流光 / 霜面 / 素底（替代原来的液态玻璃开关）
            tileLook.Children.Add(MakeLabel("主题", "setup:theme_skin"));
            var skinCombo = new DarkComboBox();
            skinCombo.ItemsSource = new string[] { "流光", "霜面", "素底" };
            skinCombo.SelectedIndex = cfg.Skin == "frost" ? 1 : (cfg.Skin == "solid" ? 2 : 0);
            skinCombo.SelectionChanged += delegate
            {
                if (loading) return;
                string s = skinCombo.SelectedIndex == 1 ? "frost" : (skinCombo.SelectedIndex == 2 ? "solid" : "liquid");
                cfg.Skin = s;
                cfg.Save();
                ThemeManager.ApplySkin(s);
            };
            tileLook.Children.Add(skinCombo);
            UiMap.Register("setup:theme_skin", delegate { return skinCombo; });

            // 布局：经典横排 / 纵向舞台
            tileLook.Children.Add(MakeLabel("布局", "setup:layout"));
            var layoutCombo = new DarkComboBox();
            layoutCombo.ItemsSource = new string[] { "经典横排", "纵向舞台" };
            layoutCombo.SelectedIndex = cfg.Layout == "vertical" ? 1 : 0;
            layoutCombo.SelectionChanged += delegate
            {
                if (loading) return;
                string l = layoutCombo.SelectedIndex == 1 ? "vertical" : "classic";
                cfg.Layout = l;
                cfg.Save();
                ThemeManager.ApplyLayout(l);
            };
            tileLook.Children.Add(layoutCombo);
            UiMap.Register("setup:layout", delegate { return layoutCombo; });

            // 亮色模式（渐变罩切换，整套 UI 重建；输入框/下拉/滑条一并换肤）
            tileLook.Children.Add(MakeLabel("亮色模式", "setup:lightmode"));
            chkLight = AddCheckRow(tileLook, "", cfg.LightMode);
            chkLight.Changed += delegate
            {
                if (loading) return;
                var sw = ThemeManager.LightModeSwitch;
                if (sw != null) sw(chkLight.IsChecked);   // cfg.LightMode 由 SwitchSkin 落盘
            };

            // 自动调色：7:00-19:00 亮色；开着时上面的手动开关被托管置灰
            tileLook.Children.Add(MakeLabel("自动调色", "setup:daynight"));
            chkDayNight = AddCheckRow(tileLook, "", cfg.AutoDayNight);
            chkDayNight.Changed += delegate
            {
                if (loading) return;
                cfg.AutoDayNight = chkDayNight.IsChecked;
                cfg.Save();
                chkLight.SetEnabled(!cfg.AutoDayNight);
                if (cfg.AutoDayNight)
                {
                    var ev = ThemeManager.EvalAuto;
                    if (ev != null) ev();
                }
            };
            chkLight.SetEnabled(!cfg.AutoDayNight);

            // 流动史莱姆：壁纸取色的 metaball 色块背景；只留背景模糊可调
            // （中层固定 60% 默认值、前景固定 0——两项已按用户要求从设置里砍掉，画面不变）
            tileLook.Children.Add(MakeLabel("流动史莱姆", "setup:slime"));
            chkSlime = AddCheckRow(tileLook, "", cfg.SlimeOn);
            chkSlime.Changed += delegate
            {
                if (loading) return;
                cfg.SlimeOn = chkSlime.IsChecked;
                cfg.SlimeUserSet = true;
                Slime.On = cfg.SlimeOn;
                cfg.Save();
                Slime.FireChanged();   // 色板半透明化 + 整套 UI 重建
            };
            AddSliderRow(tileLook, "背景模糊", 0, 20, 1, cfg.SlimeBlurBg,
                delegate(double v) { return ((int)v) + " px"; },
                delegate(double v)
                {
                    Slime.BlurBg = v;
                    cfg.SlimeBlurBg = v;
                    cfg.Save();
                    if (Slime.Current != null && Slime.Current.Effect is System.Windows.Media.Effects.BlurEffect)
                        ((System.Windows.Media.Effects.BlurEffect)Slime.Current.Effect).Radius = v;   // 即时生效，不重建
                });

            // ===== 瓷砖二：导航（顺序 / 显隐；按住 Shift+S 临时查看被移除的项） =====
            var tileNav = AddTile("导航");
            var navOrder = NavCatalog.OrderFrom(cfg);
            var navHidden = NavCatalog.HiddenFrom(cfg);
            bool navDirty = false;

            var navHead = new Grid();
            navHead.ColumnDefinitions.Add(UiHelpers.StarCol());
            navHead.ColumnDefinitions.Add(UiHelpers.AutoCol());
            navHead.ColumnDefinitions.Add(UiHelpers.AutoCol());
            var navHint = new TextBlock();
            navHint.Text = "拖动 ≡ 排序，× 移除；按住 Shift+S 可以临时看到被移除的项";
            navHint.FontSize = 11;
            navHint.TextWrapping = TextWrapping.Wrap;
            navHint.Margin = new Thickness(0, 0, 8, 0);
            navHint.VerticalAlignment = VerticalAlignment.Center;
            navHint.Foreground = Palette.B(Palette.Dim);
            navHead.Children.Add(navHint);

            var navApply = new FlatButton("✓");
            navApply.SetFontSize(12);
            navApply.SetPadding(new Thickness(9, 2, 9, 2));
            navApply.SetCornerRadius(new CornerRadius(5));
            navApply.SetColors(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(26, 255, 255, 255), Palette.Dim, Palette.Text);
            navApply.Visibility = Visibility.Collapsed;
            navApply.ToolTip = "应用导航布局";
            Grid.SetColumn(navApply, 1);
            navHead.Children.Add(navApply);

            var navAdd = new FlatButton("＋");
            navAdd.SetFontSize(13);
            navAdd.SetPadding(new Thickness(9, 1, 9, 2));
            navAdd.SetCornerRadius(new CornerRadius(5));
            navAdd.SetColors(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(26, 255, 255, 255), Palette.Dim, Palette.Text);
            navAdd.Margin = new Thickness(6, 0, 0, 0);
            navAdd.ToolTip = "添加导航项";
            Grid.SetColumn(navAdd, 2);
            navHead.Children.Add(navAdd);
            tileNav.Children.Add(navHead);

            var navList = new StackPanel();
            navList.Margin = new Thickness(0, 8, 0, 0);
            tileNav.Children.Add(navList);

            Action markDirty = delegate
            {
                navDirty = true;
                navApply.Visibility = Visibility.Visible;
            };

            // 当前可见项（按 navOrder 顺序、去掉 hidden）
            Func<List<string>> visibleKeys = delegate
            {
                var list = new List<string>();
                for (int i = 0; i < navOrder.Count; i++)
                    if (!navHidden.Contains(navOrder[i])) list.Add(navOrder[i]);
                if (list.Count == 0 && NavCatalog.All.Count > 0) list.Add(NavCatalog.All[0].Key);
                return list;
            };

            NavListEditor navEditor = null;
            navEditor = new NavListEditor(navList, navOrder, navHidden, markDirty, delegate { navEditor.BuildRows(); });
            navEditor.BuildRows();

            navAdd.Click += delegate
            {
                var pop = new Popup();
                pop.PlacementTarget = navAdd;
                pop.Placement = PlacementMode.Bottom;
                pop.StaysOpen = false;
                pop.AllowsTransparency = true;

                var panel = new Border();
                panel.Background = Palette.B(Palette.Panel);
                panel.BorderBrush = Palette.B(Palette.Line);
                panel.BorderThickness = new Thickness(1);
                panel.CornerRadius = new CornerRadius(10);
                panel.Padding = new Thickness(8);
                panel.MinWidth = 140;
                panel.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.35 };
                var col = new StackPanel();
                panel.Child = col;

                var cap = new TextBlock();
                cap.Text = "添加导航";
                cap.FontSize = 11;
                cap.Foreground = Palette.B(Palette.Dim);
                cap.Margin = new Thickness(4, 0, 0, 6);
                col.Children.Add(cap);

                bool any = false;
                for (int i = 0; i < NavCatalog.All.Count; i++)
                {
                    var it = NavCatalog.All[i];
                    if (!navHidden.Contains(it.Key)) continue;
                    any = true;
                    string k = it.Key;
                    var b = new FlatButton(it.Name);
                    b.SetFontSize(12);
                    b.SetPadding(new Thickness(10, 4, 10, 4));
                    b.SetCornerRadius(new CornerRadius(6));
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    b.Margin = new Thickness(0, 0, 0, 3);
                    b.SetColors(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(30, 255, 255, 255), Palette.Text, Palette.Text);
                    b.Click += delegate
                    {
                        navHidden.Remove(k);
                        if (!navOrder.Contains(k)) navOrder.Add(k);
                        markDirty();
                        navEditor.BuildRows();
                        pop.IsOpen = false;
                    };
                    col.Children.Add(b);
                }
                if (!any)
                {
                    var empty = new TextBlock();
                    empty.Text = "没有可添加的项";
                    empty.FontSize = 12;
                    empty.Margin = new Thickness(4, 2, 4, 2);
                    empty.Foreground = Palette.B(Palette.Dim);
                    col.Children.Add(empty);
                }

                pop.Child = panel;
                pop.IsOpen = true;
            };
            navApply.Click += delegate
            {
                if (!navDirty) return;
                NavCatalog.Save(cfg, navOrder, navHidden);
                navApply.Visibility = Visibility.Collapsed;
                navDirty = false;
                PageBase.RequestNavRefresh();
            };
            // ===== 瓷砖二：悬浮球（主窗最小化或游戏运行时的桌面简化面板） =====
            var tileBall = AddTile("悬浮球", "setup:floatball");
            var chkBall = AddCheckRow(tileBall, "", cfg.FloatBallOn);
            chkBall.Changed += delegate
            {
                if (loading) return;
                cfg.FloatBallOn = chkBall.IsChecked;
                cfg.Save();
                FloatBall.Sync(cfg);
            };

            // ===== 瓷砖三：更新 =====
            var tileUpd = AddTile("更新");
            var lblUpd = MakeLabel("自动更新", "setup:autoupdate");
            lblUpd.Margin = new Thickness(0, 2, 0, 6);
            tileUpd.Children.Add(lblUpd);
            chkUpdate = AddCheckRow(tileUpd, "", cfg.AutoUpdate);
            chkUpdate.Changed += delegate
            {
                if (loading) return;
                cfg.AutoUpdate = chkUpdate.IsChecked;
                cfg.Save();
            };
            var updRow = new StackPanel();
            updRow.Orientation = Orientation.Horizontal;
            updRow.Margin = new Thickness(0, 8, 0, 0);
            var btnCheckUpd = new FlatButton("检查更新");
            btnCheckUpd.SetPadding(new Thickness(12, 6, 12, 6));
            btnCheckUpd.Click += delegate { CheckUpdateManual(btnCheckUpd); };
            updStatus = MakeValueText("当前版本 " + MainWindow.Version);
            updStatus.Margin = new Thickness(12, 0, 0, 0);
            updRow.Children.Add(btnCheckUpd);
            updRow.Children.Add(updStatus);
            tileUpd.Children.Add(updRow);

            // Modrinth 镜像：留空 = 官方直连；填反代地址（如自建的 Cloudflare Worker）
            // ===== 瓷砖四：下载源 =====
            var tileDl = AddTile("下载源");
            var lblMirror = MakeLabel("Modrinth 镜像", "setup:mirror");
            lblMirror.Margin = new Thickness(0, 2, 0, 6);
            tileDl.Children.Add(lblMirror);
            mirrorBox = MakeInput(cfg.ModrinthMirror);
            mirrorBox.LostFocus += delegate { SaveMirror(); };
            mirrorBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; SaveMirror(); }
            };
            tileDl.Children.Add(mirrorBox);

            // ===== 瓷砖五：AI 史蒂夫 =====
            var tileAi = AddTile("AI 史蒂夫", "setup:ai");
            chkAiEnable = AddCheckRow(tileAi, "", cfg.AiEnabled);
            chkAiEnable.Changed += delegate
            {
                if (loading) return;
                cfg.AiEnabled = chkAiEnable.IsChecked;
                cfg.Save();
                UpdateAiControlState();
                HugeLauncher.Ai.AiSteve.NotifyConfigChanged();
            };

            tileAi.Children.Add(MakeValueText("API Key"));
            apiKeyBox = MakeInput(cfg.AiApiKey.Length > 0 ? MaskKey(cfg.AiApiKey) : "");
            apiKeyBox.TextChanged += delegate { if (!loading) apiKeyDirty = true; };
            apiKeyBox.LostFocus += delegate { SaveApiKey(); };
            apiKeyBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; SaveApiKey(); }
            };
            tileAi.Children.Add(apiKeyBox);

            var epLabel = MakeValueText("API 端点");
            epLabel.Margin = new Thickness(0, 10, 0, 0);
            tileAi.Children.Add(epLabel);
            apiEndpointBox = MakeInput(cfg.AiEndpoint);
            apiEndpointBox.LostFocus += delegate { SaveEndpoint(); };
            apiEndpointBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; SaveEndpoint(); }
            };
            tileAi.Children.Add(apiEndpointBox);

            var lblAnim2 = MakeLabel("拟人动画");
            lblAnim2.Margin = new Thickness(0, 10, 0, 0);
            tileAi.Children.Add(lblAnim2);
            chkAiAnim = AddCheckRow(tileAi, "", cfg.AiAnim);
            chkAiAnim.Margin = new Thickness(0, 2, 0, 0);
            chkAiAnim.Changed += delegate
            {
                if (loading) return;
                cfg.AiAnim = chkAiAnim.IsChecked;
                cfg.Save();
            };
            UpdateAiControlState();

            // ===== 瓦片：存储与位置 =====
            var tileStore = AddTile("存储与位置", "setup:storage");
            tileStore.Children.Add(MakeValueText("启动器目录"));
            var rowRoot = MakePathRow(Paths.Root);
            tileStore.Children.Add(rowRoot);
            tileStore.Children.Add(MakeValueText("游戏目录（.minecraft）"));
            tileStore.Children.Add(MakePathRow(Paths.McDir));
            tileStore.Children.Add(MakeValueText("状态与缓存（不写 U 盘）"));
            tileStore.Children.Add(MakePathRow(Paths.StateDir));
            tileStore.Children.Add(MakeValueText("日志目录"));
            tileStore.Children.Add(MakePathRow(Paths.LogDir));

            foreach (string hint in StorageTools.EnvironmentHints())
            {
                var h = MakeValueText("· " + hint);
                h.TextWrapping = TextWrapping.Wrap;
                h.MaxWidth = 560;
                h.Margin = new Thickness(0, 6, 0, 0);
                h.Foreground = Palette.B(Palette.Red);
                tileStore.Children.Add(h);
            }

            var cleanRow = new StackPanel();
            cleanRow.Orientation = Orientation.Horizontal;
            cleanRow.Margin = new Thickness(0, 10, 0, 0);
            var btnCleanCache = new FlatButton("清理缓存（" + StorageTools.Human(StorageTools.DirSize(Paths.CacheDir)) + "）");
            btnCleanCache.SetFontSize(12);
            btnCleanCache.SetPadding(new Thickness(12, 5, 12, 5));
            btnCleanCache.SetCornerRadius(new CornerRadius(6));
            btnCleanCache.Margin = new Thickness(0, 0, 8, 0);
            btnCleanCache.Click += delegate
            {
                long freed = StorageTools.CleanDir(Paths.CacheDir);
                btnCleanCache.Text = "清理缓存（" + StorageTools.Human(StorageTools.DirSize(Paths.CacheDir)) + "）";
                Toast("已清理 " + StorageTools.Human(freed));
            };
            cleanRow.Children.Add(btnCleanCache);
            var btnCleanLogs = new FlatButton("清理日志（" + StorageTools.Human(StorageTools.DirSize(Paths.LogDir)) + "）");
            btnCleanLogs.SetFontSize(12);
            btnCleanLogs.SetPadding(new Thickness(12, 5, 12, 5));
            btnCleanLogs.SetCornerRadius(new CornerRadius(6));
            btnCleanLogs.Click += delegate
            {
                long freed = StorageTools.CleanDir(Paths.LogDir);
                btnCleanLogs.Text = "清理日志（" + StorageTools.Human(StorageTools.DirSize(Paths.LogDir)) + "）";
                Toast("已清理 " + StorageTools.Human(freed));
            };
            cleanRow.Children.Add(btnCleanLogs);
            tileStore.Children.Add(cleanRow);

            // ===== 瓦片：还原点（放最下面）=====
            var tileBak = AddTile("还原点", "setup:backup");
            tileBak.Children.Add(MakeValueText("备份 config.ini / accounts.json / 签到与布局等状态；保留最近 5 个"));
            var bakRow = new StackPanel();
            bakRow.Orientation = Orientation.Horizontal;
            bakRow.Margin = new Thickness(0, 8, 0, 0);
            var btnBak = new FlatButton("创建还原点");
            btnBak.SetFontSize(12);
            btnBak.SetPadding(new Thickness(12, 5, 12, 5));
            btnBak.SetCornerRadius(new CornerRadius(6));
            btnBak.FollowAccent();
            btnBak.Click += delegate
            {
                string p2 = StorageTools.CreateBackup("manual");
                Toast(p2 == null ? "创建还原点失败" : "已创建还原点：" + System.IO.Path.GetFileName(p2));
                RefreshBackupList(tileBak);
            };
            bakRow.Children.Add(btnBak);
            tileBak.Children.Add(bakRow);
            RefreshBackupList(tileBak);

            loading = false;
        }

        // 已保存的 key 只显示掩码（前 3 位 + • + 末 4 位），拍屏/旁观不泄露；
        // 用户没动过输入框（apiKeyDirty=false）时保存不覆盖原 key。
        static string MaskKey(string k)
        {
            if (string.IsNullOrEmpty(k)) return "";
            if (k.Length <= 7) return new string('•', Math.Max(4, k.Length));
            return k.Substring(0, 3) + new string('•', k.Length - 7) + k.Substring(k.Length - 4);
        }

        void SaveApiKey()
        {
            if (loading) return;
            if (!apiKeyDirty && cfg.AiApiKey.Length > 0) return;   // 框里是掩码，未修改
            cfg.AiApiKey = (apiKeyBox.Text ?? "").Trim();
            cfg.Save();
            apiKeyDirty = false;
            if (cfg.AiApiKey.Length > 0)
            {
                loading = true;
                apiKeyBox.Text = MaskKey(cfg.AiApiKey);
            loading = false;
            }
        }

        void SaveEndpoint()
        {
            if (loading) return;
            string v = (apiEndpointBox.Text ?? "").Trim();
            cfg.AiEndpoint = v.Length == 0 ? "https://api.deepseek.com/v1" : v;
            cfg.Save();
        }

        void SaveMirror()
        {
            if (loading) return;
            cfg.ModrinthMirror = (mirrorBox.Text ?? "").Trim();
            Modrinth.MirrorOverride = cfg.ModrinthMirror.Length == 0 ? null : cfg.ModrinthMirror;
            cfg.Save();
        }

        // 手动检查更新：结果写在按钮旁的状态行；发现新版走 MainWindow 的气泡确认通道
        void CheckUpdateManual(FlatButton btn)
        {
            btn.SetEnabled(false);
            updStatus.Text = "正在检查...";
            updStatus.Foreground = Palette.B(Palette.Dim);
            Updater.CheckAsync(MainWindow.Version,
                delegate(string newVer)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        btn.SetEnabled(true);
                        updStatus.Text = "发现新版本 " + newVer;
                        updStatus.Foreground = Palette.B(Palette.Green);
                        Updater.NotifyNewVersion(newVer);
                    }));
                },
                delegate
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        btn.SetEnabled(true);
                        updStatus.Text = "已是最新（" + MainWindow.Version + "）";
                        updStatus.Foreground = Palette.B(Palette.Dim);
                    }));
                },
                delegate(string err)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        btn.SetEnabled(true);
                        updStatus.Text = "检查失败：" + err;
                        updStatus.Foreground = Palette.B(Palette.Red);
                    }));
                });
        }

        // 勾选「开启AI史蒂夫」后，Key 输入框与拟人动画开关才可用（灰底禁用）
        void UpdateAiControlState()
        {
            bool on = chkAiEnable.IsChecked;
            apiKeyBox.IsEnabled = on;
            chkAiAnim.SetEnabled(on);
        }

        // 滑条行：标签小字 + GlassSlider + 右侧数值（样式照抄内存滑条）
        void AddSliderRow(StackPanel parent, string label, double min, double max, double tick,
            double val, Func<double, string> fmt, Action<double> onChanged)
        {
            var lb = MakeValueText(label);
            lb.Margin = new Thickness(0, 8, 0, 0);
            parent.Children.Add(lb);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(UiHelpers.StarCol());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            var slider = new GlassSlider();
            slider.Minimum = min;
            slider.Maximum = max;
            slider.TickFrequency = tick;
            slider.IsSnapToTickEnabled = tick >= 1;
            slider.Value = val;
            slider.VerticalAlignment = VerticalAlignment.Center;
            var txt = MakeValueText(fmt(val));
            txt.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(txt, 1);
            grid.Children.Add(slider);
            grid.Children.Add(txt);
            slider.ValueChanged += delegate
            {
                txt.Text = fmt(slider.Value);
                if (loading) return;
                onChanged(slider.Value);
            };
            parent.Children.Add(grid);
        }

        // 复选框行/深色输入框助手已上移到 SettingsBase

        static string AnimText(double v)
        {
            if (v <= 0) return "关闭";
            return v.ToString("0.00") + " x";
        }

        void AddSwatch(Panel parent, string name, Color color)
        {
            var e = new Ellipse();
            e.Width = 26;
            e.Height = 26;
            e.Fill = Palette.B(color);
            e.Margin = new Thickness(0, 0, 10, 0);
            e.Cursor = Cursors.Hand;
            e.ToolTip = name;
            e.StrokeThickness = 2;
            e.Stroke = new SolidColorBrush(Colors.Transparent);
            swatches.Add(e);
            swatchNames.Add(name);
            e.MouseLeftButtonUp += delegate
            {
                ThemeManager.ApplyTheme(name);
                cfg.Theme = name;
                cfg.Save();
                UpdateSwatchSelection();
            };
            parent.Children.Add(e);
        }

        void UpdateSwatchSelection()
        {
            for (int i = 0; i < swatches.Count; i++)
            {
                bool on = swatchNames[i] == ThemeManager.CurrentName;
                swatches[i].Stroke = on ? Palette.B(Palette.Text) : new SolidColorBrush(Colors.Transparent);
            }
        }
        // 路径行：文本 + 打开 + 复制
        StackPanel MakePathRow(string path)
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Margin = new Thickness(0, 2, 0, 4);
            var tb = MakeValueText(path);
            tb.FontSize = 11;
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            tb.MaxWidth = 380;
            tb.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(tb);
            var open = new FlatButton("打开");
            open.SetFontSize(11);
            open.SetPadding(new Thickness(10, 3, 10, 3));
            open.SetCornerRadius(new CornerRadius(5));
            open.Margin = new Thickness(8, 0, 0, 0);
            open.Click += delegate { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\""); } catch { } };
            row.Children.Add(open);
            var copy = new FlatButton("复制");
            copy.SetFontSize(11);
            copy.SetPadding(new Thickness(10, 3, 10, 3));
            copy.SetCornerRadius(new CornerRadius(5));
            copy.Margin = new Thickness(6, 0, 0, 0);
            copy.Click += delegate { try { Clipboard.SetText(path); Toast("路径已复制"); } catch { } };
            row.Children.Add(copy);
            return row;
        }

        void RefreshBackupList(Panel host)
        {
            // 移除旧的列表（按 Tag 标记）
            for (int i = host.Children.Count - 1; i >= 0; i--)
            {
                var b = host.Children[i] as Border;
                if (b != null && (b.Tag as string) == "baklist") host.Children.RemoveAt(i);
            }
            var list = new StackPanel();
            var wrap = new Border();
            wrap.Tag = "baklist";
            wrap.Margin = new Thickness(0, 8, 0, 0);
            wrap.Child = list;
            var items = StorageTools.ListBackups();
            if (items.Count == 0)
            {
                var none = MakeValueText("还没有还原点");
                none.FontSize = 11;
                list.Children.Add(none);
            }
            foreach (string f in items)
            {
                var row = new StackPanel();
                row.Orientation = Orientation.Horizontal;
                row.Margin = new Thickness(0, 2, 0, 0);
                var name = System.IO.Path.GetFileNameWithoutExtension(f);
                var tb = MakeValueText(name);
                tb.FontSize = 11;
                tb.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(tb);
                var btn = new FlatButton("恢复");
                btn.SetFontSize(11);
                btn.SetPadding(new Thickness(10, 3, 10, 3));
                btn.SetCornerRadius(new CornerRadius(5));
                btn.Margin = new Thickness(10, 0, 0, 0);
                btn.Click += delegate
                {
                    string err = StorageTools.Restore(f);
                    if (err != null) { Toast("恢复失败：" + err); return; }
                    // 磁盘恢复了，内存也要重新加载，否则下一次 Save 会把文件覆盖回去
                    try { cfg.ReloadFromDisk(); } catch { }
                    try { ThemeManager.ApplyTheme(cfg.Theme); } catch { }
                    try { ThemeManager.ApplySkin(cfg.Skin); } catch { }
                    Toast("已恢复，主题与设置已重新加载");
                    RefreshBackupList(host);
                };
                row.Children.Add(btn);
                list.Children.Add(row);
            }
            host.Children.Add(wrap);
        }

        void Toast(string text)
        {
            try { HugeLauncher.Ui.Pages.PageBase.Toast(text); } catch { }
        }
    }
}
