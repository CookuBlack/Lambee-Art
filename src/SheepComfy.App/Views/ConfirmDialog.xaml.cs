// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-672D-B50A-D26B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SheepComfy.App.Views;

/// <summary>通用确认弹窗，视觉风格与主界面 / 退出确认保持一致。</summary>
public partial class ConfirmDialog : Window
{
    private ConfirmDialog(string title, string message, string confirmText, string cancelText)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        Loaded += OnLoaded;
    }

    /// <summary>显示确认弹窗；确认返回 true，取消 / 关闭返回 false。</summary>
    public static bool Show(string title, string message, string confirmText = "确定", string cancelText = "取消")
    {
        var owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(w => w.IsActive && w is not ConfirmDialog)
            ?? Application.Current?.MainWindow;

        var dialog = new ConfirmDialog(title, message, confirmText, cancelText);
        if (owner is not null && owner.IsLoaded && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog() == true;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            Opacity = 1;
            CardScale.ScaleX = CardScale.ScaleY = 1;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { /* 拖拽被中断时忽略 */ }
    }

    private bool _closing;

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseWithAnimation(false);

    private void Confirm_Click(object sender, RoutedEventArgs e) => CloseWithAnimation(true);

    /// <summary>关闭弹窗时轻微淡出并回收，避免确认后整块弹窗生硬消失。</summary>
    private void CloseWithAnimation(bool result)
    {
        if (_closing) return;
        _closing = true;
        if (!SystemParameters.ClientAreaAnimation)
        {
            try { DialogResult = result; }
            catch { Close(); }
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            try { DialogResult = result; }
            catch { Close(); }
        };
        BeginAnimation(OpacityProperty, fade);
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, 0.965, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, 0.965, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
    }
}