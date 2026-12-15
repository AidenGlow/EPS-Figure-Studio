using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;

namespace EpsReader
{
    internal sealed partial class Reader
    {
        ToggleButton selectArea;
        Button saveArea;
        Rectangle selectionBox;
        readonly Rectangle[] grips = new Rectangle[8];
        readonly Point[] anchors = {new Point(0,0), new Point(.5,0), new Point(1,0), new Point(1,.5),
            new Point(1,1), new Point(.5,1), new Point(0,1), new Point(0,.5)};
        readonly Cursor[] cursors = { Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE,
            Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE };
        Rect? originalSelection;
        int grip;
        const int Move = -2, Create = -1;
        Point? selectionStart;
        Rect? selection; // Fraction of the full page, independent of scrolling and zoom.
        bool Selecting { get { return selectArea.IsChecked == true; } }

        void InitSelection()
        {
            selectArea = Find<ToggleButton>("SelectArea");
            saveArea = Find<Button>("SaveArea");
            selectionBox = Find<Rectangle>("SelectionBox");
            var overlay = (Canvas)selectionBox.Parent;
            for (int i = 0; i < grips.Length; i++)
            {
                grips[i] = new Rectangle { Width = 9, Height = 9, RadiusX = 2, RadiusY = 2,
                    Stroke = selectionBox.Stroke, StrokeThickness = 1.5, Fill = System.Windows.Media.Brushes.White,
                    Visibility = Visibility.Collapsed };
                overlay.Children.Add(grips[i]);
            }
            selectArea.Checked += delegate { SetSelectionMode(true); };
            selectArea.Unchecked += delegate { SetSelectionMode(false); };
            saveArea.Click += delegate { OutputPicture(true); };
            picture.SizeChanged += delegate { DrawSelection(); };
            picture.MouseLeftButtonDown += (sender, e) => {
                if (!Selecting || drawing == null || !picture.CaptureMouse()) return;
                var p = e.GetPosition(picture);
                grip = HitTestSelection(p);
                originalSelection = selection;
                selectionStart = PagePoint(p);
                if (grip == Create) selection = null;
                picture.Focus();
                DrawSelection(); UpdateControls(); e.Handled = true;
            };
            picture.MouseMove += (sender, e) => {
                if (!Selecting) return;
                if (selectionStart.HasValue) SetSelectionEnd(e.GetPosition(picture));
                else
                {
                    int hit = HitTestSelection(e.GetPosition(picture));
                    picture.Cursor = hit == Move ? Cursors.SizeAll : hit == Create ? Cursors.Cross : cursors[hit];
                }
            };
            picture.MouseLeftButtonUp += (sender, e) => {
                if (!selectionStart.HasValue) return;
                SetSelectionEnd(e.GetPosition(picture));
                if (grip == Create && (selection.Value.Width * picture.ActualWidth < 2 || selection.Value.Height * picture.ActualHeight < 2))
                    selection = null;
                selectionStart = null;
                picture.ReleaseMouseCapture();
                DrawSelection(); UpdateControls(); ReportSelection(); e.Handled = true;
            };
            picture.LostMouseCapture += delegate {
                if (!selectionStart.HasValue) return;
                selectionStart = null; selection = originalSelection;
                DrawSelection(); UpdateControls(); ReportSelection();
            };
        }

        void SetSelectionMode(bool enabled)
        {
            selectionStart = null; selection = null;
            if (picture.IsMouseCaptured) picture.ReleaseMouseCapture();
            if (enabled) { lensToggle.IsChecked = false; HideLens(); }
            picture.Cursor = enabled ? Cursors.Cross : null;
            saveArea.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            var copy = Find<Button>("Copy");
            copy.Content = enabled ? Language.T("复制选区","Copy selection") : "复制图片";
            copy.ToolTip = enabled ? Language.T("按右侧 DPI 复制选区（Ctrl+C）","Copy selection at selected DPI (Ctrl+C)") : Language.T("按指定 DPI 复制整张图（Ctrl+C）","Copy image at selected DPI (Ctrl+C)");
            DrawSelection(); UpdateControls();
            if (enabled) ReportSelection();
            else if (drawing != null) status.Text = previewStatus;
        }

        Point PagePoint(Point p)
        {
            return new Point(Math.Max(0, Math.Min(1, p.X / picture.ActualWidth)),
                             Math.Max(0, Math.Min(1, p.Y / picture.ActualHeight)));
        }

