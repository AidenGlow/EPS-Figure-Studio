using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal sealed class Quality
    {
        readonly List<KeyValuePair<string, string>> rows = new List<KeyValuePair<string, string>>();
        public readonly Audit Audit = new Audit();
        string note;
        BitmapSource thumbnail;
        public string[] MissingNames = new string[0];

        void Add(string name, string value) { rows.Add(new KeyValuePair<string, string>(name, value)); }

        public static Quality Inspect(string path, CancellationToken token)
        {
            var report = new Quality();
            report.Add("文件格式", Path.GetExtension(path).Substring(1).ToUpperInvariant() +
                string.Format("  ·  {0:N0} 字节", new FileInfo(path).Length));
            var sample = EpsRaster.Render(path, null, 1800, 1800, 1, 0, token);
            if (sample.AutoRecovered) report.Add("渲染提示", Language.T("EPS 边界缺失或内容在画布外，已自动重算，请核对留白。","Missing or misplaced EPS bounds recovered. Check margins."));
            if (sample.ProtectedOrigin) report.Add("渲染提示", Language.T("已保留 EPS 重置坐标前的画布原点。","Preserved EPS origin across coordinate reset."));
            double k = Math.Min(240.0 / sample.Bitmap.PixelWidth, 144.0 / sample.Bitmap.PixelHeight);
            report.thumbnail = k >= 1 ? sample.Bitmap : RasterPage.Pixels(sample.Bitmap,
                Math.Max(1, (int)(k * sample.Bitmap.PixelWidth)), Math.Max(1, (int)(k * sample.Bitmap.PixelHeight)), 96, 96, false, token);
            if (sample.PageCount > 1) report.Add("检查范围", string.Format("第 1 页 / 帧，共 {0} 页 / 帧", sample.PageCount));
            report.Add("物理尺寸", string.Format("{0:0.##} × {1:0.##} mm", sample.WidthPoints * 25.4 / 72, sample.HeightPoints * 25.4 / 72));
            if (FigureFiles.Document(path)) report.Vector(path, token);
            else report.Raster(path, token);
            report.Audit.Scan(sample.Bitmap, token);
            report.Add("四周白边估算", report.Margins(sample, token, ImageConversion.IsEps(path)));
            report.note += " 白边按白底预览估算，依次为左、上、右、下。";
            return report;
        }

        // Bound the metadata probe independently of the size of the EPS.
        static void SourceType3(string path, string folder)
        {
            using (var input = new StreamReader(path, System.Text.Encoding.ASCII, false))
            {
                var head = new char[4096];
                int n = input.ReadBlock(head, 0, head.Length);
                if (!new string(head, 0, n).Contains("%%Creator: Matplotlib")) return;
                var tail = new char[524288 - head.Length];
                string source = new string(head, 0, n) + new string(tail, 0, input.ReadBlock(tail, 0, tail.Length));
                const string pattern = @"/FontMatrix\s*\[\s*([\d.]{2,18})\s+0\s+0\s+\1\s+0\s+0\s*\]\s+def\s+/FontBBox\s*\[([-\d\s]{7,64})\]\s+def\s+/FontType\s+3\s+def";
                var boxes = System.Text.RegularExpressions.Regex.Matches(source, pattern)
                    .Cast<System.Text.RegularExpressions.Match>().Take(128)
                    .Select(m => m.Groups[1].Value + " " + string.Join(" ", m.Groups[2].Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)));
                File.WriteAllLines(Path.Combine(folder, "type3-boxes.txt"), boxes);
            }
        }

        void Vector(string path, CancellationToken token)
        {
            bool eps = ImageConversion.IsEps(path);
            using (var work = new ScratchFolder())
            {
                string pdf = Path.Combine(work.Path, "page.pdf");
                var options = new ExportOptions { Extension = "pdf" };
                var replacements = new List<string>();
                if (eps) options.FontReplacement = delegate(string entry) {
                    lock (replacements)
                        if (replacements.Count < 12 && !replacements.Contains(entry)) replacements.Add(entry);
                };
                EpsRaster.Export(path, pdf, options, token);
                if (replacements.Count > 0)
                {
                    MissingNames = replacements.Select(x => x.Split(' ')[0]).Distinct().ToArray();
                    if (MissingNames.Any(name => System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)math|symbol|stix|mt-?extra|^cm(?:sy|mi|ex|r|bx)|euler|msam|msbm")))
                        Add("渲染提示", Language.T("公式字体已被替换，请先匹配原字体并核对符号和上下标，再转曲或投稿。",
                            "Math font substituted. Match the original and check symbols and scripts before outlining or submission."));
                    File.WriteAllLines(Path.Combine(work.Path, "substitutions.txt"), MissingNames);
                }
                if (replacements.Count != 0)
                    Add("EPS 字体替换", string.Join(" · ", replacements) + Language.T("（请核对公式，可在设置中补充字体）",
                        " (Check equations. Add fonts in Settings.)"));
                if (eps) SourceType3(path, work.Path);
                FigureFiles.Tool(work.Path, "inspect", token);
                Audit.Read(Path.Combine(work.Path,"regions.tsv"));
                foreach (string line in File.ReadAllLines(Path.Combine(work.Path, "stats.txt")))
                {
                    string[] pair = line.Split(new[] {'\t'}, 2);
                    if (pair.Length == 2) Add(pair[0]=="最小字号" ? "对象最小字号" : pair[0], pair[1]);
                }
            }
            note = eps ? "按转换后的 PDF 检查，字体嵌入状态可能变化。" :
                (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase) ? "按转换后的 PDF 检查，可能发生字体替换。" : "仅统计 PDF 首页。");
            note += " 位图覆盖按外框估算，仅统计可识别的文字和描边。";
        }

        void Raster(string path, CancellationToken token)
        {
            using (var page = new RasterPage(path, token))
            {
                var layout = page.Layout(new ExportOptions { Dpi = 0 });
                string format = page.SourceFormat.ToString();
                string model = format.StartsWith("Cmyk") ? "CMYK" : format.Contains("Gray") || format == "BlackWhite" ? "灰度" :
                    format.StartsWith("Indexed") ? "索引色" : "RGB";
                Add("图像构成", page.Metafile ? "Windows 图元文件 · 已栅格化" : "位图 · 100%");
                Add(page.Metafile ? "渲染像素" : "原始像素", string.Format("{0} × {1} px", layout.PixelsX, layout.PixelsY));
                Add("解码色彩", model + " · " + format + " · " + page.SourceFormat.BitsPerPixel + " 位/像素");
                Add(page.Metafile ? "渲染分辨率" : "文件分辨率", string.Format("{0:0.##} × {1:0.##} DPI",
                    layout.PixelsX * 72 / layout.WidthPt, layout.PixelsY * 72 / layout.HeightPt));
                Add("按栏宽排版", string.Format("85 mm 约 {0:0} DPI  ·  180 mm 约 {1:0} DPI",
                    layout.PixelsX * 25.4 / 85, layout.PixelsX * 25.4 / 180));
                Add("300 DPI 可用宽度", string.Format("约 {0:0.##} mm", layout.PixelsX * 25.4 / 300));
                if (!page.Metafile) Audit.Pixels=layout.PixelsX;
                note = format == "Gray32Float" ? "浮点灰度预览按 0 到 1 线性映射，超出范围时按有限像素的最小值和最大值拉伸。请保留原始数据。" :
                    page.Metafile ? "图元文件在本机栅格化，按渲染后的像素评估。" :
                    "文件分辨率来自解码器，缺少元数据时可能采用默认值。排版清晰度取决于原始像素和实际放置宽度。";
            }
        }

        string Margins(Drawing sample, CancellationToken token, bool eps)
        {
            int w = sample.Bitmap.PixelWidth, h = sample.Bitmap.PixelHeight;
            long dark = 0;
            var ink = RasterPage.MeasureInk(sample.Bitmap, token, eps ? new Action<long>(n => dark=n) : null);
            if (eps)
            {
                if (ink.IsEmpty) Add("渲染提示", Language.T("预览近乎空白，请核对边界或尝试兼容修复。","Nearly blank. Check the bounds or try Recovery."));
                else if (dark > .65*w*h) Add("渲染提示", Language.T("大面积近黑，请核对填充和底色。","Large dark area. Check fills and background."));
                else if (ink.X == 0 || ink.Y == 0 || ink.X+ink.Width == w || ink.Y+ink.Height == h)
                    Add("渲染提示", Language.T("图形触及画布边缘，请核对是否被裁切。","Artwork touches an edge. Check for clipping."));
            }
            if (ink.IsEmpty) return "预览中未检测到明显内容";
            double dx = sample.WidthPoints * 25.4 / 72 / w, dy = sample.HeightPoints * 25.4 / 72 / h;
            return string.Format("{0:0.#} / {1:0.#} / {2:0.#} / {3:0.#} mm", ink.X * dx, ink.Y * dy,
                (w - ink.X - ink.Width) * dx, (h - ink.Y - ink.Height) * dy);
        }

        static string Localize(string value)
        {
            if(value==null || !Language.English)return value;
            return value.Replace("矢量与位图混合","Mixed vector and raster").Replace("矢量内容","Vector graphics")
                .Replace("位图内容","Raster image").Replace("未检测到绘图对象","No drawing objects detected")
                .Replace(" 个图像对象"," image objects").Replace("最大面积位图约 ","Largest image ≈ ").Replace("最低约 ","minimum ≈ ")
                .Replace("无可测位图","No measurable bitmap").Replace("无可测文字，可能已转曲","No measurable text. It may be outlined.")
                .Replace("无可测描边","No measurable strokes").Replace("发丝线（0 pt）","Hairline (0 pt)")
                .Replace("未检测到字体资源","No font resources detected").Replace(" 项已嵌入或内置字形"," embedded fonts or built-in glyph sets")
                .Replace(" 项，未嵌入或未知 "," fonts, unembedded or unknown: ").Replace("共 ","")
                .Replace(" 字节"," bytes").Replace("第 1 页 / 帧，","Page/frame 1 of ").Replace(" 页 / 帧","")
                .Replace("按转换后的 PDF 检查，字体嵌入状态可能变化。","Based on the converted PDF. Font embedding may differ.")
                .Replace("按转换后的 PDF 检查，可能发生字体替换。","Based on the converted PDF. Fonts may be substituted.")
                .Replace("仅统计 PDF 首页。","First PDF page only.")
                .Replace(" 位图覆盖按外框估算，仅统计可识别的文字和描边。"," Coverage uses image bounds. Only identifiable text and strokes are measured.")
                .Replace(" 白边按白底预览估算，依次为左、上、右、下。"," Margins on white, in left, top, right, bottom order.")
                .Replace("浮点灰度预览按 0 到 1 线性映射，超出范围时按有限像素的最小值和最大值拉伸。请保留原始数据。","Floating point preview uses 0–1 or the finite sample range. Keep the original data.")
                .Replace("图元文件在本机栅格化，按渲染后的像素评估。","Metafile rasterized locally. Measurements use rendered pixels.")
                .Replace("文件分辨率来自解码器，缺少元数据时可能采用默认值。排版清晰度取决于原始像素和实际放置宽度。","Decoder DPI may be a default. Print resolution depends on pixel count and placed width.")
                .Replace("预览中未检测到明显内容","No content detected in preview")
                .Replace("灰度","Grayscale").Replace("索引色","Indexed").Replace("图元文件 · 已栅格化","metafile · rasterized")
                .Replace("位图 ·","Bitmap ·").Replace(" 位/像素"," bits/pixel").Replace("约 ","≈ ").Replace("其他","Other").Replace("未知","Unknown").Replace("、",", ");
        }

        public IEnumerable<KeyValuePair<string, string>> Rows { get { return rows.Select(row=>new KeyValuePair<string,string>(Language.Label(row.Key),Localize(row.Value))).ToArray(); } }
        internal IEnumerable<KeyValuePair<string,string>> RawRows { get { return rows; } }
        public BitmapSource Thumbnail { get { return thumbnail; } }
        public string Note { get { return Localize(note); } }

        public string ReportText(string filename)
        {
            return filename + "\r\n" + string.Join("\r\n", Rows.Select(r => r.Key + "\t" + r.Value)) + "\r\n" + Note;
        }
    }
}
