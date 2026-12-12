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

        void Add(string name, string value) { rows.Add(new KeyValuePair<string, string>(name, value)); }

        public static Quality Inspect(string path, CancellationToken token)
        {
            var report = new Quality();
            report.Add("文件格式", Path.GetExtension(path).Substring(1).ToUpperInvariant() +
                string.Format("  ·  {0:N0} 字节", new FileInfo(path).Length));
            var sample = EpsRaster.Render(path, null, 1800, 1800, 1, 0, token);
            report.thumbnail = sample.Bitmap;
            if (sample.PageCount > 1) report.Add("检查范围", string.Format("第 1 页 / 帧，共 {0} 页 / 帧", sample.PageCount));
            report.Add("物理尺寸", string.Format("{0:0.##} × {1:0.##} mm", sample.WidthPoints * 25.4 / 72, sample.HeightPoints * 25.4 / 72));
            if (FigureFiles.Document(path)) report.Vector(path, token);
            else report.Raster(path, token);
            report.Audit.Scan(sample.Bitmap, token);
            report.Add("四周白边估算", Margins(sample, token));
            report.note += " 白边按白底预览估算，依次为左、上、右、下。";
            return report;
        }

        void Vector(string path, CancellationToken token)
        {
            bool eps = ImageConversion.IsEps(path);
            using (var work = new ScratchFolder())
            {
                string pdf = Path.Combine(work.Path, "page.pdf");
                EpsRaster.Export(path, pdf, new ExportOptions { Extension = "pdf" }, token);
                FigureFiles.Tool(work.Path, "inspect", token);
                Audit.Read(Path.Combine(work.Path,"regions.tsv"));
                foreach (string line in File.ReadAllLines(Path.Combine(work.Path, "stats.txt")))
                {
                    string[] pair = line.Split(new[] {'\t'}, 2);
                    if (pair.Length == 2) Add(pair[0], pair[1]);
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

        static string Margins(Drawing sample, CancellationToken token)
        {
            int w = sample.Bitmap.PixelWidth, h = sample.Bitmap.PixelHeight;
            var ink = RasterPage.MeasureInk(sample.Bitmap, token);
            if (ink.IsEmpty) return "预览中未检测到明显内容";
            double dx = sample.WidthPoints * 25.4 / 72 / w, dy = sample.HeightPoints * 25.4 / 72 / h;
            return string.Format("{0:0.#} / {1:0.#} / {2:0.#} / {3:0.#} mm", ink.X * dx, ink.Y * dy,
                (w - ink.X - ink.Width) * dx, (h - ink.Y - ink.Height) * dy);
        }

        public IEnumerable<KeyValuePair<string, string>> Rows { get { return rows.Select(row=>new KeyValuePair<string,string>(Language.Label(row.Key),row.Value)).ToArray(); } }
        internal IEnumerable<KeyValuePair<string,string>> RawRows { get { return rows; } }
        public BitmapSource Thumbnail { get { return thumbnail; } }
        public string Note { get { return note; } }

        public string ReportText(string filename)
        {
            return filename + "\r\n" + string.Join("\r\n", rows.Select(r => r.Key + "\t" + r.Value)) + "\r\n" + note;
        }
    }
}
