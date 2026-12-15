using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EpsReader
{
    internal sealed partial class Reader
    {
        enum MarkType { Arrow, Box, Text, Ruler }
        sealed class Mark
        {
            public MarkType Type;
            public Point A, B;
            public Brush Ink;
            public string Text;
        }

        readonly Dictionary<string,List<Mark>> history = new Dictionary<string,List<Mark>>(StringComparer.OrdinalIgnoreCase);
        readonly Brush[] inks = { Brushes.Crimson, Brushes.RoyalBlue, Brushes.SeaGreen, Brushes.Black };
        ToggleButton annotate;
        ComboBox kind, ink;
        TextBox label;
        Border layer, draftLayer;
        TextBlock markHint;
        Mark draft;
        bool Marking { get { return annotate.IsChecked == true; } }
        List<Mark> Marks
        {
            get
            {
                List<Mark> items;
                return files.Count > 0 && history.TryGetValue(MarkKeyPath, out items) ? items : null;
            }
        }

        void InitMarks()
        {
            annotate = Find<ToggleButton>("Annotate");
            kind = Find<ComboBox>("MarkKind");
            ink = Find<ComboBox>("MarkColor");
            label = Find<TextBox>("MarkText");
            layer = Find<Border>("MarkLayer");
            draftLayer = Find<Border>("MarkDraft");
            markHint = Find<TextBlock>("MarkHint");
            annotate.Checked += delegate {
                selectArea.IsChecked = lensToggle.IsChecked = false;
                HideLens();
                picture.Cursor = Cursors.Cross;
                Find<Border>("MarkBar").Visibility = Visibility.Visible;
                Find<DockPanel>("ReadBar").Visibility = Visibility.Collapsed;
                Find<ToggleButton>("Reading").IsChecked = false;
                UpdateMarkButtons();
                DrawMarks();
            };
            annotate.Unchecked += delegate {
                CancelMark();
                if (!Selecting) picture.Cursor = null;
                Find<Border>("MarkBar").Visibility = Visibility.Collapsed;
                Find<DockPanel>("ReadBar").Visibility = Visibility.Visible;
                Find<ToggleButton>("Reading").IsChecked = true;
                UpdateMarkButtons();
                DrawMarks();
            };
            selectArea.Checked += delegate { annotate.IsChecked = false; };
            lensToggle.Checked += delegate { annotate.IsChecked = false; };
            kind.SelectionChanged += delegate {
                CancelMark();
                bool text = kind.SelectedIndex == (int)MarkType.Text;
                label.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
                if (text) { label.Focus(); label.SelectAll(); }
                DrawMarks();
            };
            copyDpi.SelectionChanged += delegate { DrawMarks(); };
            Find<Button>("UndoMark").Click += delegate { UndoMark(false); };
            Find<Button>("ClearMarks").Click += delegate { UndoMark(true); };
            Find<Button>("SaveMarks").Click += delegate { OutputMarks(true); };
            picture.MouseLeftButtonDown += (s,e) => {
                if (!Marking || drawing == null) return;
                e.Handled = true;
                if ((MarkType)kind.SelectedIndex == MarkType.Text && string.IsNullOrWhiteSpace(label.Text))
                {
                    label.Focus(); markHint.Text = Language.T("请先输入文字","Enter text first"); return;
                }
                picture.Focus();
                if (!picture.CaptureMouse()) return;
                BeginMark(PagePoint(e.GetPosition(picture)));
            };
            picture.MouseMove += (s,e) => {
                if (draft == null) return;
                draft.B = PagePoint(e.GetPosition(picture)); DrawDraft();
            };
            picture.MouseLeftButtonUp += (s,e) => {
                if (draft == null) return;
                EndMark(PagePoint(e.GetPosition(picture)));
                picture.ReleaseMouseCapture();
                e.Handled = true;
            };
            picture.LostMouseCapture += delegate { CancelMark(); };
        }

        void BeginMark(Point point)
        {
            draft = new Mark { A = point, B = point, Type = (MarkType)kind.SelectedIndex,
                Ink = inks[ink.SelectedIndex], Text = label.Text.Trim() };
            DrawDraft();
        }

        void EndMark(Point point)
        {
            if (draft == null) return;
            draft.B = point;
            double x = Math.Abs(point.X - draft.A.X) * picture.ActualWidth;
            double y = Math.Abs(point.Y - draft.A.Y) * picture.ActualHeight;
            if (draft.Type == MarkType.Text || (draft.Type == MarkType.Box ? Math.Min(x,y) : Math.Max(x,y)) >= 2)
            {
                if (Marks == null) history[MarkKeyPath] = new List<Mark>();
                Marks.Add(draft);
            }
            draft = null;
            DrawMarks(); UpdateMarkButtons();
        }

        void CancelMark()
        {
            if (draft == null) return;
            draft = null;
            if (picture.IsMouseCaptured) picture.ReleaseMouseCapture();
            DrawMarks();
        }

        void UndoMark(bool clear)
        {
            if (draft != null) { CancelMark(); return; }
            if (Marks == null) return;
            if (clear || Marks.Count == 1) history.Remove(MarkKeyPath);
            else Marks.RemoveAt(Marks.Count - 1);
            DrawMarks(); UpdateMarkButtons();
        }

        bool MarkKey(KeyEventArgs e, bool ctrl)
        {
            if (!Marking) return false;
            if (kind.IsDropDownOpen || ink.IsDropDownOpen) return true;
            if (e.Key == Key.Escape)
            {
                if (draft != null) CancelMark(); else annotate.IsChecked = false;
            }
            else if (ctrl && e.Key == Key.S) OutputMarks(true);
            else if (label.IsKeyboardFocusWithin) return true;
            else if (ctrl && e.Key == Key.Z) UndoMark(false);
            else if (!ctrl && (kind.IsKeyboardFocusWithin || ink.IsKeyboardFocusWithin)) return true;
            else return false;
            e.Handled = true; return true;
        }

        void UpdateMarkButtons()
        {
            bool ready = drawing != null;
            bool any = ready && Marks != null;
            annotate.IsEnabled = ready || Marking;
            annotate.Content = Language.T("标注与测量","Annotate") + (any ? " (" + Marks.Count + ")" : "");
            Find<Button>("UndoMark").IsEnabled = Find<Button>("ClearMarks").IsEnabled = any;
            Find<Button>("SaveMarks").IsEnabled = any && copying == null;
            if (Selecting) return;
            var copy = Find<Button>("Copy");
            copy.Content = Language.Label(Marking && any ? "复制标注图" : "复制图片");
            copy.ToolTip = Marking && any ? Language.T("复制带标注的图片（Ctrl+C）","Copy annotated image (Ctrl+C)") : Language.T("按指定 DPI 复制整张图（Ctrl+C）","Copy at selected DPI (Ctrl+C)");
        }

        string Distance(Mark m)
        {
            Vector d = m.B - m.A;
            var pt = new Vector(d.X * drawing.WidthPoints, d.Y * drawing.HeightPoints);
            int dpi = DpiOptions.Value(copyDpi);
            bool raster = drawing.SourceWidth > 0;
            double px = raster ? new Vector(d.X * drawing.SourceWidth, d.Y * drawing.SourceHeight).Length : pt.Length * dpi / 72;
            return string.Format("{0:0.##} mm  ·  {1:0.##} px{2}", pt.Length * 25.4 / 72, px, raster ? "" : " @" + dpi + " DPI");
        }

        static void Caption(DrawingContext dc, string text, Brush brush, Point p, double w, double h, bool center)
        {
            var font = new Typeface("Segoe UI, Microsoft YaHei UI");
            var words = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, 19, brush, 1.0);
            words.MaxTextWidth = Math.Max(1, w - 12);
            double bw = Math.Min(w, words.Width + 12), bh = Math.Min(h, words.Height + 6);
            double x = Math.Max(0, Math.Min(w - bw, p.X - (center ? bw / 2 : 0)));
            double y = Math.Max(0, Math.Min(h - bh, p.Y - (center ? bh + 5 : 0)));
            dc.DrawRoundedRectangle(Brushes.White, new Pen(brush, 1), new Rect(x,y,bw,bh), 4,4);
            dc.DrawText(words, new Point(x + 6, y + 3));
        }

        void PaintMark(DrawingContext dc, Mark m, double w, double h)
        {
            Point a = new Point(m.A.X * w, m.A.Y * h), b = new Point(m.B.X * w, m.B.Y * h);
            var pen = new Pen(m.Ink, 3);
            if (m.Type == MarkType.Box) { dc.DrawRectangle(null, pen, new Rect(a,b)); return; }
            if (m.Type == MarkType.Text) { Caption(dc, m.Text, m.Ink, a,w,h,false); return; }
            Vector unit = b - a;
            if (unit.Length < .001) return;
            double tip = Math.Min(18, unit.Length * .55);
            unit.Normalize();
            var side = new Vector(-unit.Y, unit.X);
            if (m.Type == MarkType.Ruler)
            {
                dc.DrawLine(pen, a,b);
                dc.DrawLine(pen, a-side*7, a+side*7);
                dc.DrawLine(pen, b-side*7, b+side*7);
                Caption(dc, Distance(m), m.Ink, a+(b-a)*.5,w,h,true);
                return;
            }
            Point root = b - unit*tip;
            dc.DrawLine(pen, a, root + unit*(tip*.2));
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(b,true,true);
                g.LineTo(root + side*(tip*.4),true,false);
                g.LineTo(root - side*(tip*.4),true,false);
            }
            dc.DrawGeometry(m.Ink,null,head);
        }

        // Keep the completed overlay frozen while only the active stroke changes.
        void DrawDraft()
        {
            draftLayer.Background = draft == null || drawing == null ? null : MakeOverlay(true);
            if (draft != null && draft.Type == MarkType.Ruler) markHint.Text = Distance(draft);
        }

        void DrawMarks()
        {
            if (!Marking || drawing == null) { layer.Background = draftLayer.Background = null; return; }
            string[] hints = { Language.T("拖动绘制箭头","Drag to draw an arrow"), Language.T("拖动绘制矩形","Drag to draw a rectangle"), Language.T("输入后单击放置","Type, then click to place"), Language.T("拖动测距 · 毫米与像素","Drag to measure in mm and pixels") };
            markHint.Text = hints[kind.SelectedIndex];
            markHint.ToolTip = Language.T("标注仅保留到退出软件。位图按原图像素及文件 DPI 估算毫米，文档按上方 DPI 换算像素。","Export annotations before closing. Bitmap measurements use source DPI. Document pixels use the selected DPI.");
            if (kind.SelectedIndex == (int)MarkType.Ruler && Marks != null && Marks[Marks.Count-1].Type == MarkType.Ruler)
                markHint.Text = Distance(Marks[Marks.Count-1]);
            layer.Background = Marks == null ? null : MakeOverlay(false);
            DrawDraft();
        }

        // A fixed viewbox keeps strokes and text proportional at every zoom and output resolution.
        DrawingBrush MakeOverlay(bool preview)
        {
            double k = 1000 / Math.Max(drawing.WidthPoints,drawing.HeightPoints);
            double w = drawing.WidthPoints*k, h = drawing.HeightPoints*k;
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                if (preview) PaintMark(dc,draft,w,h);
                else foreach (var mark in Marks) PaintMark(dc,mark,w,h);
            }
            var brush = new DrawingBrush(group) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0,0,w,h), Stretch = Stretch.Fill };
            brush.Freeze();
            return brush;
        }

        async void OutputMarks(bool save)
        {
            if (drawing == null || copying != null || Marks == null || draft != null || !Marking) return;
            string path = WorkingPath;
            int dpi = DpiOptions.Value(copyDpi);
            var overlay = (DrawingBrush)layer.Background;
            double pixels = drawing.SourceWidth > 0 ? (double)drawing.SourceWidth*drawing.SourceHeight :
                drawing.WidthPoints*drawing.HeightPoints*dpi*dpi/(72*72);
            if (pixels > 32000000)
            {
                status.Text = Language.T("标注图上限 3200 万像素，请降低文档 DPI 或缩小位图。","32 MP limit. Reduce document DPI or bitmap size."); return;
            }
            string target = save ? ImageOutput.Choose(window, Language.T("导出标注","Export annotations"), Language.T("_标注","_annotated"), true, files[index]) : null;
            if (save && target == null) return;
            var job = copying = new CancellationTokenSource();
            var token = job.Token;
            UpdateControls(); status.Text = Language.T("正在合成标注图…","Rendering annotations…");
            try
            {
                if (save)
                {
                    await Task.Run(() => ImageOutput.Save(target, temp => File.WriteAllBytes(temp,
                        MarkedPng(path,dpi,overlay,token)),token),token);
                    token.ThrowIfCancellationRequested();
                    status.Text = Language.T("已导出标注图 · ","Saved annotations · ") + target;
                }
                else
                {
                    var result = await Task.Run(() => new ClipboardPicture(MarkedPng(path,dpi,overlay,token),token),token);
                    token.ThrowIfCancellationRequested();
                    Clipboard.SetDataObject(result.ToDataObject(),true);
                    status.Text = Language.T("已复制标注图 · ","Copied annotations · ") + dpi + " DPI";
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!closing && !token.IsCancellationRequested) { status.Text = Language.T("标注输出失败 · ","Annotation export failed · ") + ex.Message; status.ToolTip = status.Text; } }
            finally { copying = null; job.Dispose(); if (!closing) UpdateControls(); }
        }

        static byte[] MarkedPng(string path, int dpi, DrawingBrush brush, CancellationToken token)
        {
            using (var work = new ScratchFolder())
            {
                string file = Path.Combine(work.Path,"original.png");
                FigureFiles.Export(path,file,new ExportOptions { Dpi = dpi },null,token);
                token.ThrowIfCancellationRequested();
                BitmapFrame source;
                using (var input = File.OpenRead(file))
                    source = BitmapFrame.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                int w = source.PixelWidth, h = source.PixelHeight;
                if ((long)w*h > 32000000 || w > 16384 || h > 16384)
                    throw new InvalidDataException(Language.T("标注图上限为 3200 万像素，单边不超过 16384 像素。","Annotated images must be under 32 MP and 16384 pixels per side."));
                var rect = new Rect(0,0,w,h);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawImage(source,rect);
                    dc.DrawRectangle(brush,null,rect);
                }
                var image = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                image.Render(visual);
                token.ThrowIfCancellationRequested();
                var data = new byte[w*h*4];
                image.CopyPixels(data,w*4,0);
                var encoded = BitmapSource.Create(w,h,dpi,dpi,PixelFormats.Pbgra32,null,data,w*4);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(encoded));
                using (var result = new MemoryStream())
                {
                    encoder.Save(result);
                    return result.ToArray();
                }
            }
        }
    }
}
