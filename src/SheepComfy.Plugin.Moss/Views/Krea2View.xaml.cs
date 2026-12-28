// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the PolyForm Noncommercial License 1.0.0 — commercial use prohibited.
//  Author fingerprint: LA-5C98-0A6E-792E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Windows.Controls;
using System.Windows.Input;

namespace SheepComfy.Plugin.Moss;

public partial class Krea2View : UserControl
{
    public Krea2View()
    {
        InitializeComponent();
    }

    private void PromptOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border) return;
        if (border.Parent is not Grid grid) return;
        var box = grid.Children.OfType<TextBox>().FirstOrDefault();
        if (box is null) return;
        box.Focus();
        box.CaretIndex = box.Text.Length;
        e.Handled = true;
    }
}