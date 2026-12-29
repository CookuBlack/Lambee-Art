// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-6E4B-DFE6-2696  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SheepComfy.App.Services;

namespace SheepComfy.App.Views;

/// <summary>一张幻灯片条目：图片路径、标题与提示词说明。</summary>
public sealed record SlideshowEntry(string Path, string Title, string Caption);

/// <summary>
/// 全屏幻灯片播放窗口：影院暗场 + 暖珊瑚主题控制坞，
/// 转场只作用于图片本身（淡入淡出、像素溶解、缩放、推镜、圆形展开、擦除、翻入等）并随机切换。
/// 始终使用深色影院风格，避免主题切换影响全屏观感。
/// </summary>
public partial class SlideshowWindow : Window
{
    private static readonly double[] IntervalSeconds = { 2, 3, 5, 8, 12 };
    private const int DefaultSpeedIndex = 2;
    private const int ChromeHideMs = 2800;
    private const int PlayingChromeHideMs = 1800;
    private const double ChromeEdgeZone = 112;
    private const double PointerWakeThreshold = 3;
    private const int DissolveWidth = 128;
    private const int DissolveHeight = 72;

    // 变换 / 裁剪 / 蒙版都挂在 Image 的子树里。WPF 的 Storyboard.SetTarget 对具名 Freezable
    // 会静默失效，因此统一改用“从 Image 出发的属性路径”定位，确保动画真正作用到图片上。
    private const string ScaleXPath = "(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleX)";
    private const string ScaleYPath = "(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleY)";
    private const string RotatePath = "(UIElement.RenderTransform).(TransformGroup.Children)[1].(RotateTransform.Angle)";
    private const string TransXPath = "(UIElement.RenderTransform).(TransformGroup.Children)[2].(TranslateTransform.X)";
    private const string TransYPath = "(UIElement.RenderTransform).(TransformGroup.Children)[2].(TranslateTransform.Y)";
    private const string ClipRectPath = "(UIElement.Clip).(RectangleGeometry.Rect)";
    private const string ClipSweepXPath = "(UIElement.Clip).(RectangleGeometry.Transform).(TransformGroup.Children)[1].(TranslateTransform.X)";
    private const string IrisRadiusXPath = "(UIElement.Clip).(EllipseGeometry.RadiusX)";
    private const string IrisRadiusYPath = "(UIElement.Clip).(EllipseGeometry.RadiusY)";
    private const string MaskEdgePath = "(UIElement.OpacityMask).(LinearGradientBrush.GradientStops)[1].(GradientStop.Offset)";
    private const string MaskClearPath = "(UIElement.OpacityMask).(LinearGradientBrush.GradientStops)[2].(GradientStop.Offset)";
    private static readonly float[] DissolveNoise = CreateDissolveNoise(DissolveWidth, DissolveHeight);
    private static readonly SolidColorBrush LiveDotBrush = FrozenBrush("#F07669");
    private static readonly SolidColorBrush PausedDotBrush = FrozenBrush("#8C8379");

