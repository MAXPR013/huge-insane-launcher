// HugeLauncher.Ui - 下载任务中心：跨页面任务注册、全局进度、取消、速度统计
using System;
using System.Collections.Generic;

namespace HugeLauncher.Ui
{
    class TaskStep
    {
        public int Index;
        public string Name = "";
        public long Cur, Total;      // Total=0 表示不确定进度
        public double Mbps;
        public int State;            // 0=等待 1=进行 2=完成 3=失败
        public string Error = "";
    }

    class DownloadTaskItem
    {
        public string Name;
        public List<TaskStep> Steps = new List<TaskStep>();
        public bool Finished;
        public bool Failed;
        public bool Canceled;                       // 用户取消
        public volatile bool CancelRequested;       // 取消请求（后台线程可见）
        public string FailMessage = "";
        public DateTime StartTime = DateTime.Now;
        public Action CancelAction;                 // 由发起方注册：真正中断下载
        double lastProgress;

        // 全局进度：按字节加权（未知大小的步骤按 1 个权重），并且**只增不减**，
        // 修掉以前"切阶段从 99% 掉到 60%"的观感问题
        public double Progress
        {
            get
            {
                if (Finished) return Canceled ? lastProgress : (Failed ? 0 : 1);
                if (Steps.Count == 0) return 0;
                double done = 0, all = 0;
                foreach (var s in Steps)
                {
                    if (s.Total > 0)
                    {
                        all += s.Total;
                        if (s.State == 2) done += s.Total;
                        else if (s.State == 1) done += Math.Min(s.Cur, s.Total);
                    }
                    else
                    {
                        all += 1;
                        if (s.State == 2) done += 1;
                    }
                }
                double p = all > 0 ? done / all : 0;
                if (p > lastProgress) lastProgress = p;
                return lastProgress;
            }
        }

        public double TotalMbps
        {
            get { double m = 0; foreach (var s in Steps) if (s.State == 1) m += s.Mbps; return m; }
        }

        public long RemainingFiles
        {
            get
            {
                long n = 0;
                foreach (var s in Steps)
                    if (s.State == 1 && s.Total > 0 && s.Cur < s.Total) n += (s.Total - s.Cur);
                return n;
            }
        }
    }

    static class TaskCenter
    {
        public static List<DownloadTaskItem> Tasks = new List<DownloadTaskItem>();
        public static event Action Changed;   // 可能来自后台线程，UI 须 Dispatcher

        static long lastNet, lastDisk;
        static DateTime lastSample = DateTime.UtcNow;
        static double netSpeed, diskSpeed;
        static readonly List<double> speedHist = new List<double>();   // 3 秒滑动平均，避免"30MB/s"的假象

        static void Fire()
        {
            var h = Changed;
            if (h != null) h();
        }

        public static Action<StepEvent> Register(string name)
        {
            var item = new DownloadTaskItem { Name = name };
            lock (Tasks) Tasks.Insert(0, item);
            Fire();
            return delegate(StepEvent e)
            {
                lock (item)
                {
                    switch (e.EventKind)
                    {
                        case StepEvent.Kind.StepStart:
                            TaskStep st = null;
                            foreach (var s in item.Steps) if (s.Index == e.StepIndex) { st = s; break; }
                            if (st == null) { st = new TaskStep { Index = e.StepIndex }; item.Steps.Add(st); item.Steps.Sort(delegate(TaskStep a, TaskStep b) { return a.Index - b.Index; }); }
                            st.Name = e.StepName; st.State = 1; st.Cur = 0; st.Total = 0; st.Error = "";
                            break;
                        case StepEvent.Kind.StepProgress:
                            foreach (var s in item.Steps) if (s.Index == e.StepIndex) { s.Cur = e.Current; s.Total = e.Total; s.Mbps = e.MbPerSec; }
                            break;
                        case StepEvent.Kind.StepDone:
                            foreach (var s in item.Steps) if (s.Index == e.StepIndex) { s.State = e.Success ? 2 : 3; s.Error = e.Message; if (!e.Success) { item.Failed = true; item.FailMessage = e.Message; } }
                            break;
                    }
                }
                Fire();
            };
        }

        public static void Complete(DownloadTaskItem item, bool success, string message)
        {
            lock (item)
            {
                item.Finished = true;
                item.Failed = !success;
                if (item.CancelRequested) { item.Canceled = true; item.Failed = false; item.FailMessage = "已取消"; return; }
                if (!success && !string.IsNullOrEmpty(message)) item.FailMessage = message;
            }
            Fire();
        }

        // 取消一个任务：置标志 → 通知发起方中断下载池
        public static void RequestCancel(DownloadTaskItem item)
        {
            if (item == null || item.Finished) return;
            item.CancelRequested = true;
            item.Canceled = true;
            item.Finished = true;
            item.FailMessage = "已取消";
            NetStats.RaiseCancel();   // 打断下载池 + 杀掉安装器进程
            var a = item.CancelAction;
            if (a != null) { try { a(); } catch { } }
            Fire();
        }

        public static bool AnyActive()
        {
            lock (Tasks)
                foreach (var t in Tasks) if (!t.Finished) return true;
            return false;
        }

        // 全局进度（未完成任务的平均）、网络/磁盘速度、精确剩余文件数
        public static void Overall(out double progress, out double mbps, out int remainingFiles)
        {
            double p = 0; double m = 0; int files = 0; int n = 0;
            lock (Tasks)
            {
                foreach (var t in Tasks)
                {
                    if (t.Finished) continue;
                    n++;
                    p += t.Progress;
                    m += t.TotalMbps;
                    files += (int)t.RemainingFiles;
                }
            }
            progress = n > 0 ? Math.Min(1, p / n) : (HasAnyTask() ? 1 : 0);
            mbps = m;
            remainingFiles = files;

            long nb = NetStats.NetBytes, db = NetStats.DiskBytes;
            var now = DateTime.UtcNow;
            double dt = (now - lastSample).TotalSeconds;
            if (dt >= 0.5)
            {
                netSpeed = (nb - lastNet) / 1048576.0 / dt;
                diskSpeed = (db - lastDisk) / 1048576.0 / dt;
                if (netSpeed < 0) netSpeed = 0;
                if (diskSpeed < 0) diskSpeed = 0;
                lastNet = nb; lastDisk = db; lastSample = now;
                speedHist.Add(netSpeed); if (speedHist.Count > 3) speedHist.RemoveAt(0);
            }
            if (n == 0) { netSpeed = 0; diskSpeed = 0; speedHist.Clear(); }
            if (speedHist.Count > 0)
            {
                double sum = 0; foreach (double d in speedHist) sum += d;
                netSpeed = sum / speedHist.Count;
            }
        }

        // 有没有任务（区分"一个任务都没有"和"任务全完成"）
        static bool HasAnyTask()
        {
            lock (Tasks) return Tasks.Count > 0;
        }

        public static long RemainingBytes()
        {
            long n = 0;
            lock (Tasks)
                foreach (var t in Tasks)
                {
                    if (t.Finished) continue;
                    lock (t)
                        foreach (var s in t.Steps)
                            if (s.State == 1 && s.Total > 0 && s.Cur < s.Total) n += (s.Total - s.Cur);
                }
            return n;
        }

        public static double NetSpeed { get { return netSpeed; } }
        public static double DiskSpeed { get { return diskSpeed; } }

        // 预计剩余时间（秒）；无法估计返回 -1
        public static double EtaSeconds(long remainingBytes)
        {
            if (netSpeed <= 0.05) return -1;
            return remainingBytes / 1048576.0 / netSpeed;
        }
    }
}
