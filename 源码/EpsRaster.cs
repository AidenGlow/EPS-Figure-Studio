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
        public bool AutoRecovered;
        public bool ProtectedOrigin;
        public string DocumentKey;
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
        static readonly Regex HeaderEnd = new Regex(
            @"[\r\n](?:%%(?:EndComments|BeginPreview|BeginProlog|BeginSetup|BeginDocument|Page:)|[ \t]*[^%\s])",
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
            int read = file.Read(head, 0, head.Length);
            if (read >= 4 && BitConverter.ToUInt32(head, 0) == 0xC6D3D0C5u)
            {
                if (read < head.Length) throw new InvalidDataException("EPS 二进制文件头损坏，无法定位图像数据。");
                start = BitConverter.ToUInt32(head, 4);
                length = BitConverter.ToUInt32(head, 8);
                if (start < 12 || length <= 0 || start + length > file.Length)
                    throw new InvalidDataException("EPS 二进制文件头损坏，无法定位图像数据。");
            }
            // Skip only a bounded, known transport prefix, never scan arbitrary binary data for %!PS.
            file.Position = start;
            var prefix = new byte[64];
            int count = file.Read(prefix, 0, (int)Math.Min(length, prefix.Length));
            int skip = count >= 3 && prefix[0] == 239 && prefix[1] == 187 && prefix[2] == 191 ? 3 : 0;
            while (skip < count && "\x04\t\n\f\r ".IndexOf((char)prefix[skip]) >= 0) skip++;
            start += skip;
            length -= skip;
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
            // Most EPS files declare their bounds within a few hundred bytes. Do not
            // decode 128 KiB of embedded graphics on every thumbnail or zoom.
            string header = ReadPart(file, start, Math.Min(4096, count));
            if (!header.StartsWith("%!PS", StringComparison.Ordinal))
                throw new InvalidDataException("文件头与 EPS 格式不符，请检查文件是否完整。");
            // Stop before executable code or an embedded document can introduce another drawing's box.
            var endHeader = HeaderEnd.Match(header);
            if (!endHeader.Success && header.Length < count)
            {
                header = ReadPart(file, start, count);
                endHeader = HeaderEnd.Match(header);
            }
            if (endHeader.Success) header = header.Substring(0, endHeader.Index);
            double[] normal = null, precise = null;
            ReadBoxes(header, ref normal, ref precise);
            bool deferred = header.IndexOf("(atend)", StringComparison.OrdinalIgnoreCase) >= 0;
            if (deferred || (normal == null && precise == null))
            {
                string tail = ReadPart(file, start + length - count, count);
                // Some producers omit %%Trailer. Never substitute a child document's trailer.
                int marker = Math.Max(tail.LastIndexOf("%%Trailer", StringComparison.Ordinal),
                                      tail.LastIndexOf("%%EndDocument", StringComparison.Ordinal));
                if (marker >= tail.LastIndexOf("%%BeginDocument", StringComparison.Ordinal))
                    ReadBoxes(tail.Substring(Math.Max(0, marker)), ref normal, ref precise);
            }
            return precise ?? normal;
        }

        static void ReadBoxes(string part, ref double[] normal, ref double[] precise)
        {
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

        static void StageInput(FileStream file, long start, long length, double[] box, string work, CancellationToken token, bool recover, string prolog)
        {
            using (var output = File.Create(Path.Combine(work, "input.eps")))
            {
                // An explicit DSC header also handles BoundingBox: (atend) without changing the source file.
                var outer = new[] {Math.Floor(box[0]), Math.Floor(box[1]), Math.Ceiling(box[2]), Math.Ceiling(box[3])};
                string coords = string.Join(" ", Array.ConvertAll(outer, n => n.ToString("0", Inv)));
                string precise = string.Join(" ", Array.ConvertAll(box, n => n.ToString("0.########", Inv)));
                // Some print drivers reset the coordinate system inside an EPS.
                // Preserve the enclosing page's offset and scale in Recovery only.
                string reset = recover ? "/initmatrix [matrix currentmatrix /setmatrix load] cvx def\n" +
                    "/initgraphics [/initgraphics load matrix currentmatrix /setmatrix load] cvx def\n" : "";
                byte[] header = Encoding.ASCII.GetBytes("%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: " + coords + "\n%%HiResBoundingBox: " + precise + "\n%%EndComments\n" + reset + prolog);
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

        static readonly Regex Replacement = new Regex(@"(?m)^Substituting font ([\w.+-]{1,100}) for ([\w.+-]{1,100})\.\r?$");
        static async Task<string> ReadDiagnostic(StreamReader reader, Action<string> replacement)
        {
            var text = new StringBuilder();
            var buf = new char[1024];
            string tail = "";
            int n;
            while ((n = await reader.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
            {
                if (text.Length < 2048) text.Append(buf, 0, Math.Min(n, 2048 - text.Length));
                if (replacement == null) continue;
                string lines = tail + new string(buf, 0, n);
                int end = lines.LastIndexOf('\n') + 1;
                if (end > 0)
                    foreach (Match hit in Replacement.Matches(lines.Substring(0, end)))
                        replacement(hit.Groups[2].Value + " → " + hit.Groups[1].Value);
                tail = lines.Substring(Math.Max(end, lines.Length - 256));
            }
            return text.ToString().Trim();
        }

        static readonly SemaphoreSlim LargeJob = new SemaphoreSlim(1, 1);
        internal static string RunTool(string exe, string work, string arguments, CancellationToken token, Action<string> replacement = null)
        {
            var input = new FileInfo(Path.Combine(work, "input.eps"));
            bool large = exe == "gswin64c.exe" && input.Exists && input.Length >= 24L * 1024 * 1024;
            if (large) LargeJob.Wait(token);
            try
            {
                if (exe == "gswin64c.exe" && Directory.Exists(Path.Combine(work, "fonts")))
                    arguments = "-sFONTPATH=fonts " + arguments;
                return Execute(exe, work, arguments, token, replacement);
            }
            finally { if (large) LargeJob.Release(); }
        }

        static string Execute(string exe, string work, string arguments, CancellationToken token, Action<string> replacement)
        {
            var info = new ProcessStartInfo(Bundle.FilePath(exe)) {
                Arguments = arguments,
                WorkingDirectory = work, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
            };
            foreach (var key in new[] {"GS_OPTIONS","GS_LIB","GS_DEVICE","GS_FONTPATH"}) info.EnvironmentVariables.Remove(key);
            token.ThrowIfCancellationRequested();
            using (var proc = Process.Start(info))
            using (token.Register(delegate { try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) { } }))
            {
                proc.StandardInput.Close();
                var stdout = ReadDiagnostic(proc.StandardOutput, replacement);
                var stderr = ReadDiagnostic(proc.StandardError, replacement);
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
            return RenderCore(path,zoom,areaW,areaH,deviceScale,previewDpi,token,MaxPixels);
        }

        public static Drawing Overview(string path, double? zoom, double areaW, double areaH, double deviceScale, int previewDpi, CancellationToken token)
        {
            if (!FigureFiles.Document(path)) return Render(path,zoom,areaW,areaH,deviceScale,previewDpi,token);
            return RenderCore(path,zoom,areaW,areaH,deviceScale,previewDpi,token,PreviewCache.LowMemory ? 700000 : 1300000);
        }

        static Drawing RenderCore(string path, double? zoom, double areaW, double areaH, double deviceScale, int previewDpi, CancellationToken token, double budget)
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
                var result = Preview(input,zoom,areaW,areaH,deviceScale,previewDpi,token,budget);
                if (input.CanProbe && White(result.Bitmap,token))
                {
                    // Re-open only for a blank preview. Never replace a valid
                    // blank page or trim a drawing that intersects its canvas.
                    try
                    {
                        using (var retry = new Input(path,token,true))
                            if (retry.AutoRecovered && retry.Fingerprint(token) == input.Fingerprint(token))
                                return Preview(retry,zoom,areaW,areaH,deviceScale,previewDpi,token,budget);
                    }
                    catch (IOException) { }
                    catch (InvalidDataException) { }
                    catch (TimeoutException) { }
                }
                return result;
            }
        }

        static Drawing Preview(Input input, double? zoom, double areaW, double areaH, double deviceScale, int previewDpi, CancellationToken token, double budget)
        {
            var box = input.Box;
            double scale = zoom ?? Fit(box.Width, box.Height, areaW, areaH);
            double desired = previewDpi > 0 ? previewDpi / 72.0 : scale * deviceScale * 96 / 72;
            double ratio = Math.Min(desired, Math.Min(MaxEdge / Math.Max(box.Width, box.Height), Math.Sqrt(budget / (box.Width * box.Height))));
            if (budget < MaxPixels) ratio = Math.Min(ratio,1200.0/72);
            return new Drawing { WidthPoints = box.Width, HeightPoints = box.Height, PageCount = input.PageCount,
                DocumentKey = input.Fingerprint(token),
                AutoRecovered = input.AutoRecovered, ProtectedOrigin = input.ProtectedOrigin,
                Bitmap = input.Pixels(ratio, false, token, previewDpi == 0) };
        }

        static bool White(BitmapSource bitmap, CancellationToken token)
        {
            int step = bitmap.Format == System.Windows.Media.PixelFormats.Bgr32 ? 4 : 3;
            if (step==3 && bitmap.Format != System.Windows.Media.PixelFormats.Bgr24) return false;
            int stride = bitmap.PixelWidth*step, rows = Math.Max(1,32768/stride);
            var data = new byte[stride*rows];
            for (int y=0; y<bitmap.PixelHeight; y+=rows)
            {
                token.ThrowIfCancellationRequested();
                int n = Math.Min(rows,bitmap.PixelHeight-y);
                bitmap.CopyPixels(new Int32Rect(0,y,bitmap.PixelWidth,n),data,stride,0);
                for (int i=0;i<n*stride;i+=step)
                    if (data[i]!=255 || data[i+1]!=255 || data[i+2]!=255) return false;
            }
            return true;
        }

        internal sealed class Input : IDisposable
        {
            FileStream file;
            ScratchFolder work;
            readonly long start, length;
            readonly double[] bounds;
            readonly PreparedPage prepared;
            readonly EpsFonts fonts = EpsFonts.Current;
            public readonly bool AutoRecovered;
            public readonly bool ProtectedOrigin;
            readonly string[] aliases;
            readonly string prolog;
            public bool Outline { get { return !IsPdf && fonts.Mode == 1; } }
            bool normalized;
            string digest;
            public readonly Rect Box;
            public readonly bool IsPdf;
            public readonly int PageCount = 1;

            public bool CanProbe { get { return !IsPdf && !AutoRecovered && fonts.Mode != 2; } }
            public Input(string path, CancellationToken token) : this(path,token,false) { }
            internal Input(string path, CancellationToken token, bool probeBlank)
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
                    aliases = fonts.Alternatives(path);
                    prolog = EpsFonts.Prolog(aliases);
                    bounds = fonts.Mode == 2 ? null : GetBox(file, start, length);
                    AutoRecovered = bounds == null && fonts.Mode != 2;
                    if (bounds == null) bounds = RecoverBounds(token);
                    else
                    {
                        double[] ink = null;
                        bool known;
                        lock (fonts.Bounds) known = fonts.Bounds.Count > 0;
                        if (probeBlank) ink = RecoverBounds(token);
                        else if (known)
                        {
                            var id = Fingerprint(token);
                            lock (fonts.Bounds) fonts.Bounds.TryGetValue(id,out ink);
                        }
                        if (ink != null && (ink[2]<bounds[0] || ink[3]<bounds[1] || ink[0]>bounds[2] || ink[1]>bounds[3]))
                        {
                            bounds = ink; AutoRecovered = true;
                        }
                        else if (bounds[0] != 0 || bounds[1] != 0)
                            ProtectedOrigin = Regex.IsMatch(ReadPart(file,start,(int)Math.Min(length,4096)),
                                @"\A(?:%[^\r\n]*[\r\n]+[ \t]*)+(?:initgraphics|initmatrix)(?=\s)");
                    }
                    Box = new Rect(bounds[0], bounds[1], bounds[2] - bounds[0], bounds[3] - bounds[1]);
                }
                catch { Dispose(); throw; }
            }

            double[] RecoverBounds(CancellationToken token)
            {
                if (!ReadPart(file, start, 4).StartsWith("%!PS", StringComparison.Ordinal))
                    throw new InvalidDataException("文件头与 EPS 格式不符。");
                string key = Fingerprint(token);
                double[] cached;
                lock (fonts.Bounds) if (fonts.Bounds.TryGetValue(key, out cached)) return cached;
                using (var probe = new ScratchFolder())
                {
                    StageInput(file, start, length, new double[] {0,0,16384,16384}, probe.Path, token, true, prolog);
                    fonts.Stage(probe.Path);
                    string log = RunTool("gswin64c.exe", probe.Path, Common +
                        "-dFIXEDMEDIA -sDEVICE=bbox -r144 -dDEVICEWIDTHPOINTS=16384 -dDEVICEHEIGHTPOINTS=16384 " +
                        "-c \"8192 8192 translate\" -f input.eps -c showpage", token);
                    double[] normal = null, precise = null;
                    ReadBoxes(log, ref normal, ref precise);
                    var box = precise ?? normal;
                    if (box == null || box[0] <= 0 || box[1] <= 0 || box[2] >= 16384 || box[3] >= 16384)
                        throw new InvalidDataException(Language.T("无法安全重算 EPS 边界，内容为空或超出探测范围。请切回标准模式。",
                            "EPS bounds are empty or outside the recovery area. Switch to Standard mode."));
                    // Keep a one-point guard for antialiased strokes.
                    var measured = new[] { box[0]-8193, box[1]-8193, box[2]-8191, box[3]-8191 };
                    lock (fonts.Bounds)
                    {
                        if (fonts.Bounds.Count >= 64) fonts.Bounds.Clear();
                        fonts.Bounds[key] = measured;
                    }
                    return measured;
                }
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
                    if (!IsPdf && (fonts.Count != 0 || fonts.Mode == 2 || aliases.Length != 0)) digest += "|" + fonts.Key + "|" + prolog;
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
                int width = ExportLayout.Pixels(Box.Width * ratio);
                int height = ExportLayout.Pixels(Box.Height * ratio);
                string dpi = (ratio * 72).ToString("0.########", Inv);
                string key = string.Format(Inv, "{0}|{1}x{2}|{3}|{4}", Fingerprint(token), width, height, dpi, transparent);
                if (AutoRecovered) key += "|recovered";
                string autoSource = autoPreview && !transparent ? digest + (AutoRecovered ? "|recovered" : "") : null;
                var bitmap = PreviewCache.Find(key, autoSource, ratio);
                if (bitmap != null) { token.ThrowIfCancellationRequested(); return bitmap; }
                PreviewCache.Reserve(4L * width * height);
                string folder = DetailPage(Fingerprint(token),token);
                bitmap = ReadBitmap(RenderPage(folder,width,height,Math.Max(1,(int)Math.Round(ratio*72)),transparent,false,token));
                token.ThrowIfCancellationRequested();
                PreviewCache.Add(key, autoSource, ratio, bitmap);
                return bitmap;
            }

            // Prepare one reusable page for the current viewport session. Keep
            // vector text and crop semantics independent of export settings.
            public string DetailPage(string expectedKey, CancellationToken token)
            {
                if (expectedKey != Fingerprint(token)) throw new InvalidDataException("The preview source changed.");
                string path = StagedPath(token);
                if (!IsPdf && !normalized)
                {
                    Normalize(path,null,token);
                    normalized = true;
                }
                return path;
            }

            public BitmapSource DirectReference(double scale, CancellationToken token)
            {
                return RenderStaged(StagedPath(token), ExportLayout.Pixels(Box.Width*scale),
                    ExportLayout.Pixels(Box.Height*scale),(scale*72).ToString(Inv),false,IsPdf,token);
            }

            // Direct Ghostscript reference used by the tile regression tests.
            // Pixel coordinates refer to the rounded full raster, starting at top left.
            public BitmapSource Tile(int dpi, int x, int y, int width, int height, CancellationToken token)
            {
                if (IsPdf || dpi < 1 || dpi > 1200 || width < 1 || height < 1 ||
                    width > 1024 || height > 1024 || x < 0 || y < 0)
                    throw new ArgumentOutOfRangeException("tile");
                double scale = dpi / 72.0;
                int w = ExportLayout.Pixels(Box.Width * scale), h = ExportLayout.Pixels(Box.Height * scale);
                if (x > w-width || y > h-height) throw new ArgumentOutOfRangeException("tile");
                const int guard = 4;
                int left = Math.Max(0,x-guard), top = Math.Max(0,y-guard);
                int right = Math.Min(w,x+width+guard), bottom = Math.Min(h,y+height+guard);
                string shift = string.Format(Inv, "-c \"{0:0.############} {1:0.############} translate\" ",
                    -Box.X-left/scale, -Box.Y-(h-bottom)/scale);
                var block = RenderStaged(StagedPath(token),right-left,bottom-top,dpi.ToString(Inv),false,false,token,shift);
                var crop = new CroppedBitmap(block, new Int32Rect(x-left,y-top,width,height));
                crop.Freeze();
                return crop;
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
                StageInput(file, start, length, b, folder, token, fonts.Mode == 2 || AutoRecovered || ProtectedOrigin, prolog);
                fonts.Stage(folder);
                file.Dispose(); file = null;
                return new Rect(b[0], b[1], b[2] - b[0], b[3] - b[1]);
            }

            public void Dispose()
            {
                if (file != null) file.Dispose();
                if (work != null) work.Dispose();
            }

            public void ReportAlternatives(Action<string> report)
            {
                if (report != null && aliases != null)
                    foreach (string name in aliases) report(name + " → " + EpsFonts.Alternative(name));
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

        // A single EPS conversion policy for overview, tile server, inspection and export.
        static void Normalize(string folder, Action<string> report, CancellationToken token)
        {
            string args = Common + "-dEPSCrop -sDEVICE=pdfwrite -dAutoRotatePages=/None " +
                "-dEmbedAllFonts=true -dSubsetFonts=true -sOutputFile=page.pdf -c \"<< /NeverEmbed [] >> setdistillerparams\" -f input.eps";
            RunTool("gswin64c.exe",folder,report == null ? args : args.Replace("-q ",""),token,report);
        }

        static string RenderPage(string folder,int w,int h,int dpi,bool alpha,bool placed,CancellationToken token)
        {
            ExportLayout.CheckRaster(w,h);
            FigureFiles.Tool(folder,string.Format(Inv,"raster {0} {1} {2} {3} {4}",w,h,dpi,alpha?1:0,placed?1:0),token);
            return Path.Combine(folder,"render.png");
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
            // Outlining and EPS round trips retain the native PostScript writer.
            bool viaPage = input.IsPdf || (options.Codec != "eps" &&
                !(input.Outline && options.DocumentOutput && options.FontReplacement == null));
            if (viaPage && !input.IsPdf)
            {
                input.Stage(work.Path,null,token);
                input.ReportAlternatives(options.FontReplacement);
                Normalize(work.Path,options.FontReplacement,token);
            }
            var original = viaPage ? input.Box : input.Stage(work.Path, selection, token);
            string folder = input.IsPdf ? input.StagedPath(token) : work.Path;
            if (viaPage && selection.HasValue)
            {
                Rect r = selection.Value;
                original = new Rect(r.Left * original.Width, (1 - r.Bottom) * original.Height,
                    r.Width * original.Width, r.Height * original.Height);
            }
            var layout = Plan(original, options, folder, viaPage, token);
            bool adjusted = options.Trim || options.WidthMm > 0;
            string file = "input.eps";
            string args = Common + "-sDEVICE=" + device + " -sOutputFile=result ";
            if (viaPage)
            {
                bool place = adjusted || selection.HasValue;
                if (place) FigureFiles.PlacePdf(folder, input.Box, layout, token);
                string page = Path.Combine(folder, place ? "output.pdf" : "page.pdf");
                if (options.Extension == "pdf") return page;
                if (options.Extension == "svg") return SvgFromPdf(work.Path, page, token);
                // Keep very large exports on the banded Ghostscript device to bound memory.
                if (device.StartsWith("png",StringComparison.Ordinal) && (long)layout.PixelsX*layout.PixelsY <= 16000000)
                    return RenderPage(folder,layout.PixelsX,layout.PixelsY,options.Dpi,options.Transparent,place,token);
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
                if ((long)layout.PixelsX*layout.PixelsY >= 16000000 && (options.Codec=="tif" || options.Codec=="png"))
                    args += "-dMaxBitmap=8388608 -dBufferSpace=8388608 -dNumRenderingThreads=1 ";
                args += string.Format(Inv, "-dFIXEDMEDIA -dTextAlphaBits=4 -dGraphicsAlphaBits=4 -g{0}x{1} -r{2} ", layout.PixelsX, layout.PixelsY, options.Dpi);
            }
            if (input.Outline && options.DocumentOutput && options.FontReplacement == null)
                args += "-dNoOutputFonts ";
            if (options.DocumentOutput && !input.IsPdf)
                args += "-dEmbedAllFonts=true -dSubsetFonts=true -c \"<< /NeverEmbed [] >> setdistillerparams\" ";
            if (options.FontReplacement != null) args = args.Replace("-q ", "");
            input.ReportAlternatives(options.FontReplacement);
            RunTool("gswin64c.exe", work.Path, args + "-f " + file, token, options.FontReplacement);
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

        static BitmapSource RenderStaged(string work, int width, int height, string dpi, bool transparent, bool pdf, CancellationToken token, string shift = null)
        {
            string device = transparent ? "pngalpha" : "bmp16m";
            RunTool("gswin64c.exe", work, Common + (shift != null ? "" : pdf ? "-dUseCropBox " : "-dEPSCrop ") + string.Format(Inv,
                "-dFIXEDMEDIA -sDEVICE={0} -dTextAlphaBits=4 -dGraphicsAlphaBits=4 -g{1}x{2} -r{3} -sOutputFile=result {4}-f {5}",
                device, width, height, dpi, shift, pdf ? "page.pdf" : "input.eps"), token);
            token.ThrowIfCancellationRequested();
            return ReadBitmap(Path.Combine(work,"result"));
        }

        static BitmapSource ReadBitmap(string path)
        {
            var bitmap = new BitmapImage();
            using (var stream = File.OpenRead(path))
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
