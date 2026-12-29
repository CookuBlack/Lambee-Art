// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-22AA-39A1-2AE0  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SheepComfy.App.Views;

/// <summary>
/// 开场动画窗口：不使用任何视频文件，全部由 WPF 原生动画实时绘制。
/// 窗口本体固定为主窗口尺寸并放在最终位置，开场阶段通过圆角窗口区域只露出居中的动画卡片：
/// 暖色画布上小羊徽章轻弹登场、标题依次浮现，随后柔光过渡到高清主视觉并定格；
/// 最后窗口可见区域逐渐外扩到整窗，主视觉同步放大移动到首页位置，交接给主窗口渐显其余界面。
/// </summary>
public partial class SplashWindow : Window
{
    private const double HeroImageAspect = 992.0 / 2304.0;
    private const double HeroCornerRadius = 22.0;
    private const double ProgressTrackWidth = 220.0;
    private const double IntroDurationMs = 3300.0;
    private const double NaturalExpandMs = 900.0;
    private const double SkipExpandMs = 640.0;

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private readonly double _finalWidth;
    private readonly double _finalHeight;
    private readonly double _compactWidth;
    private readonly double _compactHeight;
    private readonly double _compactLeft;
    private readonly double _compactTop;
    private readonly Rect _targetHeroRect;
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<bool>? _introDone;
    private EventHandler? _introHandler;
    private Stopwatch? _introClock;
    private bool _introRunning;

    private IntPtr _hwnd;
    private double _dpiX = 1.0;
    private double _dpiY = 1.0;
    private bool _allowClose;
    private bool _skipRequested;
    private bool _morphStarted;

