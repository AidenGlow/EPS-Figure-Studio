using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gdi = System.Drawing;

namespace EpsReader
{
    internal sealed class RasterPage : IDisposable
    {
        FileStream source;
        ScratchFolder work;
        public readonly BitmapSource Bitmap;
        public readonly int FrameCount = 1;
        public readonly bool Metafile;
        readonly double originalDpiX, originalDpiY;
        readonly BitmapFrame firstFrame;
        public readonly PixelFormat SourceFormat;
        readonly bool mappedSamples;
        readonly int sourceOrientation;

        // Use numeric intensities for scientific grayscale, not the WIC scRGB transfer curve.
        // Float data outside [0,1] is windowed over its finite range for viewing only.
        static BitmapSource MapSamples(BitmapFrame frame, bool gray, CancellationToken token)
        {
            int w = frame.PixelWidth, h = frame.PixelHeight;
            ExportLayout.CheckRaster(w,h);
            int rows = Math.Min(32,h);
            var raw = new byte[w*rows*4];
            var floats = gray ? new float[w*rows] : null;
            int stride = gray ? w : 3*w;
            var output = new byte[stride*rows];
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            if (gray)
            {
                for (int y=0;y<h;y+=rows)
                {
                    token.ThrowIfCancellationRequested();
                    int n = Math.Min(rows,h-y);
                    frame.CopyPixels(new Int32Rect(0,y,w,n),floats,w*4,0);
                    for (int i=0;i<w*n;i++)
                    {
                        double v = floats[i];
                        if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                    }
                }
                if (lo >= hi || (lo >= 0 && hi <= 1)) { lo=0; hi=1; }
            }
            var image = new WriteableBitmap(w,h,frame.DpiX,frame.DpiY,gray ? PixelFormats.Gray8 : PixelFormats.Rgb24,null);
            for (int y=0;y<h;y+=rows)
            {
                token.ThrowIfCancellationRequested();
                int n = Math.Min(rows,h-y);
                var rect = new Int32Rect(0,y,w,n);
                if (gray)
                {
                    frame.CopyPixels(rect,floats,w*4,0);
                    for (int i=0;i<w*n;i++)
                    {
                        double v = floats[i];
                        output[i] = !(v > lo) ? (byte)0 : v >= hi ? (byte)255 : (byte)(.5+(v-lo)*255/(hi-lo));
                    }
                }
                else
                {
                    frame.CopyPixels(rect,raw,w*4,0);
                    for (int i=0;i<w*n;i++)
                    {
                        int k = 255-raw[4*i+3];
                        for (int c=0;c<3;c++) output[3*i+c] = (byte)(((255-raw[4*i+c])*k+127)/255);
                    }
                }
                image.WritePixels(rect,output,stride,0);
            }
            image.Freeze();
            return image;
        }
        readonly string metaPath;

