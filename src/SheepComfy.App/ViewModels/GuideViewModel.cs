// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-9574-DECF-49B6  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using SheepComfy.App.Services;
using SheepComfy.Core.Models;

namespace SheepComfy.App.ViewModels;

/// <summary>指南里的单个要点：短标题 + 一句可执行的说明。</summary>
public sealed class GuidePointViewModel
{
    public required string Title { get; init; }
    public required string Detail { get; init; }
}

/// <summary>指南中的单个教学步骤。</summary>
public sealed class GuideStepViewModel : ViewModelBase
{
    private bool _isActive;
    private bool _isDone;

    public required int Number { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<GuidePointViewModel> Points { get; init; }
    public required Geometry IconGeometry { get; init; }
    public string? ActionLabel { get; init; }
    public string? ActionTab { get; init; }
    public string NumberText => Number.ToString("00");
    public bool HasAction => !string.IsNullOrWhiteSpace(ActionLabel) && !string.IsNullOrWhiteSpace(ActionTab);

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool IsDone
    {
        get => _isDone;
        set => SetProperty(ref _isDone, value);
    }
}

/// <summary>
/// 使用指南：既可从标题栏「指南」按钮随时打开，也可在首次启动时自动弹出。
/// 关闭或跳过时写入 HasSeenGuide，之后不再自动弹出。
/// </summary>
public sealed class GuideViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private int _currentIndex;
    private bool _isOpen;
    private bool _isFirstRun;

    public ObservableCollection<GuideStepViewModel> Steps { get; } = new();

    /// <summary>步骤内快捷按钮请求打开设置页的指定标签（由主视图模型接管导航）。</summary>
    public event Action<string>? SettingsTabRequested;

    public GuideViewModel(AppServices services)
    {
        _services = services;
        BuildSteps();

        NextCommand = new RelayCommand(_ => Next());
        PreviousCommand = new RelayCommand(_ => Previous(), _ => CanGoPrevious);
        SkipCommand = new RelayCommand(_ => Close());
        GoToStepCommand = new RelayCommand(o =>
        {
            if (o is GuideStepViewModel step) SelectStep(Steps.IndexOf(step));
            else if (o is int index) SelectStep(index);
        });
        StepActionCommand = new RelayCommand(o =>
        {
            var tab = o as string ?? CurrentStep.ActionTab;
            if (string.IsNullOrWhiteSpace(tab)) return;
            Close();
            SettingsTabRequested?.Invoke(tab);
        });

        _services.Language.LanguageChanged += (_, _) => RebuildForLanguage();

        SelectStep(0);
    }

    private static GuidePointViewModel Point(string title, string detail) => new()
    {
        Title = Loc.T(title),
        Detail = Loc.T(detail)
    };