    public SplashWindow(double finalWidth, double finalHeight, Rect targetHeroRect)
    {
        InitializeComponent();
        _finalWidth = Math.Max(480, finalWidth);
        _finalHeight = Math.Max(320, finalHeight);
        _targetHeroRect = targetHeroRect;

        // 开场卡片与主窗口首页主视觉保持完全相同的宽高比：
        // 展开时只做等比缩放，图片不拉伸、裁切一致，交接给主窗口时不会跳变。
        var area = SystemParameters.WorkArea;
        var target = GetEffectiveTargetRect();
        var targetAspect = target.Width > 1 && target.Height > 1
            ? target.Width / target.Height
            : 1.0 / HeroImageAspect;
        var compactWidth = Math.Min(1040, Math.Min(_finalWidth - 80, Math.Min(area.Width * 0.86, area.Height * 0.78 * targetAspect)));
        compactWidth = Math.Max(420, compactWidth);
        _compactWidth = compactWidth;
        _compactHeight = compactWidth / targetAspect;
        _compactLeft = (_finalWidth - _compactWidth) / 2;
        _compactTop = (_finalHeight - _compactHeight) / 2;

        // 超宽窗口下主页主视觉更扁，按高度把开场品牌内容等比收一点，避免文字与进度线重叠
        var brandScale = Math.Clamp(_compactHeight / 400.0, 0.52, 1.0);
        BrandCenterScale.ScaleX = brandScale;
        BrandCenterScale.ScaleY = brandScale;

        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = _finalWidth;
        Height = _finalHeight;
        Left = area.Left + Math.Max(0, (area.Width - _finalWidth) / 2);
        Top = area.Top + Math.Max(0, (area.Height - _finalHeight) / 2);

        HeroCard.Width = _compactWidth;
        HeroCard.Height = _compactHeight;
        HeroCard.Margin = new Thickness(_compactLeft, _compactTop, 0, 0);

        Closing += (_, e) =>
        {
            if (_allowClose) return;
            // Alt+F4 不直接关闭开场动画，而是视为跳过，仍按流程进入主界面
            e.Cancel = true;
            RequestSkip();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            RequestSkip();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        _dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        _dpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        // 窗口一出现就只露出居中的动画卡片区域（圆角与卡片一致）
        ApplyWindowRegion(_compactLeft, _compactTop,
            _compactLeft + _compactWidth, _compactTop + _compactHeight, HeroCornerRadius);
    }

    /// <summary>开场窗口展示完成并完成首帧布局。</summary>
    public async Task WaitReadyAsync()
    {
        await _ready.Task;
        await Dispatcher.Yield(DispatcherPriority.Render);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// 播放原生开场动画 → 定格到高清主视觉 → 窗口可见区域逐渐展开到整窗并把主视觉落位到首页位置。
    /// 返回时开场窗口的画面已与主窗口首页主视觉重合。
    /// </summary>
    public async Task PlayAndMorphAsync()
    {
        var natural = false;
        if (!_skipRequested && SystemParameters.ClientAreaAnimation)
        {
            UpdateIntroFrame(0);
            natural = await RunIntroAnimationAsync();
        }
        else
        {
            ApplyIntroFinalState();
        }

        // 自然播完后在主视觉上稍作停顿，让画面稳稳“定格”再展开
        if (natural && !_skipRequested && SystemParameters.ClientAreaAnimation)
            await Task.Delay(150);

        await RunWindowExpandAsync((int)(natural && !_skipRequested ? NaturalExpandMs : SkipExpandMs));
        await Dispatcher.Yield(DispatcherPriority.Render);
    }

    public void CloseAfterTransition()
    {
        _allowClose = true;
        Close();
    }

    // ==================== 原生开场动画 ====================

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateClipForCurrentSize();
        ApplyWindowRegion(_compactLeft, _compactTop,
            _compactLeft + _compactWidth, _compactTop + _compactHeight, HeroCornerRadius);

        _ = Dispatcher.BeginInvoke(new Action(() => _ready.TrySetResult(true)), DispatcherPriority.Loaded);
    }

    private Task<bool> RunIntroAnimationAsync()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _introDone = tcs;
        _introRunning = true;
        _introClock = Stopwatch.StartNew();

        EventHandler handler = (_, _) =>
        {
            if (!_introRunning) return;
            var ms = _introClock?.Elapsed.TotalMilliseconds ?? IntroDurationMs;
            if (_skipRequested)
            {
                StopIntroAnimation(applyFinal: true);
                tcs.TrySetResult(false);
                return;
            }
            if (ms >= IntroDurationMs)
            {
                UpdateIntroFrame(IntroDurationMs);
                StopIntroAnimation(applyFinal: true);
                tcs.TrySetResult(true);
                return;
            }
            UpdateIntroFrame(ms);
        };
        _introHandler = handler;
        CompositionTarget.Rendering += handler;
        return tcs.Task;
    }

    private void StopIntroAnimation(bool applyFinal)
    {
        _introRunning = false;
        if (_introHandler is not null)
        {
            CompositionTarget.Rendering -= _introHandler;
            _introHandler = null;
        }
        _introClock?.Stop();
        if (applyFinal) ApplyIntroFinalState();
    }

