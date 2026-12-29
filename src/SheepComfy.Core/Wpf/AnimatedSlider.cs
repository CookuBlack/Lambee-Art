// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A7A3-2253-1633  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace SheepComfy.Core.Wpf;

/// <summary>
/// 带弹簧动画与松手惯性的滑块：拖动时填充条直接跟随手指并记录速度；松手后按速度轻微滑行，
/// 再通过弹簧回落到当前值（带刻度时即最近有效刻度）；数值被程序改变时，填充条用带轻微过冲的弹簧动画平滑追上目标位置。
/// 模板需包含名为 PART_Fill 的 Border（左对齐的填充条，宽度由本控件驱动）。
/// </summary>
public class AnimatedSlider : Slider
{
    private const double DefaultThumbWidth = 16;

    private Border? _fill;
    private Thumb? _thumb;
    private Thumb? _hookedThumb;
    private DispatcherTimer? _timer;

    // _shown 为当前显示的进度比例（0..1），_target 为目标比例
    private double _shown;
    private double _target;
    private double _velocity;
    private bool _ready;

    // 拖动速度采样（比例 / 秒）
    private long _lastSampleTimestamp;
    private double _lastSampleRatio;
    private double _dragVelocity;

    public AnimatedSlider()
    {
        Loaded += (_, _) =>
        {
            _ready = true;
            StopAnimation();
            _shown = _target = Ratio;
            ApplyWidth();
        };
        Unloaded += (_, _) => StopAnimation();
        SizeChanged += (_, _) => ApplyWidth();
    }

    private double Ratio => Maximum > Minimum
        ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1)
        : 0;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_hookedThumb is not null)
        {
            _hookedThumb.DragStarted -= OnThumbDragStarted;
            _hookedThumb.DragDelta -= OnThumbDragDelta;
            _hookedThumb.DragCompleted -= OnThumbDragCompleted;
        }
        _fill = GetTemplateChild("PART_Fill") as Border;
        _thumb = GetTemplateChild("PART_Track") is Track track ? track.Thumb : null;
        _hookedThumb = _thumb;
        if (_hookedThumb is not null)
        {
            _hookedThumb.DragStarted += OnThumbDragStarted;
            _hookedThumb.DragDelta += OnThumbDragDelta;
            _hookedThumb.DragCompleted += OnThumbDragCompleted;
        }
        StopAnimation();
        _shown = _target = Ratio;
        ApplyWidth();
    }

    private void OnThumbDragStarted(object sender, DragStartedEventArgs e)
    {
        _dragVelocity = 0;
        _lastSampleTimestamp = 0;
        _lastSampleRatio = Ratio;
        StopAnimation();
        _shown = _target = Ratio;
        ApplyWidth();
    }

    private void OnThumbDragDelta(object sender, DragDeltaEventArgs e)
    {
        // 用于让松手判断“最后一次移动是否已经停顿”，避免停住很久后松手仍继续滑行
        var now = Stopwatch.GetTimestamp();
        if (_lastSampleTimestamp == 0) _lastSampleTimestamp = now;
    }

    private void OnThumbDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var ratio = Ratio;
        var now = Stopwatch.GetTimestamp();
        var idleSeconds = _lastSampleTimestamp == 0
            ? 1.0
            : (now - _lastSampleTimestamp) / (double)Stopwatch.Frequency;

        StopAnimation();
        _shown = _target = ratio;
        var releaseVelocity = idleSeconds > 0.09 ? 0 : Math.Clamp(_dragVelocity, -1.6, 1.6);
        _dragVelocity = 0;
        _lastSampleTimestamp = 0;

        if (SystemParameters.ClientAreaAnimation && Math.Abs(releaseVelocity) > 0.22)
        {
            // 松手后先顺着拖动方向短暂滑行，再由弹簧拉回当前刻度
            _velocity = releaseVelocity * 0.55;
            StartTimer();
        }
        else
        {
            ApplyWidth();
        }
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        var ratio = Ratio;

        // 模板未就绪、正在拖动滑块时不做动画，直接跟随；同时记录拖动速度
        if (!_ready || _fill is null || _thumb?.IsDragging == true)
        {
            if (_thumb?.IsDragging == true) TrackDragVelocity(ratio);
            StopAnimation();
            _shown = _target = ratio;
            ApplyWidth();
            return;
        }

        StartSpring(ratio);
    }

    private void TrackDragVelocity(double ratio)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastSampleTimestamp != 0)
        {
            var dt = (now - _lastSampleTimestamp) / (double)Stopwatch.Frequency;
            if (dt is > 0.004 and < 0.15)
            {
                var instant = (ratio - _lastSampleRatio) / dt;
                _dragVelocity = _dragVelocity * 0.55 + instant * 0.45;
            }
            else if (dt >= 0.15)
            {
                _dragVelocity = 0;
            }
        }
        _lastSampleTimestamp = now;
        _lastSampleRatio = ratio;
    }

    private void StartSpring(double target)
    {
        _target = target;
        StartTimer();
    }

    private void StartTimer()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += OnTick;
        }
        if (!_timer.IsEnabled) _timer.Start();
    }

    private void StopAnimation()
    {
        _timer?.Stop();
        _velocity = 0;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        const double dt = 0.016;
        const double stiffness = 180;
        const double damping = 18;

        var a = (_target - _shown) * stiffness - _velocity * damping;
        _velocity += a * dt;
        _shown += _velocity * dt;

        if (_shown > 1) { _shown = 1; _velocity = 0; }
        else if (_shown < 0) { _shown = 0; _velocity = 0; }

        if (Math.Abs(_target - _shown) < 0.001 && Math.Abs(_velocity) < 0.01)
        {
            _shown = _target;
            _velocity = 0;
            _timer?.Stop();
        }
        ApplyWidth();
    }

    private void ApplyWidth()
    {
        if (_fill is null) return;
        var width = ActualWidth;
        var thumbWidth = _thumb is { ActualWidth: > 0 } ? _thumb.ActualWidth : DefaultThumbWidth;
        if (width <= thumbWidth)
        {
            _fill.Width = 0;
            return;
        }
        // 填充条延伸到滑块圆心，与 Track 布局的滑块位置保持一致
        _fill.Width = thumbWidth / 2 + (width - thumbWidth) * _shown;
    }
}
