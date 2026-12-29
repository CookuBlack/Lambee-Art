// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-1E77-A92A-FD04  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SheepComfy.Plugin.Moss;

/// <summary>
/// 遮罩绘制窗口：支持滚轮缩放、中键平移、画笔涂抹与画笔框选（闭合区域自动填充）。
/// </summary>
public partial class MaskEditorWindow : Window
{
    private enum MaskTool { Brush, Lasso }

    private const double MinZoom = 0.05;
    private const double MaxZoom = 16.0;

    private readonly int _width;
    private readonly int _height;
    private readonly byte[] _mask;
    private readonly WriteableBitmap _overlay;

    private MaskTool _tool = MaskTool.Brush;
    private double _zoom = 1;
    private double _offsetX;
    private double _offsetY;

    private bool _drawing;
    private bool _panning;
    private Point _lastImagePoint;
    private Point _panStart;
    private double _panStartOffsetX;
    private double _panStartOffsetY;
    private readonly List<Point> _lassoPoints = new();

    /// <summary>点击「应用遮罩」后返回的新遮罩（与原图同尺寸，0–255）。</summary>
    public byte[]? ResultMask { get; private set; }

    public MaskEditorWindow(BitmapImage image, byte[]? initialMask)
    {
        InitializeComponent();

        _width = image.PixelWidth;
        _height = image.PixelHeight;
        _mask = new byte[_width * _height];
        if (initialMask is not null && initialMask.Length == _mask.Length)
            Buffer.BlockCopy(initialMask, 0, _mask, 0, _mask.Length);

        SourceImageView.Source = image;
        CanvasLayer.Width = _width;
        CanvasLayer.Height = _height;
        SourceImageView.Width = _width;
        SourceImageView.Height = _height;
        MaskOverlayView.Width = _width;
        MaskOverlayView.Height = _height;
        LassoCanvas.Width = _width;
        LassoCanvas.Height = _height;

        _overlay = new WriteableBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32, null);
        MaskOverlayView.Source = _overlay;

