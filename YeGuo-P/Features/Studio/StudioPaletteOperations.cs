using System.Collections.Generic;
using System.Text.Json;
using Avalonia.Controls;
namespace YeGuo.UI.Prototype;
public partial class MainWindow
{
    private readonly List<MenuItem> _studioRemapMenus = new();
    private void AddStudioPaletteOperations(ContextMenu menu, bool wrap = true)
    {
        var operations = new MenuItem { Header = "色段操作" };
        ItemsControl target = wrap ? operations : menu;
        void Add(ItemsControl parent, string title, string arg)
        {
            var item = new MenuItem { Header = title };
            item.Click += async (_, e) => { e.Handled = true; await StudioCommandAsync("palette-operation", arg); };
            parent.Items.Add(item);
        }
        Add(target, "生成渐变（先选择至少两色）", "gradient");
        Add(target, "反转颜色顺序", "reverse");
        var sort = new MenuItem { Header = "排序" };
        foreach (var (label, id) in new[] { ("色相",4),("饱和度",5),("明度",6),("亮度",8),("红色",0),("绿色",1),("蓝色",2),("透明度",3) })
        {
            var channel = new MenuItem { Header = label };
            Add(channel, "升序", id + " 1");
            Add(channel, "降序", id + " 0");
            sort.Items.Add(channel);
        }
        target.Items.Add(sort);
        var remap = new MenuItem { Header = "重映射像素索引（尽量保留原色）", IsEnabled = false };
        remap.Click += async (_, e) => { e.Handled = true; await StudioCommandAsync("palette-operation", "remap"); };
        target.Items.Add(remap);
        _studioRemapMenus.Add(remap);
        if (wrap) menu.Items.Insert(0, operations);
    }
    private void ApplyStudioPaletteOperationState()
    {
        foreach (var item in _studioRemapMenus)
            item.IsEnabled = _studioUiState.CanRemapPalette;
    }

    private void SyncStudioPaletteOperations(JsonElement root)
    {
        int size = root.GetProperty("paletteEntrySize").GetInt32();
        _studioUiState.PaletteSize = size <= 7 ? 24 : size <= 11 ? 32 : 48;
        _studioUiState.CanRemapPalette = root.GetProperty("canRemap").GetBoolean();
        ApplyStudioPaletteOperationState();
    }
}