    private static SolidColorBrush FrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>预生成低分辨率有机噪声（粗网格平滑 + 细噪声），供像素溶解转场逐帧按阈值揭示图片。</summary>
    private static float[] CreateDissolveNoise(int w, int h)
    {
        const int coarseW = 28;
        const int coarseH = 16;
        var rnd = new Random(20261227);
        var coarse = new float[coarseW * coarseH];
        for (var i = 0; i < coarse.Length; i++) coarse[i] = (float)rnd.NextDouble();

        static double Sample(float[] grid, int gw, int gh, double fx, double fy)
        {
            var x0 = (int)Math.Floor(fx);
            var y0 = (int)Math.Floor(fy);
            var tx = fx - x0;
            var ty = fy - y0;
            tx = tx * tx * (3 - 2 * tx);
            ty = ty * ty * (3 - 2 * ty);
            int ClampX(int v) => Math.Clamp(v, 0, gw - 1);
            int ClampY(int v) => Math.Clamp(v, 0, gh - 1);
            var a = grid[ClampY(y0) * gw + ClampX(x0)];
            var b = grid[ClampY(y0) * gw + ClampX(x0 + 1)];
            var c = grid[ClampY(y0 + 1) * gw + ClampX(x0)];
            var d = grid[ClampY(y0 + 1) * gw + ClampX(x0 + 1)];
            var top = a + (b - a) * tx;
            var bottom = c + (d - c) * tx;
            return top + (bottom - top) * ty;
        }

        var result = new float[w * h];
        var min = float.MaxValue;
        var max = float.MinValue;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var cx = (x + 0.5) * coarseW / w - 0.5;
                var cy = (y + 0.5) * coarseH / h - 0.5;
                var organic = Sample(coarse, coarseW, coarseH, cx, cy);
                var value = (float)(organic * 0.70 + rnd.NextDouble() * 0.30);
                result[y * w + x] = value;
                if (value < min) min = value;
                if (value > max) max = value;
            }
        }
        var span = Math.Max(0.0001f, max - min);
        for (var i = 0; i < result.Length; i++) result[i] = (result[i] - min) / span;
        return result;
    }

    private enum TransitionKind
    {
        CrossFade, Dissolve, ZoomIn, ZoomOut, CrossZoom,
        SlideLeft, SlideRight, SlideUp, SlideDown,
        Curtain, DiagonalWipe, SoftSweep, Iris, Flip, PageTurn
    }

    private static readonly TransitionKind[] TransitionKinds = Enum.GetValues<TransitionKind>();

    private readonly IReadOnlyList<SlideshowEntry> _entries;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _chromeTimer;
    private readonly DispatcherTimer _progressTimer;
    private readonly Stopwatch _progressWatch = new();
    private readonly int _decodeWidth;
    private readonly List<int> _history = new();
    private readonly List<TransitionKind> _transitionBag = new();
    private readonly List<TransitionKind> _recentTransitions = new();
    private Storyboard? _activeStoryboard;
    private EllipseGeometry? _irisClip;
    private EventHandler? _dissolveHandler;
    private Stopwatch? _dissolveClock;
    private WriteableBitmap? _dissolveBitmap;
    private byte[]? _dissolvePixels;
    private Point _lastPointer;
    private bool _hasPointer;

    private int _index;
    private int _speedIndex = DefaultSpeedIndex;
    private bool _isPlaying = true;
    private bool _loop = true;
    private bool _random;
    private bool _chromeHeld;
    private bool _chromeVisible = true;
    private bool _closing;
    private int _showToken;
    private CancellationTokenSource? _preloadCts;
    private int _preloadIndex = -1;
    private BitmapImage? _preloadImage;

    public SlideshowWindow(IReadOnlyList<SlideshowEntry> entries, int startIndex)
    {
        _entries = entries;
        _index = Math.Clamp(startIndex, 0, Math.Max(0, entries.Count - 1));
        _decodeWidth = (int)Math.Clamp(SystemParameters.PrimaryScreenWidth * 1.25, 1600, 3840);

        InitializeComponent();

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromSeconds(IntervalSeconds[_speedIndex])
        };
        _timer.Tick += (_, _) => _ = AutoAdvanceAsync();

        _progressTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _progressTimer.Tick += (_, _) => UpdateProgress();

        _chromeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(ChromeHideMs)
        };
        _chromeTimer.Tick += (_, _) =>
        {
            _chromeTimer.Stop();
            if (_isPlaying && !_chromeHeld && _chromeVisible) SetChromeVisible(false, animate: true);
        };

        Loaded += async (_, _) =>
        {
            UpdatePlayButton();
            UpdatePlayStatus();
            SpeedText.Text = Loc.F("{0} 秒 / 张", IntervalSeconds[_speedIndex]);
            // 记录初始指针位置：图片切换 / 光标显隐产生的同位置 MouseMove 不应把控制条重新唤出
            _lastPointer = Mouse.GetPosition(Root);
            _hasPointer = true;
            if (SystemParameters.ClientAreaAnimation)
            {
                // 开场黑场淡入：只动画顶层遮罩的透明度，不对 Root 做 Opacity 动画
                //（祖先半透明会让带 DropShadowEffect 的圆角按钮被拉成直角色块）
                FadeCover.Visibility = Visibility.Visible;
                var coverFade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                coverFade.Completed += (_, _) =>
                {
                    FadeCover.BeginAnimation(OpacityProperty, null);
                    FadeCover.Opacity = 1;
                    FadeCover.Visibility = Visibility.Collapsed;
                };
                FadeCover.BeginAnimation(OpacityProperty, coverFade);
            }
            SetChromeVisible(true, animate: false);
            RestartChromeTimer();
            await ShowEntryAsync(_index, instant: true);
        };
        Closed += (_, _) => Cleanup();
    }

    private void Cleanup()
    {
        _closing = true;
        _timer.Stop();
        _chromeTimer.Stop();
        _progressTimer.Stop();
        _progressWatch.Stop();
        // 只取消不立即 Dispose：预加载任务仍可能持有其 Token
        _preloadCts?.Cancel();
        _preloadCts = null;
        StopActiveTransition();
        BackImage.Source = null;
        FrontImage.Source = null;
        _preloadImage = null;
    }

    // ===== 切换与播放 =====

    private async Task AutoAdvanceAsync()
    {
        _timer.Stop();
        _progressTimer.Stop();
        _progressWatch.Stop();
        if (_closing || !_isPlaying) return;
        await AdvanceAsync(auto: true);
    }

    private async Task AdvanceAsync(bool auto)
    {
        if (_entries.Count == 0) return;
        if (_entries.Count == 1)
        {
            if (auto && !_loop) StopPlayback();
            else RestartTimer();
            return;
        }

        int next;
        if (_random)
        {
            next = PickRandomOther();
            _history.Add(_index);
            if (_history.Count > 64) _history.RemoveAt(0);
        }
        else
        {
            next = _index + 1;
            if (next >= _entries.Count)
            {
                if (!_loop)
                {
                    if (auto) StopPlayback();
                    return;
                }
                next = 0;
            }
        }
        await ShowEntryAsync(next, instant: false);
    }

    private async Task GoPreviousAsync()
    {
        if (_entries.Count <= 1) return;
        int prev;
        if (_random && _history.Count > 0)
        {
            prev = _history[^1];
            _history.RemoveAt(_history.Count - 1);
        }
        else
        {
            prev = _index - 1;
            if (prev < 0) prev = _loop ? _entries.Count - 1 : 0;
        }
        if (prev == _index) return;
        await ShowEntryAsync(prev, instant: false);
    }

    private int PickRandomOther()
    {
        if (_entries.Count <= 1) return _index;
        if (_entries.Count == 2) return 1 - _index;
        int next;
        do next = Random.Shared.Next(_entries.Count);
        while (next == _index);
        return next;
    }

    private int PeekNextIndex()
    {
        if (_entries.Count <= 1) return -1;
        if (_random) return PickRandomOther();
        if (_index + 1 < _entries.Count) return _index + 1;
        return _loop ? 0 : -1;
    }

    private async Task ShowEntryAsync(int index, bool instant)
    {
        if (_closing || index < 0 || index >= _entries.Count) return;
        var token = ++_showToken;
        _index = index;
        var entry = _entries[index];
        UpdateHeader(entry);
        _progressTimer.Stop();
        _progressWatch.Stop();
        ProgressScale.ScaleX = 0;

        ErrorText.Visibility = Visibility.Collapsed;
        // 只取消不立即 Dispose：预加载任务仍可能持有其 Token
        _preloadCts?.Cancel();
        _preloadCts = null;

        BitmapImage? image = null;
        if (_preloadIndex == index && _preloadImage is not null)
        {
            image = _preloadImage;
            _preloadImage = null;
            _preloadIndex = -1;
        }
        if (image is null)
        {
            var width = _decodeWidth;
            var path = entry.Path;
            image = await Task.Run(() => LoadFrozen(path, width));
        }
        if (_closing || token != _showToken) return;

        if (image is null)
        {
            ErrorText.Text = Loc.F("无法加载这张图片：{0}", entry.Title);
            ErrorText.Visibility = Visibility.Visible;
        }

        ApplyTransition(image, token, instant);

        RestartTimer();
        _ = PreloadNextAsync();
    }

    /// <summary>
    /// 洗牌袋式随机：一轮内不重复地遍历所有转场，避免连续出现相似效果；
    /// 每轮交界处也会避开上一轮最后一个效果。
    /// </summary>
    private TransitionKind PickTransition()
    {
        if (_transitionBag.Count == 0)
        {
            var pool = TransitionKinds.ToList();
            for (var i = pool.Count - 1; i > 0; i--)
            {
                var j = Random.Shared.Next(i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }
            if (_recentTransitions.Count > 0 && pool.Count > 1 && pool[0] == _recentTransitions[^1])
                (pool[0], pool[pool.Count - 1]) = (pool[pool.Count - 1], pool[0]);
            _transitionBag.AddRange(pool);
        }
        var kind = _transitionBag[0];
        _transitionBag.RemoveAt(0);
        _recentTransitions.Add(kind);
        if (_recentTransitions.Count > 2) _recentTransitions.RemoveAt(0);
        return kind;
    }

    private void ApplyTransition(BitmapImage? image, int token, bool instant)
    {
        // 先把上一张（或尚未完成的上一段转场）落到底层并清理转场资源
        CommitFrontToBack();

        if (instant || BackImage.Source is null || !SystemParameters.ClientAreaAnimation)
        {
            FrontImage.Source = null;
            BackImage.Source = image;
            BackImage.Opacity = 1;
            ResetStageTransforms();
            return;
        }

        var kind = PickTransition();
        var durationMs = kind switch
        {
            TransitionKind.Dissolve => 760,
            TransitionKind.SoftSweep => 760,
            TransitionKind.DiagonalWipe => 720,
            TransitionKind.Curtain => 720,
            TransitionKind.Iris => 760,
            TransitionKind.Flip => 680,
            TransitionKind.PageTurn => 720,
            TransitionKind.SlideLeft or TransitionKind.SlideRight or TransitionKind.SlideUp or TransitionKind.SlideDown => 640,
            TransitionKind.ZoomIn or TransitionKind.ZoomOut or TransitionKind.CrossZoom => 700,
            _ => 580
        };
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var easeInOutSoft = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeOutStrong = new QuinticEase { EasingMode = EasingMode.EaseOut };

        var storyboard = new Storyboard();
        void Add(DependencyObject target, DependencyProperty property, double from, double to,
            IEasingFunction? easing = null, double beginMs = 0, double? overrideMs = null)
        {
            var animation = new DoubleAnimation(from, to, overrideMs is { } ms ? TimeSpan.FromMilliseconds(ms) : duration)
            {
                EasingFunction = easing ?? ease,
                FillBehavior = FillBehavior.Stop
            };
            // 注意：不要给 BeginTime 赋 null（哪怕默认值就是 null），
            // WPF 会把它当作显式本地值并导致该动画时钟永远停在 0。
            if (beginMs > 0) animation.BeginTime = TimeSpan.FromMilliseconds(beginMs);
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, new PropertyPath(property));
            storyboard.Children.Add(animation);
        }
        void AddOpacity(DependencyObject target, double from, double to, IEasingFunction? easing = null, double beginMs = 0)
            => Add(target, OpacityProperty, from, to, easing ?? easeOut, beginMs);
        void AddPath(DependencyObject target, string path, double from, double to, IEasingFunction? easing = null, double? overrideMs = null)
        {
            var animation = new DoubleAnimation(from, to, overrideMs is { } ms ? TimeSpan.FromMilliseconds(ms) : duration)
            {
                EasingFunction = easing ?? ease,
                FillBehavior = FillBehavior.Stop
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, new PropertyPath(path));
            storyboard.Children.Add(animation);
        }

        var width = Math.Max(1, Root.ActualWidth);
        var height = Math.Max(1, Root.ActualHeight);

        switch (kind)
        {
            case TransitionKind.CrossFade:
                // 纯交叉淡入淡出：旧图保持在底层，新图平滑覆盖
                AddOpacity(FrontImage, 0, 1, easeInOutSoft);
                break;

            case TransitionKind.Dissolve:
                // 像素/纹理溶解：噪声阈值逐帧扫过，新图从细腻斑点中逐渐显现
                SetupPixelDissolve(storyboard, duration, easeOut);
                break;

            case TransitionKind.ZoomIn:
                // 放大淡入：新图由略大推近落定，旧图轻退
                AddOpacity(FrontImage, 0, 1, easeOut);
                AddPath(FrontImage, ScaleXPath, 1.11, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.11, 1, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 1.045, easeOut);
                AddPath(BackImage, ScaleYPath, 1, 1.045, easeOut);
                break;

            case TransitionKind.ZoomOut:
                // 缩小淡入：新图从略小放大到位，旧图向内收拢
                AddOpacity(FrontImage, 0, 1, easeOut);
                AddPath(FrontImage, ScaleXPath, 0.88, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 0.88, 1, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 0.94, easeInOutSoft);
                AddPath(BackImage, ScaleYPath, 1, 0.94, easeInOutSoft);
                break;

            case TransitionKind.CrossZoom:
                // 双图交叉缩放：旧图放大淡出，新图从近景拉回到位
                AddOpacity(FrontImage, 0.18, 1, easeOut);
                AddPath(FrontImage, ScaleXPath, 1.14, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.14, 1, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 0.90, easeOut);
                AddPath(BackImage, ScaleYPath, 1, 0.90, easeOut);
                break;

            case TransitionKind.SlideLeft:
                // 电影推镜：新图从右侧推入，旧图向左侧退让
                FrontImage.Opacity = 1;
                AddPath(FrontImage, TransXPath, width * 0.62, 0, easeOutStrong);
                AddPath(FrontImage, ScaleXPath, 1.02, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.02, 1, easeOutStrong);
                AddPath(BackImage, TransXPath, 0, -width * 0.14, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 0.975, easeOutStrong);
                AddPath(BackImage, ScaleYPath, 1, 0.975, easeOutStrong);
                AddOpacity(BackImage, 1, 0.78, easeOut);
                break;

            case TransitionKind.SlideRight:
                FrontImage.Opacity = 1;
                AddPath(FrontImage, TransXPath, -width * 0.62, 0, easeOutStrong);
                AddPath(FrontImage, ScaleXPath, 1.02, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.02, 1, easeOutStrong);
                AddPath(BackImage, TransXPath, 0, width * 0.14, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 0.975, easeOutStrong);
                AddPath(BackImage, ScaleYPath, 1, 0.975, easeOutStrong);
                AddOpacity(BackImage, 1, 0.78, easeOut);
                break;

            case TransitionKind.SlideUp:
                FrontImage.Opacity = 1;
                AddPath(FrontImage, TransYPath, height * 0.56, 0, easeOutStrong);
                AddPath(FrontImage, ScaleXPath, 1.02, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.02, 1, easeOutStrong);
                AddPath(BackImage, TransYPath, 0, -height * 0.10, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 0.975, easeOutStrong);
                AddPath(BackImage, ScaleYPath, 1, 0.975, easeOutStrong);
                AddOpacity(BackImage, 1, 0.78, easeOut);
                break;

            case TransitionKind.SlideDown:
                FrontImage.Opacity = 1;
                AddPath(FrontImage, TransYPath, -height * 0.56, 0, easeOutStrong);
                AddPath(FrontImage, ScaleXPath, 1.02, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.02, 1, easeOutStrong);
                AddPath(BackImage, TransYPath, 0, height * 0.10, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 0.975, easeOutStrong);
                AddPath(BackImage, ScaleYPath, 1, 0.975, easeOutStrong);
                AddOpacity(BackImage, 1, 0.78, easeOut);
                break;

            case TransitionKind.Curtain:
                // 幕帘展开：新图从画面中央向左右同时展开
                FrontImage.Opacity = 1;
                AddPath(FrontImage, ScaleXPath, 1.025, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.025, 1, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 1.015, easeOut);
                AddPath(BackImage, ScaleYPath, 1, 1.015, easeOut);
                var curtain = new RectAnimation(new Rect(width / 2, 0, 0, height), new Rect(0, 0, width, height), duration)
                {
                    EasingFunction = easeOutStrong,
                    FillBehavior = FillBehavior.Stop
                };
                Storyboard.SetTarget(curtain, FrontImage);
                Storyboard.SetTargetProperty(curtain, new PropertyPath(ClipRectPath));
                storyboard.Children.Add(curtain);
                break;

            case TransitionKind.DiagonalWipe:
                // 对角擦除：新图沿斜向幕线从左下扫向右上展开
                FrontImage.Opacity = 1;
                var sweepMove = new TranslateTransform(-width * 2.05, 0);
                var sweepClip = new RectangleGeometry(
                    new Rect(-width * 0.6, -height, width * 2.2, height * 3), 0, 0,
                    new TransformGroup
                    {
                        Children =
                        {
                            new RotateTransform(-18, width / 2, height / 2),
                            sweepMove
                        }
                    });
                FrontImage.Clip = sweepClip;
                AddPath(FrontImage, ScaleXPath, 1.03, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.03, 1, easeOutStrong);
                AddPath(FrontImage, ClipSweepXPath, -width * 2.05, 0, easeInOutSoft);
                AddPath(BackImage, ScaleXPath, 1, 1.02, easeOut);
                AddPath(BackImage, ScaleYPath, 1, 1.02, easeOut);
                break;

            case TransitionKind.SoftSweep:
                // 柔边斜向擦除：用渐变蒙版扫过画面，没有生硬边界
                FrontImage.Opacity = 1;
                var mask = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.RelativeToBoundingBox,
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1)
                };
                var maskBase = new GradientStop(Colors.White, 0);
                var maskEdge = new GradientStop(Colors.White, -0.3);
                var maskClear = new GradientStop(Color.FromArgb(0, 255, 255, 255), 0);
                mask.GradientStops.Add(maskBase);
                mask.GradientStops.Add(maskEdge);
                mask.GradientStops.Add(maskClear);
                FrontImage.OpacityMask = mask;
                AddPath(FrontImage, MaskEdgePath, -0.3, 1.0, easeInOutSoft);
                AddPath(FrontImage, MaskClearPath, 0.0, 1.3, easeInOutSoft);
                AddPath(FrontImage, ScaleXPath, 1.03, 1, easeOut);
                AddPath(FrontImage, ScaleYPath, 1.03, 1, easeOut);
                AddPath(BackImage, ScaleXPath, 1, 1.025, easeOut);
                AddPath(BackImage, ScaleYPath, 1, 1.025, easeOut);
                break;

            case TransitionKind.Iris:
                // 光圈展开：新图从随机焦点以圆形向四周扩散
                AddIrisReveal(storyboard, width, height, duration, easeOutStrong, 0.30, 0.72, 0.30, 0.72);
                AddPath(FrontImage, ScaleXPath, 1.045, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.045, 1, easeOutStrong);
                AddPath(BackImage, ScaleXPath, 1, 1.03, easeOut);
                AddPath(BackImage, ScaleYPath, 1, 1.03, easeOut);
                break;

            case TransitionKind.Flip:
                // 横向翻入：新图带轻微透视感翻开落定，旧图收拢
                FrontImage.Opacity = 1;
                AddPath(FrontImage, ScaleXPath, 0.74, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 1.04, 1, easeOutStrong);
                AddPath(FrontImage, RotatePath, -1.6, 0, easeOutStrong);
                AddOpacity(FrontImage, 0.25, 1, easeOut);
                AddPath(BackImage, ScaleXPath, 1, 0.955, easeInOutSoft);
                AddPath(BackImage, ScaleYPath, 1, 0.955, easeInOutSoft);
                AddPath(BackImage, RotatePath, 0, 0.7, easeInOutSoft);
                break;

            case TransitionKind.PageTurn:
                // 翻页：新图带着轻微倾角与位移翻入，旧图向内收束
                AddPath(FrontImage, TransXPath, width * 0.26, 0, easeOutStrong);
                AddPath(FrontImage, TransYPath, height * 0.05, 0, easeOutStrong);
                AddPath(FrontImage, ScaleXPath, 1.06, 1, easeOutStrong);
                AddPath(FrontImage, ScaleYPath, 0.96, 1, easeOutStrong);
                AddPath(FrontImage, RotatePath, 3.0, 0, easeOutStrong);
                AddOpacity(FrontImage, 0.25, 1, easeOut);
                AddPath(BackImage, ScaleXPath, 1, 0.96, easeInOutSoft);
                AddPath(BackImage, ScaleYPath, 1, 0.96, easeInOutSoft);
                AddPath(BackImage, RotatePath, 0, -1.0, easeInOutSoft);
                break;

            default:
                AddOpacity(FrontImage, 0, 1, easeInOutSoft);
                break;
        }

        storyboard.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_activeStoryboard, storyboard)) return;
            _activeStoryboard = null;
            if (_closing || token != _showToken) return;
            ClearTransitionArtifacts();
            BackImage.Source = image;
            BackImage.Opacity = 1;
            ResetStageTransforms();
            FrontImage.Opacity = 0;
            FrontImage.Source = null;
        };
        _activeStoryboard = storyboard;
        FrontImage.Source = image;
        storyboard.Begin();
    }

    /// <summary>像素溶解：用低分辨率噪声阈值生成实时透明度蒙版，只作用于图片本身，开销极低。</summary>
    private void SetupPixelDissolve(Storyboard storyboard, TimeSpan duration, IEasingFunction scaleEase)
    {
        ClearPixelDissolve();
        var bitmap = new WriteableBitmap(DissolveWidth, DissolveHeight, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[DissolveWidth * DissolveHeight * 4];
        bitmap.WritePixels(new Int32Rect(0, 0, DissolveWidth, DissolveHeight), pixels, DissolveWidth * 4, 0);
        FrontImage.OpacityMask = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        FrontImage.Opacity = 1;
        _dissolveBitmap = bitmap;
        _dissolvePixels = pixels;
        _dissolveClock = Stopwatch.StartNew();

        var scaleX = new DoubleAnimation(1.025, 1, duration)
        {
            EasingFunction = scaleEase,
            FillBehavior = FillBehavior.Stop
        };
        var scaleY = new DoubleAnimation(1.025, 1, duration)
        {
            EasingFunction = scaleEase,
            FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(scaleX, FrontImage);
        Storyboard.SetTargetProperty(scaleX, new PropertyPath(ScaleXPath));
        Storyboard.SetTarget(scaleY, FrontImage);
        Storyboard.SetTargetProperty(scaleY, new PropertyPath(ScaleYPath));
        storyboard.Children.Add(scaleX);
        storyboard.Children.Add(scaleY);

        var totalMs = Math.Max(1, duration.TotalMilliseconds);
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            if (_closing || !ReferenceEquals(_dissolveHandler, handler)) return;
            var t = Math.Clamp(_dissolveClock!.Elapsed.TotalMilliseconds / totalMs, 0, 1);
            var eased = t * t * (3 - 2 * t);
            var threshold = -0.08 + 1.16 * eased;
            var px = _dissolvePixels;
            if (px is null) return;
            for (var i = 0; i < DissolveNoise.Length; i++)
            {
                var on = DissolveNoise[i] <= threshold ? 255 : 0;
                var o = i * 4;
                px[o] = (byte)on;
                px[o + 1] = (byte)on;
                px[o + 2] = (byte)on;
                px[o + 3] = (byte)on;
            }
            _dissolveBitmap!.WritePixels(new Int32Rect(0, 0, DissolveWidth, DissolveHeight), px, DissolveWidth * 4, 0);
            if (t >= 1)
            {
                if (ReferenceEquals(_dissolveHandler, handler))
                {
                    CompositionTarget.Rendering -= handler;
                    _dissolveHandler = null;
                }
                _dissolveClock?.Stop();
            }
        };
        _dissolveHandler = handler;
        CompositionTarget.Rendering += handler;
    }

    private void ClearPixelDissolve()
    {
        if (_dissolveHandler is not null)
        {
            CompositionTarget.Rendering -= _dissolveHandler;
            _dissolveHandler = null;
        }
        _dissolveClock?.Stop();
        _dissolveClock = null;
        _dissolveBitmap = null;
        _dissolvePixels = null;
    }

    private void AddIrisReveal(Storyboard storyboard, double width, double height, TimeSpan duration,
        IEasingFunction easing, double minX, double maxX, double minY, double maxY)
    {
        var fx = width * (minX + Random.Shared.NextDouble() * (maxX - minX));
        var fy = height * (minY + Random.Shared.NextDouble() * (maxY - minY));
        var iris = new EllipseGeometry(new Point(fx, fy), 0, 0);
        _irisClip = iris;
        FrontImage.Clip = iris;
        FrontImage.Opacity = 1;
        var maxRadius = Math.Max(
            Math.Sqrt(fx * fx + fy * fy),
            Math.Max(
                Math.Sqrt((width - fx) * (width - fx) + fy * fy),
                Math.Max(
                    Math.Sqrt(fx * fx + (height - fy) * (height - fy)),
                    Math.Sqrt((width - fx) * (width - fx) + (height - fy) * (height - fy))))) + 48;
        var irisX = new DoubleAnimation(0, maxRadius, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop };
        var irisY = new DoubleAnimation(0, maxRadius, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop };
        Storyboard.SetTarget(irisX, FrontImage);
        Storyboard.SetTargetProperty(irisX, new PropertyPath(IrisRadiusXPath));
        Storyboard.SetTarget(irisY, FrontImage);
        Storyboard.SetTargetProperty(irisY, new PropertyPath(IrisRadiusYPath));
        storyboard.Children.Add(irisX);
        storyboard.Children.Add(irisY);
    }

    private void ResetStageTransforms()
    {
        FrontScale.ScaleX = FrontScale.ScaleY = 1;
        FrontRotate.Angle = 0;
        FrontTranslate.X = FrontTranslate.Y = 0;
        BackScale.ScaleX = BackScale.ScaleY = 1;
        BackRotate.Angle = 0;
        BackTranslate.X = BackTranslate.Y = 0;
        FrontClip.Rect = new Rect(-4000, -4000, 12000, 12000);
    }

    /// <summary>清理上一段转场的所有临时资源（裁剪、蒙版、模糊、粒子、闪光与变换动画）。</summary>
    private void ClearTransitionArtifacts()
    {
        FrontImage.BeginAnimation(OpacityProperty, null);
        BackImage.BeginAnimation(OpacityProperty, null);
        FrontScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        FrontScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        FrontRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        FrontTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        FrontTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        BackScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        BackScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        BackRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        BackTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        BackTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        FrontClip.BeginAnimation(RectangleGeometry.RectProperty, null);
        if (_irisClip is not null)
        {
            _irisClip.BeginAnimation(EllipseGeometry.RadiusXProperty, null);
            _irisClip.BeginAnimation(EllipseGeometry.RadiusYProperty, null);
            _irisClip = null;
        }
        if (!ReferenceEquals(FrontImage.Clip, FrontClip)) FrontImage.Clip = FrontClip;
        ClearPixelDissolve();
        FrontImage.OpacityMask = null;
        FrontImage.Effect = null;
        BackImage.Effect = null;
        ResetStageTransforms();
    }

    /// <summary>取消当前正在进行的转场动画，并恢复各图层的基准状态（不触发 Completed 落盘）。</summary>
    private void StopActiveTransition()
    {
        var active = _activeStoryboard;
        _activeStoryboard = null;
        if (active is not null)
        {
            try { active.Stop(); } catch { /* 已结束或已卸载时忽略 */ }
        }
        ClearTransitionArtifacts();
        FrontImage.Opacity = 0;
        BackImage.Opacity = 1;
    }

    /// <summary>用户连续点击切换时，把尚未完成转场的上层画面直接落到底层，避免闪回旧图。</summary>
    private void CommitFrontToBack()
    {
        var pending = FrontImage.Source;
        StopActiveTransition();
        if (pending is not null)
        {
            BackImage.Source = pending;
            BackImage.Opacity = 1;
        }
        ResetStageTransforms();
        FrontImage.Opacity = 0;
        FrontImage.Source = null;
    }

    private async Task PreloadNextAsync()
    {
        var next = PeekNextIndex();
        if (next < 0 || next == _index) return;
        var cts = new CancellationTokenSource();
        _preloadCts = cts;
        var path = _entries[next].Path;
        var width = _decodeWidth;
        try
        {
            var image = await Task.Run(() => LoadFrozen(path, width), cts.Token);
            if (cts.IsCancellationRequested || _closing) return;
            _preloadIndex = next;
            _preloadImage = image;
        }
        catch (OperationCanceledException)
        {
            // 已开始显示其他图片，预加载取消
        }
    }

    private static BitmapImage? LoadFrozen(string path, int decodeWidth)
    {
        try
        {
            if (!System.IO.File.Exists(path)) return null;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.DecodePixelWidth = decodeWidth;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private void UpdateHeader(SlideshowEntry entry)
    {
        IndexText.Text = $"{_index + 1:00} / {_entries.Count:00}";
        TitleText.Text = entry.Title;
        TitleText.ToolTip = entry.Caption;
        Title = Loc.F("幻灯片播放 · {0}", entry.Title);
    }

    // ===== 计时器与播放状态 =====

    private void RestartTimer()
    {
        _timer.Stop();
        _progressTimer.Stop();
        _progressWatch.Stop();
        _timer.Interval = TimeSpan.FromSeconds(IntervalSeconds[_speedIndex]);
        ProgressScale.ScaleX = 0;
        if (_isPlaying)
        {
            _progressWatch.Restart();
            _timer.Start();
            _progressTimer.Start();
        }
        UpdatePlayStatus();
    }

    private void UpdateProgress()
    {
        if (!_isPlaying) return;
        var total = IntervalSeconds[_speedIndex];
        var elapsed = _progressWatch.Elapsed.TotalSeconds;
        ProgressScale.ScaleX = Math.Clamp(elapsed / total, 0, 1);
    }

    private void UpdatePlayStatus()
    {
        PlayStatusText.Text = Loc.T(_isPlaying ? "自动轮播" : "已暂停");
        PlayStatusDot.Fill = _isPlaying ? LiveDotBrush : PausedDotBrush;
    }

    private void StopPlayback()
    {
        _isPlaying = false;
        _timer.Stop();
        _progressTimer.Stop();
        _progressWatch.Stop();
        ProgressScale.ScaleX = 0;
        UpdatePlayButton();
        UpdatePlayStatus();
        SetChromeVisible(true, animate: true);
    }

    private void UpdatePlayButton()
    {
        PlayIcon.Text = _isPlaying ? "\uE769" : "\uE768";
        PlayButton.ToolTip = Loc.T(_isPlaying ? "暂停（空格）" : "继续播放（空格）");
        // 播放 / 暂停按钮始终保留，避免随机模式下控制条布局跳动
        PlayButton.Visibility = Visibility.Visible;
    }

    private async void TogglePlayAsync()
    {
        _isPlaying = !_isPlaying;
        UpdatePlayButton();
        UpdatePlayStatus();
        if (_isPlaying)
        {
            if (_entries.Count > 1 && !_loop && _index >= _entries.Count - 1 && BackImage.Source is not null)
                await ShowEntryAsync(0, instant: false);
            else
                RestartTimer();
        }
        else
        {
            _timer.Stop();
            _progressTimer.Stop();
            _progressWatch.Stop();
        }
        if (_isPlaying)
        {
            // 继续播放后让控制条自然收起；若鼠标还停在控制条上则保持显示，移开后再自动隐藏
            if (!_chromeHeld) SetChromeVisible(false, animate: true);
            RestartChromeTimer();
        }
        else ShowChrome();
    }

    // ===== 交互事件 =====

    private void TogglePlay_Click(object sender, RoutedEventArgs e) => TogglePlayAsync();

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        _ = GoPreviousAsync();
        ShowChrome();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        _ = AdvanceAsync(auto: false);
        ShowChrome();
    }

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        _speedIndex = (_speedIndex + 1) % IntervalSeconds.Length;
        SpeedText.Text = Loc.F("{0} 秒 / 张", IntervalSeconds[_speedIndex]);
        RestartTimer();
        ShowChrome();
    }

    private void RandomToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _random = RandomToggle.IsChecked == true;
        _history.Clear();
        _preloadImage = null;
        _preloadIndex = -1;
        UpdatePlayButton();
        RestartTimer();
        _ = PreloadNextAsync();
        ShowChrome();
    }

    private void LoopToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _loop = LoopToggle.IsChecked == true;
        RestartTimer();
        ShowChrome();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.Space:
                TogglePlayAsync();
                e.Handled = true;
                break;
            case Key.Left:
                _ = GoPreviousAsync();
                ShowChrome();
                e.Handled = true;
                break;
            case Key.Right:
                _ = AdvanceAsync(auto: false);
                ShowChrome();
                e.Handled = true;
                break;
            case Key.R:
                RandomToggle.IsChecked = !(RandomToggle.IsChecked == true);
                e.Handled = true;
                break;
            case Key.L:
                LoopToggle.IsChecked = !(LoopToggle.IsChecked == true);
                e.Handled = true;
                break;
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsWithin(e.OriginalSource as DependencyObject, BottomBar) ||
            IsWithin(e.OriginalSource as DependencyObject, TopBar))
            return;
        TogglePlayAsync();
        e.Handled = true;
    }

    private void Root_MouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(Root);
        // 忽略图片切换、光标显隐等引起的“同位置”MouseMove，这是控制条反复闪现的根源
        if (_hasPointer
            && Math.Abs(pos.X - _lastPointer.X) < PointerWakeThreshold
            && Math.Abs(pos.Y - _lastPointer.Y) < PointerWakeThreshold)
            return;
        _lastPointer = pos;
        _hasPointer = true;

        // 播放中只有鼠标真正移到上下边缘区域才唤出控制层；画面中央随意移动不打扰观影
        if (_isPlaying
            && pos.Y > ChromeEdgeZone
            && pos.Y < Root.ActualHeight - ChromeEdgeZone)
            return;

        ShowChrome();
    }

    private void Chrome_MouseEnter(object sender, MouseEventArgs e)
    {
        _chromeHeld = true;
        _chromeTimer.Stop();
        SetChromeVisible(true, animate: false);
    }

    private void Chrome_MouseLeave(object sender, MouseEventArgs e)
    {
        _chromeHeld = false;
        RestartChromeTimer();
    }

    private void RestartChromeTimer()
    {
        _chromeTimer.Stop();
        if (_closing) return;
        _chromeTimer.Interval = TimeSpan.FromMilliseconds(_isPlaying ? PlayingChromeHideMs : ChromeHideMs);
        _chromeTimer.Start();
    }

    private void ShowChrome()
    {
        if (!_chromeVisible) SetChromeVisible(true, animate: true);
        if (!_chromeHeld) RestartChromeTimer();
    }

    private void SetChromeVisible(bool visible, bool animate)
    {
        _chromeVisible = visible;
        TopBar.IsHitTestVisible = visible;
        BottomBar.IsHitTestVisible = visible;
        TopScrim.IsHitTestVisible = false;
        BottomScrim.IsHitTestVisible = false;

        var animateNow = animate && SystemParameters.ClientAreaAnimation;
        void Fade(FrameworkElement element, double targetMs)
        {
            element.BeginAnimation(OpacityProperty, null);
            if (!animateNow)
            {
                element.Opacity = visible ? 1 : 0;
                return;
            }
            element.Opacity = visible ? 0 : 1;
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(visible ? 1 : 0, TimeSpan.FromMilliseconds(targetMs))
            {
                EasingFunction = new CubicEase { EasingMode = visible ? EasingMode.EaseOut : EasingMode.EaseIn }
            });
        }
        void Slide(TranslateTransform transform, double hiddenOffset)
        {
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            if (!animateNow)
            {
                transform.Y = 0;
                return;
            }
            transform.Y = 0;
            transform.BeginAnimation(TranslateTransform.YProperty, visible
                ? new DoubleAnimation(hiddenOffset, 0, TimeSpan.FromMilliseconds(280))
                {
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                }
                : new DoubleAnimation(0, hiddenOffset, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                });
        }

        Fade(TopBar, 220);
        Fade(BottomBar, 240);
        Fade(TopScrim, 260);
        Fade(BottomScrim, 260);
        Slide(TopTranslate, -14);
        Slide(BottomTranslate, 18);
        Cursor = visible ? Cursors.Arrow : Cursors.None;
    }

    private static bool IsWithin(DependencyObject? source, DependencyObject target)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, target)) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
}