using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal sealed class Drawing
    {
        public double WidthPoints, HeightPoints;
        public int SourceWidth, SourceHeight, PageCount = 1;
        public BitmapSource Bitmap;
    }

    internal static class EpsRaster
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int HeaderLimit = 131072;
        const int MaxEdge = 8192;
        const double MaxPixels = 16000000;
        static readonly Regex BoxLine = new Regex(
            @"(?:^|[\r\n])%%(HiResBoundingBox|BoundingBox):[ \t]*([^\r\n]*)",
            RegexOptions.CultureInvariant);

        public static double Fit(double widthPt, double heightPt, double areaW, double areaH)
        {
            return Math.Min(Math.Max(1, areaW - 50) / (widthPt * 96 / 72),
                            Math.Max(1, areaH - 50) / (heightPt * 96 / 72));
        }

        // Old Windows EPS files wrap their PostScript stream and TIFF/WMF preview in a binary header.
        static void GetPostScriptRange(FileStream file, out long start, out long length)
        {
            start = 0;
            length = file.Length;
            var head = new byte[12];
            if (file.Read(head, 0, head.Length) == head.Length && BitConverter.ToUInt32(head, 0) == 0xC6D3D0C5u)
            {
                start = BitConverter.ToUInt32(head, 4);
                length = BitConverter.ToUInt32(head, 8);
                if (start < 12 || length <= 0 || start + length > file.Length)
                    throw new InvalidDataException("EPS 二进制文件头损坏，无法定位图像数据。");
            }
        }

        static string ReadPart(FileStream file, long start, int count)
        {
            file.Position = start;
            using (var reader = new BinaryReader(file, Encoding.ASCII, true))
                return Encoding.ASCII.GetString(reader.ReadBytes(count));
        }

        static double[] GetBox(FileStream file, long start, long length)
        {
            int count = (int)Math.Min(HeaderLimit, length);
            string header = ReadPart(file, start, count);
            if (!header.StartsWith("%!PS", StringComparison.Ordinal))
                throw new InvalidDataException("文件头与 EPS 格式不符，请检查文件是否完整。");
            // Stop before executable code or an embedded document can introduce another drawing's box.
            var endHeader = Regex.Match(header, @"(?:\r\n|\r|\n)(?:%%(?:EndComments|BeginProlog|BeginSetup|BeginDocument|Page:)|[^%\s])");
            if (endHeader.Success) header = header.Substring(0, endHeader.Index);
            string trailer = null;
            if (header.IndexOf("(atend)", StringComparison.OrdinalIgnoreCase) >= 0 || !BoxLine.IsMatch(header))
            {
                string tail = ReadPart(file, start + length - count, count);
                int marker = tail.LastIndexOf("%%Trailer", StringComparison.Ordinal);
                trailer = marker >= 0 ? tail.Substring(marker) : tail;
            }
            double[] normal = null, precise = null;
            foreach (string part in new[] {header, trailer})
            {
                if (part == null) continue;
                foreach (Match match in BoxLine.Matches(part))
                {
                    var fields = match.Groups[2].Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length < 4) continue;
                    var box = new double[4];
                    bool valid = true;
                    for (int i = 0; i < 4; i++)
                        valid &= double.TryParse(fields[i], NumberStyles.Float, Inv, out box[i]) && Math.Abs(box[i]) <= 10000000;
                    if (!valid || box[2] <= box[0] || box[3] <= box[1]) continue;
                    if (match.Groups[1].Value == "HiResBoundingBox") precise = box;
                    else normal = box;
                }
            }
            var chosen = precise ?? normal;
            if (chosen == null) throw new InvalidDataException("找不到有效的 EPS 图像边界（BoundingBox）。");
            return chosen;
        }

        static void StageInput(FileStream file, long start, long length, double[] box, string work, CancellationToken token)
        {
            using (var output = File.Create(Path.Combine(work, "input.eps")))
            {
                // An explicit DSC header also handles BoundingBox: (atend) without changing the source file.
                var outer = new[] {Math.Floor(box[0]), Math.Floor(box[1]), Math.Ceiling(box[2]), Math.Ceiling(box[3])};
                string coords = string.Join(" ", Array.ConvertAll(outer, n => n.ToString("0", Inv)));
                string precise = string.Join(" ", Array.ConvertAll(box, n => n.ToString("0.########", Inv)));
                byte[] header = Encoding.ASCII.GetBytes("%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: " + coords + "\n%%HiResBoundingBox: " + precise + "\n%%EndComments\n");
                output.Write(header, 0, header.Length);
                file.Position = start;
                var buffer = new byte[81920];
                while (length > 0)
                {
                    token.ThrowIfCancellationRequested();
                    int n = file.Read(buffer, 0, (int)Math.Min(length, buffer.Length));
                    if (n == 0) throw new EndOfStreamException("EPS 图像数据不完整。");
                    output.Write(buffer, 0, n);
                    length -= n;
                }
            }
        }

        static async Task<string> ReadDiagnostic(StreamReader reader)
        {
            var text = new StringBuilder();
            var buf = new char[1024];
            int n;
            while ((n = await reader.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                if (text.Length < 2048) text.Append(buf, 0, Math.Min(n, 2048 - text.Length));
            return text.ToString().Trim();
        }

        internal static string RunTool(string exe, string work, string arguments, CancellationToken token)
        {
            var info = new ProcessStartInfo(Bundle.FilePath(exe)) {
                Arguments = arguments,
                WorkingDirectory = work, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
            };
            foreach (var key in new[] {"GS_OPTIONS","GS_LIB","GS_DEVICE"}) info.EnvironmentVariables.Remove(key);
            token.ThrowIfCancellationRequested();
            using (var proc = Process.Start(info))
            using (token.Register(delegate { try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) { } }))
            {
                proc.StandardInput.Close();
                var stdout = ReadDiagnostic(proc.StandardOutput);
                var stderr = ReadDiagnostic(proc.StandardError);
                if (!proc.WaitForExit(60000))
                {
                    try { proc.Kill(); } catch (InvalidOperationException) { }
                    proc.WaitForExit();
                    throw new TimeoutException("此图像渲染超过 60 秒。");
                }
                Task.WaitAll(stdout, stderr);
                token.ThrowIfCancellationRequested();
                if (proc.ExitCode != 0)
                {
                    if (proc.ExitCode == unchecked((int)0xc0000135) || proc.ExitCode == unchecked((int)0xc0000139))
                        throw new InvalidDataException(Language.T("缺少运行库或版本不兼容。请安装或修复 Microsoft Visual C++ x64 运行库，入口在设置中。",
                            "Missing or incompatible runtime. Install or repair the Microsoft Visual C++ x64 runtime from Settings."));
                    string[] lines = (stdout.Result + "\n" + stderr.Result).Split(new[] {'\n','\r'}, StringSplitOptions.RemoveEmptyEntries);
                    throw new InvalidDataException("图像处理失败。" + (lines.Length == 0 ? "" : "\n" + lines[0]));
                }
                return stderr.Result;
            }
        }

        const string Common = "-q -dSAFER -dBATCH -dNOPAUSE -dFirstPage=1 -dLastPage=1 ";

        public static Drawing Render(string path, double? zoom, double areaW, double areaH, double deviceScale, int previewDpi, CancellationToken token)
        {
            if (!FigureFiles.Document(path))
            {
                using (var page = new RasterPage(path, token, false,
                    previewDpi > 0 ? previewDpi : (zoom ?? 0) * deviceScale * 96,
                    Math.Max(1,areaW-50)*deviceScale, Math.Max(1,areaH-50)*deviceScale))
                {
                    var size = page.Layout(new ExportOptions { Dpi = 0 });
                    double requested = previewDpi > 0 ? previewDpi / 72.0 :
                        (zoom ?? Fit(size.WidthPt, size.HeightPt, areaW, areaH)) * deviceScale * 96 / 72;
                    double scale = Math.Min(requested, Math.Min(MaxEdge / Math.Max(size.WidthPt, size.HeightPt),
                        Math.Sqrt(MaxPixels / (size.WidthPt * size.HeightPt))));
                    int w = Math.Min(size.PixelsX, ExportLayout.Pixels(size.WidthPt * scale));
                    int h = Math.Min(size.PixelsY, ExportLayout.Pixels(size.HeightPt * scale));
                    return new Drawing { WidthPoints = size.WidthPt, HeightPoints = size.HeightPt,
                        SourceWidth = page.Metafile ? 0 : size.PixelsX, SourceHeight = page.Metafile ? 0 : size.PixelsY, PageCount = page.FrameCount,
                        Bitmap = page.Pixels(w, h, 96, 96, false, token) };
                }
            }
            using (var input = new Input(path, token))
            {
                var box = input.Box;
                double scale = zoom ?? Fit(box.Width, box.Height, areaW, areaH);
                double desired = previewDpi > 0 ? previewDpi / 72.0 : scale * deviceScale * 96 / 72;
                double ratio = Math.Min(desired, Math.Min(MaxEdge / Math.Max(box.Width, box.Height), Math.Sqrt(MaxPixels / (box.Width * box.Height))));
                return new Drawing { WidthPoints = box.Width, HeightPoints = box.Height, PageCount = input.PageCount,
                    Bitmap = input.Pixels(ratio, false, token, previewDpi == 0) };
            }
        }

        internal sealed class Input : IDisposable
        {
            FileStream file;
            ScratchFolder work;
            readonly long start, length;
            readonly double[] bounds;
            readonly PreparedPage prepared;
            string digest;
            public readonly Rect Box;
            public readonly bool IsPdf;
            public readonly int PageCount = 1;

            public Input(string path, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                try
                {
                    if (!ImageConversion.IsEps(path))
                    {
                        IsPdf = true;
                        string ext = Path.GetExtension(path).ToLowerInvariant();
                        length = file.Length;
                        digest = ext + Fingerprint(token);
                        prepared = PreparedPage.Find(digest);
                        if (prepared != null)
                        {
                            Box = prepared.Box;
                            PageCount = prepared.Count;
                            file.Dispose(); file = null;
                            return;
                        }
                        work = new ScratchFolder();
                        file.Position = 0;
                        using (var target = File.Create(Path.Combine(work.Path, "source" + ext)))
                            file.CopyTo(target);
                        file.Dispose(); file = null;
                        FigureFiles.Tool(work.Path, "prepare " + ext.Substring(1), token);
                        string[] fields = File.ReadAllText(Path.Combine(work.Path, "size.txt")).Split(' ');
                        Box = new Rect(0, 0, double.Parse(fields[0], Inv), double.Parse(fields[1], Inv));
                        PageCount = int.Parse(fields[2], Inv);
                        PreparedPage.Remember(digest, work.Path, Box, PageCount);
                        return;
                    }
                    GetPostScriptRange(file, out start, out length);
                    bounds = GetBox(file, start, length);
                    Box = new Rect(bounds[0], bounds[1], bounds[2] - bounds[0], bounds[3] - bounds[1]);
                }
                catch { Dispose(); throw; }
            }

            public string Fingerprint(CancellationToken token)
            {
                if (digest != null) return digest;
                file.Position = start;
                using (var hash = new SHA256Cng())
                {
                    var buffer = new byte[65536];
                    long left = length;
                    while (left > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        int n = file.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                        if (n == 0) throw new EndOfStreamException("EPS 图像数据不完整。");
                        hash.TransformBlock(buffer, 0, n, buffer, 0);
                        left -= n;
                    }
                    hash.TransformFinalBlock(buffer, 0, 0);
                    digest = Convert.ToBase64String(hash.Hash);
                    return digest;
                }
            }

            public string StagedPath(CancellationToken token)
            {
                if (work != null) return work.Path;
                // Keep the same read handle for hashing and staging, including across file replacement.
                Fingerprint(token);
                work = new ScratchFolder();
                if (prepared != null) prepared.Stage(work.Path);
                else Stage(work.Path, null, token);
                return work.Path;
            }

            public BitmapSource Pixels(double ratio, bool transparent, CancellationToken token, bool autoPreview = false)
            {
                token.ThrowIfCancellationRequested();
                int width = Math.Max(1, (int)Math.Round(Box.Width * ratio));
                int height = Math.Max(1, (int)Math.Round(Box.Height * ratio));
                string dpi = (ratio * 72).ToString("0.########", Inv);
                string key = string.Format(Inv, "{0}|{1}x{2}|{3}|{4}", Fingerprint(token), width, height, dpi, transparent);
                string autoSource = autoPreview && !transparent ? digest : null;
                var bitmap = PreviewCache.Find(key, autoSource, ratio);
                if (bitmap != null) { token.ThrowIfCancellationRequested(); return bitmap; }
                bitmap = RenderStaged(StagedPath(token), width, height, dpi, transparent, IsPdf, token);
                token.ThrowIfCancellationRequested();
                PreviewCache.Add(key, autoSource, ratio, bitmap);
                return bitmap;
            }

            public Rect Stage(string folder, Rect? selection, CancellationToken token)
            {
                var b = bounds;
                if (selection.HasValue)
                {
                    Rect r = selection.Value;
                    if (r.IsEmpty || !(r.Width > 0 && r.Height > 0 && r.Left >= 0 && r.Top >= 0 &&
                        r.Right <= 1.000000000001 && r.Bottom <= 1.000000000001))
                        throw new ArgumentException("请在图内框选有效的区域。");
                    // WPF measures from the top left; EPS bounds use the bottom left in points.
                    double w = b[2] - b[0], h = b[3] - b[1];
                    b = new[] { b[0] + w * r.Left, b[3] - h * r.Bottom, b[0] + w * r.Right, b[3] - h * r.Top };
                }
                StageInput(file, start, length, b, folder, token);
                file.Dispose(); file = null;
                return new Rect(b[0], b[1], b[2] - b[0], b[3] - b[1]);
            }

            public void Dispose()
            {
                if (file != null) file.Dispose();
                if (work != null) work.Dispose();
            }
        }

        static ExportLayout Plan(Rect original, ExportOptions options, string work, bool pdf, CancellationToken token)
        {
            Rect ink = Rect.Empty;
            if (options.Trim)
            {
                double measureDpi = Math.Min(1440, 24000000 / Math.Max(original.Width, original.Height));
                string log = RunTool("gswin64c.exe", work, Common + (pdf ? "-dUseCropBox " : "-dEPSCrop ") +
                    "-sDEVICE=bbox -r" + measureDpi.ToString("0.########", Inv) + (pdf ? " -f page.pdf" : " -f input.eps"), token);
                var match = Regex.Match(log, @"%%HiResBoundingBox:\s*([^\r\n]+)");
                if (!match.Success) throw new InvalidDataException("无法测量此图的裁切范围。");
                var values = Array.ConvertAll(match.Groups[1].Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries), s => double.Parse(s, Inv));
                if (values.Length == 4 && values[2] > values[0] && values[3] > values[1])
                {
                    ink = new Rect(original.X + values[0], original.Y + values[1], values[2] - values[0], values[3] - values[1]);
                    ink.Intersect(original);
                }
            }
            return ExportLayout.ForPage(original, ink, options);
        }

        public static ExportLayout Inspect(string path, ExportOptions options, CancellationToken token)
        {
            using (var input = new Input(path, token))
            {
                var plan = options.Trim ? Plan(input.Box, options, input.StagedPath(token), input.IsPdf, token)
                    : ExportLayout.ForPage(input.Box, Rect.Empty, options);
                double ratio = Math.Min(400 / input.Box.Width, 300 / input.Box.Height);
                plan.Thumbnail = input.Pixels(ratio, options.Transparent, token);
                return plan;
            }
        }

        public static void Export(string path, string output, ExportOptions options, CancellationToken token)
        {
            Export(path, output, options, null, token);
        }

        internal static void Export(string path, string output, ExportOptions options, Rect? selection, CancellationToken token)
        {
            using (var input = new Input(path, token))
            using (var work = new ScratchFolder())
            {
                string result = RenderExport(input, work, options, selection, token);
                if (options.Codec == "gif" || options.Codec == "webp" || options.Codec == "emf" || options.Codec == "wmf")
                {
                    using (var raster = new RasterPage(result, token))
                        raster.SaveRegion(output, options, null, token);
                    return;
                }
                File.Copy(result, output, true);
            }
        }

        internal static string RenderExport(Input input, ScratchFolder work, ExportOptions options, Rect? selection, CancellationToken token)
        {
            string device;
            switch (options.Codec)
            {
                case "png": device = options.Transparent ? "pngalpha" : "png16m"; break;
                case "gif": case "webp": case "emf": case "wmf": device = "png16m"; break;
                case "svg": case "pdf": device = "pdfwrite -dAutoRotatePages=/None"; break;
                case "eps": device = "eps2write -dAutoRotatePages=/None"; break;
                case "jpg": device = "jpeg -dJPEGQ=95"; break;
                case "tif": device = "tiff24nc -sCompression=lzw"; break;
                case "bmp": device = "bmp16m"; break;
                default: throw new ArgumentException("不支持此输出格式。");
            }
            var original = input.IsPdf ? input.Box : input.Stage(work.Path, selection, token);
            string folder = input.IsPdf ? input.StagedPath(token) : work.Path;
            if (input.IsPdf && selection.HasValue)
            {
                Rect r = selection.Value;
                original = new Rect(r.Left * original.Width, (1 - r.Bottom) * original.Height,
                    r.Width * original.Width, r.Height * original.Height);
            }
            var layout = Plan(original, options, folder, input.IsPdf, token);
            bool adjusted = options.Trim || options.WidthMm > 0;
            string file = "input.eps";
            string args = Common + "-sDEVICE=" + device + " -sOutputFile=result ";
            if (input.IsPdf)
            {
                bool place = adjusted || selection.HasValue;
                if (place) FigureFiles.PlacePdf(folder, input.Box, layout, token);
                string page = Path.Combine(folder, place ? "output.pdf" : "page.pdf");
                if (options.Extension == "pdf") return page;
                if (options.Extension == "svg") return SvgFromPdf(work.Path, page, token);
                file = "input.pdf";
                File.Copy(page, Path.Combine(work.Path, file));
                args += "-dUseCropBox ";
            }
            else if (adjusted || options.Codec == "eps")
            {
                file = "layout.ps";
                string wrapper = string.Format(Inv, "%!PS\n<< /PageSize [{0:0.########} {1:0.########}] >> setpagedevice\n" +
                    "gsave {2:0.############} dup scale {3:0.########} {4:0.########} translate\n" +
                    "{5:0.########} {6:0.########} {7:0.########} {8:0.########} rectclip\n" +
                    "/EpsReaderSavedVM save def /showpage {{}} def /setpagedevice {{pop}} def (input.eps) run\nEpsReaderSavedVM restore grestore showpage\n",
                    layout.WidthPt, layout.HeightPt, layout.Scale, -layout.Frame.X, -layout.Frame.Y,
                    original.X, original.Y, original.Width, original.Height);
                File.WriteAllText(Path.Combine(work.Path, file), wrapper, Encoding.ASCII);
                args += "--permit-file-read=input.eps ";
            }
            else args += "-dEPSCrop ";
            if (!options.DocumentOutput)
            {
                ExportLayout.CheckRaster(layout.PixelsX, layout.PixelsY);
                args += string.Format(Inv, "-dFIXEDMEDIA -dTextAlphaBits=4 -dGraphicsAlphaBits=4 -g{0}x{1} -r{2} ", layout.PixelsX, layout.PixelsY, options.Dpi);
            }
            RunTool("gswin64c.exe", work.Path, args + "-f " + file, token);
            token.ThrowIfCancellationRequested();
            string result = Path.Combine(work.Path, "result");
            if (options.Codec == "eps") return FrameEps(result, layout, token);
            return options.Extension == "svg" ? SvgFromPdf(work.Path, result, token) : result;
        }

        // eps2write reports the ink bounds, which can discard margins or include
        // objects outside a crop. Keep the chosen page bounds and the binary body.
        static string FrameEps(string source, ExportLayout layout, CancellationToken token)
        {
            string target = source + ".eps";
            using (var input = File.OpenRead(source))
            using (var output = File.Create(target))
            {
                string head = ReadPart(input, 0, (int)Math.Min(input.Length, 8192));
                var bounds = Regex.Match(head, @"(?m)^%%BoundingBox:[^\n]*\n%%HiResBoundingBox:[^\n]*\n");
                if (!bounds.Success) throw new InvalidDataException("无法确认生成的 EPS 画布边界。");
                byte[] header = Encoding.ASCII.GetBytes(head.Substring(0, bounds.Index) + string.Format(Inv,
                    "%%BoundingBox: 0 0 {0:0} {1:0}\n%%HiResBoundingBox: 0 0 {2:0.########} {3:0.########}\n",
                    Math.Ceiling(layout.WidthPt), Math.Ceiling(layout.HeightPt), layout.WidthPt, layout.HeightPt));
                output.Write(header, 0, header.Length);
                input.Position = bounds.Index + bounds.Length;
                var block = new byte[81920];
                int count;
                while ((count = input.Read(block, 0, block.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(block, 0, count);
                }
            }
            return target;
        }

        static string SvgFromPdf(string folder, string page, CancellationToken token)
        {
            File.Copy(page, Path.Combine(folder, "export.pdf"));
            FigureFiles.Tool(folder, "svg", token);
            return Path.Combine(folder, "output.svg");
        }

        static BitmapSource RenderStaged(string work, int width, int height, string dpi, bool transparent, bool pdf, CancellationToken token)
        {
            string device = transparent ? "pngalpha" : "bmp16m";
            RunTool("gswin64c.exe", work, Common + (pdf ? "-dUseCropBox " : "-dEPSCrop ") + string.Format(Inv,
                "-dFIXEDMEDIA -sDEVICE={0} -dTextAlphaBits=4 -dGraphicsAlphaBits=4 -g{1}x{2} -r{3} -sOutputFile=result -f {4}",
                device, width, height, dpi, pdf ? "page.pdf" : "input.eps"), token);
            token.ThrowIfCancellationRequested();
            var bitmap = new BitmapImage();
            using (var stream = File.OpenRead(Path.Combine(work, "result")))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
            }
            return bitmap;
        }
    }

    internal sealed class ScratchFolder : IDisposable
    {
        public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EpsReader-" + Guid.NewGuid().ToString("N"));
        public ScratchFolder() { Directory.CreateDirectory(Path); }
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
