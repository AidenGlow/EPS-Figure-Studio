using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EpsReader
{
    internal sealed partial class Reader
    {
        sealed class GalleryItem : INotifyPropertyChanged
        {
            public string File { get; set; }
            public string Name { get { return Path.GetFileName(File); } }
            public BitmapSource Thumbnail { get; private set; }
            public bool Failed;
            public string Placeholder { get { return Failed ? "无法预览" : Thumbnail == null ? "…" : ""; } }
            public event PropertyChangedEventHandler PropertyChanged;
            public void Set(BitmapSource bitmap, bool failed)
            {
                Thumbnail = bitmap;
                Failed = failed;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(""));
            }
        }

        ListBox gallery;
        ToggleButton galleryToggle;
        double galleryOffset;
        CancellationTokenSource listing;
        readonly SemaphoreSlim thumbnailSlot = new SemaphoreSlim(1);
        readonly List<GalleryItem> recent = new List<GalleryItem>();
        readonly DispatcherTimer galleryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };

        void InitGallery()
        {
            gallery = Find<ListBox>("Gallery");
            galleryToggle = Find<ToggleButton>("GalleryToggle");
            galleryToggle.IsEnabled = false;
            galleryToggle.Click += delegate { galleryManual=true; SyncGallery(); };
            gallery.SelectionChanged += delegate {
                if (gallery.SelectedIndex >= 0 && gallery.SelectedIndex != index) Step(gallery.SelectedIndex - index);
            };
            gallery.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => {
                galleryOffset = e.VerticalOffset;
                RequestThumbnails();
            }));
            gallery.SizeChanged += delegate { RequestThumbnails(); };
            galleryTimer.Tick += delegate { galleryTimer.Stop(); LoadThumbnails(); };
            window.Closed += delegate { StopThumbnails(); };
        }

        bool galleryManual;
        void SyncGallery()
        {
            galleryToggle.IsEnabled = true;
            if (!galleryManual) galleryToggle.IsChecked = files.Count > 1 && window.ActualWidth >= 980;
            bool show = galleryToggle.IsChecked == true && !focusMode;
            if (!show) StopThumbnails();
            Find<StackPanel>("FormatStrip").Visibility = Visibility.Collapsed;
            Find<Border>("GalleryPanel").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("GalleryTitle").Text = Language.T("图片  ·  ","Images  ·  ") + files.Count;
            gallery.SelectedIndex = index;
            if (show) gallery.ScrollIntoView(gallery.SelectedItem);
            RequestThumbnails();
        }

        void StopThumbnails()
        {
            galleryTimer.Stop();
            if (listing != null) listing.Cancel();
        }

        void RefreshThumbnail()
        {
            var tile = (GalleryItem)gallery.Items[index];
            tile.Set(null, false);
            recent.Remove(tile);
            RequestThumbnails();
        }

        void RequestThumbnails()
        {
            StopThumbnails();
            if (!closing && !focusMode && galleryToggle.IsChecked == true && files.Count > 0) galleryTimer.Start();
        }

        async void LoadThumbnails()
        {
            if (closing || !gallery.IsVisible || files.Count == 0) return;
            // WPF virtualizes by item. Render one screen and a small look-ahead only.
            int first = Math.Max(0, (int)galleryOffset);
            int end = Math.Min(files.Count, first + (int)Math.Ceiling(gallery.ActualHeight / 95) + 2);
            var job = listing = new CancellationTokenSource();
            var token = job.Token;
            try
            {
                await thumbnailSlot.WaitAsync(token);
                try
                {
                    for (int i = first; i < end; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        var item = (GalleryItem)gallery.Items[i];
                        if (item.Failed) continue;
                        if (item.Thumbnail == null)
                        {
                            try
                            {
                                var bitmap = await Task.Run(() => {
                                    var frame = EpsRaster.Render(item.File, null, 290, 186, 1, 0, token).Bitmap;
                                    // Auto preview can reuse a full-size cached page. Keep only a small copy.
                                    double k = Math.Min(240.0 / frame.PixelWidth, 136.0 / frame.PixelHeight);
                                    if (k >= 1) return frame;
                                    return RasterPage.Pixels(frame, Math.Max(1, (int)(k * frame.PixelWidth)),
                                        Math.Max(1, (int)(k * frame.PixelHeight)), 96, 96, false, token);
                                }, token);
                                token.ThrowIfCancellationRequested();
                                item.Set(bitmap, false);
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception) { if (!token.IsCancellationRequested) item.Set(null, true); continue; }
                        }
                        recent.Remove(item); recent.Add(item);
                        if (recent.Count > Math.Max(48, end - first))
                        {
                            recent[0].Set(null, false);
                            recent.RemoveAt(0);
                        }
                    }
                }
                finally { thumbnailSlot.Release(); }
            }
            catch (OperationCanceledException) { }
            finally { if (listing == job) listing = null; job.Dispose(); }
        }
    }
}
