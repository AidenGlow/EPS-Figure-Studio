using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EpsReader
{
    internal sealed partial class Reader
    {
        sealed class DocumentTab
        {
            public List<string> Group;
            public string File;
            public int Page = 1, Count = 1;
        }
        readonly List<DocumentTab> tabs = new List<DocumentTab>();
        DocumentTab tab;
        ScratchFolder pageFolder;
        string extracted;
        CancellationTokenSource pageLoad, splitting;
        string WorkingPath { get { return extracted ?? files[index]; } }
        bool IsPdf { get { return ImageOutput.Extension(files[index]) == "pdf"; } }
        string MarkKeyPath { get { return files[index] + "|" + tab.Page; } }

        void InitWorkspace()
        {
            Find<Button>("Language").Click += delegate { Language.Switch(window);
                quality.Translate();
                if (files.Count!=0) window.Title=filename.Text+Language.T(" · 科研图阅"," · Figure Viewer");
                if (Marking) DrawMarks();
                if (Selecting) ReportSelection();
                if (files.Count != 0) SyncGallery();
                if (status.Text == previewStatus && previewStatus != null)
                    status.Text = previewStatus = Language.Preview(previewStatus);
                UpdateControls(); };
            Find<Button>("PageBack").Click += delegate { GoPage(tab.Page-1); };
            Find<Button>("PageForward").Click += delegate { GoPage(tab.Page+1); };
            Find<Button>("SplitPdf").Click += delegate { SplitDocument(); };
            Find<Button>("Journal").Click += delegate { ProcessingLog.Show(window); };
            Find<Button>("Studio").Click += delegate {
                if (drawing != null) Studio.Edit(window, WorkingPath, files[index], drawing);
            };
            Find<Button>("LayoutTool").Click += delegate { Studio.Compose(window); };
            var strip = (FrameworkElement)Find<StackPanel>("Tabs");
            strip.PreviewMouseWheel += (sender,e) => {
                var host = System.Windows.Media.VisualTreeHelper.GetParent(strip) as FrameworkElement;
                while (host != null && !(host is ScrollViewer))
                    host = System.Windows.Media.VisualTreeHelper.GetParent(host) as FrameworkElement;
                var scroller = host as ScrollViewer;
                if (scroller != null) scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
                e.Handled = true;
            };
            Language.Apply(window);
            quality.Translate();
        }

        DocumentTab GetTab(string file)
        {
            var entry = tabs.FirstOrDefault(t => string.Equals(t.File,file,StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                entry = new DocumentTab { File = file };
                tabs.Add(entry);
            }
            entry.Group = files;
            return entry;
        }
        void OpenTabs(string[] paths)
        {
            // A folder remains a single gallery. Explicitly opened files get their own tabs.
            if (paths.Length > 1)
                foreach (var p in paths.Take(64))
                    if (FigureFiles.Supported(p) && files.Contains(Path.GetFullPath(p), StringComparer.OrdinalIgnoreCase))
                        GetTab(Path.GetFullPath(p));
            tab = GetTab(files[index]);
            tab.Page = 1;
        }

        void SelectTab(string file)
        {
            var known = tabs.FirstOrDefault(t => string.Equals(t.File,file,StringComparison.OrdinalIgnoreCase));
            if (known != null) { tab = known; tab.Group = files; }
            else { tab.File = file; tab.Page = tab.Count = 1; }
        }

        void SwitchTab(DocumentTab nextTab)
        {
            if (opening != null) opening.Cancel();
            tab = nextTab;
            if (tab.Group != files)
            {
                StopThumbnails();
                recent.Clear();
                files = tab.Group;
                gallery.ItemsSource = files.Select(p => new GalleryItem { File = p }).ToArray();
            }
            index = files.FindIndex(p => string.Equals(p,tab.File,StringComparison.OrdinalIgnoreCase));
            LoadCurrent();
        }

        void CloseTab(DocumentTab entry)
        {
            int i = tabs.IndexOf(entry);
            if (i < 0) return;
            tabs.RemoveAt(i);
            Find<StackPanel>("Tabs").Children.RemoveRange(i * 2, 2);
            if (tab != entry) { PaintTabs(); return; }
            if (tabs.Count > 0) { SwitchTab(tabs[Math.Min(i,tabs.Count-1)]); return; }
            StopThumbnails(); StopWatching(); CancelActive(); ClearPage(); HideLens();
            if (copying != null) copying.Cancel();
            Find<System.Windows.Controls.Primitives.ToggleButton>("Inspect").IsChecked = false;
            quality.ChangeFile(null);
            selectArea.IsChecked = false;
            files = new List<string>(); index = 0; tab = null;
            recent.Clear(); gallery.ItemsSource = null;
            Find<Border>("GalleryPanel").Visibility = Visibility.Collapsed;
            galleryToggle.IsEnabled = false;
            galleryManual=false;
            Find<StackPanel>("FormatStrip").Visibility = Visibility.Visible;
            SetFocusMode(false);
            drawing = null; picture.Source = null; viewport.Visibility = Visibility.Hidden;
            filename.Text = status.Text = ""; filename.ToolTip = null;
            PreviewCache.Clear();
            window.Title = Language.Label("科研图阅 1.13.0");
            PaintTabs(); UpdateControls();
            ShowMessage(Language.T("将图片或文件夹拖到这里","Drop images or a folder here"), Language.Label("打开文件夹后，使用 ← 和 → 浏览图片"));
            sample.Visibility = Visibility.Visible;
        }

        // Keep existing tab controls (and their keyboard focus) when paging or switching images.
        Button selectedTabButton;
        void PaintTabs()
        {
            var row = Find<StackPanel>("Tabs");
            // OpenTabs appends entries. CloseTab removes the corresponding pair.
            for (int i = row.Children.Count / 2; i < tabs.Count; ++i)
            {
                var item = tabs[i];
                var caption = new TextBlock { Text = Path.GetFileName(item.File), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 135 };
                var button = new Button { Content = caption, ToolTip = item.File, Tag = item, Padding = new Thickness(8,3,8,3) };
                button.SetResourceReference(FrameworkElement.StyleProperty,"Quiet");
                button.Click += delegate { if (item != tab) SwitchTab(item); };
                row.Children.Add(button);
                var close = new Button { Content = "×", ToolTip = "Ctrl+W", Padding = new Thickness(6,2,6,2), Margin = new Thickness(0,0,4,0) };
                close.SetResourceReference(FrameworkElement.StyleProperty,"Quiet");
                close.Click += delegate { CloseTab(item); };
                row.Children.Add(close);
            }
            var selected = tab == null ? null : (Button)row.Children[tabs.IndexOf(tab) * 2];
            if (selected != null && (string)selected.ToolTip != tab.File)
            {
                // Folder navigation can change the file represented by the active tab.
                selected.ToolTip = tab.File;
                ((TextBlock)selected.Content).Text = Path.GetFileName(tab.File);
            }
            if (selected != selectedTabButton)
            {
                if (selectedTabButton != null) selectedTabButton.SetResourceReference(FrameworkElement.StyleProperty,"Quiet");
                selectedTabButton = selected;
                if (selected != null)
                {
                    selected.SetResourceReference(FrameworkElement.StyleProperty,"TabActive");
                    row.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                        new Action(delegate { if (selected == selectedTabButton) selected.BringIntoView(); }));
                }
            }
            ShowPages();
        }

        void ShowPages()
        {
            bool multi = tab != null && tab.Count > 1;
            Find<StackPanel>("Pager").Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
            if (!multi) return;
            Find<TextBox>("PageInput").Text = tab.Page.ToString();
            Find<TextBlock>("PageTotal").Text = "/ " + tab.Count;
            Find<Button>("PageBack").IsEnabled = tab.Page > 1;
            Find<Button>("PageForward").IsEnabled = tab.Page < tab.Count;
        }

        bool WorkspaceKey(KeyEventArgs e, bool ctrl)
        {
            if (tab == null) return false;
            if (ctrl && e.Key == Key.Tab)
                SwitchTab(tabs[(tabs.IndexOf(tab) + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1) + tabs.Count) % tabs.Count]);
            else if (ctrl && e.Key == Key.W) CloseTab(tab);
            else if (tab.Count > 1 && (e.Key == Key.PageDown || e.Key == Key.PageUp))
                GoPage(tab.Page + (e.Key == Key.PageDown ? 1 : -1));
            else if (Find<TextBox>("PageInput").IsKeyboardFocusWithin)
            {
                if (e.Key != Key.Enter) return true;
                int n;
                if (int.TryParse(Find<TextBox>("PageInput").Text,out n)) GoPage(n);
                ShowPages();
            }
            else return false;
            return e.Handled = true;
        }
        void GoPage(int n)
        {
            if (n < 1 || n > tab.Count || n == tab.Page) return;
            tab.Page = n;
            LoadCurrent();
        }

        void ClearPage()
        {
            ClearDetail();
            if (pageLoad != null) { pageLoad.Cancel(); pageLoad = null; }
            if (pageFolder != null) { pageFolder.Dispose(); pageFolder = null; }
            extracted = null;
        }
        void CloseWorkspace()
        {
            ClearPage();
            if (splitting != null) splitting.Cancel();
        }

        async Task<bool> ReadPage()
        {
            var task = pageLoad = new CancellationTokenSource();
            var folder = new ScratchFolder();
            var source = files[index];
            int number = tab.Page;
            try
            {
                await Task.Run(() => {
                    File.Copy(source, Path.Combine(folder.Path,"source.pdf"));
                    FigureFiles.Tool(folder.Path,"extract " + (number - 1),task.Token);
                    File.Delete(Path.Combine(folder.Path,"source.pdf"));
                },task.Token);
                task.Token.ThrowIfCancellationRequested();
                extracted = Path.Combine(folder.Path, "page-" + number.ToString("D4") + ".pdf");
                pageFolder = folder;
                quality.ChangeFile(extracted,Path.GetFileName(source)+" · "+number+"/"+tab.Count);
                return true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!task.IsCancellationRequested)
                {
                    tab.Page = 1;
                    LoadCurrent();
                    status.Text = Language.T("无法读取该页","Cannot read page")+" · "+ex.Message;
                }
            }
            finally
            {
                if (folder != pageFolder) folder.Dispose();
                if (task == pageLoad) pageLoad = null;
                task.Dispose();
            }
            return false;
        }

        internal static string SplitPages(string file,string output,CancellationToken token)
        {
            using (var temp = new ScratchFolder())
            {
                File.Copy(file,Path.Combine(temp.Path,"source.pdf"));
                FigureFiles.Tool(temp.Path,"split",token);
                string staging = Path.Combine(output,".pages-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                try
                {
                    var pages = Directory.GetFiles(temp.Path,"page-*.pdf");
                    if (pages.Length == 0) throw new InvalidDataException("PDF contains no pages");
                    foreach (var part in pages)
                    {
                        token.ThrowIfCancellationRequested();
                        File.Copy(part,Path.Combine(staging,Path.GetFileName(part)));
                    }
                    string name = Path.Combine(output,Path.GetFileNameWithoutExtension(file)+"-pages");
                    string final = name;
                    for (int n=2; Directory.Exists(final) || File.Exists(final); n++) final = name + "-" + n;
                    Directory.Move(staging,final);
                    ProcessingLog.Add("PDF × " + pages.Length,final);
                    return final;
                }
                finally { if (Directory.Exists(staging)) Directory.Delete(staging,true); }
            }
        }

        async void SplitDocument()
        {
            if (splitting != null) return;
            string source = files[index], folder;
            using (var pick = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = Path.GetDirectoryName(source) })
            {
                if (pick.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                folder = pick.SelectedPath;
            }
            var task = splitting = new CancellationTokenSource();
            Find<Button>("SplitPdf").IsEnabled = false;
            status.Text = Language.T("正在拆分 PDF…","Splitting PDF…");
            try { status.Text = await Task.Run(() => SplitPages(source,folder,task.Token)); }
            catch (Exception ex) { if (!closing) status.Text = ex.Message; }
            finally { splitting = null; task.Dispose(); Find<Button>("SplitPdf").IsEnabled = true; }
        }
    }
}
