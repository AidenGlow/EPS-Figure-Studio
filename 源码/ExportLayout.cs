using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal sealed class ExportOptions
    {
        public string Extension = "png";
        public Action<string> FontReplacement;
        // Keep the requested suffix for the filename, but share the encoder for aliases.
        public string Codec { get { return ImageOutput.Codec(Extension); } }
        public bool NativePixels { get { return Codec == "tif" || Codec == "png"; } }
        public int Dpi = 300;
        public double WidthMm, MarginMm;
        public bool Trim, Transparent;
        public bool DocumentOutput { get { return Codec == "eps" || Codec == "pdf" || Codec == "svg"; } }
        public bool Opaque { get { return Codec == "jpg" || Codec == "bmp" || Codec == "gif" || Codec == "emf" || Codec == "wmf" || Codec == "eps"; } }
    }

    internal sealed class ExportLayout
    {
        public Rect Original, Frame;
        public Int32Rect RasterInk;
        public double WidthPt, HeightPt, Scale = 1;
        public int PixelsX, PixelsY;
        public BitmapSource Thumbnail;

        public static int Pixels(double n)
        {
            if (double.IsNaN(n) || double.IsInfinity(n) || n > int.MaxValue) throw new InvalidDataException("导出尺寸过大。");
            return Math.Max(1, (int)Math.Round(n, MidpointRounding.AwayFromZero));
        }

        public static ExportLayout ForPage(Rect original, Rect ink, ExportOptions options)
        {
            var area = options.Trim && !ink.IsEmpty && ink.Width > 0 && ink.Height > 0 ? ink : original;
            double pad = options.Trim ? options.MarginMm * 72 / 25.4 : 0;
            double width = options.WidthMm > 0 ? options.WidthMm * 72 / 25.4 : area.Width + 2 * pad;
            if (width <= 2 * pad) throw new InvalidDataException("目标宽度必须大于左右留白之和。");
            double scale = (width - 2 * pad) / area.Width;
            var frame = area;
            frame.Inflate(pad / scale, pad / scale);
            var plan = new ExportLayout {Original = original, Frame = frame, Scale = scale,
                WidthPt = width, HeightPt = area.Height * scale + 2 * pad};
            if (!options.DocumentOutput)
            {
                plan.PixelsX = Pixels(plan.WidthPt * options.Dpi / 72);
                plan.PixelsY = Pixels(plan.HeightPt * options.Dpi / 72);
            }
            return plan;
        }

        public static void CheckRaster(int w, int h)
        {
            if (w > 32767 || h > 32767 || (long)w * h > 120000000)
                throw new InvalidDataException("导出的图片过大，请调低 DPI 或目标宽度。");
        }
    }
}