        // ENHMETAHEADER.rclFrame is in hundredths of a millimetre. Bounds are device pixels.
        static void PhysicalFrame(string path, ref double width, ref double height)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (r.BaseStream.Length < 44 || r.ReadUInt32() != 1 || r.ReadUInt32() < 88) return;
                r.BaseStream.Position = 24;
                double left = r.ReadInt32(), top = r.ReadInt32();
                double w = r.ReadInt32() - left, h = r.ReadInt32() - top;
                if (r.ReadUInt32() != 0x464D4520 || w <= 0 || h <= 0) return;
                width = w / 2540;
                height = h / 2540;
            }
        }

        readonly byte[] compactEmf;

        BitmapSource Replay(Gdi.Imaging.Metafile image, int w, int h, double dx, double dy, Rect region, CancellationToken token)
        {
            if (w < 1 || h < 1 || region.Width <= 0 || region.Height <= 0)
                throw new InvalidDataException("请扩大选区或减少留白。");
            ExportLayout.CheckRaster(w,h);
            token.ThrowIfCancellationRequested();
            if (compactEmf!=null)
            {
                using (var data=new MemoryStream(compactEmf,false))
                using (var optimized=new Gdi.Imaging.Metafile(data))
                    return ReplayCore(optimized,w,h,dx,dy,region,token);
            }
            return ReplayCore(image,w,h,dx,dy,region,token);
        }

        static BitmapSource ReplayCore(Gdi.Imaging.Metafile image, int w, int h, double dx, double dy, Rect region, CancellationToken token)
        {
            using (var canvas = new Gdi.Bitmap(w, h))
            {
                using (var g = Gdi.Graphics.FromImage(canvas))
                {
                    g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias;
                    double sx = w / region.Width, sy = h / region.Height;
                    g.DrawImage(image, new Gdi.RectangleF((float)(-region.X*sx), (float)(-region.Y*sy), (float)sx, (float)sy));
                }
                token.ThrowIfCancellationRequested();
                var data = canvas.LockBits(new Gdi.Rectangle(0,0,w,h), Gdi.Imaging.ImageLockMode.ReadOnly, Gdi.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var result = BitmapSource.Create(w,h,dx,dy,PixelFormats.Bgra32,null,data.Scan0,data.Stride*h,data.Stride);
                    result.Freeze();
                    return result;
                }
                finally { canvas.UnlockBits(data); }
            }
        }

        public RasterPage(string path, CancellationToken token, bool keepProfile = false)
            : this(path,token,keepProfile,0,0,0) { }

        internal RasterPage(string path,CancellationToken token,bool keepProfile,double requestedDpi,double boxW,double boxH)
        {
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".wmf" || ext == ".emf")
                {
                    Metafile = true;
                    metaPath = path;
                    using (var drawing = new Gdi.Imaging.Metafile(path))
                    {
                        double width = drawing.Width / Math.Max(1.0, drawing.HorizontalResolution);
                        double height = drawing.Height / Math.Max(1.0, drawing.VerticalResolution);
                        if (ext == ".emf")
                        {
                            PhysicalFrame(path, ref width, ref height);
                            compactEmf = DenseMetafile.Compact(path,drawing,token);
                        }
                        if (width <= 0 || height <= 0) throw new InvalidDataException("无效的图元文件尺寸。");
                        double dpi = Math.Min(600, Math.Min(8192 / Math.Max(width, height), Math.Sqrt(16000000 / (width * height))));
                        // Only measure a full-size ink mask when a trim operation actually needs it.
                        if (requestedDpi > 0) dpi = Math.Min(dpi,requestedDpi);
                        else if (boxW > 0 && boxH > 0) dpi = Math.Min(dpi,Math.Min(boxW/width,boxH/height));
                        int w = ExportLayout.Pixels(width * dpi), h = ExportLayout.Pixels(height * dpi);
                        originalDpiX = w / width; originalDpiY = h / height;
                        // Supersample small previews so GDI text and cosmetic strokes survive downscaling.
                        int scale = (requestedDpi > 36 || boxW > 0) && (long)w*h <= 4000000 && Math.Max(w,h)<=4096 ? 2 : 1;
                        var rendered = Replay(drawing,w*scale,h*scale,originalDpiX*scale,originalDpiY*scale,new Rect(0,0,1,1),token);
                        Bitmap = scale == 1 ? rendered : Pixels(rendered,w,h,originalDpiX,originalDpiY,false,token);
                        SourceFormat = Bitmap.Format;
                    }
                    return;
                }
                if (string.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase))
                {
                    work = new ScratchFolder();
                    File.Copy(path, Path.Combine(work.Path, "input.webp"));
                    EpsRaster.RunTool("dwebp.exe", work.Path, "input.webp -o image.png", token);
                    path = Path.Combine(work.Path, "image.png");
                }
                token.ThrowIfCancellationRequested();
                source = File.OpenRead(path);
                var flags = BitmapCreateOptions.PreservePixelFormat;
                if (keepProfile) flags |= BitmapCreateOptions.IgnoreColorProfile;
                var frames = BitmapDecoder.Create(source, flags, BitmapCacheOption.OnDemand).Frames;
                FrameCount = frames.Count;
                var frame = firstFrame = frames[0];
                int orientation = ImageConversion.GetOrientation(frame);
                var transform = ImageConversion.OrientationTransform(orientation);
                SourceFormat = frame.Format;
                sourceOrientation = orientation;
                bool gray = frame.Format == PixelFormats.Gray32Float;
                mappedSamples = gray || (frame.Format == PixelFormats.Cmyk32 &&
                    (frame.ColorContexts == null || frame.ColorContexts.Count == 0));
                BitmapSource display = mappedSamples ? MapSamples(frame,gray,token) : (BitmapSource)frame;
                Bitmap = transform == null ? display : new TransformedBitmap(display, transform);
                originalDpiX = orientation < 5 ? frame.DpiX : frame.DpiY;
                originalDpiY = orientation < 5 ? frame.DpiY : frame.DpiX;
            }
            catch { Dispose(); throw; }
        }

        public static Int32Rect MeasureInk(BitmapSource bitmap, CancellationToken token, Action<long> darkPixels = null)
        {
            var image = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
            int w = image.PixelWidth, h = image.PixelHeight;
            int left = w, top = h, right = -1, bottom = -1;
            long dark = 0;
            int stride = checked(w * 4);
            var block = new byte[checked(stride * Math.Min(32, h))];
            for (int start = 0; start < h; start += 32)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(32, h - start);
                image.CopyPixels(new Int32Rect(0, start, w, count), block, stride, 0);
                for (int row = 0; row < count; row++)
                for (int x = 0; x < w; x++)
                {
                    int i = row * stride + x * 4;
                    // Distance from white after compositing on a white background.
                    if (block[i + 3] - Math.Min(block[i], Math.Min(block[i + 1], block[i + 2])) < 10) continue;
                    if (darkPixels != null && block[i+3] > 245 && block[i] < 24 && block[i+1] < 24 && block[i+2] < 24) dark++;
                    left = Math.Min(left, x); top = Math.Min(top, start + row);
                    right = Math.Max(right, x); bottom = start + row;
                }
            }
            if (darkPixels != null) darkPixels(dark);
            return right < 0 ? Int32Rect.Empty : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        }

        public ExportLayout Layout(ExportOptions options, CancellationToken token = default(CancellationToken))
        {
            double dx = options.Dpi > 0 ? options.Dpi : (originalDpiX > 0 ? originalDpiX : 96);
            double dy = options.Dpi > 0 ? options.Dpi : (originalDpiY > 0 ? originalDpiY : 96);
            if (Metafile) { dx = originalDpiX; dy = originalDpiY; }
            int w = Bitmap.PixelWidth, h = Bitmap.PixelHeight;
            double wp = w * 72.0 / dx, hp = h * 72.0 / dy;
            var crop = options.Trim ? MeasureInk(Bitmap, token) : Int32Rect.Empty;
            if (crop.IsEmpty) crop = new Int32Rect(0, 0, w, h);
            var ink = new Rect(crop.X * 72.0 / dx, (h - crop.Y - crop.Height) * 72.0 / dy,
                crop.Width * 72.0 / dx, crop.Height * 72.0 / dy);
            var plan = ExportLayout.ForPage(new Rect(0, 0, wp, hp), ink, options);
            plan.RasterInk = crop;
            if (options.DocumentOutput)
            {
                // Change the physical placement of an embedded image without resampling.
                plan.PixelsX = crop.Width;
                plan.PixelsY = crop.Height;
            }
            else if (!Metafile || options.Dpi <= 0)
            {
                plan.PixelsX = ExportLayout.Pixels(plan.WidthPt * dx / 72);
                plan.PixelsY = ExportLayout.Pixels(plan.HeightPt * dy / 72);
            }
            return plan;
        }

        public BitmapSource Pixels(int w, int h, double dx, double dy, bool white, CancellationToken token)
        {
            return Pixels(Bitmap, w, h, dx, dy, white, token);
        }

        internal static BitmapSource Pixels(BitmapSource scaled, int w, int h, double dx, double dy, bool white, CancellationToken token,
            int padX = 0, int padY = 0, bool transparentPad = false)
        {
            ExportLayout.CheckRaster(w, h);
            token.ThrowIfCancellationRequested();
            int innerW = w - 2 * padX, innerH = h - 2 * padY;
            if (innerW < 1 || innerH < 1) throw new InvalidDataException("留白过大，请减少四周留白或增加输出尺寸。");
            if (innerW != scaled.PixelWidth || innerH != scaled.PixelHeight)
                scaled = new TransformedBitmap(scaled, new ScaleTransform((double)innerW / scaled.PixelWidth, (double)innerH / scaled.PixelHeight));
            var converted = new FormatConvertedBitmap(scaled, white ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, 0);
            var data = new byte[checked(w * h * 4)];
            int stride = w * 4;
            if ((padX != 0 || padY != 0) && !transparentPad)
            {
                for (int i = 0; i < stride; i++) data[i] = 255;
                for (int y = 1; y < h; y++) Buffer.BlockCopy(data, 0, data, y * stride, stride);
            }
            for (int y = 0; y < innerH; y += 64)
            {
                token.ThrowIfCancellationRequested();
                int rows = Math.Min(64, innerH - y);
                int offset = (y + padY) * stride;
                converted.CopyPixels(new Int32Rect(0, y, innerW, rows), data, stride, offset + padX * 4);
                if (!white) continue;
                for (int i = offset; i < offset + rows * stride; i += 4)
                {
                    int fill = 255 - data[i + 3];
                    for (int c = 0; c < 3; c++) data[i + c] = (byte)Math.Min(255, data[i + c] + fill);
                    data[i + 3] = 255;
                }
            }
            var result = BitmapSource.Create(w, h, dx, dy, PixelFormats.Bgra32, null, data, stride);
            result.Freeze();
            return result;
        }

        public void Save(string path, ExportOptions options, ExportLayout plan, CancellationToken token)
        {
            string ext = options.Codec;
            double dx = options.Dpi > 0 ? options.Dpi : (originalDpiX > 0 ? originalDpiX : 96);
            double dy = options.Dpi > 0 ? options.Dpi : (originalDpiY > 0 ? originalDpiY : 96);
            BitmapSource crop = options.Trim ? new CroppedBitmap(Bitmap, plan.RasterInk) : Bitmap;
            double pad = options.Trim ? options.MarginMm / 25.4 : 0;
            if (options.DocumentOutput)
            {
                FigureFiles.SaveEmbedded(crop, plan.WidthPt, plan.HeightPt, path, ext, token, pad * 72);
                return;
            }
            int padX = checked((int)Math.Round(pad * dx));
            int padY = checked((int)Math.Round(pad * dy));
            if (Metafile)
            {
                ExportLayout.CheckRaster(plan.PixelsX, plan.PixelsY);
                var a = plan.RasterInk;
                double w = Bitmap.PixelWidth, h = Bitmap.PixelHeight;
                using (var image = new Gdi.Imaging.Metafile(metaPath))
                    crop = Replay(image, plan.PixelsX - 2*padX, plan.PixelsY - 2*padY, dx,dy,
                        new Rect(a.X/w, a.Y/h, a.Width/w, a.Height/h), token);
            }
            if (options.NativePixels && padX == 0 && padY == 0 && plan.PixelsX == crop.PixelWidth && plan.PixelsY == crop.PixelHeight
                && SaveNative(crop, dx, dy, path, ext, token)) return;
            if (options.NativePixels && padX == 0 && padY == 0 && (long)plan.PixelsX*plan.PixelsY >= 4000000
                && (plan.PixelsX != crop.PixelWidth || plan.PixelsY != crop.PixelHeight))
            {
                ExportLayout.CheckRaster(plan.PixelsX,plan.PixelsY);
                var scaled = new TransformedBitmap(crop,new ScaleTransform((double)plan.PixelsX/crop.PixelWidth,
                    (double)plan.PixelsY/crop.PixelHeight));
                if (scaled.PixelWidth == plan.PixelsX && scaled.PixelHeight == plan.PixelsY &&
                    StripExport.TrySave(new FormatConvertedBitmap(scaled,PixelFormats.Bgra32,null,0),dx,dy,path,ext,token))return;
            }
            var pixels = Pixels(crop, plan.PixelsX, plan.PixelsY, dx, dy, options.Opaque, token,
                padX, padY, options.Transparent && ext == "png");
            Encode(path, pixels, ext, token);
        }

        public static Int32Rect Region(int width, int height, Rect? region)
        {
            var r = region ?? new Rect(0, 0, 1, 1);
            int x = Math.Max(0, Math.Min(width - 1, (int)Math.Round(r.Left * width)));
            int y = Math.Max(0, Math.Min(height - 1, (int)Math.Round(r.Top * height)));
            int right = Math.Min(width, (int)Math.Round(r.Right * width));
            int bottom = Math.Min(height, (int)Math.Round(r.Bottom * height));
            return new Int32Rect(x, y, Math.Max(1, right - x), Math.Max(1, bottom - y));
        }

        public void SaveRegion(string path, ExportOptions options, Rect? region, CancellationToken token)
        {
            if (Metafile)
            {
                Rect r = region ?? new Rect(0,0,1,1);
                double w = Bitmap.PixelWidth*r.Width/originalDpiX, h = Bitmap.PixelHeight*r.Height/originalDpiY;
                int dpi = options.Dpi;
                using (var image = new Gdi.Imaging.Metafile(metaPath))
                {
                    var output = Replay(image, ExportLayout.Pixels(w*dpi), ExportLayout.Pixels(h*dpi), dpi,dpi,r,token);
                    if (options.DocumentOutput) FigureFiles.SaveEmbedded(output,w*72,h*72,path,options.Codec,token);
                    else Encode(path, options.Opaque ? Pixels(output,output.PixelWidth,output.PixelHeight,dpi,dpi,true,token) : output,options.Codec,token);
                }
                return;
            }
            var area = Region(Bitmap.PixelWidth, Bitmap.PixelHeight, region);
            BitmapSource crop = region.HasValue ? new CroppedBitmap(Bitmap, area) : Bitmap;
            if (options.DocumentOutput)
            {
                FigureFiles.SaveEmbedded(crop, area.Width * 72.0 / options.Dpi, area.Height * 72.0 / options.Dpi, path, options.Codec, token);
                return;
            }
            string codec = options.Codec;
            if (options.NativePixels && SaveNative(crop, options.Dpi, options.Dpi, path, codec, token)) return;
            var pixels = Pixels(crop, area.Width, area.Height, options.Dpi, options.Dpi, options.Opaque, token);
            Encode(path, pixels, codec, token);
        }

        // Avoid the 8-bit preview pipeline for unscaled TIFF and PNG. Copy scanlines verbatim
        // so changing the physical DPI never requantizes scientific pixel values.
        bool SaveNative(BitmapSource image, double dx, double dy, string path, string codec, CancellationToken token)
        {
            if (mappedSamples && codec == "tif" && SourceFormat == PixelFormats.Cmyk32)
            {
                var transform = ImageConversion.OrientationTransform(sourceOrientation);
                BitmapSource native = transform == null ? (BitmapSource)firstFrame : new TransformedBitmap(firstFrame,transform);
                var region = image as CroppedBitmap;
                image = region == null ? native : new CroppedBitmap(native,region.SourceRect);
            }
            PixelFormat fmt = image.Format;
            if (fmt != PixelFormats.Gray16 && fmt != PixelFormats.Gray8 && fmt != PixelFormats.Rgb48 &&
                fmt != PixelFormats.Rgba64 && fmt != PixelFormats.Bgr24 && fmt != PixelFormats.Rgb24 &&
                fmt != PixelFormats.Bgra32 && !(codec == "tif" && fmt == PixelFormats.Cmyk32)) return false;
            int w = image.PixelWidth, h = image.PixelHeight;
            ExportLayout.CheckRaster(w,h);
            token.ThrowIfCancellationRequested();
            var profile = firstFrame == null || mappedSamples ? null : firstFrame.ColorContexts;
            if ((profile == null || profile.Count == 0) && StripExport.TrySave(image,dx,dy,path,codec,token)) return true;
            var pixels = new WriteableBitmap(w,h,dx,dy,fmt,null);
            int stride = checked((w * fmt.BitsPerPixel + 7) / 8);
            var rows = new byte[checked(stride * Math.Min(h,64))];
            for (int y = 0; y < h; y += 64)
            {
                token.ThrowIfCancellationRequested();
                var area = new Int32Rect(0,y,w,Math.Min(64,h-y));
                image.CopyPixels(area,rows,stride,0);
                pixels.WritePixels(area,rows,stride,0);
            }
            pixels.Freeze();
            BitmapEncoder encoder = codec == "png" ? (BitmapEncoder)new PngBitmapEncoder()
                : new TiffBitmapEncoder { Compression = TiffCompressOption.Zip };
            encoder.Frames.Add(BitmapFrame.Create(pixels,null,null,profile));
            using (var output = File.Create(path)) encoder.Save(output);
            token.ThrowIfCancellationRequested();
            return true;
        }

        internal void Encode(string path, BitmapSource pixels, string ext, CancellationToken token, int quality = 95, bool lossless = true)
        {
            BitmapEncoder encoder;
            switch (ext)
            {
                case "webp": case "png": encoder = new PngBitmapEncoder(); break;
                case "jpg": encoder = new JpegBitmapEncoder {QualityLevel = quality}; break;
                case "tif": encoder = new TiffBitmapEncoder {Compression = TiffCompressOption.Zip}; break;
                case "bmp": encoder = new BmpBitmapEncoder(); break;
                case "gif": encoder = new GifBitmapEncoder(); break;
                case "emf": case "wmf": ExtraFormats.WriteMetafile(path, pixels, ext, token); return;
                default: throw new InvalidDataException("不支持此输出格式。");
            }
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            if (ext == "webp" && work == null) work = new ScratchFolder();
            string encoded = ext == "webp" ? Path.Combine(work.Path, "output.png") : path;
            using (var output = File.Create(encoded)) encoder.Save(output);
            token.ThrowIfCancellationRequested();
            if (ext == "webp")
            {
                EpsRaster.RunTool("cwebp.exe", work.Path, "-quiet " + (lossless ? "-lossless" : "-q " + quality) + " output.png -o output.webp", token);
                File.Copy(Path.Combine(work.Path, "output.webp"), path);
            }
        }

        public void Dispose() { if (source != null) source.Dispose(); if (work != null) work.Dispose(); }
    }
}
