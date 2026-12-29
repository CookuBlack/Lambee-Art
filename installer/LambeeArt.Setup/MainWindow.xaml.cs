// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-4A34-BA47-2F40  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LambeeArt.Setup
{
    public partial class MainWindow : Window
    {
        private static readonly SolidColorBrush StepInactiveBg = Frozen(0x23, 0x1F, 0x1D);
        private static readonly SolidColorBrush StepInactiveBorder = Frozen(0x3A, 0x33, 0x30);
        private static readonly SolidColorBrush StepInactiveText = Frozen(0x7E, 0x71, 0x67);
        private static readonly SolidColorBrush StepDoneBg = Frozen(0x3B, 0x2B, 0x29);
        private static readonly SolidColorBrush StepDoneBorder = Frozen(0x8F, 0x44, 0x3F);
        private static readonly SolidColorBrush StepDoneText = Frozen(0xF3, 0xC8, 0xC3);
        private static readonly SolidColorBrush StepDoneLabel = Frozen(0xD6, 0xC9, 0xBC);
        private static readonly SolidColorBrush StepActiveLabel = Frozen(0xFA, 0xF5, 0xEE);

        private string _installDir;
        private bool _isInstalling;

        public MainWindow() : this(null)
        {
        }

        public MainWindow(SetupOptions options)
        {
            InitializeComponent();
            _installDir = InstallEngine.GetDefaultInstallDirectory();

            if (options != null && !string.IsNullOrWhiteSpace(options.Directory))
            {
                _installDir = options.Directory;
                if (options.NoShortcuts)
                {
                    DesktopShortcutCheck.IsChecked = false;
                    StartMenuShortcutCheck.IsChecked = false;
                }
            }
            else if (InstallEngine.TryGetExistingInstall(out var existingDir, out var existingVersion))
            {
                _installDir = existingDir;
                var version = string.IsNullOrWhiteSpace(existingVersion) ? string.Empty : " " + existingVersion;
                UpdateNoticeText.Text = "检测到已安装的 Lambee Art" + version + "，将升级程序文件并保留作品与设置。";
                UpdateNotice.Visibility = Visibility.Visible;
            }

            UpdatePathDisplay();
            SetStepState(1);

            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
            KeyDown += OnWindowKeyDown;
        }

        private static SolidColorBrush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            OuterGrid.Opacity = 0;
            var translate = new TranslateTransform(0, 10);
            OuterGrid.RenderTransform = translate;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            OuterGrid.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        }

        private void OnWindowClosing(object sender, CancelEventArgs e)
        {
            if (_isInstalling) e.Cancel = true;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_isInstalling)
            {
                e.Handled = true;
                Close();
            }
        }

        private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void CloseWindowButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInstalling) return;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInstalling) return;
            Close();
        }

        private void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInstalling) return;

            var initial = Directory.Exists(_installDir)
                ? _installDir
                : Path.GetDirectoryName(_installDir);
            if (string.IsNullOrEmpty(initial) || !Directory.Exists(initial))
            {
                try
                {
                    initial = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
                    Directory.CreateDirectory(initial);
                }
                catch
                {
                    initial = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                }
            }

            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "请选择用于安装 Lambee Art 的文件夹";
                dialog.ShowNewFolderButton = true;
                dialog.SelectedPath = initial;
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

                var selected = dialog.SelectedPath;
                if (string.IsNullOrWhiteSpace(selected)) return;

                string hint = null;
                try
                {
                    var full = InstallEngine.NormalizeDirectoryPath(selected);
                    if (string.IsNullOrEmpty(full)) return;

                    var resolved = InstallEngine.ResolveSelectedDirectory(full, out var adjusted);
                    if (adjusted)
                    {
                        var leaf = Path.GetFileName(resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        var root = Path.GetPathRoot(full);
                        hint = string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
                            ? "不能直接安装到磁盘根目录，已自动改为子文件夹「" + leaf + "」。"
                            : "所选文件夹不是空目录，已自动安装到其下的子文件夹「" + leaf + "」，避免与现有文件混在一起。";
                    }
                    _installDir = resolved;
                }
                catch
                {
                    _installDir = selected;
                }

                if (hint != null) ShowWelcomeHint(hint);
                else WelcomeError.Visibility = Visibility.Collapsed;
                UpdatePathDisplay();
            }
        }

        private void UpdatePathDisplay()
        {
            InstallPathText.Text = _installDir;
            InstallPathText.ToolTip = _installDir;
            InstallingPathText.Text = _installDir;
            InstallingPathText.ToolTip = _installDir;
        }

        private void ShowWelcomeError(string message)
        {
            WelcomeError.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x3C, 0x35));
            WelcomeError.Text = message;
            WelcomeError.Visibility = Visibility.Visible;
        }

        private void ShowWelcomeHint(string message)
        {
            WelcomeError.Foreground = new SolidColorBrush(Color.FromRgb(0x8C, 0x6A, 0x4A));
            WelcomeError.Text = message;
            WelcomeError.Visibility = Visibility.Visible;
        }

        private async void InstallButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInstalling) return;
            WelcomeError.Visibility = Visibility.Collapsed;

            if (!InstallEngine.ValidateTargetDirectory(_installDir, out var normalized, out var error))
            {
                ShowWelcomeError(error);
                return;
            }
            _installDir = normalized;
            UpdatePathDisplay();

            if (InstallEngine.IsAppRunningFrom(_installDir))
            {
                var result = MessageBox.Show(this,
                    "检测到 Lambee Art 正在运行。\n关闭正在运行的程序并继续安装吗？",
                    "Lambee Art 安装程序", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes) return;
                if (!InstallEngine.TryCloseRunningApps(_installDir, out var closeError))
                {
                    ShowWelcomeError(closeError);
                    return;
                }
            }

            await RunInstallAsync();
        }

        private async System.Threading.Tasks.Task RunInstallAsync()
        {
            if (_isInstalling) return;
            _isInstalling = true;
            CloseWindowButton.IsEnabled = false;

            InstallProgress.Value = 0;
            InstallPercentText.Text = "0%";
            InstallStatus.Text = "正在准备安装…";
            InstallDetail.Text = "正在初始化安装文件";
            InstallFileCount.Text = string.Empty;
            InstallSizeText.Text = string.Empty;
            UpdatePathDisplay();

            ShowPage(InstallingPage, "正在安装", 2);

            bool createDesktop = DesktopShortcutCheck.IsChecked == true;
            bool createStartMenu = StartMenuShortcutCheck.IsChecked == true;
            var progress = new Progress<InstallProgressInfo>(UpdateProgress);
            string warning = null;

            try
            {
                var result = await System.Threading.Tasks.Task.Run(() => InstallEngine.Install(_installDir, progress));

                InstallStatus.Text = "正在完成安装…";
                InstallDetail.Text = "正在创建快捷方式并写入系统";
                InstallProgress.Value = 100;
                InstallPercentText.Text = "100%";

                if (createDesktop)
                {
                    try { InstallEngine.CreateDesktopShortcut(_installDir); }
                    catch (Exception ex) { InstallLog.Write("创建桌面快捷方式失败", ex); warning = "桌面快捷方式创建失败，不影响程序使用。"; }
                }
                if (createStartMenu)
                {
                    try { InstallEngine.CreateStartMenuShortcut(_installDir); }
                    catch (Exception ex) { InstallLog.Write("创建开始菜单快捷方式失败", ex); warning = "开始菜单快捷方式创建失败，不影响程序使用。"; }
                }
                try
                {
                    InstallEngine.WriteUninstallRegistry(_installDir, InstallEngine.Version, result.InstalledBytes);
                }
                catch (Exception ex)
                {
                    InstallLog.Write("写入卸载信息失败", ex);
                    warning = (warning == null ? string.Empty : warning + " ") + "系统卸载信息写入失败，可稍后手动删除安装文件夹。";
                }

                var mb = result.InstalledBytes / 1048576.0;
                var summary = "已安装到：\n" + _installDir + "\n占用约 " + mb.ToString("0.0") + " MB · 共 " + result.FileCount + " 个文件。";
                if (warning != null) summary += "\n" + warning;
                DoneSummary.Text = summary;

                LaunchCheckBox.IsChecked = true;
                ShowPage(DonePage, "安装完成", 3);
            }
            catch (Exception ex)
            {
                InstallLog.Write("安装失败", ex);
                bool disk = ex is IOException && ex.Message.IndexOf("磁盘空间不足", StringComparison.Ordinal) >= 0;
                ShowError(disk ? "磁盘空间不足，请清理空间后重试。" : ex.Message);
                ShowPage(ErrorPage, "安装向导", 2);
            }
            finally
            {
                _isInstalling = false;
                CloseWindowButton.IsEnabled = true;
            }
        }

        private void UpdateProgress(InstallProgressInfo info)
        {
            InstallProgress.Value = info.Percent;
            InstallPercentText.Text = ((int)Math.Round(info.Percent)) + "%";
            if (!string.IsNullOrEmpty(info.Stage)) InstallStatus.Text = info.Stage;
            if (!string.IsNullOrEmpty(info.Detail)) InstallDetail.Text = info.Detail;
            if (!string.IsNullOrEmpty(info.CountText)) InstallFileCount.Text = info.CountText;
            if (info.TotalBytes > 0)
            {
                var mb = info.TotalBytes / 1048576.0;
                InstallSizeText.Text = "共约 " + mb.ToString("0.0") + " MB";
            }
        }

        private void ShowError(string message)
        {
            ErrorMessage.Text = message;
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Directory.Exists(_installDir))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _installDir + "\"")
                    {
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                InstallLog.Write("打开安装文件夹失败", ex);
            }
        }

        private void FinishButton_Click(object sender, RoutedEventArgs e)
        {
            if (LaunchCheckBox.IsChecked == true)
            {
                try
                {
                    var exe = Path.Combine(_installDir, InstallEngine.AppExeName);
                    if (File.Exists(exe))
                    {
                        Process.Start(new ProcessStartInfo(exe)
                        {
                            WorkingDirectory = _installDir,
                            UseShellExecute = true
                        });
                    }
                }
                catch (Exception ex)
                {
                    InstallLog.Write("启动应用失败", ex);
                    MessageBox.Show(this, "无法启动 Lambee Art，请从桌面快捷方式或安装文件夹手动启动。",
                        "Lambee Art", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            Close();
        }

        private void ErrorCloseButton_Click(object sender, RoutedEventArgs e) => Close();

        private async void RetryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInstalling) return;
            if (!InstallEngine.ValidateTargetDirectory(_installDir, out var normalized, out var error))
            {
                ShowError(error);
                return;
            }
            _installDir = normalized;
            if (InstallEngine.IsAppRunningFrom(_installDir) &&
                !InstallEngine.TryCloseRunningApps(_installDir, out var closeError))
            {
                ShowError(closeError);
                return;
            }
            await RunInstallAsync();
        }

        private void ShowPage(FrameworkElement page, string topTitle, int step)
        {
            WelcomePage.Visibility = Visibility.Collapsed;
            InstallingPage.Visibility = Visibility.Collapsed;
            DonePage.Visibility = Visibility.Collapsed;
            ErrorPage.Visibility = Visibility.Collapsed;

            TopBarTitle.Text = topTitle;
            page.Visibility = Visibility.Visible;
            page.Opacity = 0;
            var translate = new TranslateTransform(0, 8);
            page.RenderTransform = translate;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            page.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease });

            SetStepState(step);
        }

        private void SetStepState(int active)
        {
            var dots = new[] { Step1Dot, Step2Dot, Step3Dot };
            var nums = new[] { Step1Num, Step2Num, Step3Num };
            var texts = new[] { Step1Text, Step2Text, Step3Text };
            var gradient = (Brush)FindResource("BrandGradient");

            for (int i = 0; i < 3; i++)
            {
                int step = i + 1;
                bool isActive = step == active;
                bool isDone = step < active;

                if (isActive)
                {
                    dots[i].Background = gradient;
                    dots[i].BorderBrush = Brushes.Transparent;
                    dots[i].BorderThickness = new Thickness(0);
                    nums[i].Foreground = Brushes.White;
                    texts[i].Foreground = StepActiveLabel;
                    texts[i].FontWeight = FontWeights.SemiBold;
                }
                else if (isDone)
                {
                    dots[i].Background = StepDoneBg;
                    dots[i].BorderBrush = StepDoneBorder;
                    dots[i].BorderThickness = new Thickness(1);
                    nums[i].Foreground = StepDoneText;
                    texts[i].Foreground = StepDoneLabel;
                    texts[i].FontWeight = FontWeights.Normal;
                }
                else
                {
                    dots[i].Background = StepInactiveBg;
                    dots[i].BorderBrush = StepInactiveBorder;
                    dots[i].BorderThickness = new Thickness(1);
                    nums[i].Foreground = StepInactiveText;
                    texts[i].Foreground = StepInactiveText;
                    texts[i].FontWeight = FontWeights.Normal;
                }
            }
        }
    }
}