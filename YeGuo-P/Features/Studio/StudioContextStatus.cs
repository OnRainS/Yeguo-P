using System;
using System.Text.Json;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private void SyncStudioContextInfo(JsonElement root)
    {
        try
        {
            int frame = root.TryGetProperty("frame", out var frameElement) ? frameElement.GetInt32() : 0;
            int frames = root.TryGetProperty("frames", out var framesElement) ? framesElement.GetInt32() : 0;


            int width = 0;
            int height = 0;
            if (root.TryGetProperty("sprite", out var sprite) && sprite.ValueKind == JsonValueKind.Object)
            {
                if (sprite.TryGetProperty("width", out var widthElement)) width = widthElement.GetInt32();
                if (sprite.TryGetProperty("height", out var heightElement)) height = heightElement.GetInt32();
            }

            string layerName = "";
            if (root.TryGetProperty("layers", out var layers) && layers.ValueKind == JsonValueKind.Array)
            {
                foreach (var layer in layers.EnumerateArray())
                {
                    if (layer.TryGetProperty("active", out var activeElement) &&
                        activeElement.ValueKind == JsonValueKind.True)
                    {
                        layerName = layer.TryGetProperty("name", out var nameElement)
                            ? nameElement.GetString() ?? ""
                            : "";
                        break;
                    }
                }
            }

            string selectionText = "";
            if (root.TryGetProperty("selectionBounds", out var bounds) &&
                bounds.ValueKind == JsonValueKind.Array &&
                bounds.GetArrayLength() == 4)
            {
                int x = bounds[0].GetInt32();
                int y = bounds[1].GetInt32();
                int w = bounds[2].GetInt32();
                int h = bounds[3].GetInt32();
                if (w > 0 && h > 0)
                    selectionText = $" · 选区 {w}×{h} @ {x},{y}";
            }

            string pointerText = "";
            if (root.TryGetProperty("canvasStatus", out var canvasStatus) &&
                canvasStatus.ValueKind == JsonValueKind.Object)
            {
                int x = canvasStatus.TryGetProperty("x", out var xElement) ? xElement.GetInt32() : 0;
                int y = canvasStatus.TryGetProperty("y", out var yElement) ? yElement.GetInt32() : 0;
                bool inside = canvasStatus.TryGetProperty("inside", out var insideElement) && insideElement.GetBoolean();
                if (inside)
                {
                    pointerText = $"位置 {x},{y}";
                    bool gridVisible = canvasStatus.TryGetProperty("gridVisible", out var gridElement) && gridElement.GetBoolean();
                    if (gridVisible)
                    {
                        int column = canvasStatus.TryGetProperty("gridColumn", out var columnElement) ? columnElement.GetInt32() : 0;
                        int row = canvasStatus.TryGetProperty("gridRow", out var rowElement) ? rowElement.GetInt32() : 0;
                        pointerText += $" · 网格 {column},{row}";
                    }
                    pointerText += " · ";
                }
            }

            string canvasText = width > 0 && height > 0 ? $"{width}×{height}" : "未打开画布";
            string frameText = frame > 0 && frames > 0 ? $" · 帧 {frame}/{frames}" : "";
            string displayLayer = layerName.Replace("绘制_", "").Replace("_", " · ");
            string layerText = string.IsNullOrWhiteSpace(displayLayer) ? "" : $" · {displayLayer}";
            StudioContextInfo.Text = $"{pointerText}{canvasText}{frameText}{layerText}{selectionText}";
        }
        catch
        {
            StudioContextInfo.Text = "空格拖动 · 左键选择工具";
        }
    }
}