using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace YeGuo.UI.Prototype;

internal sealed class YeGuoStudioDocument : IDisposable
{
    internal sealed class Layer
    {
        public required string Name { get; set; }
        public required byte[] Pixels { get; set; } // active-frame BGRA8888, unpremultiplied
        public List<byte[]> Frames { get; } = new();
        public bool Visible { get; set; } = true;
        public bool Editable { get; set; } = true;
    }

    public int Width { get; }
    public int Height { get; }
    public List<Layer> Layers { get; } = new();
    public int ActiveLayer { get; set; }
    public int ActiveFrame { get; private set; }
    public List<int> FrameDurations { get; } = new() { 100 };
    public int FrameCount => FrameDurations.Count;
    public bool Dirty { get; private set; }
    public byte[]? ReferencePixels { get; private set; }
    private readonly Stack<(int Layer, int Frame, byte[] Pixels)> _undo = new();
    private readonly Stack<(int Layer, int Frame, byte[] Pixels)> _redo = new();
    private (int Layer, int Frame, byte[] Pixels)? _pendingEdit;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public YeGuoStudioDocument(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public void MarkClean() => Dirty = false;

    private int PixelBufferSize => checked(Width * Height * 4);

    private void EnsureLayerFrames(Layer layer)
    {
        if (layer.Frames.Count == 0) layer.Frames.Add(layer.Pixels);
        while (layer.Frames.Count < FrameCount)
            layer.Frames.Add(new byte[PixelBufferSize]);
        while (layer.Frames.Count > FrameCount)
            layer.Frames.RemoveAt(layer.Frames.Count - 1);
        layer.Pixels = layer.Frames[Math.Clamp(ActiveFrame, 0, layer.Frames.Count - 1)];
    }

    private void BindActiveFrame()
    {
        foreach (var layer in Layers) EnsureLayerFrames(layer);
    }

    public bool SetActiveFrame(int index)
    {
        if ((uint)index >= (uint)FrameCount) return false;
        ActiveFrame = index;
        BindActiveFrame();
        return true;
    }

    public int AddFrame(bool copyCurrent = false)
    {
        int insert = Math.Clamp(ActiveFrame + 1, 0, FrameCount);
        foreach (var layer in Layers)
        {
            EnsureLayerFrames(layer);
            byte[] pixels = copyCurrent ? layer.Frames[ActiveFrame].ToArray() : new byte[PixelBufferSize];
            layer.Frames.Insert(insert, pixels);
        }
        FrameDurations.Insert(insert, FrameDurations[Math.Clamp(ActiveFrame, 0, FrameDurations.Count - 1)]);
        ActiveFrame = insert;
        BindActiveFrame();
        _undo.Clear();
        _redo.Clear();
        Dirty = true;
        return insert;
    }

    public bool RemoveActiveFrame()
    {
        if (FrameCount <= 1) return false;
        int index = ActiveFrame;
        foreach (var layer in Layers)
        {
            EnsureLayerFrames(layer);
            layer.Frames.RemoveAt(index);
        }
        FrameDurations.RemoveAt(index);
        ActiveFrame = Math.Clamp(index - 1, 0, FrameCount - 1);
        BindActiveFrame();
        _undo.Clear();
        _redo.Clear();
        Dirty = true;
        return true;
    }

    public void SetFrameDuration(int milliseconds)
    {
        FrameDurations[ActiveFrame] = Math.Clamp(milliseconds, 1, 60000);
        Dirty = true;
    }

    public int AddLayer(string name)
    {
        string safeName = string.IsNullOrWhiteSpace(name) ? "新建图层" : name.Trim();
        int index = Math.Clamp(ActiveLayer + 1, 0, Layers.Count);
        Layers.Insert(index, new Layer
        {
            Name = safeName,
            Pixels = new byte[PixelBufferSize],
            Visible = true,
            Editable = true
        });
        ActiveLayer = index;
        EnsureLayerFrames(Layers[index]);
        Dirty = true;
        return index;
    }

    public int DuplicateActiveLayer()
    {
        if (Layers.Count == 0) return AddLayer("图层副本");
        int sourceIndex = Math.Clamp(ActiveLayer, 0, Layers.Count - 1);
        var source = Layers[sourceIndex];
        int index = sourceIndex + 1;
        EnsureLayerFrames(source);
        var clone = new Layer
        {
            Name = source.Name + " 副本",
            Pixels = source.Pixels.ToArray(),
            Visible = source.Visible,
            Editable = source.Editable
        };
        foreach (var frame in source.Frames) clone.Frames.Add(frame.ToArray());
        clone.Pixels = clone.Frames[ActiveFrame];
        Layers.Insert(index, clone);
        ActiveLayer = index;
        Dirty = true;
        return index;
    }

    public bool RemoveActiveLayer()
    {
        if (Layers.Count <= 1) return false;
        int index = Math.Clamp(ActiveLayer, 0, Layers.Count - 1);
        Layers.RemoveAt(index);
        ActiveLayer = Math.Clamp(index - 1, 0, Layers.Count - 1);
        Dirty = true;
        return true;
    }

    public bool SetActiveLayer(int index)
    {
        if ((uint)index >= (uint)Layers.Count) return false;
        ActiveLayer = index;
        return true;
    }

    public bool ToggleLayerVisible(int index)
    {
        if ((uint)index >= (uint)Layers.Count) return false;
        Layers[index].Visible = !Layers[index].Visible;
        Dirty = true;
        return true;
    }

    public bool ToggleLayerEditable(int index)
    {
        if ((uint)index >= (uint)Layers.Count) return false;
        Layers[index].Editable = !Layers[index].Editable;
        Dirty = true;
        return true;
    }

    public bool RenameActiveLayer(string name)
    {
        if (Layers.Count == 0 || string.IsNullOrWhiteSpace(name)) return false;
        Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)].Name = name.Trim();
        Dirty = true;
        return true;
    }

    public void BeginEdit()
    {
        if (Layers.Count == 0 || _pendingEdit != null) return;
        int layer = Math.Clamp(ActiveLayer, 0, Layers.Count - 1);
        _pendingEdit = (layer, ActiveFrame, Layers[layer].Pixels.ToArray());
    }

    public void EndEdit()
    {
        if (_pendingEdit is not { } edit) return;
        _pendingEdit = null;
        if (edit.Layer < 0 || edit.Layer >= Layers.Count || edit.Frame < 0 || edit.Frame >= FrameCount) return;
        SetActiveFrame(edit.Frame);
        if (Layers[edit.Layer].Pixels.AsSpan().SequenceEqual(edit.Pixels)) return;
        _undo.Push(edit);
        _redo.Clear();
        Dirty = true;
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var previous = _undo.Pop();
        if (previous.Layer < 0 || previous.Layer >= Layers.Count) return false;
        if (previous.Frame < 0 || previous.Frame >= FrameCount) return false;
        SetActiveFrame(previous.Frame);
        _redo.Push((previous.Layer, previous.Frame, Layers[previous.Layer].Pixels.ToArray()));
        previous.Pixels.CopyTo(Layers[previous.Layer].Pixels, 0);
        ActiveLayer = previous.Layer;
        Dirty = true;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var next = _redo.Pop();
        if (next.Layer < 0 || next.Layer >= Layers.Count) return false;
        if (next.Frame < 0 || next.Frame >= FrameCount) return false;
        SetActiveFrame(next.Frame);
        _undo.Push((next.Layer, next.Frame, Layers[next.Layer].Pixels.ToArray()));
        next.Pixels.CopyTo(Layers[next.Layer].Pixels, 0);
        ActiveLayer = next.Layer;
        Dirty = true;
        return true;
    }

    public bool HasAnyEditablePixels => Layers.Any(layer => layer.Pixels.Where((_,i)=>i%4==3).Any(a=>a!=0));

    public bool TrySetReferenceUnderlay(byte[] pixels)
    {
        if (ReferencePixels != null || pixels.Length != checked(Width * Height * 4)) return false;
        ReferencePixels = pixels.ToArray();
        return true;
    }

    public void SetPixel(int x, int y, byte b, byte g, byte r, byte a)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || Layers.Count == 0) return;
        var layer = Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)];
        if (!layer.Editable) return;
        int i = (y * Width + x) * 4;
        layer.Pixels[i] = b;
        layer.Pixels[i + 1] = g;
        layer.Pixels[i + 2] = r;
        layer.Pixels[i + 3] = a;
        Dirty = true;
    }

    public bool TrySampleCompositePixel(int x, int y, out byte b, out byte g, out byte r, out byte a)
    {
        b = g = r = a = 0;
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return false;
        int i = (y * Width + x) * 4;
        if (ReferencePixels != null)
        {
            b = ReferencePixels[i];
            g = ReferencePixels[i + 1];
            r = ReferencePixels[i + 2];
            a = ReferencePixels[i + 3];
        }
        foreach (var layer in Layers.Where(layer => layer.Visible))
        {
            byte[] src = layer.Pixels;
            int sa = src[i + 3];
            if (sa == 0) continue;
            if (sa == 255)
            {
                b = src[i]; g = src[i + 1]; r = src[i + 2]; a = 255;
                continue;
            }
            int da = a;
            int oa = sa + (da * (255 - sa) + 127) / 255;
            if (oa == 0) continue;
            b = (byte)((src[i] * sa + b * da * (255 - sa) / 255 + oa / 2) / oa);
            g = (byte)((src[i + 1] * sa + g * da * (255 - sa) / 255 + oa / 2) / oa);
            r = (byte)((src[i + 2] * sa + r * da * (255 - sa) / 255 + oa / 2) / oa);
            a = (byte)oa;
        }
        return true;
    }

    public bool FloodFill(int x, int y, byte b, byte g, byte r, byte a)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || Layers.Count == 0) return false;
        var layer = Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)];
        if (!layer.Editable) return false;
        int start = (y * Width + x) * 4;
        byte tb = layer.Pixels[start], tg = layer.Pixels[start + 1], tr = layer.Pixels[start + 2], ta = layer.Pixels[start + 3];
        if (tb == b && tg == g && tr == r && ta == a) return false;

        var queue = new Queue<int>();
        var visited = new bool[Width * Height];
        queue.Enqueue(y * Width + x);
        bool changed = false;
        while (queue.Count > 0)
        {
            int index = queue.Dequeue();
            if (visited[index]) continue;
            visited[index] = true;
            int px = index % Width, py = index / Width;
            int offset = index * 4;
            if (layer.Pixels[offset] != tb || layer.Pixels[offset + 1] != tg ||
                layer.Pixels[offset + 2] != tr || layer.Pixels[offset + 3] != ta)
                continue;

            layer.Pixels[offset] = b;
            layer.Pixels[offset + 1] = g;
            layer.Pixels[offset + 2] = r;
            layer.Pixels[offset + 3] = a;
            changed = true;

            if (px > 0) queue.Enqueue(index - 1);
            if (px + 1 < Width) queue.Enqueue(index + 1);
            if (py > 0) queue.Enqueue(index - Width);
            if (py + 1 < Height) queue.Enqueue(index + Width);
        }
        if (changed) Dirty = true;
        return changed;
    }

    public void BlurPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || Layers.Count == 0) return;
        var layer = Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)];
        if (!layer.Editable) return;
        int sb = 0, sg = 0, sr = 0, sa = 0, count = 0;
        for (int oy = -1; oy <= 1; oy++)
        for (int ox = -1; ox <= 1; ox++)
        {
            int px = x + ox, py = y + oy;
            if ((uint)px >= (uint)Width || (uint)py >= (uint)Height) continue;
            int i = (py * Width + px) * 4;
            sb += layer.Pixels[i];
            sg += layer.Pixels[i + 1];
            sr += layer.Pixels[i + 2];
            sa += layer.Pixels[i + 3];
            count++;
        }
        if (count == 0) return;
        int dst = (y * Width + x) * 4;
        layer.Pixels[dst] = (byte)(sb / count);
        layer.Pixels[dst + 1] = (byte)(sg / count);
        layer.Pixels[dst + 2] = (byte)(sr / count);
        layer.Pixels[dst + 3] = (byte)(sa / count);
        Dirty = true;
    }

    public void SwapPixels(int x1, int y1, int x2, int y2)
    {
        if ((uint)x1 >= (uint)Width || (uint)y1 >= (uint)Height ||
            (uint)x2 >= (uint)Width || (uint)y2 >= (uint)Height || Layers.Count == 0) return;
        var layer = Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)];
        if (!layer.Editable) return;
        int a = (y1 * Width + x1) * 4, b = (y2 * Width + x2) * 4;
        for (int c = 0; c < 4; c++)
            (layer.Pixels[a + c], layer.Pixels[b + c]) = (layer.Pixels[b + c], layer.Pixels[a + c]);
        Dirty = true;
    }

    public bool TranslateActiveLayer(int dx, int dy)
    {
        if ((dx == 0 && dy == 0) || Layers.Count == 0) return false;
        var layer = Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)];
        if (!layer.Editable) return false;
        var source = layer.Pixels.ToArray();
        Array.Clear(layer.Pixels, 0, layer.Pixels.Length);
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int nx = x + dx, ny = y + dy;
            if ((uint)nx >= (uint)Width || (uint)ny >= (uint)Height) continue;
            int src = (y * Width + x) * 4;
            if (source[src + 3] == 0) continue;
            int dst = (ny * Width + nx) * 4;
            layer.Pixels[dst] = source[src];
            layer.Pixels[dst + 1] = source[src + 1];
            layer.Pixels[dst + 2] = source[src + 2];
            layer.Pixels[dst + 3] = source[src + 3];
        }
        Dirty = true;
        return true;
    }

    public void ErasePixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || Layers.Count == 0) return;
        var layer = Layers[Math.Clamp(ActiveLayer, 0, Layers.Count - 1)];
        if (!layer.Editable) return;
        int i = (y * Width + x) * 4;
        layer.Pixels[i] = layer.Pixels[i + 1] = layer.Pixels[i + 2] = layer.Pixels[i + 3] = 0;
        Dirty = true;
    }

    public bool TryGetCompositePixel(int x, int y, out Color color)
    {
        color = Colors.Transparent;
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return false;
        int i = (y * Width + x) * 4;
        int b = 0, g = 0, r = 0, a = 0;
        if (ReferencePixels != null)
        {
            b = ReferencePixels[i];
            g = ReferencePixels[i + 1];
            r = ReferencePixels[i + 2];
            a = ReferencePixels[i + 3];
        }
        foreach (var layer in Layers.Where(layer => layer.Visible))
        {
            var src = layer.Pixels;
            int sa = src[i + 3];
            if (sa == 0) continue;
            if (sa == 255)
            {
                b = src[i]; g = src[i + 1]; r = src[i + 2]; a = 255;
                continue;
            }
            int oa = sa + (a * (255 - sa) + 127) / 255;
            if (oa == 0) { b = g = r = a = 0; continue; }
            b = (src[i] * sa + b * a * (255 - sa) / 255 + oa / 2) / oa;
            g = (src[i + 1] * sa + g * a * (255 - sa) / 255 + oa / 2) / oa;
            r = (src[i + 2] * sa + r * a * (255 - sa) / 255 + oa / 2) / oa;
            a = oa;
        }
        color = Color.FromArgb((byte)a, (byte)r, (byte)g, (byte)b);
        return true;
    }

    public WriteableBitmap Composite()
    {
        var output = new byte[checked(Width * Height * 4)];
        if (ReferencePixels != null) Buffer.BlockCopy(ReferencePixels,0,output,0,output.Length);
        foreach (var layer in Layers.Where(x => x.Visible))
        {
            var src = layer.Pixels;
            for (int i = 0; i < output.Length; i += 4)
            {
                int sa = src[i + 3];
                if (sa == 0) continue;
                if (sa == 255)
                {
                    output[i] = src[i]; output[i + 1] = src[i + 1]; output[i + 2] = src[i + 2]; output[i + 3] = 255;
                    continue;
                }
                int da = output[i + 3];
                int oa = sa + (da * (255 - sa) + 127) / 255;
                if (oa == 0) continue;
                output[i] = (byte)((src[i] * sa + output[i] * da * (255 - sa) / 255 + oa / 2) / oa);
                output[i + 1] = (byte)((src[i + 1] * sa + output[i + 1] * da * (255 - sa) / 255 + oa / 2) / oa);
                output[i + 2] = (byte)((src[i + 2] * sa + output[i + 2] * da * (255 - sa) / 255 + oa / 2) / oa);
                output[i + 3] = (byte)oa;
            }
        }
        var bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = bitmap.Lock();
        int rowBytes = Width * 4;
        for (int y = 0; y < Height; y++)
            Marshal.Copy(output, y * rowBytes, IntPtr.Add(fb.Address, y * fb.RowBytes), rowBytes);
        return bitmap;
    }

    public static YeGuoStudioDocument LoadSnapshot(string folder, IReadOnlyList<string> layerNames, int width = 240, int height = 250)
    {
        var document = new YeGuoStudioDocument(width, height);
        int bytes = checked(width * height * 4);
        for (int i = 0; i < layerNames.Count; i++)
        {
            string path = Path.Combine(folder, i + ".bgra");
            if (!File.Exists(path)) continue;
            byte[] pixels = File.ReadAllBytes(path);
            if (pixels.Length != bytes) throw new InvalidDataException("YeGuo 图层像素尺寸错误：" + layerNames[i]);
            var layer = new Layer { Name = layerNames[i], Pixels = pixels };
            layer.Frames.Add(pixels);
            document.Layers.Add(layer);
        }
        return document;
    }

    public static string SidecarDirectory(string project) => project + ".yeguo.native";

    public void SaveSidecar(string project)
    {
        string directory = SidecarDirectory(project);
        Directory.CreateDirectory(directory);
        foreach (var layer in Layers) EnsureLayerFrames(layer);
        var manifest = new
        {
            version = 2,
            width = Width,
            height = Height,
            activeLayer = ActiveLayer,
            activeFrame = ActiveFrame,
            durations = FrameDurations.ToArray(),
            reference = ReferencePixels != null ? "reference.bgra" : null,
            layers = Layers.Select((layer,index) => new
            {
                index,
                layer.Name,
                layer.Visible,
                layer.Editable,
                frames = Enumerable.Range(0, FrameCount).Select(frame => $"{index}.{frame}.bgra").ToArray()
            }).ToArray()
        };
        File.WriteAllText(Path.Combine(directory, "manifest.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        for (int layer = 0; layer < Layers.Count; layer++)
            for (int frame = 0; frame < FrameCount; frame++)
                File.WriteAllBytes(Path.Combine(directory, $"{layer}.{frame}.bgra"), Layers[layer].Frames[frame]);
        if (ReferencePixels != null)
            File.WriteAllBytes(Path.Combine(directory, "reference.bgra"), ReferencePixels);
        var expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "reference.bgra" };
        for (int layer = 0; layer < Layers.Count; layer++)
            for (int frame = 0; frame < FrameCount; frame++)
                expectedFiles.Add($"{layer}.{frame}.bgra");
        foreach (string existing in Directory.EnumerateFiles(directory, "*.bgra"))
            if (!expectedFiles.Contains(Path.GetFileName(existing)))
                File.Delete(existing);

        Dirty = false;
    }

    public static YeGuoStudioDocument? TryLoadSidecar(string project)
    {
        string directory = SidecarDirectory(project);
        string manifestPath = Path.Combine(directory, "manifest.json");
        if (!File.Exists(manifestPath)) return null;
        using var json = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = json.RootElement;
        int version = root.GetProperty("version").GetInt32();
        if (version is not (1 or 2)) return null;
        int width = root.GetProperty("width").GetInt32();
        int height = root.GetProperty("height").GetInt32();
        var document = new YeGuoStudioDocument(width, height);
        int bytes = checked(width * height * 4);

        if (version == 2)
        {
            document.FrameDurations.Clear();
            if (root.TryGetProperty("durations", out var durations) && durations.ValueKind == JsonValueKind.Array)
                foreach (var duration in durations.EnumerateArray())
                    document.FrameDurations.Add(Math.Clamp(duration.GetInt32(), 1, 60000));
            if (document.FrameDurations.Count == 0) document.FrameDurations.Add(100);
            document.ActiveFrame = root.TryGetProperty("activeFrame", out var activeFrame)
                ? Math.Clamp(activeFrame.GetInt32(), 0, document.FrameCount - 1) : 0;

            foreach (var item in root.GetProperty("layers").EnumerateArray())
            {
                var frameFiles = item.GetProperty("frames").EnumerateArray()
                    .Select(x => x.GetString() ?? "").ToArray();
                if (frameFiles.Length != document.FrameCount) return null;
                var layer = new Layer
                {
                    Name = item.GetProperty("Name").GetString() ?? "图层",
                    Visible = item.GetProperty("Visible").GetBoolean(),
                    Editable = item.GetProperty("Editable").GetBoolean(),
                    Pixels = new byte[bytes]
                };
                foreach (string file in frameFiles)
                {
                    string path = Path.Combine(directory, file);
                    if (!File.Exists(path)) return null;
                    byte[] pixels = File.ReadAllBytes(path);
                    if (pixels.Length != bytes) return null;
                    layer.Frames.Add(pixels);
                }
                layer.Pixels = layer.Frames[document.ActiveFrame];
                document.Layers.Add(layer);
            }
        }
        else
        {
            foreach (var item in root.GetProperty("layers").EnumerateArray())
            {
                string file = item.GetProperty("file").GetString() ?? "";
                string path = Path.Combine(directory, file);
                if (!File.Exists(path)) return null;
                byte[] pixels = File.ReadAllBytes(path);
                if (pixels.Length != bytes) return null;
                var layer = new Layer
                {
                    Name = item.GetProperty("Name").GetString() ?? "图层",
                    Visible = item.GetProperty("Visible").GetBoolean(),
                    Editable = item.GetProperty("Editable").GetBoolean(),
                    Pixels = pixels
                };
                layer.Frames.Add(pixels);
                document.Layers.Add(layer);
            }
        }

        string referencePath = Path.Combine(directory, "reference.bgra");
        if (File.Exists(referencePath))
        {
            byte[] reference = File.ReadAllBytes(referencePath);
            if (reference.Length == bytes) document.ReferencePixels = reference;
        }
        document.ActiveLayer = Math.Clamp(root.GetProperty("activeLayer").GetInt32(), 0, Math.Max(0, document.Layers.Count - 1));
        document.BindActiveFrame();
        document.Dirty = false;
        return document;
    }

    public void Dispose() { }
}
