// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-348E-7921-1E8F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SheepComfy.Plugin.Moss;

/// <summary>选框布局独立窗口：在画布上可视化绘制 / 编辑 MOSS-Image 选框。</summary>
public partial class LayoutEditorWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;

    private readonly LayoutEditorViewModel _layout;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);

    public LayoutEditorWindow(LayoutEditorViewModel layout)
    {
        InitializeComponent();
        _layout = layout;
        DataContext = layout;

        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_translate);
        RootBorder.RenderTransformOrigin = new Point(0.5, 0.5);
        RootBorder.RenderTransform = group;

        Loaded += (_, _) => PlayOpenAnimation();
        KeyDown += OnKeyDown;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>数值输入框按 Enter 立即提交并取消焦点。</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && e.OriginalSource is not System.Windows.Controls.TextBox
            && _layout.SelectedBox is { } selected)
        {
            _layout.RemoveBox(selected);
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        if (e.OriginalSource is not System.Windows.Controls.TextBox box) return;
        if (box.AcceptsReturn) return;
        box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var corner = 2; // DWMWCP_ROUND：Win11 原生圆角
        try { DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)); } catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void PlayOpenAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            RootBorder.Opacity = 1;
            return;
        }

        RootBorder.Opacity = 0;
        _scale.ScaleX = 0.97;
        _scale.ScaleY = 0.97;
        _translate.Y = 12;

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(240);
        RootBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) return;
        DragMove();
    }

    private async void CopyJson_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_layout.BuildPromptJson());
            CopyButton.Content = "已复制";
            await Task.Delay(1200);
            CopyButton.Content = "复制 JSON";
        }
        catch
        {
            // 剪贴板被占用时忽略
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
