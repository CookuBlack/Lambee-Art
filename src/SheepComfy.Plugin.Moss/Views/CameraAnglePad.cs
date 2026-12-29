// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-1E77-8A72-B142  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SheepComfy.Plugin.Moss;

/// <summary>
/// 轻量 3D 机位与人体朝向控制台：纯 DrawingContext 软件 3D 透视绘制，不依赖 3D 引擎或图片资源。
/// 人体为带光照的体积网格，站在透视转台上；摄像机绕人体在 3D 轨道上环绕并带视锥。
/// 左键拖动人体 = 转身；左键拖动相机或空白处 = 环绕机位；右键拖动任意处 = 环绕机位；
/// 滚轮调整镜头远近，按住 Shift 拖动可精细微调，按 R / Home 复位。
/// </summary>
public sealed class CameraAnglePad : FrameworkElement
{
    private const double MinElevation = -90;
    private const double MaxElevation = 90;

    // 固定观察视角：略微俯视的透视投影，让转台与人体呈现真实纵深
    private const double ViewPitchDeg = 14.0;
    private const double EyeDistance = 4.2;
    private const double BodyHeightWorld = 1.74;
    private const int ToneLevels = 12;

    public static readonly DependencyProperty AzimuthProperty = DependencyProperty.Register(
        nameof(Azimuth), typeof(double), typeof(CameraAnglePad),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((CameraAnglePad)d).InvalidateVisual(), (d, v) => Normalize((double)v)));

    public static readonly DependencyProperty ElevationProperty = DependencyProperty.Register(
        nameof(Elevation), typeof(double), typeof(CameraAnglePad),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((CameraAnglePad)d).InvalidateVisual(),
            (d, v) => Math.Clamp(double.IsNaN((double)v) ? 0 : (double)v, MinElevation, MaxElevation)));

    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(CameraAnglePad),
        new FrameworkPropertyMetadata(5.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((CameraAnglePad)d).InvalidateVisual(),
            (d, v) => Math.Clamp(double.IsNaN((double)v) ? 5 : (double)v, 0, 10)));

    /// <summary>主体朝向：0° 面向 0° 机位，180° 背对 0° 机位，可拖动人台自由旋转。</summary>
    public static readonly DependencyProperty SubjectYawProperty = DependencyProperty.Register(
        nameof(SubjectYaw), typeof(double), typeof(CameraAnglePad),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((CameraAnglePad)d).InvalidateVisual(), (d, v) => Normalize((double)v)));

    // 相机把手始终绘制在最上层，优先级高于人体；其余位置再按人体投影骨架命中
    private const double CameraHitRadius = 21;
    private const double FineDragScale = 0.3;
    private const double BodyDragScale = 1.12;
    private const double ElevationDragScale = 0.86;

    public double Azimuth
    {
        get => (double)GetValue(AzimuthProperty);
        set => SetValue(AzimuthProperty, value);
    }

    public double Elevation
    {
        get => (double)GetValue(ElevationProperty);
        set => SetValue(ElevationProperty, value);
    }

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public double SubjectYaw
    {
        get => (double)GetValue(SubjectYawProperty);
        set => SetValue(SubjectYawProperty, value);
    }

    private enum DragMode { None, Camera, Body }

    private DragMode _dragMode = DragMode.None;
    private DragMode _hoverMode = DragMode.None;
    private MouseButton _dragButton = MouseButton.Left;
    private Point _dragLast;
    private double _dragStartAzimuth, _dragStartElevation, _dragStartSubjectYaw;

    // 上一次绘制得到的可点击几何，用于人体 / 机位命中判断
    private Point _camPoint;
    private double _camHitRadius = 24;
    private readonly List<BodyHitSegment> _bodyHitSegments = new(14);
    private bool _hasGeometry;

    private readonly struct BodyHitSegment
    {
        public readonly Point A, B;
        public readonly double Radius;

        public BodyHitSegment(Point a, Point b, double radius)
        {
            A = a;
            B = b;
            Radius = radius;
        }
    }

    public CameraAnglePad()
    {
        Cursor = Cursors.SizeAll;
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => InvalidateVisual();
        SizeChanged += (_, _) => InvalidateVisual();
        MouseLeftButtonDown += OnMouseDown;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonDown += OnRightMouseDown;
        MouseRightButtonUp += OnMouseUp;
        MouseMove += OnMouseMove;
        MouseLeave += (_, _) =>
        {
            if (_dragMode == DragMode.None && _hoverMode != DragMode.None)
            {
                _hoverMode = DragMode.None;
                UpdateCursor();
                InvalidateVisual();
            }
        };
        LostMouseCapture += (_, _) =>
        {
            _dragMode = DragMode.None;
            _hoverMode = DragMode.None;
            UpdateCursor();
            InvalidateVisual();
        };
        MouseWheel += OnMouseWheel;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1.0 : 5.0;
        switch (e.Key)
        {
            case Key.Left:
                Azimuth = Normalize(Azimuth - step);
                e.Handled = true;
                break;
            case Key.Right:
                Azimuth = Normalize(Azimuth + step);
                e.Handled = true;
                break;
            case Key.Up:
                Elevation = Math.Clamp(Elevation + step, MinElevation, MaxElevation);
                e.Handled = true;
                break;
            case Key.Down:
                Elevation = Math.Clamp(Elevation - step, MinElevation, MaxElevation);
                e.Handled = true;
                break;
            case Key.Home:
            case Key.R:
                if (_dragMode != DragMode.None) return;
                ResetAll();
                e.Handled = true;
                break;
            case Key.Escape:
                if (_dragMode == DragMode.None) break;
                Azimuth = _dragStartAzimuth;
                Elevation = _dragStartElevation;
                SubjectYaw = _dragStartSubjectYaw;
                EndDrag(applySnap: false);
                e.Handled = true;
                break;
        }
    }

    private void ResetAll()
    {
        Azimuth = 0;
        Elevation = 0;
        Zoom = 5;
        SubjectYaw = 0;
    }

    private static double Normalize(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
        var v = value % 360;
        if (v < 0) v += 360;
        return v;
    }

    private static double SignedDelta(double value, double reference) =>
        (Normalize(value) - Normalize(reference) + 540) % 360 - 180;

    private static double SnapYaw(double yaw)
    {
        // 仅在松手时吸附到正面 / 背面，拖动过程中保持连续，避免经过 0° / 180° 时出现“粘住”的死区
        if (Math.Abs(SignedDelta(yaw, 0)) <= 4.0) return 0;
        if (Math.Abs(SignedDelta(yaw, 180)) <= 4.0) return 180;
        return yaw;
    }

    private DragMode HitTestMode(Point p)
    {
        // 每次命中判断都用当前角度实时重算投影几何，避免拖动松手后立刻再点时用到上一帧的旧位置
        UpdateHitGeometry();
        if (!_hasGeometry) return DragMode.None;
        // 相机图标永远在最上层：直接点在相机上时优先拖相机，不会被人台“抢走”
        if ((p - _camPoint).Length <= _camHitRadius) return DragMode.Camera;
        // 人体按投影后的骨架胶囊命中：头、躯干、双臂、双腿都能稳定抓住；周围空白区域仍可环绕机位
        for (var i = 0; i < _bodyHitSegments.Count; i++)
        {
            var seg = _bodyHitSegments[i];
            if (DistanceToSegment(p, seg.A, seg.B) <= seg.Radius) return DragMode.Body;
        }
        return DragMode.None;
    }

    /// <summary>按当前机位 / 人体朝向重算屏幕投影骨架与相机把手命中区。</summary>
    private void UpdateHitGeometry()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 80 || h < 80)
        {
            _hasGeometry = false;
            return;
        }

        var view = new View3D(w * 0.5, h);
        var ppu = view.Ppu;
        var ringR = Math.Min(0.95, Math.Max(0.58, (w * 0.5 - 28) / ppu));

        var az = Azimuth * Math.PI / 180.0;
        var el = Elevation * Math.PI / 180.0;
        var yaw = SubjectYaw * Math.PI / 180.0;
        var sinEl = Math.Sin(el);
        var cosEl = Math.Cos(el);

        var camX = ringR * cosEl * Math.Sin(az);
        var camZ = ringR * cosEl * Math.Cos(az);
        var camY = 0.42 + (sinEl >= 0 ? sinEl * 1.42 : sinEl * 0.34);
        var camPos = new Vec3(camX, camY, camZ);
        _camPoint = view.Project(camPos, out var camDepth);
        var cameraBehind = camDepth < -0.04;
        var camScale = CameraMarkerScale(camDepth);
        var camHandleScale = cameraBehind ? Math.Max(camScale, 0.95) : camScale;
        _camHitRadius = Math.Max(CameraHitRadius, 20.5 * camHandleScale + 4.0);

        _bodyHitSegments.Clear();
        void AddBone(Vec3 a, Vec3 b, double worldRadius, double pad)
        {
            _bodyHitSegments.Add(new BodyHitSegment(
                view.Project(RotateY(a, yaw)),
                view.Project(RotateY(b, yaw)),
                worldRadius * ppu + pad));
        }

        // 躯干 + 头
        AddBone(new Vec3(0, 0.88, 0), new Vec3(0, 1.46, 0), 0.205, 4);
        AddBone(new Vec3(0, 1.61, 0), new Vec3(0, 1.61, 0), 0.135, 4);
        // 双臂（肩 → 肘 → 腕 → 手）
        foreach (var side in new[] { -1.0, 1.0 })
        {
            AddBone(new Vec3(side * 0.195, 1.42, 0), new Vec3(side * 0.285, 1.17, 0.025), 0.068, 5);
            AddBone(new Vec3(side * 0.285, 1.17, 0.025), new Vec3(side * 0.328, 0.92, 0.055), 0.060, 5);
            AddBone(new Vec3(side * 0.328, 0.92, 0.055), new Vec3(side * 0.330, 0.878, 0.066), 0.064, 5);
        }
        // 双腿（髋 → 膝 → 踝 → 脚掌）
        foreach (var side in new[] { -1.0, 1.0 })
        {
            AddBone(new Vec3(side * 0.090, 0.93, 0), new Vec3(side * 0.108, 0.50, 0.02), 0.088, 4);
            AddBone(new Vec3(side * 0.108, 0.50, 0.02), new Vec3(side * 0.112, 0.09, -0.005), 0.074, 4);
            AddBone(new Vec3(side * 0.112, 0.09, -0.005), new Vec3(side * 0.114, 0.045, 0.070), 0.078, 4);
        }
        _hasGeometry = true;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        var len2 = ab.X * ab.X + ab.Y * ab.Y;
        if (len2 < 1e-6) return (p - a).Length;
        var t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len2, 0, 1);
        var proj = new Point(a.X + ab.X * t, a.Y + ab.Y * t);
        return (p - proj).Length;
    }

    private void UpdateCursor()
    {
        var active = _dragMode != DragMode.None ? _dragMode : _hoverMode;
        Cursor = active == DragMode.Body ? Cursors.SizeWE : Cursors.SizeAll;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode != DragMode.None) return;
        Focus();
        // 不再用双击复位：连续快速抓取人体/机位时容易误触发；复位请用“复位”按钮或按 R / Home
        var p = e.GetPosition(this);
        // 左键拖人体 = 转身；拖相机图标或空白处 = 环绕机位
        _dragMode = HitTestMode(p) == DragMode.Body ? DragMode.Body : DragMode.Camera;
        _dragButton = MouseButton.Left;
        BeginDrag(p);
        e.Handled = true;
    }

    private void OnRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode != DragMode.None) return;
        // 右键拖动任意位置都可以环绕机位（包括从人体上方起手），方便在人体挡住机位时操作
        Focus();
        _dragMode = DragMode.Camera;
        _dragButton = MouseButton.Right;
        BeginDrag(e.GetPosition(this));
        e.Handled = true;
    }

    private void BeginDrag(Point p)
    {
        _dragLast = p;
        _dragStartAzimuth = Azimuth;
        _dragStartElevation = Elevation;
        _dragStartSubjectYaw = SubjectYaw;
        _hoverMode = DragMode.None;
        CaptureMouse();
        // CaptureMouse 失败时再显式请求元素级捕获，防止拖出控件边界后丢失跟随
        if (!IsMouseCaptured) Mouse.Capture(this, CaptureMode.Element);
        UpdateCursor();
        InvalidateVisual();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_dragMode == DragMode.None)
        {
            var hit = HitTestMode(p);
            if (hit != _hoverMode)
            {
                _hoverMode = hit;
                UpdateCursor();
                InvalidateVisual();
            }
            return;
        }

        var pressed = _dragButton == MouseButton.Left
            ? e.LeftButton == MouseButtonState.Pressed
            : e.RightButton == MouseButtonState.Pressed;
        if (!pressed)
        {
            EndDrag();
            return;
        }

        var dx = p.X - _dragLast.X;
        var dy = p.Y - _dragLast.Y;
        _dragLast = p;
        var fine = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? FineDragScale : 1.0;
        // 以控件宽度换算灵敏度：横拖满一整个控件宽度约旋转 180°，可控且不飘
        var degPerPx = 180.0 / Math.Max(240.0, ActualWidth);

        if (_dragMode == DragMode.Body)
        {
            SubjectYaw = Normalize(SubjectYaw + dx * degPerPx * BodyDragScale * fine);
        }
        else
        {
            Azimuth = Normalize(Azimuth + dx * degPerPx * fine);
            Elevation = Math.Clamp(Elevation - dy * degPerPx * ElevationDragScale * fine, MinElevation, MaxElevation);
        }
        e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        if (e.ChangedButton != _dragButton) return;
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag(bool applySnap = true)
    {
        var wasBody = _dragMode == DragMode.Body;
        _dragMode = DragMode.None;
        _hoverMode = DragMode.None;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (applySnap && wasBody)
            SubjectYaw = SnapYaw(SubjectYaw);
        UpdateCursor();
        InvalidateVisual();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var step = Math.Sign(e.Delta) * 0.45;
        Zoom = Math.Clamp(Zoom + step, 0, 10);
        e.Handled = true;
    }

    // ==================== 软件 3D 透视绘制 ====================

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 80 || h < 80) return;

        // 铺满整个控件的透明命中层：FrameworkElement 默认只在有绘制内容处响应鼠标，
        // 不铺底会导致点击/拖动空白区域时事件穿透到外层，无法环绕机位
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        var fg = ThemeBrush("TextSecondary", Color.FromRgb(0xA8, 0xA8, 0xB0));
        var accent = TryFindResource("BrandRed") as Brush ?? ThemeBrush("Accent", Color.FromRgb(0xE1, 0x4B, 0x45));
        var stage = ThemeBrush("PanelBackgroundAlt", Color.FromRgb(0x2E, 0x2E, 0x2E));
        var fgColor = (fg as SolidColorBrush)?.Color ?? Color.FromRgb(0xA8, 0xA8, 0xB0);
        var accentColor = (accent as SolidColorBrush)?.Color ?? Color.FromRgb(0xE1, 0x4B, 0x45);
        var stageColor = (stage as SolidColorBrush)?.Color ?? Color.FromRgb(0x2E, 0x2E, 0x2E);

        var view = new View3D(w * 0.5, h);
        var ppu = view.Ppu;
        var ringR = Math.Min(0.95, Math.Max(0.58, (w * 0.5 - 28) / ppu));

        var az = Azimuth * Math.PI / 180.0;
        var el = Elevation * Math.PI / 180.0;
        var yaw = SubjectYaw * Math.PI / 180.0;
        var sinEl = Math.Sin(el);
        var cosEl = Math.Cos(el);

        // 机位在 3D 轨道上：水平绕人体一周，俯仰时向上可升过头顶、向下可贴近地面
        var camX = ringR * cosEl * Math.Sin(az);
        var camZ = ringR * cosEl * Math.Cos(az);
        var camY = 0.42 + (sinEl >= 0 ? sinEl * 1.42 : sinEl * 0.34);
        var camPos = new Vec3(camX, camY, camZ);
        var targetWorld = new Vec3(0, 1.02, 0);
        var camScreen = view.Project(camPos, out var camDepth);
        var targetScreen = view.Project(targetWorld);

        var cameraBehind = camDepth < -0.04;
        var camActive = _dragMode == DragMode.Camera || (_dragMode == DragMode.None && _hoverMode == DragMode.Camera);
        var bodyActive = _dragMode == DragMode.Body || (_dragMode == DragMode.None && _hoverMode == DragMode.Body);

        var gridPen = FrozenPen(WithAlpha(fgColor, 0x48), 1.0);
        var faintPen = FrozenPen(WithAlpha(fgColor, 0x22), 1.0);
        var tickPen = FrozenPen(WithAlpha(fgColor, 0x3E), 1.0);
        var dashedPen = FrozenPen(WithAlpha(fgColor, 0x40), 1.0, new DashStyle(new[] { 3.0, 3.0 }, 0));
        var accentBrush = WithAlpha(accentColor, 0xE8);
        var accentPen = FrozenPen(WithAlpha(accentColor, 0xC8), 1.25);

        // 1) 透视地面：轨道圆环、刻度、转台
        DrawGroundStage(dc, view, ringR, fgColor, accentColor, bodyActive, yaw, gridPen, faintPen, tickPen, dashedPen, accentBrush, accentPen);

        // 2) 升降轨道参考弧（当前机位方位所在竖直平面）
        DrawElevationGuide(dc, view, ringR, az, camActive, accentColor);

        // 3) 机位到地面的垂线与视锥（始终在人体下方/周围，避免遮挡人物识别）
        var camGround = new Vec3(camX, 0.01, camZ);
        var camGroundScreen = view.Project(camGround);
        if ((camGroundScreen - camScreen).Length > 2.5)
            dc.DrawLine(dashedPen, camGroundScreen, camScreen);
        DrawCameraCone(dc, view, camPos, targetWorld, camScreen, Zoom, cameraBehind, camActive, accentColor);
        DrawCameraSightLine(dc, targetScreen, camScreen, cameraBehind, accentColor);

        // 4) 3D 体积人台（真实透视 + 光照分面着色）
        DrawMannequin3D(dc, view, yaw, fgColor, accentColor);

        // 5) 正面胸骨标记 / 背面脊线标记，帮助辨认当前朝向
        DrawOrientationMarker(dc, view, yaw, accentColor);

        // 6) 相机把手始终绘制在最上层：即使机位转到人体背后也能清楚看见并稳定点到
        DrawCameraMarker(dc, targetScreen, camScreen, camDepth, cameraBehind, camActive, accentColor, stageColor);
    }

    // ==================== 地面、转台与轨道 ====================

    private static void DrawGroundStage(DrawingContext dc, View3D view, double ringR, Color fgColor, Color accentColor,
        bool bodyActive, double yaw, Pen gridPen, Pen faintPen, Pen tickPen, Pen dashedPen, Brush accentBrush, Pen accentPen)
    {
        var center = new Vec3(0, 0.012, 0);
        // 轨道圆环（透视投影为椭圆）与内环
        var ring = ProjectCircle(view, center, ringR, ringR, 56);
        var ringFill = WithAlpha(fgColor, 0x0D);
        FillClosedPolygon(dc, ring, ringFill, gridPen);
        var inner = ProjectCircle(view, center, ringR * 0.64, ringR * 0.64, 44);
        DrawClosedPolyline(dc, inner, faintPen);

        // 环绕刻度
        for (var i = 0; i < 24; i++)
        {
            var a = i * Math.PI / 12.0;
            var major = i % 6 == 0;
            var r0 = ringR * (major ? 0.985 : 1.0);
            var r1 = ringR * (major ? 1.075 : 1.04);
            var p0 = view.Project(new Vec3(Math.Cos(a) * r0, 0.014, Math.Sin(a) * r0));
            var p1 = view.Project(new Vec3(Math.Cos(a) * r1, 0.014, Math.Sin(a) * r1));
            dc.DrawLine(major ? gridPen : tickPen, p0, p1);
        }

        // 转台圆盘 + 高亮圈
        var discR = 0.34;
        var disc = ProjectCircle(view, new Vec3(0, 0.02, 0), discR, discR, 40);
        var discFill = WithAlpha(fgColor, 0x18);
        var discPen = FrozenPen(WithAlpha(bodyActive ? accentColor : fgColor, bodyActive ? (byte)0xB8 : (byte)0x58),
            bodyActive ? 1.5 : 1.0);
        FillClosedPolygon(dc, disc, discFill, discPen);

        if (bodyActive)
        {
            var halo = ProjectCircle(view, new Vec3(0, 0.02, 0), discR + 0.10, discR + 0.10, 40);
            FillClosedPolygon(dc, halo, WithAlpha(accentColor, 0x14),
                FrozenPen(WithAlpha(accentColor, 0x66), 1.0, new DashStyle(new[] { 3.0, 4.0 }, 0)));
        }

        // 脚下柔和投影
        var shadow = ProjectCircle(view, new Vec3(0, 0.018, 0), 0.28, 0.18, 28);
        var shadowColor = Color.FromArgb(0x46, 0, 0, 0);
        FillClosedPolygon(dc, shadow, FrozenSolid(shadowColor), null);

        // 人体朝向箭头（转台上的 3D 指示）
        var dir = new Vec3(Math.Sin(yaw), 0, Math.Cos(yaw));
        var perp = new Vec3(dir.Z, 0, -dir.X);
        var a0 = view.Project(new Vec3(0, 0.03, 0) + dir * 0.10);
        var a1 = view.Project(new Vec3(0, 0.03, 0) + dir * 0.27);
        var arrowPen = FrozenPen(WithAlpha(accentColor, bodyActive ? (byte)0xF2 : (byte)0xC8), bodyActive ? 2.4 : 1.8);
        dc.DrawLine(arrowPen, a0, a1);
        var tip = view.Project(new Vec3(0, 0.03, 0) + dir * 0.315);
        var wing1 = view.Project(new Vec3(0, 0.03, 0) + dir * 0.255 + perp * 0.055);
        var wing2 = view.Project(new Vec3(0, 0.03, 0) + dir * 0.255 - perp * 0.055);
        var head = new StreamGeometry();
        using (var g = head.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(wing1, true, false);
            g.LineTo(wing2, true, false);
        }
        head.Freeze();
        dc.DrawGeometry(accentBrush, null, head);
    }

    private static void DrawElevationGuide(DrawingContext dc, View3D view, double ringR, double az, bool active, Color accentColor)
    {
        var pen = FrozenPen(WithAlpha(accentColor, active ? (byte)0x66 : (byte)0x30), 1.0,
            new DashStyle(new[] { 2.5, 4.0 }, 0));
        var pts = new List<Point>(25);
        for (var i = 0; i <= 24; i++)
        {
            var theta = (-82 + 164.0 * i / 24) * Math.PI / 180.0;
            var s = Math.Sin(theta);
            var c = Math.Cos(theta);
            var y = 0.42 + (s >= 0 ? s * 1.42 : s * 0.34);
            pts.Add(view.Project(new Vec3(ringR * c * Math.Sin(az), y, ringR * c * Math.Cos(az))));
        }
        DrawOpenPolyline(dc, pts, pen);
    }

    // ==================== 机位视锥与相机图标 ====================

    private static void DrawCameraCone(DrawingContext dc, View3D view, Vec3 camPos, Vec3 target, Point camScreen,
        double zoom, bool behind, bool active, Color accentColor)
    {
        var toTarget = target - camPos;
        var dist = toTarget.Length;
        if (dist < 1e-4) return;
        var fwd = toTarget / dist;
        var right = Vec3.Cross(fwd, new Vec3(0, 1, 0));
        right = right.Length < 0.12 ? new Vec3(1, 0, 0) : right.Normalized();
        var up = Vec3.Cross(right, fwd).Normalized();

        var coneLen = Math.Min(dist * 0.54, 0.48);
        var halfFov = Math.Clamp(0.46 - zoom * 0.032, 0.10, 0.46);
        var halfW = Math.Tan(halfFov) * coneLen;
        var halfH = halfW * 0.62;
        var far = camPos + fwd * coneLen;
        var c1 = far + right * halfW + up * halfH;
        var c2 = far - right * halfW + up * halfH;
        var c3 = far - right * halfW - up * halfH;
        var c4 = far + right * halfW - up * halfH;
        var p1 = view.Project(c1);
        var p2 = view.Project(c2);
        var p3 = view.Project(c3);
        var p4 = view.Project(c4);

        var fill = WithAlpha(accentColor, behind ? (byte)0x12 : (active ? (byte)0x2C : (byte)0x1E));
        var edge = FrozenPen(WithAlpha(accentColor, behind ? (byte)0x3A : (byte)0x72), 1.0);
        var quad = new StreamGeometry();
        using (var g = quad.Open())
        {
            g.BeginFigure(p1, true, true);
            g.LineTo(p2, true, false);
            g.LineTo(p3, true, false);
            g.LineTo(p4, true, false);
        }
        quad.Freeze();
        dc.DrawGeometry(fill, edge, quad);

        var wire = FrozenPen(WithAlpha(accentColor, behind ? (byte)0x22 : (byte)0x3C), 0.9);
        dc.DrawLine(wire, camScreen, p1);
        dc.DrawLine(wire, camScreen, p2);
        dc.DrawLine(wire, camScreen, p3);
        dc.DrawLine(wire, camScreen, p4);
    }

    /// <summary>机位到主体的视线延长线（压在人体下方绘制，不干扰把手识别）。</summary>
    private static void DrawCameraSightLine(DrawingContext dc, Point targetScreen, Point camScreen,
        bool behind, Color accentColor)
    {
        var sightPen = FrozenPen(WithAlpha(accentColor, behind ? (byte)0x30 : (byte)0x60), 1.0,
            new DashStyle(new[] { 4.0, 4.0 }, 0));
        dc.DrawLine(sightPen, camScreen, targetScreen);
    }

    private static double CameraMarkerScale(double camDepth) =>
        Math.Clamp(EyeDistance / Math.Max(0.8, EyeDistance - camDepth), 0.72, 1.32) * 0.86;

    /// <summary>
    /// 相机抓手图标：始终绘制在最上层。位于人体背后时以虚线外圈 + 虚线描边表示“背面机位”，
    /// 既保留空间纵深信息，又保证任何角度都能被看见、被点到。
    /// </summary>
    private static void DrawCameraMarker(DrawingContext dc, Point targetScreen, Point camScreen,
        double camDepth, bool behind, bool active, Color accentColor, Color stageColor)
    {
        var dir = targetScreen - camScreen;
        if (dir.Length < 0.01) dir = new Vector(0, 1);
        dir.Normalize();

        var baseScale = CameraMarkerScale(camDepth);
        // 背面机位的手柄不缩小，保持与正面机位同等的可读性和可点击体积
        var s = behind ? Math.Max(baseScale, 0.95) : baseScale;

        if (active)
        {
            dc.DrawEllipse(WithAlpha(accentColor, 0x24), FrozenPen(WithAlpha(accentColor, 0x9C), 1.35),
                camScreen, 22.5 * s, 22.5 * s);
        }

        if (behind)
        {
            // 背面机位外圈虚线：提示该把手浮在人体上方、仍可直接拖动
            dc.DrawEllipse(null, FrozenPen(WithAlpha(accentColor, 0x78), 1.0, new DashStyle(new[] { 2.5, 3.0 }, 0)),
                camScreen, 20.0 * s, 20.0 * s);
        }

        // 轻微投影 + 暗色底托，让相机覆盖在人台上时依然清晰锐利
        dc.DrawEllipse(WithAlpha(0, 0, 0, 0x38), null, new Point(camScreen.X, camScreen.Y + 1.6 * s), 16.0 * s, 16.0 * s);
        var stageBrush = WithAlpha(stageColor, behind ? (byte)0xEA : (byte)0xF6);
        var stagePen = behind
            ? FrozenPen(WithAlpha(accentColor, 0xBC), 1.25, new DashStyle(new[] { 2.2, 1.8 }, 0))
            : FrozenPen(WithAlpha(accentColor, 0xC8), 1.2);
        dc.DrawEllipse(stageBrush, stagePen, camScreen, 15.5 * s, 15.5 * s);

        var angle = Math.Atan2(dir.Y, dir.X) * 180.0 / Math.PI;
        dc.PushTransform(new RotateTransform(angle, camScreen.X, camScreen.Y));

        var outline = FrozenPen(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF), 1.15 * s);
        var accentBrush = WithAlpha(accentColor, 0xF0);
        var accentDeep = WithAlpha(ScaleColor(accentColor, 0.72), 0xF0);

        // 机身（带上下明暗的圆角体块）
        var body = new Rect(camScreen.X - 10.2 * s, camScreen.Y - 7.0 * s, 18.4 * s, 14.0 * s);
        dc.DrawRoundedRectangle(accentBrush, outline, body, 3.2 * s, 3.2 * s);
        var bodyShade = new Rect(camScreen.X - 9.0 * s, camScreen.Y + 0.8 * s, 16.2 * s, 5.4 * s);
        dc.DrawRoundedRectangle(accentDeep, null, bodyShade, 2.4 * s, 2.4 * s);
        var top = new Rect(camScreen.X - 5.2 * s, camScreen.Y - 10.0 * s, 7.8 * s, 3.3 * s);
        dc.DrawRoundedRectangle(accentDeep, null, top, 1.2 * s, 1.2 * s);
        var lensHousing = new Rect(camScreen.X + 5.8 * s, camScreen.Y - 4.8 * s, 5.6 * s, 9.6 * s);
        dc.DrawRoundedRectangle(accentBrush, outline, lensHousing, 1.6 * s, 1.6 * s);
        var lensCenter = new Point(camScreen.X + 9.4 * s, camScreen.Y);
        dc.DrawEllipse(WithAlpha(accentColor, 0xD0), outline, lensCenter, 3.2 * s, 3.2 * s);
        dc.DrawEllipse(FrozenSolid(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)), null, lensCenter, 1.5 * s, 1.5 * s);
        // 取景窗小点 + 机身顶部高光
        dc.DrawEllipse(WithAlpha(0xFF, 0xFF, 0xFF, 0xD8), null,
            new Point(camScreen.X - 5.8 * s, camScreen.Y - 2.4 * s), 1.25 * s, 1.25 * s);
        dc.DrawLine(FrozenPen(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 1.0 * s),
            new Point(camScreen.X - 7.6 * s, camScreen.Y - 4.8 * s), new Point(camScreen.X + 2.6 * s, camScreen.Y - 4.8 * s));

        dc.Pop();
    }

    // ==================== 3D 人台网格 ====================

    private static readonly List<SubMesh> BodyMeshes = BuildBodyMeshes();
    private static Color _toneFgColor;
    private static Brush[]? _toneBrushes;
    private static Pen[]? _tonePens;

    private static void DrawMannequin3D(DrawingContext dc, View3D view, double yaw, Color fgColor, Color accentColor)
    {
        var palette = GetTonePalette(fgColor);
        var cosY = Math.Cos(yaw);
        var sinY = Math.Sin(yaw);
        Vec3 Rot(Vec3 p) => new(p.X * cosY + p.Z * sinY, p.Y, -p.X * sinY + p.Z * cosY);

        var pitch = ViewPitchDeg * Math.PI / 180.0;
        var toViewer = new Vec3(0, Math.Sin(pitch), Math.Cos(pitch)).Normalized();
        var lightDir = new Vec3(-0.38, 0.70, 0.60).Normalized();
        var focus = new Vec3(0, 0.92, 0);

        // 按深度由远到近排序各体块，保证手臂/躯干/双腿遮挡正确
        var order = new List<(SubMesh Mesh, double Depth, Vec3 Center)>(BodyMeshes.Count);
        foreach (var mesh in BodyMeshes)
        {
            var c = Rot(mesh.Centroid);
            order.Add((mesh, Vec3.Dot(c - focus, toViewer), c));
        }
        order.Sort((a, b) => a.Depth.CompareTo(b.Depth));

        var bucketPoints = new List<Point>[ToneLevels];
        foreach (var item in order)
        {
            var mesh = item.Mesh;
            for (var i = 0; i < ToneLevels; i++) bucketPoints[i]?.Clear();

            foreach (var tri in mesh.Tris)
            {
                var n = Rot(tri.Normal);
                var facing = Vec3.Dot(n, toViewer);
                if (facing < -0.02) continue; // 背面剔除

                var lum = 0.30 + 0.70 * Math.Max(0, Vec3.Dot(n, lightDir));
                lum += 0.10 * Math.Pow(1 - Math.Clamp(facing, 0, 1), 2);
                lum = Math.Clamp(lum, 0, 1);
                var shade = Math.Clamp((int)Math.Round(lum * (ToneLevels - 1)), 0, ToneLevels - 1);

                var pa = view.Project(Rot(tri.A));
                var pb = view.Project(Rot(tri.B));
                var pc = view.Project(Rot(tri.C));
                var list = bucketPoints[shade] ??= new List<Point>(48);
                list.Add(pa);
                list.Add(pb);
                list.Add(pc);
            }

            for (var s = 0; s < ToneLevels; s++)
            {
                var pts = bucketPoints[s];
                if (pts is null || pts.Count == 0) continue;
                var geo = new StreamGeometry { FillRule = FillRule.Nonzero };
                using (var g = geo.Open())
                {
                    for (var i = 0; i + 2 < pts.Count; i += 3)
                    {
                        g.BeginFigure(pts[i], true, true);
                        g.LineTo(pts[i + 1], true, false);
                        g.LineTo(pts[i + 2], true, false);
                    }
                }
                geo.Freeze();
                dc.DrawGeometry(palette.Brushes[s], palette.Pens[s], geo);
            }
        }
    }

    private static void DrawOrientationMarker(DrawingContext dc, View3D view, double yaw, Color accentColor)
    {
        var cosY = Math.Cos(yaw);
        var sinY = Math.Sin(yaw);
        Vec3 Rot(Vec3 p) => new(p.X * cosY + p.Z * sinY, p.Y, -p.X * sinY + p.Z * cosY);
        var frontNormal = Rot(new Vec3(0, 0, 1));
        var pitch = ViewPitchDeg * Math.PI / 180.0;
        var toViewer = new Vec3(0, Math.Sin(pitch), Math.Cos(pitch)).Normalized();
        var facing = Vec3.Dot(frontNormal, toViewer);
        if (facing > 0.12)
        {
            var a = view.Project(Rot(new Vec3(0, 1.34, 0.108)));
            var b = view.Project(Rot(new Vec3(0, 1.21, 0.112)));
            var alpha = (byte)Math.Clamp((facing - 0.12) * 255, 0, 0xB8);
            dc.DrawLine(FrozenPen(WithAlpha(accentColor, alpha), 2.2), a, b);
            dc.DrawEllipse(WithAlpha(accentColor, alpha), null, a, 2.0, 2.0);
        }
        else if (facing < -0.12)
        {
            var a = view.Project(Rot(new Vec3(0, 1.36, -0.105)));
            var b = view.Project(Rot(new Vec3(0, 1.05, -0.105)));
            var alpha = (byte)Math.Clamp((-facing - 0.12) * 255, 0, 0xA8);
            dc.DrawLine(FrozenPen(WithAlpha(accentColor, alpha), 1.2, new DashStyle(new[] { 2.5, 2.5 }, 0)), a, b);
        }
    }

    private static (Brush[] Brushes, Pen[] Pens) GetTonePalette(Color fgColor)
    {
        if (_toneBrushes is not null && _tonePens is not null && _toneFgColor == fgColor)
            return (_toneBrushes, _tonePens);
        var brushes = new Brush[ToneLevels];
        var pens = new Pen[ToneLevels];
        for (var i = 0; i < ToneLevels; i++)
        {
            var lum = i / (double)(ToneLevels - 1);
            var factor = 0.36 + 0.78 * lum;
            var c = ScaleColor(fgColor, factor);
            // 高光处带一点点暖白，暗部保持中性，体积感更自然
            if (lum > 0.55)
            {
                var mix = (lum - 0.55) * 0.18;
                c = Color.FromRgb(
                    (byte)Math.Min(255, c.R + 255 * mix),
                    (byte)Math.Min(255, c.G + 244 * mix),
                    (byte)Math.Min(255, c.B + 232 * mix));
            }
            var brush = new SolidColorBrush(Color.FromArgb(0xF4, c.R, c.G, c.B));
            brush.Freeze();
            var pen = new Pen(brush, 0.75) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            brushes[i] = brush;
            pens[i] = pen;
        }
        _toneFgColor = fgColor;
        _toneBrushes = brushes;
        _tonePens = pens;
        return (brushes, pens);
    }

    private static Color ScaleColor(Color c, double factor)
    {
        return Color.FromRgb(
            (byte)Math.Clamp((int)Math.Round(c.R * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.G * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.B * factor), 0, 255));
    }

    private static Vec3 RotateY(Vec3 p, double yaw)
    {
        var cosY = Math.Cos(yaw);
        var sinY = Math.Sin(yaw);
        return new Vec3(p.X * cosY + p.Z * sinY, p.Y, -p.X * sinY + p.Z * cosY);
    }

    // ---------- 网格构建（只在类型初始化时执行一次） ----------

    private static List<SubMesh> BuildBodyMeshes()
    {
        var list = new List<SubMesh>();

        // 躯干 + 骨盆 + 颈部（放同一体块，避免腰胯处穿插）
        var torso = new MeshGroup();
        var torsoCenter = new Vec3(0, 1.15, 0);
        torso.Loft(torsoCenter, new[]
        {
            (0.86, 0.152, 0.104),
            (0.93, 0.164, 0.110),
            (1.02, 0.146, 0.098),
            (1.12, 0.130, 0.089),
            (1.24, 0.164, 0.101),
            (1.36, 0.196, 0.110),
            (1.44, 0.202, 0.104),
            (1.47, 0.172, 0.084)
        }, 12);
        torso.Tube(torsoCenter, new Vec3(0, 1.42, 0), new Vec3(0, 1.535, 0.004), 0.049, 0.043, 8);
        AddMesh(list, torso);

        // 头部（含鼻梁微凸，侧身时能分辨面朝方向）
        var head = new MeshGroup();
        var headCenter = new Vec3(0, 1.605, 0);
        head.Ellipsoid(headCenter, 0.098, 0.122, 0.104, 10, 6);
        head.Ellipsoid(new Vec3(0, 1.60, 0.098), 0.017, 0.026, 0.030, 6, 4);
        AddMesh(list, head);

        // 双臂（A-Pose 自然下垂）
        foreach (var side in new[] { -1.0, 1.0 })
        {
            var arm = new MeshGroup();
            var center = new Vec3(side * 0.26, 1.17, 0);
            var shoulder = new Vec3(side * 0.195, 1.42, 0);
            var elbow = new Vec3(side * 0.285, 1.17, 0.025);
            var wrist = new Vec3(side * 0.325, 0.93, 0.055);
            arm.Tube(center, shoulder, elbow, 0.050, 0.042, 8);
            arm.Tube(center, elbow, wrist, 0.041, 0.032, 8);
            arm.Ellipsoid(shoulder, 0.058, 0.058, 0.058, 8, 5);
            arm.Ellipsoid(elbow, 0.044, 0.044, 0.044, 8, 4);
            arm.Ellipsoid(wrist, 0.034, 0.036, 0.034, 8, 4);
            arm.Ellipsoid(new Vec3(side * 0.330, 0.878, 0.066), 0.034, 0.052, 0.027, 8, 4);
            AddMesh(list, arm);
        }

        // 双腿 + 脚
        foreach (var side in new[] { -1.0, 1.0 })
        {
            var leg = new MeshGroup();
            var center = new Vec3(side * 0.10, 0.50, 0);
            var hip = new Vec3(side * 0.088, 0.93, 0);
            var knee = new Vec3(side * 0.108, 0.50, 0.02);
            var ankle = new Vec3(side * 0.112, 0.09, -0.005);
            leg.Tube(center, hip, knee, 0.082, 0.058, 8);
            leg.Tube(center, knee, ankle, 0.055, 0.036, 8);
            leg.Ellipsoid(hip, 0.080, 0.078, 0.078, 8, 5);
            leg.Ellipsoid(knee, 0.060, 0.060, 0.060, 8, 5);
            leg.Ellipsoid(ankle, 0.042, 0.044, 0.042, 8, 4);
            leg.Ellipsoid(new Vec3(side * 0.114, 0.045, 0.072), 0.046, 0.033, 0.105, 8, 4);
            AddMesh(list, leg);
        }

        return list;
    }

    private static void AddMesh(List<SubMesh> list, MeshGroup group)
    {
        var mesh = group.Mesh;
        if (mesh.Tris.Count == 0) return;
        mesh.Centroid = mesh.CentroidSum / mesh.Tris.Count;
        list.Add(mesh);
    }

    private sealed class MeshGroup
    {
        public readonly SubMesh Mesh = new();

        public void Tri(Vec3 center, Vec3 a, Vec3 b, Vec3 c)
        {
            var n = Vec3.Cross(b - a, c - a);
            var fc = (a + b + c) * (1.0 / 3.0);
            if (Vec3.Dot(n, fc - center) < 0)
            {
                (b, c) = (c, b);
                n = -n;
            }
            var len = n.Length;
            if (len < 1e-9) return;
            Mesh.Tris.Add(new BodyTri(a, b, c, n / len));
            Mesh.CentroidSum += fc;
        }

        public void Quad(Vec3 center, Vec3 a, Vec3 b, Vec3 c, Vec3 d)
        {
            Tri(center, a, b, c);
            Tri(center, a, c, d);
        }

        public void Ellipsoid(Vec3 center, double rx, double ry, double rz, int seg = 8, int rings = 4)
        {
            for (var r = 0; r < rings; r++)
            {
                var t0 = Math.PI * r / rings;
                var t1 = Math.PI * (r + 1) / rings;
                var st0 = Math.Sin(t0);
                var ct0 = Math.Cos(t0);
                var st1 = Math.Sin(t1);
                var ct1 = Math.Cos(t1);

                Vec3 Ring(double phi, double st, double ct) => new(
                    center.X + Math.Cos(phi) * st * rx,
                    center.Y + ct * ry,
                    center.Z + Math.Sin(phi) * st * rz);

                for (var s = 0; s < seg; s++)
                {
                    var p0 = 2 * Math.PI * s / seg;
                    var p1 = 2 * Math.PI * (s + 1) / seg;
                    var a = Ring(p0, st0, ct0);
                    var b = Ring(p1, st0, ct0);
                    var c = Ring(p1, st1, ct1);
                    var d = Ring(p0, st1, ct1);
                    if (r == 0) Tri(center, a, c, d);
                    else if (r == rings - 1) Tri(center, a, b, d);
                    else Quad(center, a, b, c, d);
                }
            }
        }

        public void Loft(Vec3 center, (double Y, double Rx, double Rz)[] rings, int seg)
        {
            Vec3 P(int ring, double phi) => new(
                Math.Cos(phi) * rings[ring].Rx,
                rings[ring].Y,
                Math.Sin(phi) * rings[ring].Rz);

            for (var r = 0; r < rings.Length - 1; r++)
            {
                for (var s = 0; s < seg; s++)
                {
                    var p0 = 2 * Math.PI * s / seg;
                    var p1 = 2 * Math.PI * (s + 1) / seg;
                    Quad(center, P(r, p0), P(r, p1), P(r + 1, p1), P(r + 1, p0));
                }
            }

            var bottomCenter = new Vec3(0, rings[0].Y, 0);
            var topCenter = new Vec3(0, rings[^1].Y, 0);
            var last = rings.Length - 1;
            for (var s = 0; s < seg; s++)
            {
                var p0 = 2 * Math.PI * s / seg;
                var p1 = 2 * Math.PI * (s + 1) / seg;
                Tri(center, bottomCenter, P(0, p1), P(0, p0));
                Tri(center, topCenter, P(last, p0), P(last, p1));
            }
        }

        public void Tube(Vec3 center, Vec3 a, Vec3 b, double ra, double rb, int seg = 8)
        {
            var axis = b - a;
            var len = axis.Length;
            if (len < 1e-6) return;
            axis /= len;
            var helper = Math.Abs(axis.Y) > 0.92 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
            var u = Vec3.Cross(axis, helper).Normalized();
            var v = Vec3.Cross(axis, u).Normalized();
            for (var s = 0; s < seg; s++)
            {
                var p0 = 2 * Math.PI * s / seg;
                var p1 = 2 * Math.PI * (s + 1) / seg;
                var r0 = u * Math.Cos(p0) + v * Math.Sin(p0);
                var r1 = u * Math.Cos(p1) + v * Math.Sin(p1);
                Quad(center, a + r0 * ra, a + r1 * ra, b + r1 * rb, b + r0 * rb);
            }
        }
    }

    // ==================== 投影与绘制辅助 ====================

    private readonly struct View3D
    {
        public readonly double Cx;
        public readonly double TargetScreenY;
        public readonly double Ppu;
        public readonly double EyeDist;
        public readonly double CosP;
        public readonly double SinP;

        public View3D(double centerX, double height)
        {
            Cx = centerX;
            Ppu = Math.Min(height * 0.60, 138.0) / BodyHeightWorld;
            TargetScreenY = height * 0.46;
            EyeDist = EyeDistance;
            var pitch = ViewPitchDeg * Math.PI / 180.0;
            CosP = Math.Cos(pitch);
            SinP = Math.Sin(pitch);
        }

        public Point Project(Vec3 p, out double depth)
        {
            var rx = p.X;
            var ry = p.Y - 0.92;
            var rz = p.Z;
            depth = ry * SinP + rz * CosP;
            var persp = EyeDist / Math.Max(0.6, EyeDist - depth);
            var sx = Cx + rx * Ppu * persp;
            var sy = TargetScreenY - (ry * CosP - rz * SinP) * Ppu * persp;
            return new Point(sx, sy);
        }

        public Point Project(Vec3 p) => Project(p, out _);
    }

    private readonly struct Vec3
    {
        public readonly double X, Y, Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        public Vec3 Normalized()
        {
            var len = Length;
            return len < 1e-9 ? new Vec3(0, 0, 0) : new Vec3(X / len, Y / len, Z / len);
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator *(double s, Vec3 a) => new(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator /(Vec3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);
        public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    private readonly struct BodyTri
    {
        public readonly Vec3 A, B, C, Normal;

        public BodyTri(Vec3 a, Vec3 b, Vec3 c, Vec3 normal)
        {
            A = a;
            B = b;
            C = c;
            Normal = normal;
        }
    }

    private sealed class SubMesh
    {
        public readonly List<BodyTri> Tris = new();
        public Vec3 CentroidSum;
        public Vec3 Centroid;
    }

    private static List<Point> ProjectCircle(View3D view, Vec3 center, double rx, double rz, int segments)
    {
        var pts = new List<Point>(segments);
        for (var i = 0; i < segments; i++)
        {
            var a = 2 * Math.PI * i / segments;
            pts.Add(view.Project(new Vec3(center.X + Math.Cos(a) * rx, center.Y, center.Z + Math.Sin(a) * rz)));
        }
        return pts;
    }

    private static void FillClosedPolygon(DrawingContext dc, IReadOnlyList<Point> pts, Brush? fill, Pen? pen)
    {
        if (pts.Count < 3) return;
        var geo = BuildPolygon(pts, true);
        dc.DrawGeometry(fill, pen, geo);
    }

    private static void DrawClosedPolyline(DrawingContext dc, IReadOnlyList<Point> pts, Pen pen)
    {
        if (pts.Count < 2) return;
        dc.DrawGeometry(null, pen, BuildPolygon(pts, true));
    }

    private static void DrawOpenPolyline(DrawingContext dc, IReadOnlyList<Point> pts, Pen pen)
    {
        if (pts.Count < 2) return;
        dc.DrawGeometry(null, pen, BuildPolygon(pts, false));
    }

    private static StreamGeometry BuildPolygon(IReadOnlyList<Point> pts, bool closed)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(pts[0], closed, closed);
            for (var i = 1; i < pts.Count; i++) g.LineTo(pts[i], true, false);
        }
        geo.Freeze();
        return geo;
    }

    private Brush ThemeBrush(string key, Color fallback)
    {
        if (TryFindResource(key) is SolidColorBrush brush) return brush;
        if (TryFindResource(key) is Brush other) return other;
        var solid = new SolidColorBrush(fallback);
        solid.Freeze();
        return solid;
    }

    private static SolidColorBrush WithAlpha(Color color, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush WithAlpha(byte r, byte g, byte b, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush FrozenSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness, DashStyle? dash = null)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dash is not null) pen.DashStyle = dash;
        pen.Freeze();
        return pen;
    }

    private static Pen FrozenPen(Color color, double thickness, DashStyle? dash = null)
        => FrozenPen(FrozenSolid(color), thickness, dash);
}