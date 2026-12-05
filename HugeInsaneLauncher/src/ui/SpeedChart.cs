// HugeLauncher.Ui - 速度曲线：主题色折线 + 渐变填充，60 秒滚动窗口（类似 Windows 拷贝大文件的图）
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace HugeLauncher.Ui
{
    class SpeedChart : FrameworkElement
    {
        readonly List<double> samples = new List<double>();
        const int Capacity = 60;
        double maxSeen = 1;

        public SpeedChart()
        {
            Height = 92;
            Margin = new Thickness(0, 8, 0, 4);
            SnapsToDevicePixels = true;
        }

        public void Push(double mbps)
        {
            if (double.IsNaN(mbps) || mbps < 0) mbps = 0;
            samples.Add(mbps);
            while (samples.Count > Capacity) samples.RemoveAt(0);
            if (mbps > maxSeen) maxSeen = mbps;
            // 峰值慢慢回落，避免老高峰把曲线压扁
            maxSeen = Math.Max(1.0, Math.Max(mbps, maxSeen * 0.995));
            InvalidateVisual();
        }

        public void Clear() { samples.Clear(); maxSeen = 1; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            try { OnRenderCore(dc); } catch { }
        }

        void OnRenderCore(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 1 || h <= 1) return;

            // 底：淡色面板 + 横向网格
            var bg = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, w, h), 6, 6);
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)), 1);
            for (int i = 1; i < 4; i++)
                dc.DrawLine(grid, new Point(0, h * i / 4.0), new Point(w, h * i / 4.0));

            if (samples.Count < 2) return;

            double stepX = w / (Capacity - 1);
            int offset = Capacity - samples.Count;
            var accent = ThemeManager.Accent;
            var line = new Pen(accent, 2);


            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                Point first = new Point((offset) * stepX, h - Math.Min(h, samples[0] / maxSeen * (h - 6)));
                ctx.BeginFigure(new Point(first.X, h), true, true);
                ctx.LineTo(first, true, false);
                for (int i = 1; i < samples.Count; i++)
                {
                    double x = (offset + i) * stepX;
                    double y = h - Math.Min(h, samples[i] / maxSeen * (h - 6));
                    ctx.LineTo(new Point(x, y), true, false);
                }
                ctx.LineTo(new Point((offset + samples.Count - 1) * stepX, h), true, false);
            }


            var fill = new LinearGradientBrush(
                Color.FromArgb(120, ((SolidColorBrush)accent).Color.R, ((SolidColorBrush)accent).Color.G, ((SolidColorBrush)accent).Color.B),
                Color.FromArgb(6, ((SolidColorBrush)accent).Color.R, ((SolidColorBrush)accent).Color.G, ((SolidColorBrush)accent).Color.B),
                90);
            dc.DrawGeometry(fill, null, geo);

            var lg = new StreamGeometry();
            using (var ctx = lg.Open())
            {
                Point first = new Point(offset * stepX, h - Math.Min(h, samples[0] / maxSeen * (h - 6)));
                ctx.BeginFigure(first, false, false);
                for (int i = 1; i < samples.Count; i++)
                {
                    double x = (offset + i) * stepX;
                    double y = h - Math.Min(h, samples[i] / maxSeen * (h - 6));
                    ctx.LineTo(new Point(x, y), true, false);
                }
            }

            dc.DrawGeometry(null, line, lg);
        }
    }
}
