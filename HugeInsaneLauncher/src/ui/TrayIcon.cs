// HugeLauncher.Ui - 托盘图标（下载中关窗不退出用）
using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace HugeLauncher.Ui
{
    static class TrayIcon
    {
        static NotifyIcon icon;

        public static void Init(Action show, Action exit)
        {
            if (icon != null) return;
            icon = new NotifyIcon();
            try { icon.Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            icon.Text = "Huge Insane Launcher";
            var menu = new ContextMenuStrip();
            menu.Items.Add("显示主界面", null, delegate { show(); });
            menu.Items.Add("退出（会中断下载）", null, delegate { exit(); });
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += delegate { show(); };
            icon.Visible = true;
        }

        public static void Balloon(string title, string text)
        {
            try { if (icon != null) icon.ShowBalloonTip(2500, title, text, ToolTipIcon.Info); } catch { }
        }

        public static void Hide()
        {
            try { if (icon != null) { icon.Visible = false; icon.Dispose(); } } catch { }
            icon = null;
        }
    }
}