    /// <summary>逐帧插值：不依赖视频或外部素材，所有节奏都按毫秒时间轴驱动。</summary>
    private void UpdateIntroFrame(double ms)
    {
        var sec = ms / 1000.0;
        const double TwoPi = Math.PI * 2.0;

        // 1) 背景色晕缓慢漂浮
        BlobAmberMove.X = 18 * Math.Sin(sec * 0.90);
        BlobAmberMove.Y = 12 * Math.Sin(sec * 0.65 + 0.6);
        BlobBlueMove.X = -20 * Math.Sin(sec * 0.75 + 0.4);
        BlobBlueMove.Y = -10 * Math.Sin(sec * 0.90);
        BlobCoralMove.X = 14 * Math.Sin(sec * 0.85 + 1.1);
        BlobCoralMove.Y = 10 * Math.Cos(sec * 0.70);

        // 2) 小羊徽章：轻弹落位（带一点回弹）→ 呼吸微微起伏
        var logoIn = Clamp01(ms / 720.0);
        var logoScale = 0.72 + 0.28 * EaseOutBack(logoIn);
        if (ms > 720) logoScale *= 1 + 0.014 * Math.Sin((ms - 720) / 1000.0 * TwoPi / 1.9);
        LogoScale.ScaleX = logoScale;
        LogoScale.ScaleY = logoScale;
        LogoRotate.Angle = -9 * (1 - EaseOutCubic(Clamp01(ms / 760.0)));
        LogoMove.Y = ms > 720 ? 2.6 * Math.Sin((ms - 720) / 1000.0 * TwoPi / 2.6) : 0;
        LogoBadge.Opacity = SmoothStep(Clamp01(ms / 300.0));

        var haloPulse = Math.Sin(sec * 2.2);
        LogoHalo.Opacity = 0.52 + 0.20 * haloPulse;
        var haloScale = 0.92 + 0.09 * haloPulse;
        HaloScale.ScaleX = haloScale;
        HaloScale.ScaleY = haloScale;

        // 3) 小星芒依次闪烁
        UpdateSparkle(Sparkle1, Sparkle1Scale, Sparkle1Rotate, ms, 360, 1.05, 0.0);
        UpdateSparkle(Sparkle2, Sparkle2Scale, Sparkle2Rotate, ms, 470, 0.95, 1.4);
        UpdateSparkle(Sparkle3, Sparkle3Scale, Sparkle3Rotate, ms, 580, 0.80, 2.6);
        UpdateSparkle(Sparkle4, Sparkle4Scale, Sparkle4Rotate, ms, 690, 0.85, 3.8);

        // 4) 标题、副标题、英文标识依次落入
        var titleIn = Clamp01((ms - 260) / 620.0);
        BrandTitle.Opacity = SmoothStep(titleIn);
        BrandTitleMove.Y = 16 * (1 - EaseOutCubic(titleIn));
        var subIn = Clamp01((ms - 430) / 620.0);
        BrandSubtitle.Opacity = SmoothStep(subIn);
        BrandSubtitleMove.Y = 12 * (1 - EaseOutCubic(subIn));
        var engIn = Clamp01((ms - 560) / 620.0);
        BrandEnglish.Opacity = SmoothStep(engIn);
        BrandEnglishMove.Y = 8 * (1 - EaseOutCubic(engIn));

        // 5) 开场进度线
        ProgressFill.Width = ProgressTrackWidth * SmoothStep(Clamp01(ms / 1900.0));

        // 6) 品牌舞台淡出上浮，主视觉从轻微推近的镜头感中落定
        var outT = SmoothStep(Clamp01((ms - 1780.0) / 520.0));
        BrandScene.Opacity = 1 - outT;
        var brandScale = 1 + 0.04 * outT;
        BrandSceneScale.ScaleX = brandScale;
        BrandSceneScale.ScaleY = brandScale;

        var settle = EaseOutCubic(Clamp01((ms - 1700.0) / 1500.0));
        var heroScale = 1.10 - 0.10 * settle;
        HeroScale.ScaleX = heroScale;
        HeroScale.ScaleY = heroScale;

        // 7) 转场柔光与主视觉上的柔光扫过
        var bloomT = Clamp01((ms - 1780.0) / 920.0);
        CrossBloom.Opacity = 0.88 * Math.Sin(Math.PI * bloomT);
        var bloomScale = 0.42 + 1.10 * EaseOutCubic(bloomT);
        BloomScale.ScaleX = bloomScale;
        BloomScale.ScaleY = bloomScale;

        var sheenT = Clamp01((ms - 2280.0) / 760.0);
        if (sheenT > 0 && sheenT < 1)
        {
            Sheen.Opacity = Math.Sin(Math.PI * sheenT);
            SheenMove.X = -300 + sheenT * (_compactWidth + 600);
        }
        else
        {
            Sheen.Opacity = 0;
        }
    }

