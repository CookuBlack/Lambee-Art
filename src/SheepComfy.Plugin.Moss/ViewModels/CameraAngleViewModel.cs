// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-7BBE-8D1D-66DF  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.ComponentModel;
using System.Globalization;
using SheepComfy.Core.Models;

namespace SheepComfy.Plugin.Moss;

/// <summary>
/// Anima「3D 视角」参数模型：把环绕主体的摄像机方位（水平角 / 俯仰角 / 缩放 / 倾斜）
/// 映射为 Anima（Danbooru 标签体系）能识别的镜头语言标签，并负责在调整视角时锁定种子。
/// 说明：Anima 官方没有专用 3D 相机节点 / LoRA，社区通行的做法是用 <c>from above / from below / from behind / from side / three-quarter view / dutch angle / wide shot / close-up</c>
/// 等标签控制机位；保持 seed 不变后，模型会在同一构图基础上改变观察角度。
/// </summary>
public sealed class CameraAngleViewModel : ViewModelBase
{
    public event EventHandler? ParametersChanged;

    private bool _isEnabled;
    private double _subjectYaw;
    private double _azimuth;
    private double _elevation;
    private double _zoom = 5;
    private double _roll;
    private long? _lockedSeed;

    public CameraAngleViewModel()
    {
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set { if (SetProperty(ref _isEnabled, value)) RaiseDerived(); }
    }

