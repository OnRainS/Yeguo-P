using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Interactivity;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private WriteableBitmap? _studioNativePreviewBitmap;
    private DateTime _studioNativePreviewWriteTimeUtc = DateTime.MinValue;
    private long _studioNativePreviewLength = -1;
    private bool _studioPreviewCheckerboardBuilt;
    private byte[]? _studioNativePreviewPixels;

    private void EnsureStudioPreviewCheckerboard()
    {
        if (_studioPreviewCheckerboardBuilt)
            return;
        var grid = StudioPreviewCheckerboard;
        const int rows = 12, columns = 12;
        for (int row = 0; row < rows; row++)
            grid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        for (int column = 0; column < columns; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        for (int row = 0; row < rows; row++)
        for (int column = 0; column < columns; column++)
        {
            var tile = new Border
            {
                Background = new SolidColorBrush(Color.Parse(((row + column) & 1) == 0 ? "#383838" : "#2E2E2E"))
            };
            Grid.SetRow(tile, row);
            Grid.SetColumn(tile, column);
            grid.Children.Add(tile);
        }
        _studioPreviewCheckerboardBuilt = true;
    }

    private void ApplyStudioLivePreviewState()
    {
        StudioUiState state = _studioUiState;
        StudioNativePreviewPlaceholder.IsVisible = !state.PreviewAvailable;
        StudioNativePreviewInfo.Text = state.PreviewStatusText;
        StudioPreviewPlayButton.Content = state.PreviewPlaying ? "Ⅱ 暂停" : "▶ 播放";
        StudioPreviewPlayButton.IsEnabled = state.PreviewAvailable && state.PreviewFrameCount > 1;
    }

    private void UpdateStudioPreviewStatus()
    {
        _studioUiState.PreviewStatusText = _studioUiState.PreviewAvailable
            ? $"帧 {_studioUiState.PreviewCurrentFrame + 1} / {_studioUiState.PreviewFrameCount} · " +
              (_studioUiState.PreviewPlaying ? "播放中" : "实时同步")
            : "等待绘图内核";
    }

    private void SyncStudioLivePreview(LibreSpriteBridge bridge)
    {
        if (!_studioUiState.StudioMode || !ReferenceEquals(_studioBridge, bridge))
            return;
        EnsureStudioPreviewCheckerboard();

        string path = System.IO.Path.Combine(bridge.DirectoryPath, "live-preview.bgra");
        if (_studioUiState.PreviewPath.Length != 0 && _studioUiState.PreviewPath != path)
            ClearStudioLivePreview();
        if (!File.Exists(path))
        {
            if (_studioUiState.PreviewPath == path && _studioNativePreviewBitmap != null)
                ClearStudioLivePreview();
            _studioUiState.PreviewAvailable = _studioNativePreviewBitmap != null;
            if (!_studioUiState.PreviewAvailable)
                _studioUiState.PreviewStatusText = "等待绘图内核";
            ApplyStudioLivePreviewState();
            return;
        }

        try
        {
            var info = new FileInfo(path);
            if (_studioUiState.PreviewPath == path &&
                info.Length == _studioNativePreviewLength &&
                info.LastWriteTimeUtc == _studioNativePreviewWriteTimeUtc)
                return;

            byte[] file;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length < 32 || stream.Length > 16 * 1024 * 1024 + 256)
                    return;
                file = new byte[checked((int)stream.Length)];
                stream.ReadExactly(file);
            }

            int newline = Array.IndexOf(file, (byte)'\n');
            if (newline <= 0 || newline > 160)
                return;
            string header = Encoding.ASCII.GetString(file, 0, newline);
            string[] fields = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 7 || fields[0] != "YGPV1" ||
                !int.TryParse(fields[1], out int width) ||
                !int.TryParse(fields[2], out int height) ||
                !long.TryParse(fields[3], out long documentId) ||
                !int.TryParse(fields[4], out int frame) ||
                !int.TryParse(fields[5], out int playing) ||
                !int.TryParse(fields[6], out int frameCount) ||
                width < 1 || height < 1 || width > 2048 || height > 2048 ||
                (long)width * height > 4_194_304 || (playing != 0 && playing != 1) ||
                frameCount < 1 || frame < 0 || frame >= frameCount)
                return;

            int pixelBytes = checked(width * height * 4);
            if (file.Length - newline - 1 != pixelBytes)
                return;

            byte[] pixels = new byte[pixelBytes];
            Buffer.BlockCopy(file, newline + 1, pixels, 0, pixelBytes);
            _studioNativePreviewPixels = pixels;
            _studioUiState.PreviewPixelWidth = width;
            _studioUiState.PreviewPixelHeight = height;
            UpdateYeGuoReferenceUnderlay(pixels, width, height);
            var bitmap = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Unpremul);
            using (var framebuffer = bitmap.Lock())
            {
                int rowBytes = checked(width * 4);
                for (int y = 0; y < height; y++)
                    Marshal.Copy(pixels, y * rowBytes,
                        IntPtr.Add(framebuffer.Address, y * framebuffer.RowBytes), rowBytes);
            }

            var previous = _studioNativePreviewBitmap;
            _studioNativePreviewBitmap = bitmap;
            _studioUiState.PreviewPath = path;
            _studioNativePreviewLength = info.Length;
            _studioNativePreviewWriteTimeUtc = info.LastWriteTimeUtc;
            _studioUiState.PreviewCurrentFrame = frame;
            _studioUiState.PreviewFrameCount = frameCount;
            _studioUiState.PreviewPlaying = playing == 1;
            _studioUiState.PreviewAvailable = true;
            UpdateStudioPreviewStatus();

            StudioNativePreviewImage.Source = bitmap;
            if (!IsYeGuoNativeCanvasMode || _studioNativeDocument == null)
                StudioNativeCanvas.SetFrame(bitmap, width, height);
            ApplyStudioLivePreviewState();
            previous?.Dispose();
        }
        catch (IOException)
        {
            // The native bridge atomically replaces this file while rendering.
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ArgumentException)
        {
        }
        catch (OverflowException)
        {
        }
    }

    private async void StudioPreviewPlay_Click(object? sender, RoutedEventArgs e)
    {
        var bridge = _studioBridge;
        if (bridge == null || _studioUiState.PreviewFrameCount <= 1)
            return;

        bool play = !_studioUiState.PreviewPlaying;
        try
        {
            await bridge.SendAsync("preview-play", play ? "1" : "0");
            _studioUiState.PreviewPlaying = play;
            UpdateStudioPreviewStatus();
            ApplyStudioLivePreviewState();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            _studioUiState.PreviewStatusText = "预览控制失败";
            ApplyStudioLivePreviewState();
        }
    }

    private async void StudioPreviewFollow_Click(object? sender, RoutedEventArgs e)
    {
        var bridge = _studioBridge;
        if (bridge == null)
            return;

        try
        {
            await bridge.SendAsync("preview-play", "0");
            _studioUiState.PreviewPlaying = false;
            UpdateStudioPreviewStatus();
            ApplyStudioLivePreviewState();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            _studioUiState.PreviewStatusText = "无法同步当前帧";
            ApplyStudioLivePreviewState();
        }
    }

    private async void StudioAuxiliaryBack_Click(object? sender, RoutedEventArgs e)
    {
        if (_studioBridge != null && _studioUiState.PreviewPlaying)
        {
            try { await _studioBridge.SendAsync("preview-play", "0"); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException) { }
        }
        SelectStudioInspector("preview");
    }

    private void ClearStudioLivePreview()
    {
        StudioNativePreviewImage.Source = null;
        StudioNativeCanvas.ClearFrame();
        _studioNativePreviewBitmap?.Dispose();
        _studioNativePreviewBitmap = null;
        _studioUiState.PreviewPath = "";
        _studioNativePreviewWriteTimeUtc = DateTime.MinValue;
        _studioNativePreviewLength = -1;
        _studioUiState.PreviewCurrentFrame = 0;
        _studioUiState.PreviewFrameCount = 0;
        _studioUiState.PreviewPlaying = false;
        _studioUiState.PreviewAvailable = false;
        _studioUiState.PreviewStatusText = "等待绘图内核";
        _studioNativePreviewPixels = null;
        _studioUiState.PreviewPixelWidth = _studioUiState.PreviewPixelHeight = 0;
        ApplyStudioLivePreviewState();
    }
}