    private static void UpdateSparkle(UIElement sparkle, ScaleTransform scale, RotateTransform rotate, double ms, double delay, double baseScale, double phase)
    {
        var appear = SmoothStep(Clamp01((ms - delay) / 480.0));
        var pulse = 0.72 + 0.28 * Math.Sin(ms / 1000.0 * 2.5 + phase);
        sparkle.Opacity = appear * (0.50 + 0.42 * pulse);
        var sc = baseScale * (0.70 + 0.30 * pulse) * (0.55 + 0.45 * appear);
        scale.ScaleX = sc;
        scale.ScaleY = sc;
        rotate.Angle = 9 * Math.Sin(ms / 1000.0 * 0.9 + phase);
    }

    private void ApplyIntroFinalState()
    {
        BrandScene.Opacity = 0;
        BrandScene.Visibility = Visibility.Collapsed;
        HeroScale.ScaleX = 1;
        HeroScale.ScaleY = 1;
        CrossBloom.Opacity = 0;
        Sheen.Opacity = 0;
        ProgressFill.Width = ProgressTrackWidth;
    }

    private void RequestSkip()
    {
        if (_morphStarted) return;
        _skipRequested = true;
        var pending = _introDone;
        if (_introRunning) StopIntroAnimation(applyFinal: true);
        else if (BrandScene.Visibility == Visibility.Visible) ApplyIntroFinalState();
        pending?.TrySetResult(false);
    }

    // ==================== 窗口展开与主视觉落位 ====================

    private Rect GetEffectiveTargetRect()
    {
        if (_targetHeroRect.Width > 1 && _targetHeroRect.Height > 1) return _targetHeroRect;
        var width = Math.Max(240, _finalWidth * 0.80);
        var contentTop = 60.0;
        var contentHeight = Math.Max(200, _finalHeight - contentTop);
        var height = Math.Min(width * HeroImageAspect + 2, contentHeight - 36);
        return new Rect((_finalWidth - width) / 2, contentTop, width, height);
    }

