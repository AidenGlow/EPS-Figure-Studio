using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

namespace EpsReader
{
    // Reuse the normalized PDF for zoom, inspection and export only on a full source hash match.
    internal sealed class PreparedPage
    {
        const int MaxSize = 12 * 1024 * 1024;
        static readonly LinkedList<PreparedPage> pages = new LinkedList<PreparedPage>();
        readonly string key;
        readonly byte[] data;
        public readonly Rect Box;
        public readonly int Count;

        PreparedPage(string digest, string path, Rect box, int count)
        {
            key = digest; data = File.ReadAllBytes(path);
            Box = box; Count = count;
        }

        public static PreparedPage Find(string digest)
        {
            lock (pages)
            {
                for (var entry = pages.First; entry != null; entry = entry.Next)
                {
                    if (entry.Value.key != digest) continue;
                    pages.Remove(entry); pages.AddFirst(entry);
                    return entry.Value;
                }
                return null;
            }
        }

        public static void Remember(string digest, string folder, Rect box, int count)
        {
            string path = Path.Combine(folder, "page.pdf");
            if (new FileInfo(path).Length > (PreviewCache.LowMemory ? MaxSize / 3 : MaxSize)) return;
            var page = new PreparedPage(digest, path, box, count);
            lock (pages)
            {
                foreach (var item in pages) if (item.key == digest) return;
                int limit = PreviewCache.LowMemory ? 1 : 2;
                while (pages.Count >= limit) pages.RemoveLast();
                pages.AddFirst(page);
            }
        }

        public void Stage(string folder) { File.WriteAllBytes(Path.Combine(folder, "page.pdf"), data); }
        public static void Clear() { lock (pages) pages.Clear(); }
    }

    // Frozen bitmaps are used for previews and comparisons, never for document exports.
    internal static class PreviewCache
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Size, Load;
            public ulong Physical, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
        }
        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus value);
        internal static volatile bool Economy = DpiOptions.ReadMemory();
        internal static bool LowMemory
        {
            get
            {
                if (Economy) return true;
                var value = new MemoryStatus { Size = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
                return GlobalMemoryStatusEx(ref value) && (value.Available < 1536UL*1024*1024 || value.Load >= 90);
            }
        }
        static long ByteLimit { get { return (LowMemory ? 12L : 36L) * 1024 * 1024; } }
        const int EntryLimit = 12;
        sealed class Entry
        {
            public string Key, AutoSource;
            public double Ratio;
            public BitmapSource Bitmap;
            public long Bytes;
        }

        static readonly LinkedList<Entry> recent = new LinkedList<Entry>();
        static long bytes;

        public static void Clear()
        {
            lock (recent) { recent.Clear(); bytes = 0; }
            PreparedPage.Clear();
        }

        // Discard older zoom levels before allocating the next full-size bitmap.
        public static void Reserve(long size)
        {
            lock (recent)
                while (recent.Count > 0 && bytes + size > ByteLimit)
                {
                    bytes -= recent.Last.Value.Bytes;
                    recent.RemoveLast();
                }
        }

        public static BitmapSource Find(string key, string autoSource, double ratio)
        {
            Reserve(0);
            long pixels = LowMemory ? 700000 : 1300000;
            lock (recent)
            {
                LinkedListNode<Entry> best = null;
                for (var node = recent.First; node != null; node = node.Next)
                {
                    var entry = node.Value;
                    if (entry.Key == key) { best = node; break; }
                    // Auto preview can downscale a sharper page. Limit resampling to 2x per axis.
                    if (autoSource != null && entry.AutoSource == autoSource &&
                        (long)entry.Bitmap.PixelWidth * entry.Bitmap.PixelHeight <= pixels &&
                        entry.Ratio > ratio && entry.Ratio <= ratio * 2 &&
                        (best == null || entry.Ratio < best.Value.Ratio))
                        best = node;
                }
                if (best == null) return null;
                recent.Remove(best);
                recent.AddFirst(best);
                return best.Value.Bitmap;
            }
        }

        public static void Add(string key, string autoSource, double ratio, BitmapSource bitmap)
        {
            long size = (long)bitmap.PixelWidth * bitmap.PixelHeight * Math.Max(4, (bitmap.Format.BitsPerPixel + 7) / 8);
            long limit = ByteLimit;
            if (size > limit) return;
            lock (recent)
            {
                // Two consumers may finish the same page while scaling or switching windows.
                foreach (var entry in recent) if (entry.Key == key) return;
                while (bytes + size > limit || recent.Count >= EntryLimit)
                {
                    bytes -= recent.Last.Value.Bytes;
                    recent.RemoveLast();
                }
                recent.AddFirst(new Entry { Key = key, AutoSource = autoSource, Ratio = ratio, Bitmap = bitmap, Bytes = size });
                bytes += size;
            }
        }
    }
}
