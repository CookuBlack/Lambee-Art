// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-0F1E-8ED9-E2DA  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    /// <summary>双击缩略图行：全屏查看该记录的大图。</summary>
    private void Thumb_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not HistoryViewModel vm) return;
        if ((sender as FrameworkElement)?.DataContext is not HistoryThumbViewModel item) return;
        if (e.ClickCount == 2)
        {
            vm.OpenViewer(item);
            e.Handled = true;
        }
    }
}
