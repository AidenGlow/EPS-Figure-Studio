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
开源许可 · 科研图阅|Licenses · EPS Reader
默认打开方式|Default apps
为当前用户注册科研图阅，再到 Windows 默认应用中按格式选择。不会自动更改默认程序。移动 EXE 后请重新注册。|Register for this user, then choose formats in Windows. Register again after moving the EXE.
注册并选择格式|Register formats
打开默认应用 ↗|Default apps ↗
设置 · 科研图阅|Settings · 科研图阅
批量转换 · 科研图阅|Batch conversion · 科研图阅
文件格式|File
物理尺寸|Size
图像构成|Content
字体资源|Fonts
位图覆盖|Raster coverage
位图有效分辨率|Raster DPI
最小字号|Min font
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
已停靠在右侧|Docked right";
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
            if (element != null && (element.Name == "Tabs" || element.Name == "Filename")) return;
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
