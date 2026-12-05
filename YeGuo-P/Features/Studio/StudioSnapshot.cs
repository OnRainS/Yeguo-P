using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private async Task<string> CaptureStudioSnapshotDirectoryAsync(bool saveDocument)
    {
        if (_studioBridge == null || !_studioSessionProject)
            throw new InvalidOperationException("请先在 YeGuo 内置绘图工作台中打开当前模板工程。");

        if (saveDocument)
        {
            await _studioBridge.SendAsync("stop");
            await _studioBridge.SendAsync("save");
        }

        await _studioBridge.SendAsync("snapshot");
        LibreSpriteBridge.State? state = _studioBridge.Read();
        if (state is not { Revision: > 0 })
            throw new InvalidDataException("内嵌绘图快照没有生成。");

        string directory = Path.Combine(_studioBridge.DirectoryPath,
            "snapshot-" + state.Revision.ToString(CultureInfo.InvariantCulture));
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException("找不到内嵌绘图快照目录。");
        return directory;
    }
}
