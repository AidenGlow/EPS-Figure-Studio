using System;
using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EpsReader
{
    internal sealed partial class Reader
    {
        FileSystemWatcher watcher;
        readonly DispatcherTimer reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        int waitCount;
        string previewStatus;

        void InitRefresh()
        {
            Find<Button>("Reload").Click += delegate { RefreshCurrent(); };
            Find<CheckBox>("AutoReload").Click += delegate { WatchCurrent(); };
            reloadTimer.Tick += delegate {
                reloadTimer.Stop();
                if (closing || files.Count == 0) return;
                try
                {
                    // Some editors replace the old file or hold an exclusive lock while saving.
                    using (var current = File.Open(files[index], FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                        if (current.Length == 0) throw new IOException();
                }
                catch (IOException) { RetryRefresh(); return; }
                catch (UnauthorizedAccessException) { RetryRefresh(); return; }
                RefreshCurrent();
            };
        }

        void RetryRefresh()
        {
            if (++waitCount < 10) reloadTimer.Start();
            else status.Text = Language.T("暂时无法读取文件，保存完成后按 F5 刷新。","File temporarily unavailable. Press F5 after saving.");
        }

        void StopWatching()
        {
            reloadTimer.Stop();
            if (watcher != null) { watcher.Dispose(); watcher = null; }
        }

        void WatchCurrent()
        {
            StopWatching();
            if (files.Count == 0 || Find<CheckBox>("AutoReload").IsChecked != true) return;
            string path = files[index];
            try
            {
                watcher = new FileSystemWatcher(Path.GetDirectoryName(path), Path.GetFileName(path)) {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Changed += FileChanged;
                watcher.Created += FileChanged;
                watcher.Renamed += FileChanged;
                watcher.Deleted += FileChanged;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                StopWatching();
                Find<CheckBox>("AutoReload").IsChecked = false;
                Find<CheckBox>("AutoReload").ToolTip = Language.T("无法监视此目录，可按 F5 刷新。","Folder monitoring unavailable. Press F5 to reload.") + ex.Message;
            }
        }

        void FileChanged(object sender, FileSystemEventArgs args)
        {
            window.Dispatcher.BeginInvoke(new Action(delegate {
                if (closing || sender != watcher) return;
                waitCount = 0;
                reloadTimer.Stop();
                reloadTimer.Start();
            }));
        }

        void RefreshCurrent()
        {
            if (closing || files.Count == 0) return;
            reloadTimer.Stop();
            FinishScaling();
            HideLens();
            if (copying != null) copying.Cancel();
            if (tab.Page > 1) { tab.Page = 1; LoadCurrent(); return; }
            quality.ChangeFile(files[index]);
            RefreshThumbnail();
            Render();
        }
    }
}
