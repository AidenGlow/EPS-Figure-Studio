using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal sealed class ImageComparison
    {
        const int Tile = 24;
        public readonly BitmapSource Original, Revised, Mask;
        public readonly int Width, Height, ChangedPixels;
        public readonly List<Int32Rect> Regions;
        public readonly bool Downsampled;
        public readonly int Threshold;

        sealed class Source : IDisposable
        {
            readonly RasterPage raster;
            readonly EpsRaster.Input eps;
            readonly ExportLayout layout;
            public bool IsEps { get { return eps != null; } }
            public double PixelsPerPoint { get { return layout.PixelsX / layout.WidthPt; } }

            public Source(string path, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (FigureFiles.Document(path))
                    {
                        eps = new EpsRaster.Input(path, token);
                    }
                    else
                    {
                        raster = new RasterPage(path, token);
                        layout = raster.Layout(new ExportOptions { Dpi = 0 });
                    }
                }
                catch { Dispose(); throw; }
            }

            // A raster pair shares a pixel grid. With an EPS, use the physical sizes of both pages.
            public Size Dimensions(double pixelsPerPoint)
            {
                if (IsEps) return new Size(eps.Box.Width * pixelsPerPoint, eps.Box.Height * pixelsPerPoint);
                if (pixelsPerPoint == 0) return new Size(layout.PixelsX, layout.PixelsY);
                return new Size(layout.WidthPt * pixelsPerPoint, layout.HeightPt * pixelsPerPoint);
            }

            public BitmapSource Read(Size size, double scale, double pixelsPerPoint, CancellationToken token)
            {
                if (IsEps) return eps.Pixels(pixelsPerPoint * scale, true, token);
                int w = Math.Max(1, ExportLayout.Pixels(size.Width * scale));
                int h = Math.Max(1, ExportLayout.Pixels(size.Height * scale));
                return raster.Pixels(w, h, 96, 96, false, token);
            }

            public Task<BitmapSource> ReadEpsAsync(double ratio, CancellationTokenSource group)
            {
                return Task.Run(() =>
                {
                    try { return eps.Pixels(ratio, true, group.Token); }
                    catch { group.Cancel(); throw; }
                }, group.Token);
            }

            public void Dispose()
            {
                if (raster != null) raster.Dispose();
                if (eps != null) eps.Dispose();
            }
        }

        public static ImageComparison Load(string original, string revised, bool matchWidth, CancellationToken token)
        {
            return Compare(original,revised,matchWidth,0,token);
        }

        public static ImageComparison Compare(string original, string revised, bool matchWidth, int threshold, CancellationToken token)
        {
            using (var a = new Source(original, token))
            using (var b = new Source(revised, token))
            {
                double grid = 0;
                if (a.IsEps && b.IsEps) grid = 300.0 / 72;
                else if (a.IsEps || b.IsEps) grid = a.IsEps ? b.PixelsPerPoint : a.PixelsPerPoint;
                var sa = a.Dimensions(grid);
                var sb = b.Dimensions(grid);
                double align = matchWidth ? sa.Width / sb.Width : 1;
                double width = Math.Max(sa.Width, sb.Width * align);
                double height = Math.Max(sa.Height, sb.Height * align);
                double scale = Math.Min(1, Math.Min(6000 / Math.Max(width, height), Math.Sqrt(8000000 / (width * height))));
                if (a.IsEps && b.IsEps && Environment.ProcessorCount >= 4 &&
                    !string.Equals(System.IO.Path.GetFullPath(original), System.IO.Path.GetFullPath(revised), StringComparison.OrdinalIgnoreCase))
                {
                    using (var group = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        var left = a.ReadEpsAsync(grid * scale, group);
                        var right = b.ReadEpsAsync(grid * (scale * align), group);
                        var pages = Task.WhenAll(left, right).GetAwaiter().GetResult();
                        return new ImageComparison(pages[0], pages[1], scale < 1, threshold, token);
                    }
                }
                var first = a.Read(sa, scale, grid, token);
                var second = b.Read(sb, scale * align, grid, token);
                return new ImageComparison(first, second, scale < 1, threshold, token);
            }
        }

        ImageComparison(BitmapSource a, BitmapSource b, bool reduced, int threshold, CancellationToken token)
        {
            Original = a; Revised = b; Downsampled = reduced;
            Width = Math.Max(a.PixelWidth, b.PixelWidth);
            Height = Math.Max(a.PixelHeight, b.PixelHeight);
            int columns = (Width + Tile - 1) / Tile;
            var tiles = new Bounds[columns * ((Height + Tile - 1) / Tile)];
            var mask = new byte[Width * Height];
            // Premultiplication drops invisible RGB under alpha zero while retaining opacity differences.
            var first = new FormatConvertedBitmap(a, PixelFormats.Pbgra32, null, 0);
            var second = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
            Threshold = threshold;
            const int rows = 32;
            var left = new int[a.PixelWidth * rows];
            var right = new int[b.PixelWidth * rows];
            for (int start = 0; start < Height; start += rows)
            {
                token.ThrowIfCancellationRequested();
                ReadRows(first, start, rows, left);
                ReadRows(second, start, rows, right);
                for (int y = start; y < Math.Min(Height, start + rows); y++)
                {
                    int aw = y < a.PixelHeight ? a.PixelWidth : 0;
                    int bw = y < b.PixelHeight ? b.PixelWidth : 0;
                    int overlap = Math.Min(aw, bw), edge = Math.Max(aw, bw);
                    int offA = (y - start) * aw, offB = (y - start) * bw;
                    int tileRow = y / Tile * columns;
                    for (int x = 0; x < edge; x++)
                    {
                        if (x < overlap && !Changed(left[offA + x],right[offB + x],threshold)) continue;
                        mask[y * Width + x] = 1;
                        tiles[tileRow + x / Tile].Include(x, y);
                        ChangedPixels++;
                    }
                }
            }
            var palette = new BitmapPalette(new[] { Colors.Transparent, Color.FromRgb(232, 0, 103) });
            Mask = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Indexed8, palette, mask, Width);
            Mask.Freeze();
            Regions = GroupTiles(tiles, columns);
        }

        // WPF Pbgra32, including alpha. Ignore invisible colors under zero alpha.
        static bool Changed(int a, int b, int threshold)
        {
            if (a == b) return false;
            if (threshold == 0) return true;
            for (int shift = 0; shift < 32; shift += 8)
                if (Math.Abs(((a >> shift) & 255) - ((b >> shift) & 255)) > threshold) return true;
            return false;
        }

        static void ReadRows(BitmapSource image, int y, int rows, int[] buffer)
        {
            int count = Math.Min(rows, image.PixelHeight - y);
            if (count > 0) image.CopyPixels(new Int32Rect(0, y, image.PixelWidth, count), buffer, image.PixelWidth * 4, 0);
        }

        struct Bounds
        {
            public int Left, Top, Right, Bottom;
            public bool HasPixels { get { return Right > 0; } }
            public void Include(int x, int y)
            {
                if (!HasPixels) { Left = x; Top = y; Right = x + 1; Bottom = y + 1; return; }
                Left = Math.Min(Left, x); Top = Math.Min(Top, y);
                Right = Math.Max(Right, x + 1); Bottom = Math.Max(Bottom, y + 1);
            }
        }

        static List<Int32Rect> GroupTiles(Bounds[] tiles, int columns)
        {
            var result = new List<Int32Rect>();
            var visited = new bool[tiles.Length];
            var queue = new Queue<int>();
            int rows = tiles.Length / columns;
            for (int i = 0; i < tiles.Length; i++)
            {
                if (visited[i] || !tiles[i].HasPixels) continue;
                Bounds bounds = tiles[i];
                queue.Enqueue(i); visited[i] = true;
                while (queue.Count > 0)
                {
                    int current = queue.Dequeue(), tx = current % columns, ty = current / columns;
                    Bounds tile = tiles[current];
                    bounds.Include(tile.Left, tile.Top); bounds.Include(tile.Right - 1, tile.Bottom - 1);
                    for (int y = Math.Max(0, ty - 1); y <= Math.Min(rows - 1, ty + 1); y++)
                    for (int x = Math.Max(0, tx - 1); x <= Math.Min(columns - 1, tx + 1); x++)
                    {
                        int neighbor = y * columns + x;
                        if (visited[neighbor] || !tiles[neighbor].HasPixels) continue;
                        visited[neighbor] = true; queue.Enqueue(neighbor);
                    }
                }
                result.Add(new Int32Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
            }
            return result;
        }
    }
}
