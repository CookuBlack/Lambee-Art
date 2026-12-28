using System.Windows;
using System.Windows.Controls;
using SheepComfy.App.ViewModels;

namespace SheepComfy.App.Controls;

/// <summary>图库混合列表的模板选择器：文件夹卡片与图片卡片共用同一布局面板，但使用不同模板。</summary>
public sealed class GalleryTileTemplateSelector : DataTemplateSelector
{
    public DataTemplate? ImageTemplate { get; set; }
    public DataTemplate? FolderTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        return item is GalleryFolderViewModel ? FolderTemplate : ImageTemplate;
    }
}