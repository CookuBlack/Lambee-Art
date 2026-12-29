// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-C88C-2BFB-FCB1  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System;
using System.IO;
using System.Windows;

namespace LambeeArt.Uninstaller
{
    public partial class MainWindow : Window
    {
        private readonly string _installDir;
        private bool _isUninstalling;
        private bool _uninstalled;
        private bool _deleteData;
        private bool _cleanupScheduled;

        public MainWindow()
        {
            InitializeComponent();
            _installDir = UninstallEngine.GetInstallDirectory();
            InstallPathText.Text = _installDir;
            InstallPathText.ToolTip = _installDir;

            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            OuterGrid.Opacity = 0;
            OuterGrid.BeginAnimation(OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                    }
                });
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_isUninstalling)
            {
                e.Cancel = true;
                return;
            }
            if (_uninstalled && !_cleanupScheduled)
            {
                _cleanupScheduled = true;
                UninstallEngine.ScheduleSelfCleanup(_installDir, _deleteData);
            }
        }

        private void DragArea_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void CloseWindowButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isUninstalling) return;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isUninstalling) return;
            Close();
        }

        private void FinishButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private async void UninstallButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isUninstalling) return;
            UninstallError.Visibility = Visibility.Collapsed;

            bool deleteData = DeleteDataCheck.IsChecked == true;
            if (deleteData)
            {
                var confirm = MessageBox.Show(this,
                    "将永久删除作品、设置与回收站，且无法恢复。\n确定继续卸载吗？",
                    "卸载 Lambee Art", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return;
            }

            if (UninstallEngine.IsAppRunning(_installDir))
            {
                var ask = MessageBox.Show(this,
                    "Lambee Art 正在运行。\n关闭程序并继续卸载吗？",
                    "卸载 Lambee Art", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ask != MessageBoxResult.Yes) return;
                if (!UninstallEngine.TryCloseRunningApps(_installDir, out var closeError))
                {
                    ShowError(closeError);
                    return;
                }
            }

            await RunUninstallAsync(deleteData);
        }

        private async System.Threading.Tasks.Task RunUninstallAsync(bool deleteData)
        {
            _isUninstalling = true;
            CloseWindowButton.IsEnabled = false;
            _deleteData = deleteData;

            ShowPage(WorkingPage, "正在卸载");
            StartPulse();

            try
            {
                var outcome = await System.Threading.Tasks.Task.Run(() => UninstallEngine.Uninstall(_installDir, deleteData));
                StopPulse();
                _uninstalled = true;

                var workData = Path.Combine(_installDir, "WorkData");
                if (deleteData && outcome.DataDeleted)
                {
                    DoneSummary.Text = "Lambee Art 及其作品、设置与回收站已从本机移除。";
                }
                else if (deleteData)
                {
                    DoneSummary.Text = "程序文件已移除。\n部分数据文件正被占用，系统会在稍后继续清理安装目录。";
                }
                else if (Directory.Exists(workData))
                {
                    DoneSummary.Text = "程序文件、快捷方式与系统卸载信息已移除。\n作品与设置已保留在：\n" + workData;
                }
                else
                {
                    DoneSummary.Text = "Lambee Art 已从本机移除。";
                }

                ShowPage(DonePage, "卸载完成");
            }
            catch (Exception ex)
            {
                StopPulse();
                UninstallLog.Write("卸载失败", ex);
                ShowPage(ConfirmPage, "卸载");
                ShowError(ex.Message);
            }
            finally
            {
                _isUninstalling = false;
                CloseWindowButton.IsEnabled = true;
            }
        }

        private void ShowError(string message)
        {
            UninstallError.Text = message;
            UninstallError.Visibility = Visibility.Visible;
        }

        private void ShowPage(FrameworkElement page, string title)
        {
            ConfirmPage.Visibility = Visibility.Collapsed;
            WorkingPage.Visibility = Visibility.Collapsed;
            DonePage.Visibility = Visibility.Collapsed;
            TopBarTitle.Text = title;
            page.Visibility = Visibility.Visible;
            page.Opacity = 0;
            page.BeginAnimation(OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                    }
                });
        }

        private void StartPulse()
        {
            var animation = new System.Windows.Media.Animation.DoubleAnimation(-112, 300,
                TimeSpan.FromMilliseconds(1100))
            {
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            WorkingPulseTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, animation);
        }

        private void StopPulse()
        {
            WorkingPulseTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
        }
    }
}