using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.8.0.0")]
[assembly: AssemblyCopyright("Copyright © 2026 AidenGlow · AGPL-3.0-only")]
[assembly: AssemblyProduct("科研图阅")]
[assembly: AssemblyTitle("科研图阅")]

namespace EpsReader
{
    internal sealed partial class Reader
    {
        readonly Window window;
        readonly QualityPane quality;
        readonly Grid stage;
        readonly ScrollViewer viewport;
        readonly Image picture;
        readonly StackPanel message;
        readonly TextBlock title, body, filename, status, scale, counter;
        readonly Button previous, next, smaller, larger, fit, sample;
        readonly ComboBox previewDpi;
        readonly DispatcherTimer resizeTimer;
        bool? fitHighlighted;
        bool renderAfterResize;
        List<string> files = new List<string>();
        int index;
        Drawing drawing;
        double? zoom; // null tracks the available window size.
        CancellationTokenSource active;
        Point? dragOrigin;
        double dragX, dragY;
        bool closing;
        readonly ComboBox copyDpi;
        readonly ClipboardRenderer clipboard = new ClipboardRenderer();
        readonly Ellipse lens;
        readonly ToggleButton lensToggle;
        CancellationTokenSource copying, lensRender;
        BitmapSource lensImage;

        T Find<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }

