// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F2B8-8D84-103E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using SheepComfy.App.Services;
using SheepComfy.App.Views;
using SheepComfy.Core;

namespace SheepComfy.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 多显示器下限制窗口裁剪到所在屏幕，避免 WindowChrome 最大化时溢出到副屏导致 D3D 降级掉帧
        CoreCompatibilityPreferences.EnableMultiMonitorDisplayClipping = true;

        // 版权指纹：把作者身份以零宽字符隐形水印写入运行期资源，并登记项目主指纹，便于从运行中的程序追溯原作者。
        Resources["LambeeArt.Provenance"] = WorkFingerprint.InvisibleMark;
        Resources["LambeeArt.CopyrightFingerprint"] = WorkFingerprint.MasterFingerprint;

        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Write("界面线程未处理异常", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) AppLog.Write("后台线程未处理异常", ex);
        };
        try
        {
            Services = new AppServices();
            LocalizationManager.Register();
            Services.Theme.Apply(Services.Settings.Current.Theme);
        }
        catch (Exception ex)
        {
            AppLog.Write("应用初始化失败", ex);
            MessageBox.Show($"Lambee Art 初始化失败：{ex.Message}\n\n请检查程序目录是否可写，日志位于 WorkData/app.log。",
                "Lambee Art", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // 按设置异步拉起本地 ComfyUI（非 Mock 且开关开启时），与界面加载并行，不阻塞启动流程。
        _ = Services.StartupAsync();

        _ = RunShowMainAsync();
    }

    private async Task RunShowMainAsync()
    {
        try
        {
            await ShowMainAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write("主窗口显示失败", ex);
            MessageBox.Show($"主窗口启动失败：{ex.Message}\n\n日志位于 WorkData/app.log。",
                "Lambee Art", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task ShowMainAsync()
    {
        // 1. 先在屏幕外构建并加载主窗口：此时屏幕上还没有开场动画，UI 线程被占用不会造成动画卡顿。
        //    不能在屏幕内以 Opacity=0 预显示，否则 WindowChrome 窗口在首帧渲染前会露出黑色空窗。
        var main = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        MainWindow = main;

        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (main.IsLoaded) loaded.TrySetResult(true);
        else main.Loaded += (_, _) => loaded.TrySetResult(true);

        main.Show();
        await loaded.Task;

        // 等首页主视觉完成创建和布局（插件在后台加载，不会卡住首页）
        var wait = Stopwatch.StartNew();
        while (!main.IsHomeHeroReady && wait.ElapsedMilliseconds < 2500)
        {
            await Task.Delay(20);
            await Dispatcher.Yield(DispatcherPriority.Render);
        }
        await Dispatcher.Yield(DispatcherPriority.Render);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        // 2. 主窗口继续在屏幕外待命；开场窗口先以动画画面大小居中亮相（不占整窗）
        var area = SystemParameters.WorkArea;
        var windowWidth = main.ActualWidth > 0 ? main.ActualWidth : main.Width;
        var windowHeight = main.ActualHeight > 0 ? main.ActualHeight : main.Height;
        var windowLeft = area.Left + Math.Max(0, (area.Width - windowWidth) / 2);
        var windowTop = area.Top + Math.Max(0, (area.Height - windowHeight) / 2);

        // 首页主视觉的精确位置，以及“只露主视觉”的预备状态
        var heroRect = main.GetHomeHeroRectInWindow();
        main.PrepareStartupReveal();

        // 3. 开场窗口播放原生开场动画 → 定格到高清主视觉 → 窗口逐渐展开到主窗口尺寸并把主视觉落位
        SplashWindow? splash = null;
        try
        {
            splash = new SplashWindow(windowWidth, windowHeight, heroRect);
            splash.Show();
            await splash.WaitReadyAsync();
            await splash.PlayAndMorphAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write("开场动画执行失败，已直接显示主界面", ex);
            try { splash?.CloseAfterTransition(); } catch { }
        }

        // 4. 开场窗口此时已展开到主窗口尺寸并显示“纯背景 + 首页主视觉”；
        //    把已加载好的主窗口移到它正后方（开场窗口置顶遮挡），等主窗口在新位置完成布局与合成后再无缝切换
        main.Left = windowLeft;
        main.Top = windowTop;
        await Dispatcher.Yield(DispatcherPriority.Render);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        main.ShowInTaskbar = true;
        main.Activate();
        await Dispatcher.Yield(DispatcherPriority.Render);
        try { splash?.CloseAfterTransition(); } catch { }
        await Dispatcher.Yield(DispatcherPriority.Render);
        main.PlayStartupRevealAnimation();

        // 等界面展开一小段后再亮出全局资源监视悬浮球
        await Task.Delay(360);
        main.ShowGlobalResourceOverlay();

        // 首次启动：等首页与资源球稳定后弹出教学引导，用户可随时跳过
        await Task.Delay(420);
        if (main.IsVisible) main.ShowFirstRunGuideIfNeeded();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Services?.ShutdownAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            AppLog.Write("应用退出清理失败", ex);
        }
        base.OnExit(e);
    }
}