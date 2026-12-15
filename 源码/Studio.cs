using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace EpsReader
{
    internal sealed class Studio
    {
        readonly Window dialog;
        readonly StackPanel side = new StackPanel { Margin = new Thickness(14,0,10,0) };
        readonly Image preview = new Image { Stretch = Stretch.Uniform };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,0) };
        readonly TextBlock report = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(4,6,0,6) };
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly ComboBox dpi = new ComboBox { Width = 92 };
        readonly TextBox width = new TextBox { Width = 68 };
        readonly TextBox minType = new TextBox { Text = "7", Width = 50 };
        readonly TextBox minStroke = new TextBox { Text = "0.3", Width = 55 };
        readonly TextBox minimum = new TextBox { Text = "300", Width = 55 };
        readonly ComboBox format = new ComboBox { Width = 94, ItemsSource = new[] {"TIFF","PNG","JPG","WebP"}, SelectedIndex = 0 };
        readonly Slider quality = new Slider { Minimum = 1, Maximum = 100, Value = 95, Width = 125, IsSnapToTickEnabled = true, TickFrequency = 1 };
        readonly CheckBox lossless = new CheckBox { Content = T("无损","Lossless"), IsChecked = true };
        readonly List<string> files = new List<string>();
        readonly ListBox list = new ListBox { Height = 175 };
        readonly ComboBox columns = new ComboBox { ItemsSource = new[] {1,2,3,4,5,6}, SelectedIndex = 1, Width = 65 };
        readonly CheckBox labels = new CheckBox { Content = "(a) (b) (c)", IsChecked = true };
        readonly FigureEditor editor = new FigureEditor();
        Drawing original;
        BitmapSource small;
        string source, file;
        Quality checks;
        bool busy;
        static string T(string a,string b) { return Language.T(a,b); }

        Studio(Window owner,string title)
        {
            dialog = new Window { Owner = owner, Title = title, Width = Math.Min(1010,SystemParameters.WorkArea.Width),
                Height = Math.Min(735,SystemParameters.WorkArea.Height), MinWidth = 720, MinHeight = 430,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = owner.FontFamily, FontSize = 14, Icon = owner.Icon };
            dialog.SetResourceReference(Control.BackgroundProperty,"CanvasTone");
            dialog.SetResourceReference(Control.ForegroundProperty,"Ink");
            Theme.Attach(dialog);
            var root = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(status,Dock.Bottom);
            root.Children.Add(status);
            var scroll = new ScrollViewer { Width = 340, Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            DockPanel.SetDock(scroll,Dock.Right); root.Children.Add(scroll);
            root.Children.Add(new Border { Child = preview, Background = Brushes.White, CornerRadius = new CornerRadius(6), Padding = new Thickness(6) });
            dialog.Content = root;
            dialog.Closing += delegate { lifetime.Cancel(); };
            DpiOptions.Populate(dpi,"ExportDpi",null);
        }

        void Heading(string text)
        {
            side.Children.Add(new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(3,9,0,6) });
        }
        WrapPanel Row(params object[] controls)
        {
            var row = new WrapPanel();
            foreach (var item in controls)
            {
                var child = item as FrameworkElement ?? new TextBlock { Text = item.ToString() };
                child.VerticalAlignment = VerticalAlignment.Center;
                child.Margin = new Thickness(3,4,3,4);
                row.Children.Add(child);
            }
            side.Children.Add(row);
            return row;
        }
        Button ActionButton(string text,Action action,bool primary=false)
        {
            var b = new Button { Content = text, Padding = new Thickness(10,5,10,5) };
            if (primary) b.SetResourceReference(FrameworkElement.StyleProperty,"PrimaryAction");
            b.Click += delegate { action(); };
            return b;
        }

        void Dimensions(bool sheet)
        {
            Heading(T("输出尺寸","Output size"));
            width.Text = sheet ? "180" : "85";
            Row(T("宽度 mm","Width mm"),width,"DPI",dpi);
            Row(ActionButton("85 mm",()=>width.Text="85"),ActionButton("180 mm",()=>width.Text="180"));
        }

        public static void Edit(Window owner,string source,string original,Drawing drawing)
        {
            var ui = new Studio(owner,T("编辑与投稿","Edit & submit")+" · "+Path.GetFileName(original));
            ui.file = original; ui.source = source; ui.original = drawing;
            ui.EditControls();
            ui.dialog.ShowDialog();
        }
        void EditControls()
        {
            Heading(T("旋转与翻转","Rotate & flip"));
            Row(ActionButton("↻ 90°",()=>{
                editor.Turns = (editor.Turns+1)%4;
                bool x = editor.FlipX; editor.FlipX = editor.FlipY; editor.FlipY = x;
                RefreshEdit();
            }),ActionButton(T("水平翻转","Flip H"),()=>{ editor.FlipX = !editor.FlipX; RefreshEdit(); }),
               ActionButton(T("垂直翻转","Flip V"),()=>{ editor.FlipY = !editor.FlipY; RefreshEdit(); }));
            var colours = new ComboBox { Width = 185, ItemsSource = new[] { T("原色","Original"), T("灰度","Grayscale"),
                T("红色盲模拟","Protanopia"), T("绿色盲模拟","Deuteranopia"), T("蓝色盲模拟","Tritanopia") }, SelectedIndex = 0 };
            colours.SelectionChanged += delegate { editor.Filter = colours.SelectedIndex; RefreshEdit(); };
            Row(colours,ActionButton(T("还原","Reset"),()=>{ editor.Turns = 0; editor.FlipX = editor.FlipY = false; colours.SelectedIndex = 0; RefreshEdit(); }));
            Dimensions(false);
            Heading(T("投稿检查 · 参考值","Submission checks · estimates"));
            Row(T("最低 DPI","Min DPI"),minimum);
            Row(T("字号 pt","Type pt"),minType,T("线宽 pt","Stroke pt"),minStroke);
            minType.TextChanged += delegate { Check(); };
            minStroke.TextChanged += delegate { Check(); };
            side.Children.Add(report);
            width.TextChanged += delegate { Check(); };
            minimum.TextChanged += delegate { Check(); };
            dpi.SelectionChanged += delegate { Check(); };
            Row(ActionButton(T("一键导出投稿 TIFF","Export submission TIFF"),()=>SaveEdit("tiff"),true));
            Heading(T("自定义导出","Custom export"));
            Row(format,lossless,ActionButton(T("另存为…","Save as…"),()=>SaveEdit(format.Text.ToLowerInvariant())));
            var value = new TextBlock { Text = "95" };
            var line = Row(T("压缩质量","Quality"),quality,value);
            quality.ValueChanged += delegate { value.Text = ((int)quality.Value).ToString(); };
            Action changed = delegate {
                lossless.Visibility = format.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
                line.Visibility = format.SelectedIndex == 2 || (format.SelectedIndex == 3 && lossless.IsChecked != true) ? Visibility.Visible : Visibility.Collapsed;
            };
            format.SelectionChanged += delegate { changed(); };
            lossless.Click += delegate { changed(); };
            changed();
            status.Text = T("导出应用当前颜色与变换。模拟仅供参考，投稿请核对期刊要求。","Exports include colour simulation and transforms. Check your journal's requirements.");
            dialog.Loaded += delegate { Inspect(); };
        }
        async void Inspect()
        {
            var token = lifetime.Token;
            try
            {
                small = await Task.Run(() => {
                    var image = original.Bitmap;
                    double factor = Math.Min(1,1200.0 / Math.Max(image.PixelWidth,image.PixelHeight));
                    return RasterPage.Pixels(image,ExportLayout.Pixels(image.PixelWidth*factor),ExportLayout.Pixels(image.PixelHeight*factor),96,96,false,token);
                });
                RefreshEdit();
                checks = await Task.Run(()=>Quality.Inspect(source,token));
                Check();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { status.Text = ex.Message; }
        }

        void RefreshEdit()
        {
            if (small != null && !lifetime.IsCancellationRequested)
                preview.Source = editor.Apply(small,96,false,lifetime.Token);
            Check();
        }
        double WidthMm()
        {
            double mm;
            return double.TryParse(width.Text.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out mm)
                && mm >= 1 && mm <= 2000 ? mm : 0;
        }
        void Check()
        {
            double mm = WidthMm();
            int min;
            if (mm == 0 || !int.TryParse(minimum.Text,out min) || min < 1 || min > 1200)
            {
                report.Text = T("宽度 1–2000 mm，最低 DPI 1–1200。","Width 1–2000 mm, minimum DPI 1–1200.");
                return;
            }
            double type,stroke;
            if(!double.TryParse(minType.Text.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out type) ||
               !double.TryParse(minStroke.Text.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out stroke) || type>200)
            { report.Text=T("请核对字号与线宽","Check type and stroke limits"); return; }
            int d = DpiOptions.Value(dpi);
            double pts = editor.PortraitSwap ? original.HeightPoints : original.WidthPoints;
            double px = editor.PortraitSwap ? original.SourceHeight : original.SourceWidth;
            var lines = new List<string> { (d < min ? "⚠ " : "✓ ") + T("输出 ","Output ") + ExportLayout.Pixels(mm*d/25.4)+" px · "+d+" DPI" };
            if (px > 0)
            {
                double effective = px*25.4/mm;
                lines.Add((effective < min ? "⚠ " : "✓ ") + T("原图有效分辨率 ","Source ") + effective.ToString("0.#")+" DPI");
            }
            if (checks != null)
            {
                var a=checks.Audit;
                var r=a.Assess(mm*original.WidthPoints/pts,type,stroke,min);
                if (checks.RawRows.Any(row=>row.Key=="字体资源" && row.Value.Contains("未嵌入")))
                    lines.Add(T("⚠ 有字体未嵌入或未知","⚠ Unembedded or unknown fonts"));
                if (px<=0&&r.Density.HasValue)
                    lines.Add((r.Low?"⚠ ":"")+T("内嵌位图 ","Embedded ")+r.Density.Value.ToString("0.#")+" DPI");
                lines.Add((r.Small.Count>0?"⚠ ":"")+T("字号 ","Font ")+Audit.Value(r.Size,a.EstimateText));
                if(r.ReviewSize)lines.Add(T("字号估值接近阈值，请复核。","Font estimate near limit. Please verify."));
                lines.Add((r.Fine.Count>0?"⚠ ":"")+T("线宽 ","Stroke ")+Audit.Value(r.Stroke,a.EstimateLine));
            }
            if (lines.Count == 1) lines.Add(T("文字、描边及位图细节待核对","Check text, strokes and raster details manually"));
            report.Text = string.Join("\n",lines);
        }

        string Choose(string name,string ext,string[] inputs)
        {
            var save = new SaveFileDialog { FileName = name, DefaultExt = "."+ext, Filter = ext.ToUpperInvariant()+"|*."+ext };
            if (save.ShowDialog(dialog) != true) return null;
            if (ImageOutput.Extension(save.FileName) != ext || inputs.Contains(save.FileName,StringComparer.OrdinalIgnoreCase))
            {
                status.Text = T("请用指定后缀另存为新文件。","Choose a new file with the selected extension.");
                return null;
            }
            return save.FileName;
        }
        async void Run(Func<CancellationToken,BitmapSource> operation,string success)
        {
            if (busy) return;
            side.IsEnabled = false; busy = true;
            status.Text = T("处理中…","Working…");
            try
            {
                var token = lifetime.Token;
                var image = await Task.Run(()=>operation(token),token);
                if (image != null) preview.Source = image;
                status.Text = success;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { busy = false; side.IsEnabled = true; }
        }
        void SaveEdit(string ext)
        {
            if (WidthMm() == 0) { Check(); return; }
            string path = Choose(Path.GetFileNameWithoutExtension(file)+"-export."+ext,ext,new[] {file});
            if (path == null) return;
            editor.Quality = (int)quality.Value; editor.Lossless = lossless.IsChecked == true;
            var options = new ExportOptions { Extension = ext, WidthMm = WidthMm(), Dpi = DpiOptions.Value(dpi) };
            double aspect = original.SourceWidth > 0 ? (double)original.SourceWidth/original.SourceHeight : original.WidthPoints/original.HeightPoints;
            Run(token=>{
                ImageOutput.Save(path,tmp=>editor.Export(source,tmp,aspect,options,token),token);
                return null;
            },path);
        }

        public static void Compose(Window owner)
        {
            var ui = new Studio(owner,T("多图拼版","Figure grid"));
            ui.LayoutControls();
            ui.dialog.ShowDialog();
        }
        void LayoutControls()
        {
            Heading(T("子图顺序 · 文档取首页","Panels · first page of documents"));
            list.SetResourceReference(Control.BackgroundProperty,"CanvasTone");
            list.SetResourceReference(Control.ForegroundProperty,"Ink");
            side.Children.Add(list);
            Row(ActionButton(T("添加图片","Add files"),()=>{
                var pick = new OpenFileDialog { Multiselect = true, Filter = FigureFiles.Filter };
                if (pick.ShowDialog(dialog) == true) { files.AddRange(pick.FileNames); ShowList(files.Count-1); }
            }),ActionButton("↑",()=>Move(-1)),ActionButton("↓",()=>Move(1)),ActionButton(T("移除","Remove"),()=>Move(0)));
            Dimensions(true);
            Row(T("列数","Columns"),columns,labels);
            Row(ActionButton(T("更新预览","Preview"),()=>MakeGrid(false)),ActionButton(T("导出 PNG","Export PNG"),()=>MakeGrid(true),true));
            status.Text = T("按原比例居中，白底排版。添加图片后点击更新预览。","White background, fit to cells. Click Preview after adding files.");
            columns.SelectionChanged += delegate { preview.Source = null; };
            labels.Click += delegate { preview.Source = null; };
        }
        void ShowList(int i)
        {
            list.ItemsSource = files.Select(s=>Path.GetFileName(s)).ToArray();
            list.SelectedIndex = Math.Min(i,files.Count-1);
            preview.Source = null;
        }
        void Move(int delta)
        {
            int i = list.SelectedIndex, j = i+delta;
            if (i < 0 || j < 0 || j >= files.Count) return;
            string item = files[i];
            files.RemoveAt(i);
            if (delta != 0) files.Insert(j,item);
            ShowList(j);
        }
        void MakeGrid(bool save)
        {
            if (files.Count == 0 || WidthMm() == 0) { status.Text = T("请添加图片并输入有效宽度。","Add files and enter a valid width."); return; }
            string[] inputs = files.ToArray();
            string path = save ? Choose("figure-grid.png","png",inputs) : null;
            if (save && path == null) return;
            int d = DpiOptions.Value(dpi), cols = (int)columns.SelectedItem;
            int pixels = ExportLayout.Pixels(WidthMm()*d/25.4);
            bool label = labels.IsChecked == true;
            Run(token=>{
                var image = FigureEditor.Compose(inputs,cols,save ? pixels : Math.Min(1000,pixels),save ? d : 96,label,token);
                if (!save) return image;
                ImageOutput.Save(path,tmp=>{
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using (var stream = File.Create(tmp)) png.Save(stream);
                },token);
                return null;
            },path ?? (pixels + " px · "+d+" DPI"));
        }
    }
}