    private void BuildSteps()
    {
        Steps.Add(new GuideStepViewModel
        {
            Number = 1,
            Title = Loc.T("欢迎使用 Lambee Art"),
            Subtitle = Loc.T("本地 AI 图像创作工作台"),
            Description = Loc.T("Lambee Art 把「配置后端 → 选择工作流 → 填写提示词 → 生成与整理」收进一个界面。首次使用建议按左侧顺序花两分钟看完，之后可随时从标题栏「指南」重新打开。"),
            Points = new[]
            {
                Point("三步上手", "先配好 ComfyUI 后端，再选工具生成，作品会自动保存进图库"),
                Point("全本地运行", "模型推理、图片与提示词都留在本机，不会上传到云端"),
                Point("随时可回看", "点击标题栏左上角的「指南」，就能再次打开这份引导")
            },
            IconGeometry = NavIcons.Get("Sparkles")
        });

        Steps.Add(new GuideStepViewModel
        {
            Number = 2,
            Title = Loc.T("配置 ComfyUI 后端"),
            Subtitle = Loc.T("首次使用只需设置一次"),
            Description = Loc.T("打开「设置 → 后端」。如果电脑上已经装好 ComfyUI，按下面四项把路径和启动方式填对即可；暂时不想配置，也可以保持开启「使用内置演示后端」，先体验界面和流程。"),
            Points = new[]
            {
                Point("ComfyUI 目录", "选到包含 main.py 的根目录，例如 D:\\ComfyUI，或整合包里的 ComfyUI 文件夹"),
                Point("模型目录", "选到 models 文件夹（内含 unet / clip / vae 等子目录），模型下拉框会从这里读取"),
                Point("启动方式", "选「应用自动启动」由软件拉起后端；选「手动启动」则先自行打开 ComfyUI"),
                Point("测试连接", "端口默认 8188；点击「测试连接」验证，就绪后标题栏状态胶囊会亮起品牌红圆点")
            },
            ActionLabel = Loc.T("打开后端设置"),
            ActionTab = "backend",
            IconGeometry = NavIcons.Get("Settings")
        });

        Steps.Add(new GuideStepViewModel
        {
            Number = 3,
            Title = Loc.T("选择创作工具"),
            Subtitle = Loc.T("左侧导航与分组"),
            Description = Loc.T("左侧导航按「创作工具」和「系统」分组：Moss 适合通用图像创作与编辑，Qwen / Z-Image / Ideogram 4.6 侧重文生图，Krea 2 支持文生图与图生图（多 LoRA 叠加），Anima 支持二次元与 3D 视角，Kandinsky、面部修复与 SeedVR2 用于放大和修复。"),
            Points = new[]
            {
                Point("悬停展开", "鼠标移入导航栏即可展开，点击图钉可让它固定常驻"),
                Point("拖动排序", "长按并拖动同一分组内的工具，把常用的放到顺手的位置"),
                Point("按需启用", "在「设置 → 导航栏管理」里可以隐藏不常用的工具，保持界面清爽")
            },
            IconGeometry = NavIcons.Get("Palette")
        });

        Steps.Add(new GuideStepViewModel
        {
            Number = 4,
            Title = Loc.T("生成与排队"),
            Subtitle = Loc.T("连续提交，自动依次执行"),
            Description = Loc.T("选好工作流后，在中间填写提示词、选择模型与尺寸，点击「生成」提交。可以连续提交多个任务，右侧队列悬浮条会显示排队顺序与实时进度，支持暂停、取消或重试。"),
            Points = new[]
            {
                Point("参数快照", "每个任务都会保留提交时的参数，之后再改参数不会影响队列里的任务"),
                Point("队列控制", "展开右侧队列条查看详情、取消或重试，运行完成后结果自动进入图库"),
                Point("种子递增", "连续生成时会自动递增种子，方便一次比较多个结果")
            },
            IconGeometry = NavIcons.Get("Queue")
        });

        Steps.Add(new GuideStepViewModel
        {
            Number = 5,
            Title = Loc.T("图库与小窗"),
            Subtitle = Loc.T("整理作品、放大细节"),
            Description = Loc.T("所有生成结果都会自动保存到「图库」。点击图片查看提示词、参数与文件信息；右键图片选择「在小窗中查看」，即可打开独立小窗，滚轮缩放、按住左键拖动画面。"),
            Points = new[]
            {
                Point("多目录与筛选", "可添加多个图库目录，支持关键词搜索、色块筛选和图片尺寸调节"),
                Point("独立小窗", "右键图片 →「在小窗中查看」，双击小窗即可复位缩放与位置"),
                Point("回收站", "删除的作品会进入「设置 → 回收站」，最长保留 30 天，可随时还原")
            },
            IconGeometry = NavIcons.Get("Gallery")
        });

        Steps.Add(new GuideStepViewModel
        {
            Number = 6,
            Title = Loc.T("对比与幻灯片"),
            Subtitle = Loc.T("高效筛选满意作品"),
            Description = Loc.T("「图像对比」可并排或拖动分割线比较两张图片；图库右上角的幻灯片按钮可以全屏轮播作品，图片之间使用溶解、淡入淡出等纯图片转场，随机播放时操作条会自动隐去。"),
            Points = new[]
            {
                Point("分割对比", "左右拖动分割线查看细节，支持双侧上传或从历史记录中选择图片"),
                Point("幻灯片", "空格暂停、方向键切换，图片以溶解与淡入淡出平滑过渡"),
                Point("全屏查看", "图库大图支持滚轮缩放与按住拖动，双击复位")
            },
            IconGeometry = NavIcons.Get("Compare")
        });

        Steps.Add(new GuideStepViewModel
        {
            Number = 7,
            Title = Loc.T("模型下载与外观"),
            Subtitle = Loc.T("补齐模型 + 个性化设置"),
            Description = Loc.T("在「设置 → 模型」按工作流下载所需的基础模型与 LoRA，下载后放入「模型目录」对应的子文件夹；在「设置 → 通用」可以切换深浅主题、中英文语言、资源监视与图库展开方式。"),
            Points = new[]
            {
                Point("模型下载", "同一组里任选一个版本即可，不必全部下载；带「推荐」标签的优先"),
                Point("下载来源", "提供 ModelScope、HuggingFace 镜像与原站链接，点击后用浏览器打开"),
                Point("主题与语言", "支持跟随系统、深色纯灰与浅色奶白，中英文可即时切换")
            },
            ActionLabel = Loc.T("打开模型下载"),
            ActionTab = "models",
            IconGeometry = NavIcons.Get("Settings")
        });
    }

