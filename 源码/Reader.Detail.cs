// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EpsReader
{
    // A single sequential channel per page. Only pixel coordinates cross stdin.
    // Replacing the document cancels the interpreter and closes its scratch page.
    internal sealed class TilePipe : IDisposable
    {
        readonly string source, key;
        EpsRaster.Input page;
        Process process;
        public TilePipe(string path, string digest) { source = path; key = digest; }

        void Stop()
        {
            try { if (process != null && !process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        public BitmapSource Read(int w, int h, Int32Rect rect, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (process == null)
            {
                page = new EpsRaster.Input(source,token);
                string directory = page.DetailPage(key,token);
                token.ThrowIfCancellationRequested();
                process = Process.Start(new ProcessStartInfo(Bundle.FilePath("FigureTools.exe"),"tiles") {
                    WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                });
                process.BeginErrorReadLine();
            }
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (timeout.Token.Register(Stop))
            {
                timeout.CancelAfter(30000);
                process.StandardInput.WriteLine("{0} {1} {2} {3} {4} {5}",w,h,rect.X,rect.Y,rect.Width,rect.Height);
                process.StandardInput.Flush();
                Stream stream = process.StandardOutput.BaseStream;
                foreach (byte c in new byte[] {84,73,76,69})
                    if (stream.ReadByte()!=c) throw new InvalidDataException("Tile response unavailable.");
                var bytes = new byte[checked(rect.Width*rect.Height*3)];
                for (int at=0; at<bytes.Length;)
                {
                    int n = stream.Read(bytes,at,bytes.Length-at);
                    if (n<=0) throw new EndOfStreamException();
                    at+=n;
                }
                token.ThrowIfCancellationRequested();
                var bitmap = BitmapSource.Create(rect.Width,rect.Height,96,96,PixelFormats.Rgb24,null,bytes,rect.Width*3);
                bitmap.Freeze();
                return bitmap;
            }
        }
        public void Dispose()
        {
            if (process!=null)
            {
                Stop();
                try { process.WaitForExit(1500); } catch (InvalidOperationException) { }
                process.Dispose();
            }
            if (page!=null) page.Dispose();
        }
    }

    internal sealed partial class Reader
    {
        const int Side = 512;
        readonly DispatcherTimer detailDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
        readonly DispatcherTimer detailIdle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        readonly Dictionary<Int32Rect,BitmapSource> detailCache = new Dictionary<Int32Rect,BitmapSource>();
        readonly LinkedList<Int32Rect> detailOrder = new LinkedList<Int32Rect>();
        readonly Queue<Int32Rect> detailQueue = new Queue<Int32Rect>();
        int detailDpi, detailWidth, detailHeight, generation;
        bool fetching, detailFailed;
        Canvas detailLayer;
        TextBlock detailStatus;
        TilePipe pipe;
        Task<BitmapSource> pendingTile;
        CancellationTokenSource pipeLife;
        void InitDetail()
        {
            detailLayer=Find<Canvas>("DetailLayer");
            detailStatus=Find<TextBlock>("DetailStatus");
            detailDelay.Tick+=delegate { detailDelay.Stop(); PlanTiles(); };
            detailIdle.Tick+=delegate { detailIdle.Stop(); RetirePipe(); };
            viewport.ScrollChanged+=delegate { ScheduleDetail(); };
            picture.SizeChanged+=delegate { ScheduleDetail(); };
            window.StateChanged+=delegate {
                if (window.WindowState==WindowState.Minimized) { ClearDetail(); PreviewCache.Clear(); }
                else ScheduleDetail();
            };
        }

        void RetirePipe()
        {
            detailIdle.Stop();
            if (pipe==null) return;
            var old=pipe; var life=pipeLife;
            pipe=null; pipeLife=null;
            life.Cancel();
            // Disposal must also run when the dispatcher is shutting down.
            var read = pendingTile;
            pendingTile = null;
            if (read == null) Task.Run(delegate { old.Dispose(); life.Dispose(); });
            else read.ContinueWith(done => { old.Dispose(); life.Dispose(); }, TaskScheduler.Default);
        }
        void DropTiles()
        {
            generation++; detailQueue.Clear(); detailCache.Clear(); detailOrder.Clear();
            detailLayer.Children.Clear(); detailStatus.Text=""; detailDpi=0;
        }
        void ClearDetail()
        {
            detailDelay.Stop(); DropTiles(); RetirePipe(); detailFailed=false;
        }
        bool CanDetail()
        {
            return !closing && drawing!=null && drawing.DocumentKey!=null && !detailFailed &&
                active==null && files.Count>0 && window.WindowState!=WindowState.Minimized;
        }
        void ScheduleDetail()
        {
            if (!CanDetail()) return;
            generation++; detailQueue.Clear();
            detailDelay.Stop(); detailDelay.Start();
        }
        void PlanTiles()
        {
            if (!CanDetail() || picture.ActualWidth<=0 || picture.ActualHeight<=0) return;
            double w=picture.ActualWidth,h=picture.ActualHeight;
            Point p=viewport.TranslatePoint(new Point(),picture);
            var visible=new Rect(p,new Size(viewport.ViewportWidth,viewport.ViewportHeight));
            visible.Intersect(new Rect(0,0,w,h));
            if (visible.IsEmpty || visible.Width<=0 || visible.Height<=0) return;
            var visual=PresentationSource.FromVisual(window);
            double screen=visual==null ? 1 : visual.CompositionTarget.TransformToDevice.M11;
            double need=w*screen*72/drawing.WidthPoints;
            int cap=DpiOptions.Value(previewDpi);
            int dpi=Math.Min(cap>0?cap:1200,Math.Max(1,(int)Math.Ceiling(Math.Min(1200,need)*1.06)));
            bool low=PreviewCache.LowMemory;
            int slots=low?10:28;
            double baseDpi=drawing.Bitmap.PixelWidth*72/drawing.WidthPoints;
            var visibleBlocks=new List<Int32Rect>();
            int pw=0,ph=0;
            // Bound both the visible set and the retained cache, including edge tiles.
            while (dpi>baseDpi*1.12)
            {
                pw=ExportLayout.Pixels(drawing.WidthPoints*dpi/72);
                ph=ExportLayout.Pixels(drawing.HeightPoints*dpi/72);
                if (Math.Max(pw,ph)>1000000) { dpi=(int)(dpi*.8); continue; }
                int left=(int)(visible.Left/w*pw)/Side*Side,top=(int)(visible.Top/h*ph)/Side*Side;
                double right=visible.Right/w*pw,bottom=visible.Bottom/h*ph;
                if (Math.Ceiling((right-left)/Side)*Math.Ceiling((bottom-top)/Side)>slots)
                    { dpi=(int)(dpi*.85); continue; }
                for(int y=top;y<bottom && y<ph;y+=Side)
                    for(int x=left;x<right && x<pw;x+=Side)
                        visibleBlocks.Add(new Int32Rect(x,y,Math.Min(Side,pw-x),Math.Min(Side,ph-y)));
                break;
            }
            if (visibleBlocks.Count==0) { DropTiles(); RetirePipe(); return; }
            if (dpi!=detailDpi) DropTiles();
            detailDpi=dpi;detailWidth=pw;detailHeight=ph;
            detailLayer.Children.Clear(); detailQueue.Clear();
            double cx=(visible.Left+visible.Width/2)*pw/w,cy=(visible.Top+visible.Height/2)*ph/h;
            foreach(var r in visibleBlocks.OrderBy(r=>Math.Pow(r.X+r.Width*.5-cx,2)+Math.Pow(r.Y+r.Height*.5-cy,2)))
            {
                BitmapSource bitmap;
                if(detailCache.TryGetValue(r,out bitmap)) { Touch(r,bitmap,slots); ShowTile(r,bitmap); }
                else detailQueue.Enqueue(r);
            }
            while (detailOrder.Count>slots) EvictTile();
            ShowProgress(); FetchTiles();
        }

        void EvictTile()
        {
            detailCache.Remove(detailOrder.Last.Value); detailOrder.RemoveLast();
        }
        void Touch(Int32Rect r,BitmapSource bitmap,int slots)
        {
            detailOrder.Remove(r); detailOrder.AddFirst(r); detailCache[r]=bitmap;
            while(detailOrder.Count>slots) EvictTile();
        }
        void ShowTile(Int32Rect r, BitmapSource bitmap)
        {
            double sx=picture.ActualWidth/detailWidth,sy=picture.ActualHeight/detailHeight;
            var tile=new Image { Source=bitmap, Stretch=Stretch.Fill, Width=r.Width*sx, Height=r.Height*sy, IsHitTestVisible=false };
            Canvas.SetLeft(tile,r.X*sx); Canvas.SetTop(tile,r.Y*sy);
            detailLayer.Children.Add(tile);
        }
        void ShowProgress()
        {
            detailStatus.Text=(detailQueue.Count>0?Language.T("细化中","Refining"):Language.T("局部高清","Detail"))+" · "+detailDpi+" DPI";
        }
        async void FetchTiles()
        {
            if (fetching || !CanDetail() || detailQueue.Count==0) return;
            fetching=true;
            if (pipe==null) { pipe=new TilePipe(WorkingPath,drawing.DocumentKey);pipeLife=new CancellationTokenSource(); }
            var session=pipe;var life=pipeLife;
            detailIdle.Stop();
            try
            {
                while (session==pipe && detailQueue.Count>0 && CanDetail())
                {
                    int version=generation, w=detailWidth,h=detailHeight;
                    var r=detailQueue.Dequeue();
                    pendingTile=Task.Run(()=>session.Read(w,h,r,life.Token),life.Token);
                    var bitmap=await pendingTile;
                    pendingTile=null;
                    if (session!=pipe || generation!=version || !CanDetail()) continue;
                    Touch(r,bitmap,PreviewCache.LowMemory?10:28); ShowTile(r,bitmap); ShowProgress();
                }
            }
            catch(Exception)
            {
                if (session==pipe)
                {
                    DropTiles(); RetirePipe(); detailFailed=true;
                    detailStatus.Text=Language.T("已回退到整图预览","Full preview");
                }
            }
            finally
            {
                fetching=false;
                if (pipe==session) {
                    detailIdle.Interval=TimeSpan.FromSeconds(PreviewCache.LowMemory?5:20);
                    detailIdle.Start();
                }
                if (!closing && detailQueue.Count>0) FetchTiles();
            }
        }
    }
}
