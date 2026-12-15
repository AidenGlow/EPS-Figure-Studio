using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace EpsReader
{
    // One view and one inspection per file revision, independent of zoom and docking.
    internal sealed partial class QualityPane : IDisposable
    {
        const double DefaultWidth = 312;
        readonly Window owner;
        readonly Grid workspace, stage;
        readonly ContentControl host;
        readonly GridSplitter splitter;
        readonly Border hint;
        readonly ToggleButton toggle;
        readonly FrameworkElement pane;
        readonly Button copy, side, detach;
        readonly TextBlock progress, name, grip, location;
        readonly ItemsControl rows;
        Window floating;
        double width = DefaultWidth;
        bool left, visible = true, ready, started, disposed;
        string file;
        Quality report;
        CancellationTokenSource job;
        Point? dragStart;
        bool? snapLeft;

        T Part<T>(string id) where T : FrameworkElement { return (T)pane.FindName(id); }
        ColumnDefinition DockColumn { get { return workspace.ColumnDefinitions[left ? 0 : 2]; } }
        double WidthLimit { get { return Math.Min(520, Math.Max(300, workspace.ActualWidth * .46)); } }

        public QualityPane(Window window, Func<string[]> gallery, Action<Rect> center)
        {
            owner = window;
            workspace = (Grid)owner.FindName("Workspace");
            stage = (Grid)owner.FindName("Stage");
            host = (ContentControl)owner.FindName("QualityHost");
            splitter = (GridSplitter)owner.FindName("QualitySplitter");
            hint = (Border)owner.FindName("DockHint");
            toggle = (ToggleButton)owner.FindName("Inspect");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Quality.xaml"))
                pane = (FrameworkElement)XamlReader.Load(stream);
            name = Part<TextBlock>("Name");
            grip = Part<TextBlock>("Grip");
            progress = Part<TextBlock>("Progress");
            location = Part<TextBlock>("Location");
            rows = Part<ItemsControl>("Rows");
            copy = Part<Button>("CopyReport");
            side = Part<Button>("Side");
            detach = Part<Button>("Float");
            InitAudit(gallery,center);
            toggle.Click += delegate { if (visible) Hide(); else Dock(left); };
            Part<Button>("ClosePanel").Click += delegate { Hide(); };
            side.Click += delegate { Dock(floating != null || !left); };
            detach.Click += delegate { if (floating == null) Float(false); else Dock(false); };
            copy.Click += delegate {
                if (report == null) return;
                try { Clipboard.SetText(report.ReportText(name.Text) + "\n" + Part<TextBox>("ColumnMm").Text+" mm\n"+Part<TextBlock>("AuditResult").Text); copy.Content = Language.T("已复制","Copied"); }
                catch (Exception ex) { MessageBox.Show(floating ?? owner, ex.Message, Language.T("复制报告失败","Could not copy report")); }
            };
            workspace.SizeChanged += delegate {
                if (host.IsVisible) DockColumn.MaxWidth = WidthLimit;
            };
            splitter.DragCompleted += delegate { width = DockColumn.Width.Value; };
            splitter.KeyUp += delegate { width = DockColumn.Width.Value; };
            splitter.MouseDoubleClick += (s, e) => {
                width = DefaultWidth;
                DockColumn.Width = new GridLength(width);
                e.Handled = true;
            };
            grip.MouseLeftButtonDown += (s, e) => {
                e.Handled = true;
                if (e.ClickCount == 2) { if (floating == null) Float(false); else Dock(left); }
                else if (floating != null) floating.DragMove();
                else if (grip.CaptureMouse()) dragStart = e.GetPosition(grip);
            };
            grip.MouseLeftButtonUp += delegate { grip.ReleaseMouseCapture(); };
            grip.LostMouseCapture += delegate { dragStart = null; };
            grip.MouseMove += (s, e) => {
                if (!dragStart.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
                Vector delta = e.GetPosition(grip) - dragStart.Value;
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                grip.ReleaseMouseCapture();
                Float(true);
            };
        }

        public void ChangeFile(string path, string display = null)
        {
            if (path == null) { bool reopen = visible; Hide(); visible = reopen; }
            file = path;
            ready = false;
            ResetReport();
            name.Text = display ?? Path.GetFileName(path);
            name.ToolTip = path;
            if (path != null && visible && floating == null && host.Content == null) Dock(left);
        }

        public void Translate()
        {
            Language.Apply(pane);
            if (report != null) { rows.ItemsSource = report.Rows; Part<TextBlock>("Note").Text=report.Note; UpdateAudit(); }
        }

        public void PreviewReady() { ready = true; StartInspection(); }

        public void PreviewFailed()
        {
            if (!ready) progress.Text = Language.T("图片未载入，按 F5 重新读取。","Image not loaded. Press F5 to reload.");
        }

        void ResetReport()
        {
            if (job != null) { job.Cancel(); job = null; }
            started = false;
            report = null;
            Part<StackPanel>("AuditPanel").Visibility = Visibility.Collapsed;
            ClearAudit();
            copy.IsEnabled = false;
            copy.Content = Language.Label("复制报告");
            rows.ItemsSource = null;
            Part<Image>("Thumbnail").Source = null;
            Part<TextBlock>("Note").Text = "";
            Part<ScrollViewer>("Details").ScrollToTop();
            progress.Text = Language.Label("正在检查图片…");
            progress.Visibility = Visibility.Visible;
        }

        async void StartInspection()
        {
            if (!ready || !visible || started || disposed) return;
            started = true;
            var current = job = new CancellationTokenSource();
            var token = current.Token;
            string path = file;
            try
            {
                // Skip expensive work while the user is paging through a folder.
                await Task.Delay(160, token);
                var result = await Task.Run(() => Quality.Inspect(path, token), token);
                if (job != current || disposed) return;
                report = result;
                Part<StackPanel>("AuditPanel").Visibility = Visibility.Visible;
                UpdateAudit();
                rows.ItemsSource = result.Rows;
                Part<Image>("Thumbnail").Source = result.Thumbnail;
                Part<TextBlock>("Note").Text = result.Note;
                progress.Visibility = Visibility.Collapsed;
                copy.IsEnabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (job == current) progress.Text = Language.T("检查失败 · ","Inspection failed · ") + ex.GetBaseException().Message + Language.T("\n按 F5 重试。","\nPress F5 to retry.");
            }
            finally
            {
                if (job == current) job = null;
                current.Dispose();
            }
        }

        internal void SuppressDock(bool hide)
        {
            if (!visible || floating != null) return;
            if (hide) CollapseDock();
            else if (host.Content == null) Dock(left);
        }

        void Hide()
        {
            ClearAudit();
            visible = false;
            toggle.IsChecked = false;
            if (job != null) ResetReport();
            CloseFloat();
            CollapseDock();
        }

        void CollapseDock()
        {
            host.Content = null;
            host.Visibility = splitter.Visibility = Visibility.Collapsed;
            DockColumn.MinWidth = 0;
            DockColumn.Width = new GridLength(0);
        }

        void Dock(bool onLeft)
        {
            if (disposed) return;
            CloseFloat();
            left = onLeft;
            visible = true;
            toggle.IsChecked = true;
            Grid.SetColumn(stage, left ? 2 : 0);
            Grid.SetColumn(host, left ? 0 : 2);
            var canvas = workspace.ColumnDefinitions[Grid.GetColumn(stage)];
            canvas.MaxWidth = double.PositiveInfinity;
            canvas.MinWidth = 0;
            canvas.Width = new GridLength(1, GridUnitType.Star);
            DockColumn.MaxWidth = WidthLimit;
            DockColumn.MinWidth = 300;
            DockColumn.Width = new GridLength(width);
            host.Content = pane;
            host.Visibility = splitter.Visibility = Visibility.Visible;
            side.Content = Language.Label(left ? "靠右" : "靠左");
            side.ToolTip = left ? Language.T("停靠到右侧","Dock right") : Language.T("停靠到左侧","Dock left");
            detach.Content = Language.Label("浮动");
            detach.ToolTip = Language.T("在独立窗口查看，仍可操作主图","Inspect in a separate window");
            grip.ToolTip = Language.T("拖出或双击使面板浮动","Drag out or double-click to detach");
            location.Text = Language.Label(left ? "已停靠在左侧" : "已停靠在右侧");
            StartInspection();
        }

        void Float(bool dragging)
        {
            if (disposed || floating != null) return;
            CollapseDock();
            var popup = floating = new Window {
                Title = "图片体检", Owner = owner, Icon = owner.Icon, ShowInTaskbar = false,
                Width = 440, Height = 626, MinWidth = 330, MinHeight = 300,
                FontFamily = owner.FontFamily, FontSize = owner.FontSize, Foreground = owner.Foreground,
                UseLayoutRounding = true, Content = pane, WindowStartupLocation = WindowStartupLocation.Manual
            };
            popup.SetResourceReference(Control.ForegroundProperty, "Ink");
            popup.SetResourceReference(Control.BackgroundProperty, "Paper");
            Theme.Attach(popup);
            Position(popup, dragging);
            side.Content = "靠左";
            side.ToolTip = Language.T("停靠到左侧","Dock left");
            detach.Content = "靠右";
            detach.ToolTip = Language.T("停靠到右侧","Dock right");
            grip.ToolTip = Language.T("拖到主窗口左右边缘停靠，或双击返回原侧","Drag to either edge to dock or double-click to return");
            location.Text = Language.T("拖到主窗口左右边缘停靠","Drag to either edge to dock");
            popup.SourceInitialized += delegate {
                ((HwndSource)PresentationSource.FromVisual(popup)).AddHook(TrackMove);
            };
            popup.Closed += delegate {
                if (floating != popup) return;
                floating = null;
                popup.Content = null;
                ClearHint();
                Hide();
            };
            popup.Show();
            if (dragging && Mouse.LeftButton == MouseButtonState.Pressed) popup.DragMove();
        }

        void CloseFloat()
        {
            ClearHint();
            if (floating == null) return;
            var popup = floating;
            floating = null;
            popup.Content = null;
            popup.Close();
        }

        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out System.Drawing.Point point);

        void Position(Window popup, bool dragging)
        {
            var transform = PresentationSource.FromVisual(owner).CompositionTarget.TransformFromDevice;
            var corner = workspace.PointToScreen(new Point(left ? 0 : workspace.ActualWidth, 0));
            var anchor = new System.Drawing.Point((int)corner.X, (int)corner.Y);
            System.Drawing.Point mouse;
            if (dragging && GetCursorPos(out mouse)) anchor = mouse;
            var work = System.Windows.Forms.Screen.FromPoint(anchor).WorkingArea;
            var top = transform.Transform(new Point(work.Left, work.Top));
            var bottom = transform.Transform(new Point(work.Right, work.Bottom));
            var point = transform.Transform(new Point(anchor.X, anchor.Y));
            popup.Height = Math.Max(popup.MinHeight, Math.Min(popup.Height, bottom.Y - top.Y - 12));
            double x = point.X - (dragging ? 55 : left ? popup.Width : 0);
            popup.Left = Math.Max(top.X, Math.Min(bottom.X - popup.Width, x));
            popup.Top = Math.Max(top.Y, Math.Min(bottom.Y - popup.Height, point.Y - (dragging ? 45 : 0)));
        }

        void ClearHint()
        {
            hint.Visibility = Visibility.Collapsed;
            snapLeft = null;
        }

        void ShowHint(Point point)
        {
            double w = workspace.ActualWidth;
            if (point.Y < -108 || point.Y > workspace.ActualHeight + 42 ||
                Math.Min(Math.Abs(point.X), Math.Abs(point.X - w)) > 58)
            {
                ClearHint();
                return;
            }
            bool target = point.X < w / 2;
            if (snapLeft == target) return;
            snapLeft = target;
            hint.Width = Math.Min(width, WidthLimit) - 8;
            hint.HorizontalAlignment = target ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            ((TextBlock)hint.Child).Text = target ? Language.T("松开停靠到左侧","Release to dock left") : Language.T("松开停靠到右侧","Release to dock right");
            hint.Visibility = Visibility.Visible;
        }

        // Native title-bar moves run inside a Windows modal move loop. Dock after it exits.
        IntPtr TrackMove(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int Moving = 0x0216, ExitSizeMove = 0x0232;
            if (disposed || floating == null) return IntPtr.Zero;
            System.Drawing.Point pointer;
            if (message == Moving && GetCursorPos(out pointer))
                ShowHint(workspace.PointFromScreen(new Point(pointer.X, pointer.Y)));
            if (message == ExitSizeMove && snapLeft.HasValue)
            {
                bool target = snapLeft.Value;
                var popup = floating;
                ClearHint();
                owner.Dispatcher.BeginInvoke(new Action(delegate {
                    if (!disposed && popup == floating) Dock(target);
                }));
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            disposed = true;
            if (batchJob != null) batchJob.Cancel();
            if (job != null) { job.Cancel(); job = null; }
            CloseFloat();
        }
    }
}