        Loaded += (_, _) =>
        {
            FitToViewport();
            UpdateOverlayRegion(0, 0, _width - 1, _height - 1);
            UpdateHint();
        };
        Closed += (_, _) =>
        {
            _drawing = false;
            _panning = false;
        };
    }

    // ===== 视图变换：缩放与平移 =====

    private void FitToViewport()
    {
        double vw = Viewport.ActualWidth;
        double vh = Viewport.ActualHeight;
        if (vw <= 0 || vh <= 0) return;

        double fit = Math.Min(vw / _width, vh / _height);
        _zoom = Math.Clamp(fit * 0.94, MinZoom, MaxZoom);
        _offsetX = (vw - _width * _zoom) / 2;
        _offsetY = (vh - _height * _zoom) / 2;
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        ZoomTransform.ScaleX = _zoom;
        ZoomTransform.ScaleY = _zoom;
        PanTransform.X = _offsetX;
        PanTransform.Y = _offsetY;
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
        LassoPreview.StrokeThickness = Math.Max(1.0, 2.0 / _zoom);
    }

    private void ZoomAt(Point viewportPoint, double factor)
    {
        double next = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(next - _zoom) < 1e-6) return;

        double imageX = (viewportPoint.X - _offsetX) / _zoom;
        double imageY = (viewportPoint.Y - _offsetY) / _zoom;
        _zoom = next;
        _offsetX = viewportPoint.X - imageX * _zoom;
        _offsetY = viewportPoint.Y - imageY * _zoom;
        ApplyTransform();
    }

    private Point ToImage(Point viewportPoint) =>
        new((viewportPoint.X - _offsetX) / _zoom, (viewportPoint.Y - _offsetY) / _zoom);

    private Point ClampToImage(Point p) =>
        new(Math.Clamp(p.X, 0, Math.Max(0, _width - 0.001)),
            Math.Clamp(p.Y, 0, Math.Max(0, _height - 0.001)));

    private bool IsInsideImage(Point p) =>
        p.X >= 0 && p.Y >= 0 && p.X < _width && p.Y < _height;

    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_drawing || _panning) return;
        ZoomAt(e.GetPosition(Viewport), e.Delta > 0 ? 1.15 : 1.0 / 1.15);
        e.Handled = true;
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) =>
        ZoomAt(new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2), 1.2);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) =>
        ZoomAt(new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2), 1.0 / 1.2);

    private void FitView_Click(object sender, RoutedEventArgs e) => FitToViewport();

    private void ActualSize_Click(object sender, RoutedEventArgs e)
    {
        double vw = Viewport.ActualWidth;
        double vh = Viewport.ActualHeight;
        _zoom = 1;
        _offsetX = (vw - _width) / 2;
        _offsetY = (vh - _height) / 2;
        ApplyTransform();
    }

    // ===== 鼠标绘制 / 平移 =====

    private void Viewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            _panning = true;
            _panStart = e.GetPosition(Viewport);
            _panStartOffsetX = _offsetX;
            _panStartOffsetY = _offsetY;
            Viewport.CaptureMouse();
            Viewport.Cursor = Cursors.SizeAll;
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || _drawing) return;
        var imagePoint = ToImage(e.GetPosition(Viewport));
        if (!IsInsideImage(imagePoint)) return;

        _drawing = true;
        _lastImagePoint = imagePoint;
        Viewport.CaptureMouse();

        if (_tool == MaskTool.Lasso)
        {
            _lassoPoints.Clear();
            _lassoPoints.Add(imagePoint);
            UpdateLassoPreview();
        }
        else
        {
            PaintStroke(imagePoint, imagePoint, BrushRadius(), IsErase);
        }
        e.Handled = true;
    }

    private void Viewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (_panning)
        {
            var p = e.GetPosition(Viewport);
            _offsetX = _panStartOffsetX + (p.X - _panStart.X);
            _offsetY = _panStartOffsetY + (p.Y - _panStart.Y);
            ApplyTransform();
            e.Handled = true;
            return;
        }

        if (!_drawing) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrawing();
            return;
        }

        var point = ClampToImage(ToImage(e.GetPosition(Viewport)));
        if (_tool == MaskTool.Lasso)
        {
            if ((point - _lassoPoints[^1]).LengthSquared < 0.35) return;
            _lassoPoints.Add(point);
            UpdateLassoPreview();
        }
        else
        {
            PaintStroke(_lastImagePoint, point, BrushRadius(), IsErase);
        }
        _lastImagePoint = point;
        e.Handled = true;
    }

    private void Viewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && _panning)
        {
            _panning = false;
            if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
            Viewport.Cursor = Cursors.Cross;
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || !_drawing) return;
        if (_tool == MaskTool.Lasso) FinishLasso();
        EndDrawing();
        e.Handled = true;
    }

    private void Viewport_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _drawing = false;
        _panning = false;
        _lassoPoints.Clear();
        LassoPreview.Points = new PointCollection();
        Viewport.Cursor = Cursors.Cross;
    }

    private void EndDrawing()
    {
        _drawing = false;
        _lassoPoints.Clear();
        LassoPreview.Points = new PointCollection();
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
        Viewport.Cursor = Cursors.Cross;
    }

    // ===== 工具状态 =====

    private bool IsErase => EraserToggle.IsChecked == true;

    private double BrushRadius() =>
        Math.Max(0.6, BrushSizeSlider.Value / 2.0 / Math.Max(_zoom, 0.0001));

    private void ToolRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _tool = LassoToolRadio.IsChecked == true ? MaskTool.Lasso : MaskTool.Brush;
        UpdateHint();
    }

    private void EraserToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateHint();
    }

    private void UpdateHint()
    {
        if (HintText is null) return;
        string action = _tool == MaskTool.Lasso
            ? (IsErase ? "画笔框选（擦除）：圈出封闭区域，松开后自动清除区域内遮罩" : "画笔框选：圈出封闭区域，松开后自动填充该区域")
            : (IsErase ? "画笔涂抹（擦除）：按住左键擦除已有遮罩" : "画笔涂抹：按住左键涂抹需要修复的区域");
        HintText.Text = $"滚轮缩放 · 按住中键拖动平移 · {action}";
    }

    // ===== 遮罩绘制 =====

    private void UpdateLassoPreview()
    {
        var points = new PointCollection(_lassoPoints);
        if (_lassoPoints.Count > 2) points.Add(_lassoPoints[0]);
        LassoPreview.Points = points;
        LassoPreview.StrokeThickness = Math.Max(1.0, 2.0 / _zoom);
    }

    private void FinishLasso()
    {
        if (_lassoPoints.Count >= 3)
        {
            var pts = _lassoPoints.ToList();
            FillPolygon(pts, IsErase);
        }
        _lassoPoints.Clear();
        LassoPreview.Points = new PointCollection();
    }

    private void PaintStroke(Point from, Point to, double radius, bool erase, bool updateOverlay = true)
    {
        int w = _width;
        int h = _height;
        double dxTotal = to.X - from.X;
        double dyTotal = to.Y - from.Y;
        double distance = Math.Sqrt(dxTotal * dxTotal + dyTotal * dyTotal);
        int steps = Math.Max(1, (int)Math.Ceiling(distance / Math.Max(1.0, radius * 0.5)));

        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int i = 0; i <= steps; i++)
        {
            double t = steps == 0 ? 0 : (double)i / steps;
            double cx = from.X + dxTotal * t;
            double cy = from.Y + dyTotal * t;
            int x0 = Math.Max(0, (int)Math.Floor(cx - radius));
            int x1 = Math.Min(w - 1, (int)Math.Ceiling(cx + radius));
            int y0 = Math.Max(0, (int)Math.Floor(cy - radius));
            int y1 = Math.Min(h - 1, (int)Math.Ceiling(cy + radius));
            double r2 = radius * radius;
            double soft = Math.Max(1.0, radius * 0.25);

            for (int y = y0; y <= y1; y++)
            {
                double dy = y + 0.5 - cy;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    double dx = x + 0.5 - cx;
                    double d2 = dx * dx + dy * dy;
                    if (d2 > r2) continue;

                    if (erase)
                    {
                        if (_mask[row + x] == 0) continue;
                        _mask[row + x] = 0;
                    }
                    else
                    {
                        double d = Math.Sqrt(d2);
                        byte target = (byte)Math.Round(Math.Clamp((radius - d) / soft, 0, 1) * 255);
                        if (target <= _mask[row + x]) continue;
                        _mask[row + x] = target;
                    }

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < 0) return;
        if (updateOverlay) UpdateOverlayRegion(minX, minY, maxX, maxY);
    }

    /// <summary>把闭合折线按扫描线填充进遮罩（画笔框选）。</summary>
    private void FillPolygon(List<Point> pts, bool erase)
    {
        int n = pts.Count;
        if (n < 3) return;

        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        foreach (var p in pts)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }

        int yStart = Math.Max(0, (int)Math.Floor(minY));
        int yEnd = Math.Min(_height - 1, (int)Math.Ceiling(maxY));
        var xs = new List<double>(16);

        for (int y = yStart; y <= yEnd; y++)
        {
            double sy = y + 0.5;
            xs.Clear();
            for (int i = 0; i < n; i++)
            {
                var p1 = pts[i];
                var p2 = pts[(i + 1) % n];
                if ((p1.Y <= sy && p2.Y > sy) || (p2.Y <= sy && p1.Y > sy))
                {
                    double t = (sy - p1.Y) / (p2.Y - p1.Y);
                    xs.Add(p1.X + t * (p2.X - p1.X));
                }
            }
            if (xs.Count < 2) continue;
            xs.Sort();

            int row = y * _width;
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int xa = Math.Max(0, (int)Math.Ceiling(xs[k] - 0.5));
                int xb = Math.Min(_width - 1, (int)Math.Floor(xs[k + 1] - 0.5));
                for (int x = xa; x <= xb; x++)
                    _mask[row + x] = erase ? (byte)0 : (byte)255;
            }
        }

        // 沿闭合边界再描一圈，避免细长区域漏填
        double edgeRadius = Math.Max(0.8, 1.5 / Math.Max(_zoom, 0.0001));
        for (int i = 0; i < n; i++)
            PaintStroke(pts[i], pts[(i + 1) % n], edgeRadius, erase, updateOverlay: false);

        int x0 = Math.Max(0, (int)Math.Floor(minX) - 2);
        int y0 = Math.Max(0, (int)Math.Floor(minY) - 2);
        int x1 = Math.Min(_width - 1, (int)Math.Ceiling(maxX) + 2);
        int y1 = Math.Min(_height - 1, (int)Math.Ceiling(maxY) + 2);
        if (x1 >= x0 && y1 >= y0) UpdateOverlayRegion(x0, y0, x1, y1);
    }

    private void UpdateOverlayRegion(int minX, int minY, int maxX, int maxY)
    {
        int rw = maxX - minX + 1;
        int rh = maxY - minY + 1;
        if (rw <= 0 || rh <= 0) return;

        var region = new byte[rw * rh * 4];
        int w = _width;
        for (int y = 0; y < rh; y++)
        {
            int my = minY + y;
            for (int x = 0; x < rw; x++)
            {
                byte m = _mask[my * w + minX + x];
                if (m == 0) continue;
                byte a = (byte)(m * 0.55);
                int di = (y * rw + x) * 4;
                // Pbgra32：预乘 alpha 的珊瑚红遮罩
                region[di] = (byte)(66 * a / 255);
                region[di + 1] = (byte)(100 * a / 255);
                region[di + 2] = (byte)(245 * a / 255);
                region[di + 3] = a;
            }
        }
        _overlay.WritePixels(new Int32Rect(minX, minY, rw, rh), region, rw * 4, 0);
    }

    private void ClearMask_Click(object sender, RoutedEventArgs e)
    {
        Array.Clear(_mask, 0, _mask.Length);
        var zeros = new byte[_width * _height * 4];
        _overlay.WritePixels(new Int32Rect(0, 0, _width, _height), zeros, _width * 4, 0);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        ResultMask = (byte[])_mask.Clone();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