    /// <summary>主体朝向基准：0° 面向初始镜头，180° 背对初始镜头；可在控件中直接拖动人体自由旋转。</summary>
    public double SubjectYaw
    {
        get => _subjectYaw;
        set
        {
            var v = NormalizeAzimuth(value);
            if (Math.Abs(v - _subjectYaw) < 0.01) return;
            _subjectYaw = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SubjectFacingBack));
            RaiseDerived();
        }
    }

    /// <summary>背面快捷开关：人体朝向落在背面半区时为开启，切换时直接翻到 0° / 180°。</summary>
    public bool SubjectFacingBack
    {
        get => Math.Abs(SignedDelta(_subjectYaw, 180)) <= 45;
        set
        {
            if (SubjectFacingBack == value) return;
            SubjectYaw = value ? 180 : 0;
        }
    }

    public string SubjectFacingText
    {
        get
        {
            if (Math.Abs(SignedDelta(_subjectYaw, 0)) <= 1) return "主体正面";
            if (SubjectFacingBack) return "主体背面";
            return $"人体朝向 {_subjectYaw:0}°";
        }
    }

    /// <summary>按人体朝向换算后的相对机位角（0° 始终指人体正面）。</summary>
    public double EffectiveAzimuth => NormalizeAzimuth(_azimuth - _subjectYaw);

    /// <summary>水平环绕角：相对当前主体朝向基准，0° 基准侧、90° 右侧、180° 反向、270° 左侧。</summary>
    public double Azimuth
    {
        get => _azimuth;
        set
        {
            var v = NormalizeAzimuth(value);
            if (Math.Abs(v - _azimuth) < 0.01) return;
            _azimuth = v;
            OnPropertyChanged();
            RaiseDerived();
        }
    }

    /// <summary>俯仰角：-90° 正底视 ~ 0° 平视 ~ +90° 正顶视，完整球面无死角。</summary>
    public double Elevation
    {
        get => _elevation;
        set
        {
            var v = Math.Clamp(double.IsNaN(value) ? 0 : value, -90, 90);
            if (Math.Abs(v - _elevation) < 0.01) return;
            _elevation = v;
            OnPropertyChanged();
            RaiseDerived();
        }
    }

    /// <summary>镜头远近：0 = 广角远景（wide shot），10 = 特写（close-up）。</summary>
    public double Zoom
    {
        get => _zoom;
        set
        {
            var v = Math.Clamp(double.IsNaN(value) ? 5 : value, 0, 10);
            if (Math.Abs(v - _zoom) < 0.01) return;
            _zoom = v;
            OnPropertyChanged();
            RaiseDerived();
        }
    }

    /// <summary>镜头滚转（倾斜）：|角度| ≥ 6° 时追加 dutch angle。</summary>
    public double Roll
    {
        get => _roll;
        set
        {
            var v = Math.Clamp(double.IsNaN(value) ? 0 : value, -25, 25);
            if (Math.Abs(v - _roll) < 0.01) return;
            _roll = v;
            OnPropertyChanged();
            RaiseDerived();
        }
    }

    /// <summary>3D 视角开启后自动锁定的种子：调整角度再次生成时保持不变。</summary>
    public long? LockedSeed
    {
        get => _lockedSeed;
        set
        {
            if (_lockedSeed == value) return;
            _lockedSeed = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SeedLockText));
        }
    }

    public IReadOnlyList<string> ShotTagsList
    {
        get
        {
            if (!IsEnabled) return Array.Empty<string>();
            var tags = new List<string>(5);
            var az = EffectiveAzimuth;

            // 水平机位（Danbooru 常见镜头标签）
            if (az <= 22.5 || az >= 337.5) tags.Add("front view");
            else if (az < 67.5) tags.Add("three-quarter view");
            else if (az <= 112.5) tags.Add("from side");
            else if (az < 157.5) { tags.Add("from behind"); tags.Add("from side"); }
            else if (az <= 202.5) tags.Add("from behind");
            else if (az < 247.5) { tags.Add("from behind"); tags.Add("from side"); }
            else if (az <= 292.5) tags.Add("from side");
            else tags.Add("three-quarter view");

            // 垂直机位
            if (_elevation >= 10) { tags.Add("from above"); tags.Add("high angle"); }
            else if (_elevation <= -6) { tags.Add("from below"); tags.Add("low angle"); }

            // 镜头远近
            if (_zoom <= 2.2) tags.Add("wide shot");
            else if (_zoom >= 7.2) tags.Add("close-up");

            // 倾斜
            if (Math.Abs(_roll) >= 6) tags.Add("dutch angle");
            return tags;
        }
    }

    /// <summary>追加到正向提示词末尾的镜头标签串（未开启时为空）。</summary>
    public string ShotTags => string.Join(", ", ShotTagsList);

    public string SummaryText
    {
        get
        {
            if (!IsEnabled) return "未开启";
            var parts = new List<string>(4);
            parts.Add(DirectionText);
            parts.Add(ElevationSummary);
            parts.Add(_zoom >= 7.2 ? "特写" : _zoom <= 2.2 ? "远景" : "中景");
            if (Math.Abs(_roll) >= 6) parts.Add($"倾斜 {_roll:0}°");
            if (Math.Abs(SignedDelta(_subjectYaw, 0)) > 1) parts.Add(SubjectFacingText);
            return string.Join(" · ", parts);
        }
    }

    public string DirectionText
    {
        get
        {
            var az = EffectiveAzimuth;
            if (az <= 22.5 || az >= 337.5) return "正面机位";
            if (az < 67.5) return "右前方机位";
            if (az <= 112.5) return "右侧机位";
            if (az < 157.5) return "右后方机位";
            if (az <= 202.5) return "背面机位";
            if (az < 247.5) return "左后方机位";
            if (az <= 292.5) return "左侧机位";
            return "左前方机位";
        }
    }

    public string ElevationSummary
    {
        get
        {
            if (_elevation >= 78) return $"顶视 {_elevation:0}°";
            if (_elevation >= 10) return $"俯视 {_elevation:0}°";
            if (_elevation <= -78) return $"底视 {Math.Abs(_elevation):0}°";
            if (_elevation <= -6) return $"仰视 {Math.Abs(_elevation):0}°";
            return "平视";
        }
    }

    public string TagPreview => IsEnabled && !string.IsNullOrEmpty(ShotTags) ? ShotTags : "按机位自动追加视角标签";

    public string SeedLockText => _lockedSeed is long seed
        ? $"已锁定种子 #{seed} · 构图一致"
        : "生成后锁定种子，保持构图";

    public string AzimuthText => $"{_azimuth:0}°";
    public string ElevationText => $"{_elevation:0}°";
    public string ZoomText => _zoom.ToString("0.0", CultureInfo.InvariantCulture);
    public string RollText => $"{_roll:0}°";
    public string SubjectYawText => $"{_subjectYaw:0}°";

    public void Reset()
    {
        IsEnabled = false;
        _subjectYaw = 0;
        _azimuth = 0;
        _elevation = 0;
        _zoom = 5;
        _roll = 0;
        LockedSeed = null;
        OnPropertyChanged(nameof(Azimuth));
        OnPropertyChanged(nameof(Elevation));
        OnPropertyChanged(nameof(Zoom));
        OnPropertyChanged(nameof(Roll));
        OnPropertyChanged(nameof(SubjectYaw));
        OnPropertyChanged(nameof(SubjectFacingBack));
        RaiseDerived();
    }

    /// <summary>快速机位预设。</summary>
    public void ApplyPreset(string? preset)
    {
        switch (preset)
        {
            case "Front": Azimuth = 0; Elevation = 0; break;
            case "Left": Azimuth = 270; Elevation = 0; break;
            case "Right": Azimuth = 90; Elevation = 0; break;
            case "Back": Azimuth = 180; Elevation = 0; break;
            case "BackLeft": Azimuth = 225; Elevation = 0; break;
            case "BackRight": Azimuth = 135; Elevation = 0; break;
            case "Top": Elevation = 72; break;
            case "Low": Elevation = -72; break;
            case "TopFull": Elevation = 90; break;
            case "BottomFull": Elevation = -90; break;
            case "Close": Zoom = 8.2; break;
            case "Wide": Zoom = 1.4; break;
            case "Reset": Azimuth = 0; Elevation = 0; Zoom = 5; Roll = 0; SubjectYaw = 0; break;
        }
    }

    private static double SignedDelta(double value, double reference)
    {
        var delta = (NormalizeAzimuth(value) - NormalizeAzimuth(reference) + 540) % 360 - 180;
        return delta;
    }

    private static double NormalizeAzimuth(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
        var v = value % 360;
        if (v < 0) v += 360;
        return v;
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(ShotTags));
        OnPropertyChanged(nameof(ShotTagsList));
        OnPropertyChanged(nameof(EffectiveAzimuth));
        OnPropertyChanged(nameof(SubjectFacingText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(DirectionText));
        OnPropertyChanged(nameof(ElevationSummary));
        OnPropertyChanged(nameof(TagPreview));
        OnPropertyChanged(nameof(SeedLockText));
        OnPropertyChanged(nameof(AzimuthText));
        OnPropertyChanged(nameof(ElevationText));
        OnPropertyChanged(nameof(ZoomText));
        OnPropertyChanged(nameof(RollText));
        OnPropertyChanged(nameof(SubjectYawText));
        ParametersChanged?.Invoke(this, EventArgs.Empty);
    }
}