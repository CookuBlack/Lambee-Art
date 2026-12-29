// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-C50B-EEAD-3FEF  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;

namespace SheepComfy.App.Services;

/// <summary>
/// 轻量界面本地化：在视图加载与切换语言时，对已构建的界面树中写死的中文文案做中文 ↔ English 替换。
/// 只处理未绑定的字面文案；用户数据、模型名、提示词等数据绑定内容保持原样。
/// </summary>
public static class LocalizationManager
{
    private sealed class Entry
    {
        public string? Original;
        public string? Applied;
    }

    private sealed class StateBag
    {
        public readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    }

    private static readonly ConditionalWeakTable<DependencyObject, StateBag> States = new();
    private static readonly object Gate = new();
    private static readonly List<WeakReference<FrameworkElement>> Tracked = new();
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnElementLoaded));
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        Track(element);
        // 中文界面本身就是源文案，无需在加载时为整棵界面树建立翻译条目；
        // 切到英文时 RefreshAll 会统一遍历所有窗口与已跟踪根节点补全。
        if (!LanguageService.Instance.IsEnglish) return;
        try
        {
            // 窗口 / 页面 / 用户控件 / 弹层根加载时，整棵子树一次性翻译；
            // 其余零散加载的元素（如模板生成的文本）单独翻译。
            if (element is Window or Page or UserControl || Window.GetWindow(element) is null)
            {
                ApplyTree(element);
                // 详情面板、滚动区域等在 Loaded 之后才实例化内容，稍后再补刷几次
                ScheduleRefresh(element);
            }
            else
            {
                ApplyElement(element);
            }
        }
        catch
        {
            // 单个元素翻译失败不能影响界面加载
        }
    }

    private static void Track(FrameworkElement element)
    {
        lock (Gate)
        {
            if (Tracked.Count > 4000)
            {
                for (var i = Tracked.Count - 1; i >= 0; i--)
                    if (!Tracked[i].TryGetTarget(out _)) Tracked.RemoveAt(i);
            }
            Tracked.Add(new WeakReference<FrameworkElement>(element));
        }
    }

    /// <summary>语言切换后刷新所有已打开窗口、弹层（含模板内与折叠区域的控件）。</summary>
    public static void RefreshAll()
    {
        var app = Application.Current;
        if (app is not null)
        {
            foreach (Window window in app.Windows)
            {
                if (window is null) continue;
                try { ApplyTree(window); } catch { /* 单个窗口刷新失败不影响其他窗口 */ }
            }
        }

        // 独立弹层 / 提示层（不在窗口可视树中）通过已跟踪的根元素补刷
        List<FrameworkElement> roots = new();
        lock (Gate)
        {
            for (var i = Tracked.Count - 1; i >= 0; i--)
            {
                if (!Tracked[i].TryGetTarget(out var element)) { Tracked.RemoveAt(i); continue; }
                if (Window.GetWindow(element) is null) roots.Add(element);
            }
        }
        foreach (var root in roots)
        {
            try { ApplyTree(root); } catch { }
        }
    }

    /// <summary>递归遍历可视树并翻译每一个可本地化元素。</summary>
    private static void ScheduleRefresh(FrameworkElement root)
    {
        var dispatcher = root.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        double[] delays = { 120, 420 };
        foreach (var delay in delays)
        {
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(delay)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    if (root.IsLoaded && LanguageService.Instance.IsEnglish) ApplyTree(root);
                }
                catch { }
            };
            timer.Start();
        }
    }

    private static void ApplyTree(DependencyObject root)
    {
        if (root is FrameworkElement fe)
        {
            try { ApplyElement(fe); }
            catch { /* 单个元素翻译失败不影响其余子树 */ }
        }
        if (root is Popup popup && popup.Child is not null)
        {
            try { ApplyTree(popup.Child); } catch { }
        }

        if (root is Visual || root is System.Windows.Media.Media3D.Visual3D)
        {
            int count;
            try { count = VisualTreeHelper.GetChildrenCount(root); }
            catch { return; }
            for (var i = 0; i < count; i++)
            {
                DependencyObject child;
                try { child = VisualTreeHelper.GetChild(root, i); } catch { continue; }
                ApplyTree(child);
            }
        }
    }

    private static void ApplyElement(FrameworkElement element)
    {
        if (element is TextBlock textBlock)
        {
            if (textBlock.Inlines.Count == 0)
            {
                Apply(element, "text", TextBlock.TextProperty, textBlock.Text, v => textBlock.Text = v);
            }
            else
            {
                // 修改 Run.Text 会使 Inlines 枚举器失效，先快照再写回
                List<Run> runs = new();
                CollectRuns(textBlock.Inlines, runs);
                foreach (var run in runs)
                    Apply(run, "run", Run.TextProperty, run.Text, v => run.Text = v);
            }
        }
        else if (element is ContentControl control && element is not Window)
        {
            if (control.Content is string text)
                Apply(control, "content", ContentControl.ContentProperty, text, v => control.Content = v);
        }

        if (element is HeaderedContentControl headeredContent && headeredContent.Header is string header)
            Apply(headeredContent, "header", HeaderedContentControl.HeaderProperty, header, v => headeredContent.Header = v);
        else if (element is HeaderedItemsControl headeredItems && headeredItems.Header is string itemsHeader)
            Apply(headeredItems, "header", HeaderedItemsControl.HeaderProperty, itemsHeader, v => headeredItems.Header = v);

        if (element is Window window && !string.IsNullOrEmpty(window.Title))
            Apply(window, "title", Window.TitleProperty, window.Title, v => window.Title = v);

        if (element.ToolTip is string tip && tip.Length > 0)
            Apply(element, "tooltip", FrameworkElement.ToolTipProperty, tip, v => element.ToolTip = v);

        var autoName = System.Windows.Automation.AutomationProperties.GetName(element);
        if (!string.IsNullOrEmpty(autoName) && !IsDataBound(element, System.Windows.Automation.AutomationProperties.NameProperty))
            ApplyAttachedName(element, autoName);
    }

    private static void ApplyAttachedName(DependencyObject element, string current)
    {
        var bag = States.GetOrCreateValue(element);
        if (!bag.Entries.TryGetValue("automation", out var entry))
        {
            entry = new Entry();
            bag.Entries["automation"] = entry;
        }
        if (entry.Applied is not null && !string.Equals(current, entry.Applied, StringComparison.Ordinal))
            entry.Original = current;
        else entry.Original ??= current;
        var target = LanguageService.Instance.Translate(entry.Original);
        if (!string.Equals(current, target, StringComparison.Ordinal))
            System.Windows.Automation.AutomationProperties.SetName(element, target);
        entry.Applied = target;
    }

    private static void CollectRuns(InlineCollection inlines, List<Run> runs)
    {
        foreach (var inline in inlines)
        {
            if (inline is Run run) runs.Add(run);
            else if (inline is Span span) CollectRuns(span.Inlines, runs);
        }
    }

    private static void Apply(DependencyObject target, string key, DependencyProperty property,
        string? current, Action<string> setter)
    {
        if (string.IsNullOrEmpty(current) || IsDataBound(target, property)) return;

        var bag = States.GetOrCreateValue(target);
        if (!bag.Entries.TryGetValue(key, out var entry))
        {
            entry = new Entry();
            bag.Entries[key] = entry;
        }

        // 代码在首次翻译之后又改写过该属性时，以新内容作为新的原文
        if (entry.Applied is not null && !string.Equals(current, entry.Applied, StringComparison.Ordinal))
            entry.Original = current;
        else
            entry.Original ??= current;

        var targetText = LanguageService.Instance.Translate(entry.Original);
        if (!string.Equals(current, targetText, StringComparison.Ordinal))
            setter(targetText);
        entry.Applied = targetText;
    }

    private static bool IsDataBound(DependencyObject target, DependencyProperty property)
    {
        try { return BindingOperations.IsDataBound(target, property); }
        catch { return false; }
    }
}