    private async Task RunWindowExpandAsync(int durationMs)
    {
        _morphStarted = true;

        var target = GetEffectiveTargetRect();
        // 卡片与目标主视觉同宽高比，等比缩放即可无失真落位
        var scaleX = Math.Max(0.1, target.Width / _compactWidth);
        var scaleY = Math.Max(0.1, target.Height / _compactHeight);
        var scaleTargetX = scaleX;
        var scaleTargetY = scaleY;
        var startCenterX = _compactLeft + _compactWidth / 2;
        var startCenterY = _compactTop + _compactHeight / 2;
        var moveTargetX = target.X + target.Width / 2 - startCenterX;
        var moveTargetY = target.Y + target.Height / 2 - startCenterY;

        if (!SystemParameters.ClientAreaAnimation)
        {
            CardScale.ScaleX = scaleTargetX;
            CardScale.ScaleY = scaleTargetY;
            CardMove.X = moveTargetX;
            CardMove.Y = moveTargetY;
            ClearWindowRegion();
            return;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sw = Stopwatch.StartNew();
        EventHandler? renderHandler = null;
        renderHandler = (_, _) =>
        {
            var progress = Math.Clamp(sw.Elapsed.TotalMilliseconds / durationMs, 0, 1);
            // 五次平滑曲线：起点和终点的速度、加速度都为零，展开与落位不突兀、不顿挫
            var eased = SmootherStep(progress);

            // 1) 主视觉卡片在 GPU 层平滑放大并移动到首页主视觉位置
            var sx = 1 + (scaleTargetX - 1) * eased;
            var sy = 1 + (scaleTargetY - 1) * eased;
            var moveX = moveTargetX * eased;
            var moveY = moveTargetY * eased;
            CardScale.ScaleX = sx;
            CardScale.ScaleY = sy;
            CardMove.X = moveX;
            CardMove.Y = moveY;

            // 2) 窗口可见区域（圆角裁剪区）始终包住卡片，并从卡片边界逐渐外扩到整窗
            var cardWidth = _compactWidth * sx;
            var cardHeight = _compactHeight * sy;
            var cardLeft = startCenterX + moveX - cardWidth / 2;
            var cardTop = startCenterY + moveY - cardHeight / 2;
            var cardRight = cardLeft + cardWidth;
            var cardBottom = cardTop + cardHeight;

            var expand = Math.Pow(eased, 0.78);
            var regionLeft = cardLeft + (0 - cardLeft) * expand;
            var regionTop = cardTop + (0 - cardTop) * expand;
            var regionRight = cardRight + (_finalWidth - cardRight) * expand;
            var regionBottom = cardBottom + (_finalHeight - cardBottom) * expand;
            var regionRadius = HeroCornerRadius * ((sx + sy) / 2) * (1 - expand);
            ApplyWindowRegion(regionLeft, regionTop, regionRight, regionBottom, regionRadius);

            if (progress >= 1)
            {
                CompositionTarget.Rendering -= renderHandler;
                CardScale.ScaleX = scaleTargetX;
                CardScale.ScaleY = scaleTargetY;
                CardMove.X = moveTargetX;
                CardMove.Y = moveTargetY;
                ClearWindowRegion();
                tcs.TrySetResult();
            }
        };

        CompositionTarget.Rendering += renderHandler;
        await tcs.Task;
    }

    // ==================== 窗口圆角可见区域 ====================

    private void ApplyWindowRegion(double leftDip, double topDip, double rightDip, double bottomDip, double radiusDip, bool redraw = true)
    {
        if (_hwnd == IntPtr.Zero) return;

        var left = (int)Math.Round(leftDip * _dpiX);
        var top = (int)Math.Round(topDip * _dpiY);
        var right = (int)Math.Round(rightDip * _dpiX);
        var bottom = (int)Math.Round(bottomDip * _dpiY);
        if (right <= left) right = left + 1;
        if (bottom <= top) bottom = top + 1;

        var radiusPx = (int)Math.Round(Math.Max(0, radiusDip) * Math.Min(_dpiX, _dpiY));
        var ellipse = Math.Max(0, radiusPx * 2);
        var region = CreateRoundRectRgn(left, top, right + 1, bottom + 1, ellipse, ellipse);
        if (region == IntPtr.Zero) return;
        if (SetWindowRgn(_hwnd, region, redraw) == 0)
        {
            DeleteObject(region);
        }
    }

    private void ClearWindowRegion()
    {
        if (_hwnd != IntPtr.Zero)
        {
            SetWindowRgn(_hwnd, IntPtr.Zero, true);
        }
    }

    // ==================== 缓动与裁切 ====================

    private static double Clamp01(double t) => Math.Clamp(t, 0, 1);

    private static double SmoothStep(double t)
    {
        t = Clamp01(t);
        return t * t * (3 - 2 * t);
    }

    private static double EaseOutCubic(double t)
    {
        t = Clamp01(t);
        var inv = 1 - t;
        return 1 - inv * inv * inv;
    }

    private static double EaseOutBack(double t)
    {
        t = Clamp01(t);
        const double s = 1.35;
        var u = t - 1;
        return 1 + (s + 1) * u * u * u + s * u * u;
    }

    private static double SmootherStep(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * t * (t * (t * 6 - 15) + 10);
    }

    private void CardClip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_morphStarted) return;
        UpdateClipForCurrentSize();
    }

    private void UpdateClipForCurrentSize()
    {
        var w = CardClip.ActualWidth;
        var h = CardClip.ActualHeight;
        if (w <= 0 || h <= 0) return;
        CardClip.Clip = new RectangleGeometry(new Rect(0, 0, w, h), HeroCornerRadius - 1, HeroCornerRadius - 1);
    }
}