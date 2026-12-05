// HugeLauncher.Ui - 更新完成报告（HIL 内部弹窗，不是系统 MessageBox）
// 更新器在替换 exe 前写 update/pending-report.json，新版本首帧后读它弹一次。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HugeLauncher.Ui
{
    class UpdateReportDialog : Window
    {
        readonly StackPanel list;
        readonly TextBlock title;
        readonly TextBlock sub;
        bool showingAll;

        public UpdateReportDialog(string installed, string fromVersion, List<string> notes)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 540;
            Height = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); };

            var card = new Border();
            card.CornerRadius = new CornerRadius(12);
            card.Background = Palette.B(Palette.Light ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromRgb(0x1C, 0x1F, 0x27));
            card.BorderBrush = Palette.B(Palette.Line);
            card.BorderThickness = new Thickness(1);
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.35 };
            card.Padding = new Thickness(24, 20, 24, 18);

            var root = new Grid();
            root.RowDefinitions.Add(UiHelpers.AutoRow());
            root.RowDefinitions.Add(UiHelpers.StarRow());
            root.RowDefinitions.Add(UiHelpers.AutoRow());

            title = new TextBlock();
            title.Text = "已更新至 " + installed;
            title.FontSize = 20;
            title.FontWeight = FontWeights.Bold;
            title.Foreground = Palette.B(Palette.Text);

            sub = new TextBlock();
            sub.Text = string.IsNullOrEmpty(fromVersion) ? "这次更新包含以下变化" : "你之前用的是 " + fromVersion;
            sub.FontSize = 12.5;
            sub.Margin = new Thickness(0, 6, 0, 0);
            sub.Foreground = Palette.B(Palette.Dim);
            Grid.SetRow(sub, 0);
            var head = new StackPanel();
            head.Children.Add(title);
            head.Children.Add(sub);
            root.Children.Add(head);

            list = new StackPanel();
            var scroll = new SmoothScrollViewer();
            scroll.Content = list;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.Margin = new Thickness(0, 16, 0, 16);
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            var foot = new StackPanel();
            foot.Orientation = Orientation.Horizontal;
            foot.HorizontalAlignment = HorizontalAlignment.Right;

            var allBtn = new FlatButton("查看全部更新记录");
            allBtn.SetFontSize(12);
            allBtn.SetPadding(new Thickness(12, 5, 12, 5));
            allBtn.SetCornerRadius(new CornerRadius(6));
            allBtn.SetColors(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(26, 255, 255, 255), Palette.Dim, Palette.Text);
            allBtn.Margin = new Thickness(0, 0, 8, 0);
            allBtn.Click += delegate { showingAll = !showingAll; Render(showingAll, installed, fromVersion, notes); };
            foot.Children.Add(allBtn);

            var ok = new FlatButton("知道了");
            ok.SetFontSize(12);
            ok.SetPadding(new Thickness(18, 5, 18, 5));
            ok.SetCornerRadius(new CornerRadius(6));
            ok.SetColors(ThemeManager.CurrentColor, Palette.Lighten(ThemeManager.CurrentColor, 0.12), Palette.Dark, Palette.Dark);
            ok.Click += delegate { Close(); };
            foot.Children.Add(ok);

            Grid.SetRow(foot, 2);
            root.Children.Add(foot);

            card.Child = root;
            Content = card;

            Render(false, installed, fromVersion, notes);
        }

        void Render(bool all, string installed, string fromVersion, List<string> notes)
        {
            list.Children.Clear();
            title.Text = all ? "更新记录" : "已更新至 " + installed;
            sub.Text = all ? "最近几个版本改了什么" : (string.IsNullOrEmpty(fromVersion) ? "这次更新包含以下变化" : "你之前用的是 " + fromVersion);

            if (all)
            {
                var entries = ChangeLog.All();
                if (entries.Count == 0)
                {
                    list.Children.Add(Line("暂时拿不到更新记录（离线）", 12.5, Palette.Dim));
                    return;
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    var head = Line(e.Version + (string.IsNullOrEmpty(e.Date) ? "" : "    " + e.Date), 14, Palette.Text);
                    head.FontWeight = FontWeights.Bold;
                    head.Margin = new Thickness(0, i == 0 ? 0 : 14, 0, 6);
                    list.Children.Add(head);
                    for (int k = 0; k < e.Notes.Count; k++)
                        list.Children.Add(Bullet(e.Notes[k]));
                }
                return;
            }

            if (notes == null || notes.Count == 0)
            {
                list.Children.Add(Line("这次更新没有附带说明。", 12.5, Palette.Dim));
                return;
            }
            for (int i = 0; i < notes.Count; i++) list.Children.Add(Bullet(notes[i]));
        }

        static TextBlock Line(string text, double size, Color color)
        {
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = size;
            t.TextWrapping = TextWrapping.Wrap;
            t.Foreground = Palette.B(color);
            return t;
        }

        static UIElement Bullet(string text)
        {
            var g = new Grid();
            g.Margin = new Thickness(0, 0, 0, 8);
            g.ColumnDefinitions.Add(UiHelpers.AutoCol());
            g.ColumnDefinitions.Add(UiHelpers.StarCol());

            var dot = new TextBlock();
            dot.Text = "·";
            dot.FontSize = 14;
            dot.Margin = new Thickness(2, 0, 8, 0);
            dot.Foreground = Palette.B(ThemeManager.CurrentColor);
            g.Children.Add(dot);

            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 13;
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = 21;
            t.Foreground = Palette.B(Palette.Text);
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            return g;
        }
    }
}