    private void RebuildForLanguage()
    {
        void Rebuild()
        {
            var index = _currentIndex;
            Steps.Clear();
            BuildSteps();
            SelectStep(index);
            OnPropertyChanged(nameof(CurrentStep));
            OnPropertyChanged(nameof(NextButtonText));
            OnPropertyChanged(nameof(SkipButtonText));
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Rebuild();
        else dispatcher.Invoke(Rebuild);
    }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public bool IsFirstRun
    {
        get => _isFirstRun;
        private set
        {
            if (!SetProperty(ref _isFirstRun, value)) return;
            OnPropertyChanged(nameof(SkipButtonText));
        }
    }

    public int CurrentIndex
    {
        get => _currentIndex;
        private set
        {
            if (SetProperty(ref _currentIndex, value))
            {
                OnPropertyChanged(nameof(CurrentStep));
                OnPropertyChanged(nameof(IsLastStep));
                OnPropertyChanged(nameof(CanGoPrevious));
                OnPropertyChanged(nameof(StepCounterText));
                OnPropertyChanged(nameof(NextButtonText));
                (PreviousCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public GuideStepViewModel CurrentStep => Steps[Math.Clamp(_currentIndex, 0, Steps.Count - 1)];
    public bool IsLastStep => _currentIndex >= Steps.Count - 1;
    public bool CanGoPrevious => _currentIndex > 0;
    public string StepCounterText => $"{_currentIndex + 1:00} / {Steps.Count:00}";
    public string NextButtonText => Loc.T(IsLastStep ? "开始使用" : "下一步");
    public string SkipButtonText => Loc.T(IsFirstRun ? "跳过引导" : "关闭指南");

    public ICommand NextCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand SkipCommand { get; }
    public ICommand GoToStepCommand { get; }
    public ICommand StepActionCommand { get; }

    /// <summary>首次启动且用户尚未看过或跳过引导时自动弹出。</summary>
    public bool ShouldAutoShow => !_services.Settings.Current.HasSeenGuide;

    /// <summary>打开指南；firstRun 为 true 时显示「跳过引导」文案。</summary>
    public void Open(bool firstRun)
    {
        IsFirstRun = firstRun;
        SelectStep(0);
        IsOpen = true;
    }

    /// <summary>关闭指南并记为已读；首次启动与手动打开都会写入，避免下次启动重复弹出。</summary>
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        MarkSeen();
    }

    private void MarkSeen()
    {
        if (_services.Settings.Current.HasSeenGuide) return;
        _services.Settings.Current.HasSeenGuide = true;
        _services.Settings.SaveQuiet();
    }

    private void Next()
    {
        if (IsLastStep)
        {
            Close();
            return;
        }
        SelectStep(_currentIndex + 1);
    }

    private void Previous()
    {
        if (!CanGoPrevious) return;
        SelectStep(_currentIndex - 1);
    }

    private void SelectStep(int index)
    {
        if (Steps.Count == 0) return;
        index = Math.Clamp(index, 0, Steps.Count - 1);
        CurrentIndex = index;
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].IsActive = i == index;
            Steps[i].IsDone = i < index;
        }
    }
}