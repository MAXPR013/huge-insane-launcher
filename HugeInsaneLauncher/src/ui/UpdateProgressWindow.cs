// HugeLauncher.Ui - 更新进度窗口：和启动屏同款的圆角卡片，中间换进度条 + 当前更新步骤
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace HugeLauncher.Ui
{
    class UpdateProgressWindow : Window
    {
        TextBlock _tbTitle, _tbStep, _tbBytes, _tbPct, _tbFail;
        Border _track, _fill;
        double _percent;

        public UpdateProgressWindow(string newVer)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Width = 460;
            Height = 246;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = true;
            Title = "Huge Insane Launcher 更新";

            var card = new Border();
            card.CornerRadius = new CornerRadius(18);
            card.Background = Palette.B(Palette.Panel);
            card.Padding = new Thickness(26, 22, 26, 20);
            card.Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 4, Opacity = 0.28, Color = Colors.Black };
            Content = card;

            var sp = new StackPanel();
            card.Child = sp;

            _tbTitle = new TextBlock();
            _tbTitle.Text = "正在更新到 " + newVer;
            _tbTitle.FontSize = 17;
            _tbTitle.FontWeight = FontWeights.SemiBold;
            _tbTitle.Foreground = Palette.B(Palette.Text);
            sp.Children.Add(_tbTitle);

            var sub = new TextBlock();
            sub.Text = "下载完成后会自动替换并重启，不需要手动操作";
            sub.FontSize = 11.5;
            sub.Margin = new Thickness(0, 6, 0, 0);
            sub.Foreground = Palette.B(Palette.Dim);
            sp.Children.Add(sub);

            // 进度条
            _track = new Border();
            _track.Height = 8;
            _track.Margin = new Thickness(0, 20, 0, 0);
            _track.CornerRadius = new CornerRadius(4);
            _track.Background = Palette.B(Palette.Dark);
            _track.SizeChanged += delegate { ApplyPercent(); };

            _fill = new Border();
            _fill.CornerRadius = new CornerRadius(4);
            _fill.HorizontalAlignment = HorizontalAlignment.Left;
            _fill.Background = ThemeManager.Accent;
            _track.Child = _fill;
            sp.Children.Add(_track);

            var row = new Grid();
            row.Margin = new Thickness(0, 8, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _tbStep = new TextBlock();
            _tbStep.FontSize = 12;
            _tbStep.Foreground = Palette.B(Palette.Text);
            row.Children.Add(_tbStep);

            _tbPct = new TextBlock();
            _tbPct.FontSize = 12;
            _tbPct.HorizontalAlignment = HorizontalAlignment.Right;
            _tbPct.Foreground = ThemeManager.Accent;
            Grid.SetColumn(_tbPct, 1);
            row.Children.Add(_tbPct);
            sp.Children.Add(row);

            _tbBytes = new TextBlock();
            _tbBytes.FontSize = 11;
            _tbBytes.Margin = new Thickness(0, 4, 0, 0);
            _tbBytes.Foreground = Palette.B(Palette.Dim);
            sp.Children.Add(_tbBytes);

            _tbFail = new TextBlock();
            _tbFail.FontSize = 11.5;
            _tbFail.TextWrapping = TextWrapping.Wrap;
            _tbFail.Margin = new Thickness(0, 8, 0, 0);
            _tbFail.Foreground = Palette.B(Palette.Red);
            _tbFail.Visibility = Visibility.Collapsed;
            sp.Children.Add(_tbFail);

            SetStep("连接官网…", 0);
        }

        void Ui(Action a)
        {
            if (Dispatcher.CheckAccess()) a();
            else Dispatcher.BeginInvoke(DispatcherPriority.Normal, a);
        }

        public void SetStep(string text, double percent)
        {
            Ui(delegate
            {
                _tbStep.Text = text;
                _percent = Math.Max(0, Math.Min(1, percent));
                ApplyPercent();
            });
        }

        public void SetBytes(long cur, long total)
        {
            Ui(delegate
            {
                double mb = cur / 1048576.0;
                if (total > 0)
                {
                    _tbBytes.Text = mb.ToString("F1") + " / " + (total / 1048576.0).ToString("F1") + " MB";
                    _percent = Math.Max(0, Math.Min(1, (double)cur / total));
                }
                else
                {
                    _tbBytes.Text = mb.ToString("F1") + " MB";
                }
                ApplyPercent();
            });
        }

        void ApplyPercent()
        {
            if (_track == null || _fill == null) return;
            double w = _track.ActualWidth;
            if (w <= 0) return;
            _fill.Width = Math.Max(0, w * _percent);
            _tbPct.Text = ((int)Math.Floor(_percent * 100)) + " %";
        }

        public void Fail(string reason)
        {
            Ui(delegate
            {
                _tbFail.Text = "更新失败：" + reason + "（可关闭本窗口后重试）";
                _tbFail.Visibility = Visibility.Visible;
                _tbTitle.Text = "更新没有完成";
            });
        }

        public void Done()
        {
            Ui(delegate
            {
                _percent = 1;
                ApplyPercent();
                _tbStep.Text = "正在重启启动器…";
            });
        }
    }
}
