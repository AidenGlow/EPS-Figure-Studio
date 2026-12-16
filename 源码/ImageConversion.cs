using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal static class ImageConversion
    {
        public static string ConvertFile(string input, string folder, string extension, int dpi, CancellationToken token)
        {
            return ConvertWithOptions(input, folder, new ExportOptions {Extension = extension, Dpi = dpi}, token);
        }

        public static bool IsEps(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".eps" || e == ".epsi" || e == ".epsf";
        }

        public static ExportLayout Inspect(string input, ExportOptions options, CancellationToken token)
        {
            if (FigureFiles.Document(input)) return EpsRaster.Inspect(input, options, token);
            using (var page = new RasterPage(input, token))
            {
                var plan = page.Layout(options, token);
                double ratio = Math.Min(1, Math.Min(400.0 / page.Bitmap.PixelWidth, 300.0 / page.Bitmap.PixelHeight));
                bool white = options.Opaque;
                plan.Thumbnail = page.Pixels(Math.Max(1, (int)Math.Round(page.Bitmap.PixelWidth * ratio)),
                    Math.Max(1, (int)Math.Round(page.Bitmap.PixelHeight * ratio)), 96, 96, white, token);
                return plan;
            }
        }

        public static string ConvertWithOptions(string input, string folder, ExportOptions options, CancellationToken token)
        {
            string extension = options.Extension;
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, ".epsreader-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                FigureFiles.Export(input, temp, options, null, token, true);
                string stem = Path.GetFileNameWithoutExtension(input);
                for (int n = 1; ; n++)
                {
                    token.ThrowIfCancellationRequested();
                    string name = n == 1 ? stem : stem + " (" + n + ")";
                    string result = Path.Combine(folder, name + "." + extension);
                    try { File.Move(temp, result); ProcessingLog.Add(options.Extension.ToUpperInvariant()+" · "+options.Dpi+" DPI",result); return result; }
                    catch (IOException) { if (!File.Exists(result) && !Directory.Exists(result)) throw; }
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static int GetOrientation(BitmapFrame frame)
        {
            var metadata = frame.Metadata as BitmapMetadata;
            if (metadata != null)
                foreach (var key in new[] {"/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"})
                    try
                    {
                        var value = metadata.GetQuery(key);
                        if (value is ushort && (ushort)value >= 1 && (ushort)value <= 8) return (ushort)value;
                    }
                    catch (NotSupportedException) { }
            return 1;
        }

        internal static Transform OrientationTransform(int orientation)
        {
            switch (orientation)
            {
                case 2: return new ScaleTransform(-1, 1);
                case 3: return new RotateTransform(180);
                case 4: return new ScaleTransform(1, -1);
                case 5: return new MatrixTransform(0, 1, 1, 0, 0, 0);
                case 6: return new RotateTransform(90);
                case 7: return new MatrixTransform(0, -1, -1, 0, 0, 0);
                case 8: return new RotateTransform(270);
                default: return null;
            }
        }

        static void Ascii(Stream output, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            output.Write(bytes, 0, bytes.Length);
        }

        internal static void WriteEps(BitmapSource bitmap, double wp, double hp, double pad, string path, CancellationToken token)
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
                var inv = CultureInfo.InvariantCulture;
                string size = wp.ToString("0.########", inv) + " " + hp.ToString("0.########", inv);
                Ascii(output, "%!PS-Adobe-3.0 EPSF-3.0\n%%Creator: EPS Figure Studio\n%%BoundingBox: 0 0 " +
                      Math.Ceiling(wp).ToString(inv) + " " + Math.Ceiling(hp).ToString(inv) +
                      "\n%%HiResBoundingBox: 0 0 " + size + "\n%%LanguageLevel: 3\n%%DocumentData: Clean7Bit\n%%Pages: 1\n%%EndComments\n");
                Ascii(output, string.Format(inv, "gsave\n{0:0.########} dup translate\n{1:0.########} {2:0.########} scale\n/DeviceRGB setcolorspace\n", pad, wp - 2 * pad, hp - 2 * pad) +
                    string.Format(inv, "<< /ImageType 1 /Width {0} /Height {1} /BitsPerComponent 8 /Decode [0 1 0 1 0 1] /ImageMatrix [{0} 0 0 -{1} 0 {1}] ", width, height) +
                    "/DataSource currentfile /ASCIIHexDecode filter /FlateDecode filter >> image\n");
                var pixels = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
                WritePixels(output, pixels, token);
                Ascii(output, ">\ngrestore\nshowpage\n%%EOF\n");
            }
        }

        // PostScript's FlateDecode expects a zlib header and Adler-32 around the raw DEFLATE payload.
        static void WritePixels(Stream output, BitmapSource pixels, CancellationToken token)
        {
            int width = pixels.PixelWidth, height = pixels.PixelHeight;
            int stride = checked(width * 4);
            int rows = Math.Max(1, Math.Min(64, 524288 / stride));
            var bgra = new byte[checked(stride * rows)];
            var rgb = new byte[checked(width * 3 * rows)];
            var hex = new HexStream(output);
            hex.Write(new byte[] {0x78, 0x01}, 0, 2);
            uint a = 1, b = 0;
            using (var deflate = new DeflateStream(hex, CompressionLevel.Optimal, true))
            {
                for (int y = 0; y < height; y += rows)
                {
                    token.ThrowIfCancellationRequested();
                    int count = Math.Min(rows, height - y);
                    pixels.CopyPixels(new Int32Rect(0, y, width, count), bgra, stride, 0);
                    int bytes = width * count * 3;
                    for (int i = 0, j = 0; j < bytes; i += 4)
                    {
                        int white = 255 - bgra[i + 3];
                        rgb[j++] = (byte)Math.Min(255, bgra[i + 2] + white);
                        rgb[j++] = (byte)Math.Min(255, bgra[i + 1] + white);
                        rgb[j++] = (byte)Math.Min(255, bgra[i] + white);
                    }
                    for (int start = 0; start < bytes; start += 5552)
                    {
                        int end = Math.Min(bytes, start + 5552);
                        for (int k = start; k < end; k++) { a += rgb[k]; b += a; }
                        a %= 65521; b %= 65521;
                    }
                    deflate.Write(rgb, 0, bytes);
                }
            }
            hex.Write(new byte[] {(byte)(b >> 8), (byte)b, (byte)(a >> 8), (byte)a}, 0, 4);
        }

        sealed class HexStream : Stream
        {
            readonly Stream output;
            readonly byte[] encoded = new byte[8192];
            static readonly byte[] Digits = Encoding.ASCII.GetBytes("0123456789ABCDEF");
            int column;
            internal HexStream(Stream output) { this.output = output; }
            public override void Write(byte[] data, int offset, int count)
            {
                int used = 0;
                for (int i = offset; i < offset + count; i++)
                {
                    if (used > encoded.Length - 3) { output.Write(encoded, 0, used); used = 0; }
                    encoded[used++] = Digits[data[i] >> 4];
                    encoded[used++] = Digits[data[i] & 15];
                    if (++column == 64) { encoded[used++] = 10; column = 0; }
                }
                output.Write(encoded, 0, used);
            }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { output.Flush(); }
            public override int Read(byte[] b, int offset, int count) { throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }
    }
}