        Reader(Window shell)
        {
            window = shell;
            stage = Find<Grid>("Stage"); viewport = Find<ScrollViewer>("Viewport"); picture = Find<Image>("Picture");
            message = Find<StackPanel>("MessagePanel"); title = Find<TextBlock>("MsgTitle"); body = Find<TextBlock>("MsgBody");
            filename = Find<TextBlock>("Filename"); status = Find<TextBlock>("Status"); scale = Find<TextBlock>("Scale"); counter = Find<TextBlock>("Counter");
            previous = Find<Button>("Prev"); next = Find<Button>("Next"); smaller = Find<Button>("Smaller");
            larger = Find<Button>("Larger"); fit = Find<Button>("Fit"); sample = Find<Button>("Sample");

            resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            resizeTimer.Tick += delegate {
                FinishScaling();
                if (renderAfterResize) Render();
            };
            previewDpi = Find<ComboBox>("PreviewDpi");
            DpiOptions.Populate(previewDpi, "PreviewDpi", "自动");
            previewDpi.SelectionChanged += delegate {
                DpiOptions.Remember("PreviewDpi", DpiOptions.Value(previewDpi));
                if (files.Count > 0) { FinishScaling(); Render(); }
            };
            Find<Button>("Open").Click += delegate { ChooseFiles(); };
            Find<Button>("OpenFolder").Click += delegate { ChooseFolder(); };
            copyDpi = Find<ComboBox>("CopyDpi");
            DpiOptions.Populate(copyDpi, "CopyDpi", null);
            copyDpi.SelectionChanged += delegate { DpiOptions.Remember("CopyDpi", DpiOptions.Value(copyDpi)); ReportSelection(); };
            Find<Button>("Copy").Click += delegate { OutputPicture(false); };
            lens = Find<Ellipse>("Lens"); lensToggle = Find<ToggleButton>("LensToggle");
            InitSelection();
            InitMarks();
            InitGallery();
            Find<Button>("Settings").Click += delegate { SettingsWindow.Show(window); };
            InitRefresh();
            quality = new QualityPane(window, () => files.ToArray(), FocusRegion);
            InitWorkspace();
            lensToggle.Click += delegate { if (lensToggle.IsChecked == true) selectArea.IsChecked = false; UpdateLens(); };
            stage.MouseMove += delegate { UpdateLens(); };
            stage.MouseLeave += delegate { HideLens(); };
            window.PreviewKeyUp += delegate(object s, KeyEventArgs e) { if (e.Key == Key.LeftShift || e.Key == Key.RightShift) UpdateLens(); };
            window.Deactivated += delegate { HideLens(); };
            sample.Click += delegate {
                try { OpenPaths(new[] {Bundle.FilePath(Path.Combine("示例", "01 频率响应.eps"))}); }
                catch (Exception ex) { MessageBox.Show(window, ex.Message, "打开示例"); }
            };
            Find<Button>("Batch").Click += delegate { BatchWindow.Show(window, files.Count > 0 ? files[index] : null); };
            Find<Button>("Compare").Click += delegate { CompareWindow.Show(window, files.Count > 0 ? files[index] : null); };
            previous.Click += delegate { Step(-1); };
            next.Click += delegate { Step(1); };
            smaller.Click += delegate { ZoomBy(1 / 1.25, null); };
            larger.Click += delegate { ZoomBy(1.25, null); };
            fit.Click += delegate { SetFit(); };
            stage.SizeChanged += delegate { if (!zoom.HasValue && drawing != null) { LayoutPage(); RefreshAutoPreview(); } };
            window.PreviewKeyDown += OnKey;
            stage.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) {
                if (drawing == null || e.Delta == 0) return;
                ZoomBy(Math.Pow(1.25, Math.Max(-4, Math.Min(4, e.Delta / 120.0))), e.GetPosition(viewport));
                e.Handled = true;
            };
            viewport.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (Selecting || Marking || drawing == null || !(e.OriginalSource is Image) || (viewport.ScrollableWidth == 0 && viewport.ScrollableHeight == 0)) return;
                dragOrigin = e.GetPosition(viewport);
                dragX = viewport.HorizontalOffset; dragY = viewport.VerticalOffset;
                viewport.CaptureMouse(); viewport.Cursor = Cursors.ScrollAll; e.Handled = true;
            };
            viewport.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (!dragOrigin.HasValue) return;
                Point p = e.GetPosition(viewport);
                viewport.ScrollToHorizontalOffset(dragX + dragOrigin.Value.X - p.X);
                viewport.ScrollToVerticalOffset(dragY + dragOrigin.Value.Y - p.Y);
            };
            viewport.MouseLeftButtonUp += delegate { if (dragOrigin.HasValue) viewport.ReleaseMouseCapture(); };
            viewport.LostMouseCapture += delegate { dragOrigin = null; viewport.Cursor = null; };
            window.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            window.Drop += delegate(object sender, DragEventArgs e) {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null) OpenPaths(paths);
            };
            window.Closing += delegate { closing = true; CloseWorkspace(); if (opening != null) opening.Cancel(); quality.Dispose(); StopWatching(); resizeTimer.Stop(); CancelActive(); HideLens(); if (copying != null) copying.Cancel(); };
            UpdateControls();
        }

        [STAThread]
        public static void Main(string[] args)
        {
            var app = new Application();
            Theme.Init();
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Reader.ico"))
            {
                var icons = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                app.Resources["ReaderIcon"] = icons.Frames.OrderByDescending(frame => frame.PixelWidth).First();
            }
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            Window shell;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Reader.xaml"))
                shell = (Window)XamlReader.Load(stream);
            shell.Width = Math.Max(shell.MinWidth, Math.Min(shell.Width, SystemParameters.WorkArea.Width));
            shell.Height = Math.Max(shell.MinHeight, Math.Min(shell.Height, SystemParameters.WorkArea.Height));
            var reader = new Reader(shell);
            Theme.Attach(shell);
            shell.ContentRendered += delegate { if (args.Length > 0) reader.OpenPaths(args); };
            app.Run(shell);
        }

        void ChooseFiles()
        {
            var dialog = new OpenFileDialog { Title = "打开科研图片", Multiselect = true,
                Filter = FigureFiles.Filter + "|所有文件 (*.*)|*.*" };
            if (files.Count > 0) dialog.InitialDirectory = Path.GetDirectoryName(files[index]);
            if (dialog.ShowDialog(window) == true) OpenPaths(dialog.FileNames);
        }

        CancellationTokenSource opening;

        void ChooseFolder()
        {
            using (var picker = new System.Windows.Forms.FolderBrowserDialog {
                Description = "打开科研图片文件夹（仅读取当前目录）", ShowNewFolderButton = false })
            {
                if (files.Count > 0) picker.SelectedPath = Path.GetDirectoryName(files[index]);
                var owner = new FolderOwner { Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle };
                if (picker.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                    OpenPaths(new[] {picker.SelectedPath});
            }
        }

        sealed class FolderOwner : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; set; }
        }

        static List<string> ReadFolder(string path, CancellationToken token)
        {
            var group = new List<string>();
            foreach (string p in Directory.EnumerateFiles(Path.GetFullPath(path)))
            {
                token.ThrowIfCancellationRequested();
                if (FigureFiles.Supported(p)) group.Add(p);
            }
            group.Sort(StringComparer.OrdinalIgnoreCase);
            return group;
        }

        static List<string> CollectPictures(string[] paths, CancellationToken token)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (Directory.Exists(path))
                {
                    foreach (string p in ReadFolder(path, token)) if (seen.Add(p)) list.Add(p);
                }
                else if (FigureFiles.Supported(path) && File.Exists(path))
                {
                    string p = Path.GetFullPath(path);
                    if (seen.Add(p)) list.Add(p);
                }
            }
            if (paths.Length == 1 && list.Count == 1 && !Directory.Exists(paths[0]))
            {
                try
                {
                    var group = ReadFolder(Path.GetDirectoryName(list[0]), token);
                    if (group.Contains(list[0], StringComparer.OrdinalIgnoreCase)) return group;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return list;
        }

        async void OpenPaths(string[] paths)
        {
            if (opening != null) opening.Cancel();
            var scan = opening = new CancellationTokenSource();
            var token = scan.Token;
            try
            {
                GalleryItem[] tiles = null;
                var selected = await Task.Run(() => {
                    var list = CollectPictures(paths, token);
                    tiles = list.Select(p => new GalleryItem { File = p }).ToArray();
                    return list;
                }, token);
                if (closing || token.IsCancellationRequested) return;
                if (selected.Count == 0)
                {
                    MessageBox.Show(window, "未找到支持的图片。打开文件夹时仅读取当前目录，不包含子文件夹。", "科研图阅", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                files = selected;
                recent.Clear();
                gallery.ItemsSource = tiles;
                string first = Path.GetFullPath(paths[0]);
                index = Math.Max(0, files.FindIndex(p => string.Equals(p, first, StringComparison.OrdinalIgnoreCase)));
                OpenTabs(paths);
                LoadCurrent();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!closing && !token.IsCancellationRequested) MessageBox.Show(window, ex.Message, "打开图片", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { if (opening == scan) opening = null; scan.Dispose(); }
        }

        void Step(int delta)
        {
            int target = index + delta;
            if (target < 0 || target >= files.Count) return;
            index = target;
            SelectTab(files[index]);
            LoadCurrent();
        }

        async void LoadCurrent()
        {
            ClearPage();
            PaintTabs();
            CancelMark();
            SyncGallery();
            WatchCurrent();
            selectArea.IsChecked = false;
            HideLens();
            if (copying != null) copying.Cancel();
            FinishScaling();
            CancelActive();
            zoom = null; drawing = null; picture.Source = null;
            quality.ChangeFile(files[index]);
            filename.Text = Path.GetFileName(files[index]); filename.ToolTip = files[index];
            window.Title = filename.Text + " · 科研图阅";
            viewport.Visibility = Visibility.Hidden;
            viewport.ScrollToHome();
            ShowMessage("正在打开图片…", "");
            status.Text = ""; status.ToolTip = null;
            UpdateControls();
            if (tab.Page > 1 && !await ReadPage()) return;
            Render();
        }

        void ShowMessage(string heading, string detail)
        {
            message.Visibility = Visibility.Visible;
            Find<Image>("DocMark").Visibility = Visibility.Collapsed;
            sample.Visibility = Visibility.Collapsed;
            title.Text = heading; body.Text = detail;
        }

        double CurrentZoom()
        {
            return zoom ?? EpsRaster.Fit(drawing.WidthPoints, drawing.HeightPoints, stage.ActualWidth, stage.ActualHeight);
        }

        void LayoutPage()
        {
            double value = CurrentZoom();
            picture.Width = drawing.WidthPoints * (96.0 / 72) * value;
            picture.Height = drawing.HeightPoints * (96.0 / 72) * value;
            scale.Text = (value * 100).ToString(value < .1 ? "0.##" : "0") + "%";
            bool fitting = !zoom.HasValue;
            if (fitHighlighted != fitting)
            {
                fitHighlighted = fitting;
                fit.Style = (Style)window.FindResource(fitting ? "Soft" : "Quiet");
            }
        }

        void FocusRegion(Rect box)
        {
            if (drawing == null) return;
            double factor = Math.Min(viewport.ViewportWidth*.75/(Math.Max(.01,box.Width)*picture.Width),
                viewport.ViewportHeight*.35/(Math.Max(.01,box.Height)*picture.Height));
            zoom = Math.Max(CurrentZoom(), Math.Min(32, CurrentZoom()*factor));
            LayoutPage();
            viewport.UpdateLayout();
            var target = picture.TranslatePoint(new Point((box.X+box.Width*.5)*picture.Width,
                (box.Y+box.Height*.5)*picture.Height), viewport);
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset+target.X-viewport.ViewportWidth*.5);
            viewport.ScrollToVerticalOffset(viewport.VerticalOffset+target.Y-viewport.ViewportHeight*.5);
            RefreshAutoPreview();
        }

        void ZoomBy(double factor, Point? anchor)
        {
            if (drawing == null) return;
            double before = CurrentZoom();
            double after = Math.Max(Math.Min(before, .01), Math.Min(Math.Max(before, 32), before * factor));
            if (Math.Abs(after - before) < 1e-8) return;
            Point focus = anchor ?? new Point(viewport.ViewportWidth / 2, viewport.ViewportHeight / 2);
            Point inImage = viewport.TranslatePoint(focus, picture);
            zoom = after;
            LayoutPage();
            viewport.UpdateLayout();
            Point target = picture.TranslatePoint(new Point(inImage.X * after / before, inImage.Y * after / before), viewport);
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + target.X - focus.X);
            viewport.ScrollToVerticalOffset(viewport.VerticalOffset + target.Y - focus.Y);
            RefreshAutoPreview();
        }

        void SetFit()
        {
            if (drawing == null) return;
            zoom = null; LayoutPage(); viewport.ScrollToHome();
            FinishScaling();
            if (DpiOptions.Value(previewDpi) == 0) Render();
        }

        void RefreshAutoPreview()
        {
            if (!resizeTimer.IsEnabled)
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.LowQuality);
            ScheduleRender();
        }

        void FinishScaling()
        {
            resizeTimer.Stop();
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        }

        void CancelActive()
        {
            if (active != null) { var old = active; active = null; old.Cancel(); }
        }

        void ScheduleRender()
        {
            if (closing) return;
            renderAfterResize = DpiOptions.Value(previewDpi) == 0;
            if (renderAfterResize) CancelActive();
            resizeTimer.Stop(); resizeTimer.Start();
        }

        void UpdateControls()
        {
            Find<Button>("Studio").IsEnabled = drawing != null;
            previous.IsEnabled = index > 0; next.IsEnabled = index + 1 < files.Count;
            smaller.IsEnabled = larger.IsEnabled = fit.IsEnabled = drawing != null;
            lensToggle.IsEnabled = drawing != null;
            selectArea.IsEnabled = drawing != null;
            UpdateMarkButtons();
            Find<ToggleButton>("Inspect").IsEnabled = files.Count != 0;
            Find<Button>("Reload").IsEnabled = files.Count != 0;
            bool outputReady = drawing != null && copying == null && (!Selecting || (selection.HasValue && !selectionStart.HasValue));
            Find<Button>("Copy").IsEnabled = outputReady;
            saveArea.IsEnabled = Selecting && outputReady;
            if (drawing == null) scale.Text = "—";
            counter.Text = files.Count == 0 ? "—" : (index + 1) + " / " + files.Count;
        }

        async void OutputPicture(bool save)
        {
            if (Marking && Marks != null) { OutputMarks(save); return; }
            if (drawing == null || copying != null || selectionStart.HasValue || (Selecting && !selection.HasValue) || (save && !Selecting)) return;
            Rect? region = Selecting ? selection : null;
            string path = WorkingPath; int dpi = DpiOptions.Value(copyDpi);
            string target = save ? ImageOutput.Choose(window, "导出选区", "_选区", false, files[index]) : null;
            if (save && target == null) return;
            var task = copying = new CancellationTokenSource();
            UpdateControls(); status.Text = save ? "正在导出选区…" : "正在准备剪贴板图片…";
            try
            {
                if (save)
                {
                    var options = new ExportOptions { Dpi = dpi, Extension = ImageOutput.Extension(target) };
                    await Task.Run(() => ImageOutput.Save(target, temp => FigureFiles.Export(path, temp, options, region, task.Token), task.Token), task.Token);
                    if (!task.IsCancellationRequested) status.Text = "已导出选区 · " + target;
                    return;
                }
                var prepared = await Task.Run(() => clipboard.Prepare(path, dpi, region, task.Token), task.Token);
                task.Token.ThrowIfCancellationRequested();
                var data = prepared.ToDataObject();
                Clipboard.SetDataObject(data, true);
                var frame = data.GetImage();
                status.Text = string.Format("已复制 {0} × {1} 像素 · {2} DPI", frame.PixelWidth, frame.PixelHeight, dpi);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!closing && !task.IsCancellationRequested) { status.Text = (save ? "导出失败 · " : "复制失败 · ") + ex.Message; status.ToolTip = status.Text; } }
            finally { copying = null; task.Dispose(); if (!closing) UpdateControls(); }
        }

        void HideLens()
        {
            lens.Visibility = Visibility.Collapsed; lens.Fill = null; lensImage = null;
            if (lensRender != null) { lensRender.Cancel(); lensRender = null; }
        }

        void UpdateLens()
        {
            var p = Mouse.GetPosition(picture);
            if (Selecting || Marking || drawing == null || (!lensToggle.IsChecked.GetValueOrDefault() && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                || !viewport.IsMouseOver || p.X < 0 || p.Y < 0 || p.X >= picture.ActualWidth || p.Y >= picture.ActualHeight)
            { HideLens(); return; }
            bool opening = lens.Visibility != Visibility.Visible;
            lens.Visibility = Visibility.Visible;
            double width = lens.Width / (3 * picture.ActualWidth), height = lens.Height / (3 * picture.ActualHeight);
            lens.Fill = new ImageBrush(lensImage ?? drawing.Bitmap) {ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(p.X / picture.ActualWidth - width / 2, p.Y / picture.ActualHeight - height / 2, width, height), Stretch = Stretch.Fill};
            var pos = Mouse.GetPosition(stage);
            Canvas.SetLeft(lens, Math.Max(0, pos.X + 18 + lens.Width <= stage.ActualWidth ? pos.X + 18 : pos.X - lens.Width - 18));
            Canvas.SetTop(lens, Math.Max(0, Math.Min(stage.ActualHeight - lens.Height, pos.Y - lens.Height / 2)));
            if (opening) LoadLensDetail();
        }

        async void LoadLensDetail()
        {
            var job = lensRender = new CancellationTokenSource();
            string path = WorkingPath; double factor = CurrentZoom() * 3;
            var visual = PresentationSource.FromVisual(window);
            double screen = visual == null ? 1 : visual.CompositionTarget.TransformToDevice.M11;
            try
            {
                var detail = await Task.Run(() => EpsRaster.Render(path, factor, 0, 0, screen, 0, job.Token), job.Token);
                if (lensRender == job && !closing) { lensImage = detail.Bitmap.PixelWidth > drawing.Bitmap.PixelWidth ? detail.Bitmap : drawing.Bitmap; UpdateLens(); }
            }
            catch (Exception) { /* The current preview is already visible in the lens. */ }
            finally { if (lensRender == job) lensRender = null; job.Dispose(); }
        }

        async void Render()
        {
            if (closing || files.Count == 0) return;
            CancelActive();
            var current = active = new CancellationTokenSource();
            var token = current.Token;
            if (pageLoad != null) return;
            var path = WorkingPath; var requested = zoom;
            double w = stage.ActualWidth, h = stage.ActualHeight;
            var source = PresentationSource.FromVisual(window);
            double screenScale = source == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
            int selectedDpi = DpiOptions.Value(previewDpi);
            status.Text = Language.T("正在渲染…","Rendering…");
            try
            {
                var result = await Task.Run(() => EpsRaster.Render(path, requested, w, h, screenScale, selectedDpi, token), token);
                if (current != active || closing) return;
                HideLens();
                drawing = result;
                if (tab.Page == 1) tab.Count = IsPdf ? result.PageCount : 1;
                ShowPages();
                picture.Source = result.Bitmap;
                DrawMarks();
                viewport.Visibility = Visibility.Visible;
                message.Visibility = Visibility.Collapsed;
                LayoutPage(); UpdateControls();
                quality.PreviewReady();
                double actualDpi = result.Bitmap.PixelWidth * 72 / result.WidthPoints;
                bool limited = selectedDpi > 0 && selectedDpi * result.WidthPoints / 72 > result.Bitmap.PixelWidth + 0.5;
                string dimensions = result.SourceWidth > 0
                    ? string.Format("{0} × {1} px", result.SourceWidth, result.SourceHeight)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0.##} × {1:0.##} pt", result.WidthPoints, result.HeightPoints);
                status.Text = (IsPdf ? "PDF " + tab.Page + "/" + tab.Count + " · " : result.PageCount > 1 ? "首帧 · " : "") + dimensions +
                    string.Format("  ·  {0} {1:0} DPI", limited ? Language.T("受限预览","Limited preview") : Language.T("预览","Preview"), actualDpi);
                status.ToolTip = string.Format("预览 {0} × {1} 像素，约 {2:0.#} DPI", result.Bitmap.PixelWidth, result.Bitmap.PixelHeight, actualDpi)
                    + (limited ? (result.SourceWidth > 0 ? "。预览受原图像素及预览上限限制。" : "。已按预览像素上限缩放，导出时使用转换 DPI。") : "");
                previewStatus = status.Text;
                ReportSelection();
                if (lensToggle.IsChecked == true) UpdateLens();
                if (selectedDpi == 0 && !zoom.HasValue && (Math.Abs(stage.ActualWidth - w) > 1 || Math.Abs(stage.ActualHeight - h) > 1))
                    ScheduleRender();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (current != active || closing) return;
                quality.PreviewFailed();
                if (drawing == null)
                {
                    ShowMessage("无法打开这张图片", ex.Message);
                    status.Text = "打开失败";
                }
                else { status.Text = "重新渲染失败 · " + ex.Message; }
                status.ToolTip = ex.Message;
            }
            finally
            {
                if (active == current) active = null;
                current.Dispose();
            }
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (WorkspaceKey(e,ctrl)) return;
            if (MarkKey(e, ctrl)) return;
            if (e.Key == Key.F5) { RefreshCurrent(); e.Handled = true; return; }
            if (e.OriginalSource is GridSplitter && (e.Key == Key.Left || e.Key == Key.Right)) return;
            if (NudgeSelection(e.Key)) { e.Handled = true; return; }
            if (e.Key == Key.Escape && Selecting) { selectArea.IsChecked = false; e.Handled = true; return; }
            if (e.Key == Key.LeftShift || e.Key == Key.RightShift) { UpdateLens(); return; }
            if (!ctrl && (previewDpi.IsKeyboardFocusWithin || copyDpi.IsKeyboardFocusWithin)) return;
            if (ctrl && e.Key == Key.O && (Keyboard.Modifiers & ModifierKeys.Shift) != 0) ChooseFolder();
            else if (ctrl && e.Key == Key.O) ChooseFiles();
            else if (ctrl && e.Key == Key.C) OutputPicture(false);
            else if (ctrl && e.Key == Key.S && Selecting) OutputPicture(true);
            else if (ctrl && (e.Key == Key.Add || e.Key == Key.OemPlus)) ZoomBy(1.25, null);
            else if (ctrl && (e.Key == Key.Subtract || e.Key == Key.OemMinus)) ZoomBy(1 / 1.25, null);
            else if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0)) SetFit();
            else if (e.Key == Key.Left || e.Key == Key.PageUp) Step(-1);
            else if (e.Key == Key.Right || e.Key == Key.PageDown) Step(1);
            else return;
            e.Handled = true;
        }
    }
}
