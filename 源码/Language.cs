using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace EpsReader
{
    internal static class Language
    {
        static bool english = DpiOptions.ReadLanguage();
        public static bool English { get { return english; } }
        public static string T(string cn,string en) { return english ? en : cn; }
        const string Labels = @"打开文件|Open
打开文件夹|Folder
图片体检|Inspect
批量转换|Convert
两版对比|Compare
缩略图|Thumbnails
标注与测量|Annotate
支持格式|Formats
放大镜|Lens
框选局部|Select
复制图片|Copy
复制标注图|Copy marks
导出选区…|Export…
自动刷新|Auto refresh
撤销|Undo
清空|Clear
导出标注 PNG|Export annotated PNG
箭头|Arrow
矩形|Rectangle
文字|Text
测距|Distance
红色|Red
蓝色|Blue
绿色|Green
黑色|Black
未打开文件|No file
预览 DPI|Preview DPI
适应窗口|Fit
自动|Auto
将图片或文件夹拖到这里|Drop images or a folder here
打开文件夹后，使用 ← 和 → 浏览图片|Use ← and → to browse the folder
查看示例|Open sample
编辑与投稿|Edit & submit
多图拼版|Figure grid
处理记录|History
拆分 PDF|Split PDF
转换方向|Mode
多格式转换|All formats
图片 → EPS（指定 DPI）|Image to EPS
位图互转|Raster conversion
输出格式|Format
转换 DPI|Output DPI
按原图尺寸或目标宽度|Original or custom width
目标宽度 (mm)|Width (mm)
常用宽度 ▾|Presets ▾
沿用原图宽度|Original
单栏参考　85 mm|Single column 85 mm
双栏参考　180 mm|Double column 180 mm
裁白边|Trim
四周留白 (mm)|Margin (mm)
透明 PNG|Transparent PNG
清空列表|Clear list
添加文件夹…|Add folder…
添加文件…|Add files…
包含子目录|Subfolders
保留目录结构|Keep tree
源文件|Source
状态|Status
输出文件 / 失败原因|Output / Error
拖入文件或文件夹|Drop files or folders
导出预览|Preview
输出目录|Output
浏览…|Browse…
开始转换|Convert
仅重试失败项|Retry errors
取消转换|Cancel
选择…|Browse
原版 A|Original A
新版 B|Revision B
等宽对齐|Match width
高亮改动|Highlight
导出高亮图…|Export diff…
原版|Original
新版 50%|Revision 50%
上一处|Previous
下一处|Next
看全图|Fit all
拖入两张图片，或在上方分别选择原版和新版。|Drop two images or choose the original and revision above.
靠左|Left
靠右|Right
浮动|Float
复制报告|Copy report
正在检查图片…|Inspecting…
完成|Done
浅色|Light
深色|Dark
跟随系统|System
应用主题|Theme
点击检查时连接 GitHub，仅查询公开版本信息。|Checks public release information on GitHub on request.
检查更新|Check for updates
GitHub 发布页 ↗|GitHub releases ↗
开源许可|Licenses
本版源码 ↗|Version source ↗
VC++ 运行库 ↗|VC++ runtime ↗
阅读|Read
导出|Export
专注|Focus
开源许可 · EPS Figure Studio|Licenses · EPS Figure Studio
默认打开方式|Default apps
为当前用户注册 EPS Figure Studio，再到 Windows 默认应用中按格式选择。不会自动更改默认程序。移动 EXE 后请重新注册。|Register for this user, then choose formats in Windows. Register again after moving the EXE.
注册并选择格式|Register formats
打开默认应用 ↗|Default apps ↗
设置 · EPS Figure Studio|Settings · EPS Figure Studio
批量转换 · EPS Figure Studio|Batch conversion · EPS Figure Studio
文件格式|File
物理尺寸|Size
图像构成|Content
字体资源|Fonts
EPS 字体替换|EPS font substitutions
选择 TTF…|Select TTF…
清除字体|Clear fonts
定位替换字体|Locate substitution
匹配当前 EPS 的本机字体|Match local fonts for current EPS
标准 · 保留文字|Standard · Keep text
公式转曲 · EPS 矢量导出|Outline text · EPS vector exports
兼容修复 · 重算图像边界|Recovery · Recalculate bounds
渲染提示|Rendering check
位图覆盖|Raster coverage
位图有效分辨率|Raster DPI
最小字号|Min font
对象最小字号|Min object font
最细描边|Min stroke
解析色彩|Colour
四周白边估算|Margins
渲染像素|Rendered pixels
渲染分辨率|Render DPI
文件分辨率|File DPI
原始像素|Source pixels
解码色彩|Colour
按栏宽排版|Column width
300 DPI 可用宽度|Width at 300 DPI
检查范围|Scope
已停靠在左侧|Docked left
整图排版预检|Full image checks
批量体检 CSV|Batch CSV
栏宽 mm|Width mm
期刊阈值 · 字号 pt / 线宽 pt / DPI|Limits · type pt / stroke pt / DPI
最小字号 pt|Min type pt
最细线宽 pt|Min stroke pt
定位最小字号|Find smallest
高亮风险|Highlight
已停靠在右侧|Docked right
打开科研图片（Ctrl+O） · EPS / PDF / SVG / PNG / JPEG / TIFF / BMP / GIF / WebP / EMF / WMF|Open figures (Ctrl+O) · EPS / PDF / SVG / PNG / JPEG / TIFF / BMP / GIF / WebP / EMF / WMF
浏览文件夹内的图片（Ctrl+Shift+O）|Browse a folder (Ctrl+Shift+O)
设置|Settings
设置 · 外观、检查更新和默认应用|Settings · Appearance, updates and default apps
显示或收起图片体检|Toggle inspection
叠加两张图并高亮改动|Overlay two images and highlight changes
显示或隐藏左侧图片列表|Toggle thumbnails
绘制箭头、矩形、文字或测量距离。退出程序前请导出标注。|Draw arrows, rectangles and text or measure distances. Export before closing.
EPS 包含 EPSF 和 EPSI，JPEG 包含 JPG，TIFF 包含 TIF。SVG 和 WebP 支持静态图片，多页取首页。|Includes EPSF, EPSI, JPG and TIF. Static SVG and WebP. First page by default.
按指定 DPI 复制整张图（Ctrl+C）|Copy at selected DPI (Ctrl+C)
按选区另存，支持全部 15 个扩展名（Ctrl+S）|Save selection in any supported format (Ctrl+S)
复制与选区导出 DPI|Copy and export DPI
复制图片及导出选区使用的 DPI|Resolution for copies and selections
按右侧 DPI 导出图片（Ctrl+Shift+S）|Export at selected DPI (Ctrl+Shift+S)
也可在图上按住 Shift 临时放大 3 倍|Hold Shift over the image for 3× magnification
拖动控制点调整大小，方向键移动，Shift 加方向键快移，Esc 退出|Drag handles to resize. Arrow keys move. Hold Shift for larger steps. Esc exits.
上一张（←）|Previous image (←)
上一张|Previous image
下一张（→）|Next image (→)
下一张|Next image
重新读取文件（F5）|Reload file (F5)
刷新|Refresh
外部保存当前文件时自动重载，保留缩放和选区|Reload after changes and preserve zoom and selection
撤销上一个标注 (Ctrl+Z)|Undo last annotation (Ctrl+Z)
清空本图标注|Clear annotations on this image
按上方 DPI 保存带标注的图片 (Ctrl+S)|Export annotated PNG at selected DPI (Ctrl+S)
标注工具|Annotation tool
标注颜色|Annotation color
输入标注，再单击图片放置|Enter text, then click the image to place it
标注内容|Annotation text
自动随缩放更新清晰度，也可以固定预览分辨率|Adjust resolution with zoom or select a preview limit
缩小（Ctrl+−）|Zoom out (Ctrl+−)
缩小|Zoom out
放大（Ctrl++）|Zoom in (Ctrl++)
放大|Zoom in
适应窗口（Ctrl+0）|Fit to window (Ctrl+0)
隐藏顶部工具和侧栏（F11），Esc 返回|Hide tools and panels (F11). Press Esc to return.
图片缩略图|Thumbnails of open images
拖动调整体检栏宽度，双击恢复默认宽度|Drag to resize the panel. Double-click to reset.
调整体检栏宽度|Resize inspection panel
留空使用原始尺寸；输入宽度后等比缩放|Leave blank for original size or enter a width to scale proportionally
选择常用出图宽度|Choose a preset width
文档未绘制处和新增留白设为透明。位图保留原有透明度，不移除白色像素。|Transparent document backgrounds and margins. Existing bitmap transparency is preserved.
添加或拖入文件夹前选择|Select before adding or dropping a folder
选择原版|Choose original
选择新版|Choose revision
预乘颜色或透明度的通道差值超过所选阈值时标记改动|Highlight changes above the selected channel or alpha threshold
把新版按原比例缩放至原版宽度，两图左上角对齐|Scale the revision to match the original width and align top left
在新版上标出变化像素，再按一次恢复叠加|Highlight changes on the revision. Click again to overlay.
按当前对比分辨率保存完整的高亮差异 PNG|Save the full highlighted PNG at the comparison resolution
新版叠加比例|Revision opacity
放大查看上一处改动|Zoom to previous change
放大查看下一处改动|Zoom to next change
收起图片体检|Hide inspection
最低 DPI|Minimum DPI
每日自动检查并下载更新，退出时安装|Check daily and download updates to install on exit
下载更新|Download update
取消本次更新|Cancel update
复制选区|Copy selection
许可证 / Licenses|License documents";
        public static string Preview(string text)
        {
            return english ? text.Replace("受限预览","Limited preview").Replace("预览","Preview") :
                text.Replace("Limited preview","受限预览").Replace("Preview","预览");
        }
        static readonly Dictionary<string,string> pairs = Labels.Replace("\r","").Split('\n')
            .Select(row=>row.Split('|')).ToDictionary(parts=>parts[0],parts=>parts[1]);
        public static string Label(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string translated;
            if (english) return pairs.TryGetValue(text,out translated) ? translated : text;
            return pairs.FirstOrDefault(p=>p.Value == text).Key ?? text;
        }

        public static void Switch(Window window)
        {
            english = !english;
            DpiOptions.Remember("English",english ? 1 : 0);
            Apply(window);
        }

        public static void Apply(DependencyObject root)
        {
            var win = root as Window;
            if (win != null) win.Title = Label(win.Title);
            var element = root as FrameworkElement;
            if (element != null && element.Name == "Language") { ((Button)element).Content = T("EN","中文"); return; }
            if (element != null && (element.Name == "Tabs" || (element.Name == "Filename" && element.ToolTip!=null))) return;
            if (element != null)
            {
                if (element.ToolTip is string) element.ToolTip=Label((string)element.ToolTip);
                var name=System.Windows.Automation.AutomationProperties.GetName(element);
                if (!string.IsNullOrEmpty(name)) System.Windows.Automation.AutomationProperties.SetName(element,Label(name));
                if (element.Name=="Name" || element.Name=="Status") return;
            }
            var text = root as TextBlock;
            if (text != null)
            {
                if (!BindingOperations.IsDataBound(text,TextBlock.TextProperty) && text.Text != Label(text.Text)) text.Text = Label(text.Text);
                return;
            }
            var content = root as ContentControl;
            if (content != null && content.Content is string && !BindingOperations.IsDataBound(content,ContentControl.ContentProperty))
                content.Content = Label((string)content.Content);
            var header = root as HeaderedItemsControl;
            if (header != null && header.Header is string) header.Header = Label((string)header.Header);
            var grid = root as DataGrid;
            if (grid != null)
                foreach (var col in grid.Columns) if (col.Header is string) col.Header = Label((string)col.Header);
            if (root is ItemsControl && ((ItemsControl)root).ItemsSource != null) return;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().ToArray()) Apply(child);
        }
    }
}
