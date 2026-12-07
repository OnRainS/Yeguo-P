using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private Window? _studioPaletteEditorWindow;
    private ComboBox? _studioPaletteEditorColorMode;
    private ComboBox? _studioPaletteEditorAdjustMode;
    private TextBlock? _studioPaletteEditorSelectionText;
    private TextBox? _studioPaletteEditorHex;
    private Border? _studioPaletteEditorPreview;
    private Slider[] _studioPaletteEditorSliders = Array.Empty<Slider>();
    private NumericUpDown[] _studioPaletteEditorValues = Array.Empty<NumericUpDown>();
    private TextBlock[] _studioPaletteEditorLabels = Array.Empty<TextBlock>();
    private DispatcherTimer? _studioPaletteEditorTimer;
    private readonly Dictionary<int, int> _studioPaletteEditorDeltas = new();
    private List<uint> _studioPaletteEditorBase = new();
    private List<uint> _studioPaletteEditorWorking = new();
    private List<uint> _studioPaletteEditorLastApplied = new();
    private int[] _studioPaletteEditorSelection = Array.Empty<int>();
    private uint _studioPaletteEditorDisplayColor = PackRgba(255, 255, 255, 255);
    private uint _studioPaletteEditorDisplayBaseColor = PackRgba(255, 255, 255, 255);
    private long _studioPaletteEditorDocumentId;
    private int _studioPaletteEditorFrame;
    private string? _studioPaletteEditorPending;
    private bool _studioPaletteEditorIsHsv;
    private bool _studioPaletteEditorRelative;
    private bool _studioPaletteEditorSyncing;
    private bool _studioPaletteEditorFlushRunning;
    private bool _studioPaletteEditorClosing;

    private async Task ShowStudioPaletteEditorAsync(bool backgroundTarget = false, int requestFlags = 4)
    {
        var bridge = _studioBridge;
        if (bridge == null)
        {
            SetStudioStatusMessage("请先打开绘图工程。");
            return;
        }

        bool closeRequested = (requestFlags & 1) != 0;
        bool switchRequested = (requestFlags & 2) != 0;
        bool openRequested = (requestFlags & 4) != 0;

        if (_studioPaletteEditorWindow is { IsVisible: true } existing)
        {
            if (switchRequested || closeRequested)
            {
                existing.Close();
                return;
            }

            try
            {
                using var json = JsonDocument.Parse(
                    LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
                RefreshStudioPaletteEditorTarget(json.RootElement, backgroundTarget);
                existing.Activate();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                SetStudioStatusMessage("读取调色板失败：" + ex.Message);
            }
            return;
        }

        if (closeRequested || (!switchRequested && !openRequested))
            return;

        try
        {
            using var json = JsonDocument.Parse(
                LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "interface.json")));
            InitializeStudioPaletteEditorSession(json.RootElement, backgroundTarget);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            SetStudioStatusMessage("读取调色板失败：" + ex.Message);
            return;
        }

        if (!await StudioCommandAsync("palette-editor-begin") || !ReferenceEquals(_studioBridge, bridge))
            return;

        var window = new Window
        {
            Title = "调色板编辑器",
            Width = 560,
            MinWidth = 500,
            SizeToContent = SizeToContent.Height,
            CanResize = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("#F4F5F7")
        };
        DialogUiStyles.Apply(window);
        _studioPaletteEditorWindow = window;
        _studioPaletteEditorClosing = false;

        _studioPaletteEditorColorMode = new ComboBox
        {
            Width = 116,
            MinWidth = 116,
            ItemsSource = new[] { "RGB", "HSB" },
            SelectedIndex = 0
        };
        _studioPaletteEditorAdjustMode = new ComboBox
        {
            Width = 116,
            MinWidth = 116,
            ItemsSource = new[] { "绝对", "相对" },
            SelectedIndex = 0
        };
        _studioPaletteEditorSelectionText = new TextBlock
        {
            Text = "",
            Foreground = Brush("#667085"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _studioPaletteEditorPreview = new Border
        {
            Width = 42,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            BorderBrush = Brush("#D7DCE5"),
            BorderThickness = new Thickness(1)
        };
        _studioPaletteEditorHex = new TextBox
        {
            Width = 126,
            MinWidth = 126,
            Height = 34,
            MinHeight = 34,
            MaxLength = 9,
            PlaceholderText = "#RRGGBB"
        };
        var applyHex = new Button { Content = "应用 HEX", Height = 34, MinWidth = 88 };
        applyHex.Click += (_, _) => ApplyStudioPaletteEditorHex();

        var top = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*"),
            ColumnSpacing = 8
        };
        AddCell(top, new TextBlock { Text = "颜色模式", VerticalAlignment = VerticalAlignment.Center }, 0, 0);
        AddCell(top, _studioPaletteEditorColorMode, 0, 1);
        AddCell(top, new TextBlock { Text = "调整方式", VerticalAlignment = VerticalAlignment.Center }, 0, 2);
        AddCell(top, _studioPaletteEditorAdjustMode, 0, 3);

        var hexRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        hexRow.Children.Add(_studioPaletteEditorPreview);
        hexRow.Children.Add(new TextBlock { Text = "颜色", VerticalAlignment = VerticalAlignment.Center });
        hexRow.Children.Add(_studioPaletteEditorHex);
        hexRow.Children.Add(applyHex);

        var channels = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("60,*,84"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 10
        };
        _studioPaletteEditorSliders = new Slider[4];
        _studioPaletteEditorValues = new NumericUpDown[4];
        _studioPaletteEditorLabels = new TextBlock[4];
        for (int i = 0; i < 4; i++)
        {
            int channel = i;
            var label = new TextBlock
            {
                Text = GetStudioPaletteEditorChannelName(i, _studioPaletteEditorIsHsv),
                VerticalAlignment = VerticalAlignment.Center
            };
            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 255,
                SmallChange = 1,
                LargeChange = 16,
                Height = 30, MinWidth = 120, Width = double.NaN,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Foreground = Brush(new[] { "#DA5252", "#39A06B", "#4585D5", "#68788D" }[i]),
                Template = CreateStudioPaletteSliderTemplate(),
                VerticalAlignment = VerticalAlignment.Center
            };
            var numeric = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 255,
                Increment = 1,
                Width = 84,
                Height = 34,
                MinHeight = 34,
                FormatString = "0"
            };
            slider.ValueChanged += (_, e) =>
            {
                if (_studioPaletteEditorSyncing) return;
                int value = (int)Math.Round(e.NewValue);
                _studioPaletteEditorSyncing = true;
                numeric.Value = value;
                _studioPaletteEditorSyncing = false;
                ApplyStudioPaletteEditorChannel(channel, value);
            };
            numeric.ValueChanged += (_, e) =>
            {
                if (_studioPaletteEditorSyncing) return;
                int value = (int)Math.Round((double)(e.NewValue ?? 0));
                _studioPaletteEditorSyncing = true;
                slider.Value = value;
                _studioPaletteEditorSyncing = false;
                ApplyStudioPaletteEditorChannel(channel, value);
            };
            _studioPaletteEditorLabels[i] = label;
            _studioPaletteEditorSliders[i] = slider;
            _studioPaletteEditorValues[i] = numeric;
            AddCell(channels, label, i, 0);
            AddCell(channels, slider, i, 1);
            AddCell(channels, numeric, i, 2);
        }

        _studioPaletteEditorColorMode.SelectionChanged += (_, _) =>
        {
            if (_studioPaletteEditorSyncing) return;
            _studioPaletteEditorIsHsv = _studioPaletteEditorColorMode.SelectedIndex == 1;
            RebaseStudioPaletteEditor();
        };
        _studioPaletteEditorAdjustMode.SelectionChanged += (_, _) =>
        {
            if (_studioPaletteEditorSyncing) return;
            _studioPaletteEditorRelative = _studioPaletteEditorAdjustMode.SelectedIndex == 1;
            RebaseStudioPaletteEditor();
        };

        var close = new Button { Content = "关闭", MinWidth = 84, Height = 34 };
        close.Click += (_, _) => window.Close();
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        footer.Children.Add(close);

        var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
        body.Children.Add(new TextBlock
        {
            Text = "调色板编辑器",
            FontSize = 18,
            FontWeight = FontWeight.SemiBold
        });
        body.Children.Add(_studioPaletteEditorSelectionText);
        body.Children.Add(top);
        body.Children.Add(hexRow);
        body.Children.Add(channels);
        body.Children.Add(footer);
        window.Content = body;

        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && _studioPaletteEditorHex?.IsKeyboardFocusWithin == true)
            {
                ApplyStudioPaletteEditorHex();
                e.Handled = true;
            }
        };
        window.Closed += (_, _) => _ = EndStudioPaletteEditorAsync();
        _studioPaletteEditorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _studioPaletteEditorTimer.Tick += async (_, _) =>
        {
            _studioPaletteEditorTimer?.Stop();
            await FlushStudioPaletteEditorAsync();
        };

        UpdateStudioPaletteEditorControls();
        window.Show(this);
    }

    private static FuncControlTemplate<Slider> CreateStudioPaletteSliderTemplate()
    {
        return new FuncControlTemplate<Slider>((slider, scope) =>
        {
            var thumb = new Thumb { Width = 18, Height = 18, Name = "PART_Thumb" };
            thumb.Template = new FuncControlTemplate<Thumb>((_, _) => new Border
            {
                Background = Brushes.White, BorderBrush = slider.Foreground,
                BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(9)
            });
            RepeatButton Segment(string name, IBrush brush)
            {
                var button = new RepeatButton { Name = name, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Height = 8 };
                button.Template = new FuncControlTemplate<RepeatButton>((_, _) => new Border
                { Background = brush, Height = 8, CornerRadius = new CornerRadius(4) });
                scope.Register(name, button);
                return button;
            }
            var track = new Track { Name = "PART_Track", Orientation = Orientation.Horizontal,
                Thumb = thumb, DecreaseButton = Segment("PART_DecreaseButton", slider.Foreground ?? Brushes.Gray),
                IncreaseButton = Segment("PART_IncreaseButton", new SolidColorBrush(Color.Parse("#DDE2EA"))) };
            scope.Register("PART_Track", track);
            scope.Register("PART_Thumb", thumb);
            track.Bind(Track.MinimumProperty, new Binding("Minimum") { Source = slider });
            track.Bind(Track.MaximumProperty, new Binding("Maximum") { Source = slider });
            track.Bind(Track.ValueProperty, new Binding("Value") { Source = slider, Mode = BindingMode.TwoWay });
            return track;
        });
    }

    private static void AddCell(Grid grid, Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private void InitializeStudioPaletteEditorSession(JsonElement root, bool backgroundTarget)
    {
        ReadStudioPaletteEditorState(root, out var colors, out var selection, out long documentId, out int frame);
        _studioPaletteEditorBase = colors.ToList();
        _studioPaletteEditorWorking = colors.ToList();
        _studioPaletteEditorLastApplied = colors.ToList();
        _studioPaletteEditorSelection = selection;
        _studioPaletteEditorDisplayColor = selection.Length > 0 ? colors[selection[0]] : ReadStudioPaletteEditorColor(root, backgroundTarget ? "backgroundColor" : "color", PackRgba(255, 255, 255, 255));
        _studioPaletteEditorDisplayBaseColor = _studioPaletteEditorDisplayColor;
        _studioPaletteEditorDocumentId = documentId;
        _studioPaletteEditorFrame = frame;
        _studioPaletteEditorDeltas.Clear();
        _studioPaletteEditorPending = null;
        _studioPaletteEditorIsHsv = false;
        _studioPaletteEditorRelative = false;
    }

    private void RefreshStudioPaletteEditorTarget(JsonElement root, bool backgroundTarget)
    {
        uint fallback = _studioPaletteEditorSelection.Length > 0
            ? _studioPaletteEditorWorking[_studioPaletteEditorSelection[0]]
            : _studioPaletteEditorDisplayColor;
        _studioPaletteEditorDisplayColor = fallback;
        UpdateStudioPaletteEditorControls();
    }

    private void SyncStudioPaletteEditorWindow(JsonElement root)
    {
        if (_studioPaletteEditorWindow is not { IsVisible: true } || _studioPaletteEditorClosing)
            return;
        try
        {
            ReadStudioPaletteEditorState(root, out var colors, out var selection, out long documentId, out int frame);
            bool contextChanged = documentId != _studioPaletteEditorDocumentId ||
                frame != _studioPaletteEditorFrame ||
                !selection.SequenceEqual(_studioPaletteEditorSelection);
            bool hasPending = _studioPaletteEditorPending != null || _studioPaletteEditorFlushRunning;
            bool externalPaletteChanged = !hasPending &&
                !_studioPaletteEditorLastApplied.SequenceEqual(colors);
            if (!contextChanged && !externalPaletteChanged) return;

            _studioPaletteEditorBase = colors.ToList();
            _studioPaletteEditorWorking = colors.ToList();
            _studioPaletteEditorLastApplied = colors.ToList();
            _studioPaletteEditorSelection = selection;
            if (selection.Length > 0)
                _studioPaletteEditorDisplayColor = colors[selection[0]];
            _studioPaletteEditorDisplayBaseColor = _studioPaletteEditorDisplayColor;
            _studioPaletteEditorDocumentId = documentId;
            _studioPaletteEditorFrame = frame;
            _studioPaletteEditorDeltas.Clear();
            UpdateStudioPaletteEditorControls();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException)
        {
            SetStudioStatusMessage("调色板编辑器状态同步失败：" + ex.Message);
        }
    }

    private static void ReadStudioPaletteEditorState(
        JsonElement root, out List<uint> colors, out int[] selection, out long documentId, out int frame)
    {
        colors = new List<uint>();
        var palette = root.GetProperty("palette").EnumerateArray().Select(x => x.GetString() ?? "#000000").ToArray();
        var alpha = root.GetProperty("paletteAlpha").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        for (int i = 0; i < palette.Length; i++)
        {
            string value = palette[i].Trim().TrimStart('#');
            if (value.Length != 6 || !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                rgb = 0;
            int a = i < alpha.Length ? Math.Clamp(alpha[i], 0, 255) : 255;
            colors.Add(PackRgba((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)a));
        }
        int colorCount = colors.Count;
        selection = root.TryGetProperty("paletteSelection", out var selected)
            ? selected.EnumerateArray().Select(x => x.GetInt32()).Where(x => x >= 0 && x < colorCount).Distinct().OrderBy(x => x).ToArray()
            : Array.Empty<int>();
        documentId = root.TryGetProperty("documentId", out var id) ? id.GetInt64() : 0;
        frame = root.TryGetProperty("frame", out var frameValue) ? frameValue.GetInt32() : 0;
    }

    private static uint ReadStudioPaletteEditorColor(JsonElement root, string property, uint fallback)
    {
        if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            return fallback;
        string hex = (value.GetString() ?? "").Trim().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return fallback;
        return PackRgba((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }

    private void RebaseStudioPaletteEditor()
    {
        _studioPaletteEditorBase = _studioPaletteEditorWorking.ToList();
        if (_studioPaletteEditorSelection.Length > 0)
            _studioPaletteEditorDisplayColor = _studioPaletteEditorWorking[_studioPaletteEditorSelection[0]];
        _studioPaletteEditorDisplayBaseColor = _studioPaletteEditorDisplayColor;
        _studioPaletteEditorDeltas.Clear();
        UpdateStudioPaletteEditorControls();
    }

    private void UpdateStudioPaletteEditorControls()
    {
        if (_studioPaletteEditorWindow == null ||
            _studioPaletteEditorSliders.Length != 4 ||
            _studioPaletteEditorSelectionText == null)
            return;

        _studioPaletteEditorSyncing = true;
        try
        {
            int count = _studioPaletteEditorSelection.Length;
            _studioPaletteEditorSelectionText.Text = count switch
            {
                0 => "请先在调色板中选择颜色。",
                1 => $"当前编辑：第 {_studioPaletteEditorSelection[0] + 1} 色",
                _ => $"当前编辑：{count} 个选中色块（{string.Join("、", _studioPaletteEditorSelection.Select(x => x + 1))}）"
            };
            bool enabled = count > 0;
            foreach (var slider in _studioPaletteEditorSliders) slider.IsEnabled = enabled;
            foreach (var numeric in _studioPaletteEditorValues) numeric.IsEnabled = enabled;
            if (_studioPaletteEditorHex != null) _studioPaletteEditorHex.IsEnabled = enabled;
            if (_studioPaletteEditorPreview != null) _studioPaletteEditorPreview.IsVisible = enabled;

            if (!enabled) return;
            uint representative = _studioPaletteEditorDisplayColor;
            var channels = GetStudioPaletteEditorChannels(representative, _studioPaletteEditorIsHsv);
            for (int i = 0; i < 4; i++)
            {
                string label = GetStudioPaletteEditorChannelName(i, _studioPaletteEditorIsHsv);
                _studioPaletteEditorLabels[i].Text = label;
                int absoluteMax = _studioPaletteEditorIsHsv && i == 0 ? 360 :
                    _studioPaletteEditorIsHsv && i is 1 or 2 ? 100 : 255;
                int minimum = _studioPaletteEditorRelative ? -absoluteMax : 0;
                int maximum = _studioPaletteEditorRelative ? absoluteMax : absoluteMax;
                int value = _studioPaletteEditorRelative
                    ? (_studioPaletteEditorDeltas.TryGetValue(i, out int delta) ? delta : 0)
                    : channels[i];
                _studioPaletteEditorSliders[i].Minimum = minimum;
                _studioPaletteEditorSliders[i].Maximum = maximum;
                _studioPaletteEditorSliders[i].Value = Math.Clamp(value, minimum, maximum);
                _studioPaletteEditorValues[i].Minimum = minimum;
                _studioPaletteEditorValues[i].Maximum = maximum;
                _studioPaletteEditorValues[i].Value = Math.Clamp(value, minimum, maximum);
            }
                if (_studioPaletteEditorHex != null)
                _studioPaletteEditorHex.Text = $"#{GetR(representative):X2}{GetG(representative):X2}{GetB(representative):X2}";
            if (_studioPaletteEditorPreview != null)
                _studioPaletteEditorPreview.Background = new SolidColorBrush(ToAvaloniaColor(representative));
        }
        finally { _studioPaletteEditorSyncing = false; }
    }

    private static string GetStudioPaletteEditorChannelName(int index, bool hsvMode) => (hsvMode, index) switch
    {
        (false, 0) => "红色",
        (false, 1) => "绿色",
        (false, 2) => "蓝色",
        (true, 0) => "色相",
        (true, 1) => "饱和度",
        (true, 2) => "亮度",
        _ => "透明度"
    };

    private void ApplyStudioPaletteEditorChannel(int channel, int value)
    {
        if (_studioPaletteEditorSelection.Length == 0 || channel is < 0 or > 3)
            return;

        if (_studioPaletteEditorRelative)
        {
            _studioPaletteEditorDeltas[channel] = value;
            _studioPaletteEditorWorking = _studioPaletteEditorBase.ToList();
            _studioPaletteEditorDisplayColor = ApplyStudioPaletteRelative(
                _studioPaletteEditorDisplayBaseColor, _studioPaletteEditorDeltas, _studioPaletteEditorIsHsv);
            foreach (int index in _studioPaletteEditorSelection)
                _studioPaletteEditorWorking[index] = ApplyStudioPaletteRelative(
                    _studioPaletteEditorBase[index], _studioPaletteEditorDeltas, _studioPaletteEditorIsHsv);
        }
        else
        {
            _studioPaletteEditorDisplayColor = ApplyStudioPaletteAbsolute(
                _studioPaletteEditorDisplayColor, channel, value, _studioPaletteEditorIsHsv);
            foreach (int index in _studioPaletteEditorSelection)
                _studioPaletteEditorWorking[index] = _studioPaletteEditorSelection.Length == 1
                    ? _studioPaletteEditorDisplayColor
                    : ApplyStudioPaletteAbsolute(_studioPaletteEditorWorking[index], channel, value, _studioPaletteEditorIsHsv);
        }

        UpdateStudioPaletteEditorPreviewOnly();
        ScheduleStudioPaletteEditorApply();
    }

    private void UpdateStudioPaletteEditorPreviewOnly()
    {
        if (_studioPaletteEditorSelection.Length == 0) return;
        uint color = _studioPaletteEditorDisplayColor;
        if (_studioPaletteEditorPreview != null)
            _studioPaletteEditorPreview.Background = new SolidColorBrush(ToAvaloniaColor(color));
        if (_studioPaletteEditorHex != null)
            _studioPaletteEditorHex.Text = $"#{GetR(color):X2}{GetG(color):X2}{GetB(color):X2}";
    }

    private void ApplyStudioPaletteEditorHex()
    {
        if (_studioPaletteEditorSelection.Length == 0 || _studioPaletteEditorHex == null) return;
        string value = (_studioPaletteEditorHex.Text ?? "").Trim().TrimStart('#');
        if (value.Length != 6 ||
            !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint parsed))
        {
            SetStudioStatusMessage("HEX 颜色格式无效，请输入 #RRGGBB。");
            return;
        }
        byte r = (byte)(parsed >> 16);
        byte g = (byte)(parsed >> 8);
        byte b = (byte)parsed;
        uint color = PackRgba(r, g, b, GetA(_studioPaletteEditorDisplayColor));
        _studioPaletteEditorDisplayColor = color;
        foreach (int index in _studioPaletteEditorSelection)
            _studioPaletteEditorWorking[index] = PackRgba(r, g, b, GetA(_studioPaletteEditorWorking[index]));
        _studioPaletteEditorBase = _studioPaletteEditorWorking.ToList();
        _studioPaletteEditorDisplayBaseColor = color;
        _studioPaletteEditorDeltas.Clear();
        UpdateStudioPaletteEditorControls();
        ScheduleStudioPaletteEditorApply();
    }

    private void ScheduleStudioPaletteEditorApply()
    {
        if (_studioPaletteEditorTimer == null || _studioPaletteEditorSelection.Length == 0) return;
        _studioPaletteEditorPending = BuildStudioPaletteEditorPayload();
        _studioPaletteEditorTimer.Stop();
        _studioPaletteEditorTimer.Start();
    }

    private string BuildStudioPaletteEditorPayload()
    {
        var parts = new List<string>
        {
            _studioPaletteEditorDocumentId.ToString(CultureInfo.InvariantCulture),
            _studioPaletteEditorFrame.ToString(CultureInfo.InvariantCulture),
            _studioPaletteEditorSelection.Length.ToString(CultureInfo.InvariantCulture)
        };
        foreach (int index in _studioPaletteEditorSelection)
        {
            uint color = _studioPaletteEditorWorking[index];
            parts.Add(index.ToString(CultureInfo.InvariantCulture));
            parts.Add($"{GetR(color):X2}{GetG(color):X2}{GetB(color):X2}{GetA(color):X2}");
        }
        return string.Join(" ", parts);
    }

    private async Task FlushStudioPaletteEditorAsync()
    {
        if (_studioPaletteEditorFlushRunning) return;
        var bridge = _studioBridge;
        if (bridge == null) return;
        _studioPaletteEditorFlushRunning = true;
        try
        {
            while (_studioPaletteEditorPending is { } argument && ReferenceEquals(_studioBridge, bridge))
            {
                _studioPaletteEditorPending = null;
                bool applied = await StudioCommandAsync("palette-editor-apply", argument);
                if (applied)
                {
                    _studioPaletteEditorLastApplied = _studioPaletteEditorWorking.ToList();
                    await PollStudioAsync();
                }
            }
        }
        finally
        {
            _studioPaletteEditorFlushRunning = false;
            if (_studioPaletteEditorPending != null && !_studioPaletteEditorClosing)
                _ = FlushStudioPaletteEditorAsync();
        }
    }

    private async Task EndStudioPaletteEditorAsync()
    {
        if (_studioPaletteEditorClosing) return;
        _studioPaletteEditorTimer?.Stop();
        while (_studioPaletteEditorFlushRunning)
            await Task.Delay(20);
        await FlushStudioPaletteEditorAsync();
        _studioPaletteEditorClosing = true;
        try
        {
            if (_studioBridge != null)
                await StudioCommandAsync("palette-editor-end");
        }
        catch (Exception ex) { SetStudioStatusMessage("关闭调色板编辑器时发生错误：" + ex.Message); }
        _studioPaletteEditorWindow = null;
        _studioPaletteEditorColorMode = null;
        _studioPaletteEditorAdjustMode = null;
        _studioPaletteEditorSelectionText = null;
        _studioPaletteEditorHex = null;
        _studioPaletteEditorPreview = null;
        _studioPaletteEditorSliders = Array.Empty<Slider>();
        _studioPaletteEditorValues = Array.Empty<NumericUpDown>();
        _studioPaletteEditorLabels = Array.Empty<TextBlock>();
        _studioPaletteEditorTimer = null;
        _studioPaletteEditorPending = null;
    }

    private static uint ApplyStudioPaletteAbsolute(uint source, int channel, int value, bool hsvMode)
    {
        if (!hsvMode)
        {
            byte r = GetR(source), g = GetG(source), b = GetB(source), a = GetA(source);
            switch (channel)
            {
                case 0: r = (byte)Math.Clamp(value, 0, 255); break;
                case 1: g = (byte)Math.Clamp(value, 0, 255); break;
                case 2: b = (byte)Math.Clamp(value, 0, 255); break;
                case 3: a = (byte)Math.Clamp(value, 0, 255); break;
            }
            return PackRgba(r, g, b, a);
        }

        var hsv = ToStudioHsv(source);
        switch (channel)
        {
            case 0: hsv.H = Math.Clamp(value, 0, 360); break;
            case 1: hsv.S = Math.Clamp(value, 0, 100); break;
            case 2: hsv.V = Math.Clamp(value, 0, 100); break;
            case 3: hsv.A = Math.Clamp(value, 0, 255); break;
        }
        return FromStudioHsv(hsv);
    }

    private static uint ApplyStudioPaletteRelative(uint source, IReadOnlyDictionary<int, int> deltas, bool hsvMode)
    {
        if (!hsvMode)
        {
            int r = GetR(source), g = GetG(source), b = GetB(source), a = GetA(source);
            if (deltas.TryGetValue(0, out int dr)) r = Math.Clamp(r + dr, 0, 255);
            if (deltas.TryGetValue(1, out int dg)) g = Math.Clamp(g + dg, 0, 255);
            if (deltas.TryGetValue(2, out int db)) b = Math.Clamp(b + db, 0, 255);
            if (deltas.TryGetValue(3, out int da)) a = Math.Clamp(a + da, 0, 255);
            return PackRgba((byte)r, (byte)g, (byte)b, (byte)a);
        }

        var hsv = ToStudioHsv(source);
        if (deltas.TryGetValue(0, out int dh))
        {
            hsv.H += dh;
            if (hsv.H < 0) hsv.H += 360;
            else if (hsv.H > 360) hsv.H -= 360;
        }
        if (deltas.TryGetValue(1, out int ds)) hsv.S = Math.Clamp(hsv.S + ds, 0, 100);
        if (deltas.TryGetValue(2, out int dv)) hsv.V = Math.Clamp(hsv.V + dv, 0, 100);
        if (deltas.TryGetValue(3, out int dAlpha)) hsv.A = Math.Clamp(hsv.A + dAlpha, 0, 255);
        return FromStudioHsv(hsv);
    }

    private static int[] GetStudioPaletteEditorChannels(uint color, bool hsvMode)
    {
        if (!hsvMode) return new[] { (int)GetR(color), (int)GetG(color), (int)GetB(color), (int)GetA(color) };
        var hsv = ToStudioHsv(color);
        return new[] { (int)Math.Round(hsv.H), (int)Math.Round(hsv.S), (int)Math.Round(hsv.V), hsv.A };
    }

    private struct StudioHsv
    {
        public double H;
        public double S;
        public double V;
        public int A;
    }

    private static StudioHsv ToStudioHsv(uint color)
    {
        double r = GetR(color) / 255.0, g = GetG(color) / 255.0, b = GetB(color) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
        }
        if (h < 0) h += 360;
        return new StudioHsv
        {
            H = h,
            S = max <= 0 ? 0 : delta / max * 100,
            V = max * 100,
            A = GetA(color)
        };
    }

    private static uint FromStudioHsv(StudioHsv hsv)
    {
        double h = ((hsv.H % 360) + 360) % 360;
        double s = Math.Clamp(hsv.S, 0, 100) / 100.0;
        double v = Math.Clamp(hsv.V, 0, 100) / 100.0;
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = v - c;
        double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; }
        else if (h < 120) { r = x; g = c; }
        else if (h < 180) { g = c; b = x; }
        else if (h < 240) { g = x; b = c; }
        else if (h < 300) { r = x; b = c; }
        else { r = c; b = x; }
        return PackRgba(
            (byte)Math.Clamp((int)Math.Round((r + m) * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round((g + m) * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round((b + m) * 255), 0, 255),
            (byte)Math.Clamp(hsv.A, 0, 255));
    }

    private static uint PackRgba(byte r, byte g, byte b, byte a) =>
        (uint)(r | (g << 8) | (b << 16) | (a << 24));
    private static byte GetR(uint color) => (byte)color;
    private static byte GetG(uint color) => (byte)(color >> 8);
    private static byte GetB(uint color) => (byte)(color >> 16);
    private static byte GetA(uint color) => (byte)(color >> 24);
    private static Color ToAvaloniaColor(uint color) => Color.FromArgb(GetA(color), GetR(color), GetG(color), GetB(color));
}