        int HitTestSelection(Point point)
        {
            if (!selection.HasValue) return Create;
            double nearest = double.MaxValue;
            int hit = Create;
            for (int i = 0; i < grips.Length; i++)
            {
                double dx = Math.Abs(point.X - Canvas.GetLeft(grips[i]) - 4.5);
                double dy = Math.Abs(point.Y - Canvas.GetTop(grips[i]) - 4.5);
                if (dx <= 6 && dy <= 6 && dx + dy < nearest) { nearest = dx + dy; hit = i; }
            }
            if (hit >= 0) return hit;
            return selection.Value.Contains(PagePoint(point)) ? Move : Create;
        }

        static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(max, value)); }

        static Rect MoveWithinPage(Rect area, Vector delta)
        {
            area.X = Clamp(area.Left + delta.X, 0, 1 - area.Width);
            area.Y = Clamp(area.Top + delta.Y, 0, 1 - area.Height);
            return area;
        }

        void SetSelectionEnd(Point point)
        {
            Point p = PagePoint(point);
            if (grip == Create) selection = new Rect(selectionStart.Value, p);
            else if (grip == Move) selection = MoveWithinPage(originalSelection.Value, p - selectionStart.Value);
            else
            {
                Rect r = originalSelection.Value;
                Point anchor = anchors[grip];
                Vector delta = p - selectionStart.Value;
                double dw = Math.Min(r.Width, 2 / picture.ActualWidth), dh = Math.Min(r.Height, 2 / picture.ActualHeight);
                double left = anchor.X == 0 ? Clamp(r.Left + delta.X, 0, r.Right - dw) : r.Left;
                double right = anchor.X == 1 ? Clamp(r.Right + delta.X, r.Left + dw, 1) : r.Right;
                double top = anchor.Y == 0 ? Clamp(r.Top + delta.Y, 0, r.Bottom - dh) : r.Top;
                double bottom = anchor.Y == 1 ? Clamp(r.Bottom + delta.Y, r.Top + dh, 1) : r.Bottom;
                selection = new Rect(new Point(left, top), new Point(right, bottom));
            }
            DrawSelection(); ReportSelection();
        }

        bool NudgeSelection(Key key)
        {
            if (!Selecting || !selection.HasValue || selectionStart.HasValue || previewDpi.IsDropDownOpen || copyDpi.IsDropDownOpen) return false;
            int x = key == Key.Left ? -1 : key == Key.Right ? 1 : 0;
            int y = key == Key.Up ? -1 : key == Key.Down ? 1 : 0;
            if (x == 0 && y == 0) return false;
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
            double dpi = DpiOptions.Value(copyDpi);
            double width = drawing.SourceWidth > 0 ? drawing.SourceWidth : drawing.WidthPoints * dpi / 72;
            double height = drawing.SourceHeight > 0 ? drawing.SourceHeight : drawing.HeightPoints * dpi / 72;
            selection = MoveWithinPage(selection.Value, new Vector(step * x / width, step * y / height));
            DrawSelection(); ReportSelection();
            return true;
        }

        void DrawSelection()
        {
            selectionBox.Visibility = selection.HasValue ? Visibility.Visible : Visibility.Collapsed;
            foreach (var handle in grips) handle.Visibility = selectionBox.Visibility;
            if (!selection.HasValue) return;
            Rect r = selection.Value;
            Canvas.SetLeft(selectionBox, r.Left * picture.ActualWidth);
            Canvas.SetTop(selectionBox, r.Top * picture.ActualHeight);
            selectionBox.Width = r.Width * picture.ActualWidth;
            selectionBox.Height = r.Height * picture.ActualHeight;
            for (int i = 0; i < grips.Length; i++)
            {
                Canvas.SetLeft(grips[i], (r.Left + anchors[i].X * r.Width) * picture.ActualWidth - 4.5);
                Canvas.SetTop(grips[i], (r.Top + anchors[i].Y * r.Height) * picture.ActualHeight - 4.5);
            }
        }

        void ReportSelection()
        {
            if (!Selecting || drawing == null) return;
            if (!selection.HasValue) { status.Text = Language.T("拖动框选，方向键微调，Esc 退出","Drag to select. Nudge with arrows. Esc to exit."); return; }
            double dpi = DpiOptions.Value(copyDpi);
            if (drawing.SourceWidth > 0)
            {
                var area = RasterPage.Region(drawing.SourceWidth, drawing.SourceHeight, selection);
                status.Text = string.Format(Language.T("选区 {0} × {1} px · {2} DPI","Selection {0} × {1} px · {2} DPI"), area.Width, area.Height, dpi);
                return;
            }
            status.Text = string.Format(Language.T("选区 {0} × {1} 像素 · {2} DPI","Selection {0} × {1} px · {2} DPI"),
                ExportLayout.Pixels(selection.Value.Width * drawing.WidthPoints * dpi / 72),
                ExportLayout.Pixels(selection.Value.Height * drawing.HeightPoints * dpi / 72), dpi);
        }
    }
}
