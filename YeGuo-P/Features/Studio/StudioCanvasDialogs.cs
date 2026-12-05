using System;
using System.Globalization;
using System.IO;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    private string _studioDialogRequest = "";

    private bool CheckStudioDialogRequest(LibreSpriteBridge bridge)
    {
        try
        {
            string raw = LibreSpriteBridge.ReadTextShared(Path.Combine(bridge.DirectoryPath, "dialog-request.txt"));
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string[] lines = raw.Replace("\r", "").Split('\n');
            if (lines.Length < 4 || string.IsNullOrWhiteSpace(lines[0])) return false;

            string requestId = lines[0];
            string kind = lines[1];
            if (kind is not ("close-document" or "close-all-documents" or
                             "despeckle" or "convolution-matrix" or
                             "color-curve" or "invert-color" or "cel-properties" or "palette-editor"))
                return false;
            if (requestId == _studioDialogRequest) return true;

            if (!int.TryParse(lines[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width) ||
                !int.TryParse(lines[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height))
                return false;

            bool closeRequest = kind is "close-document" or "close-all-documents";
            bool valid = kind switch
            {
                "close-document" => width > 0 && height == 0,
                "close-all-documents" => width == 0 && height == 0,
                "despeckle" => width > 0 && height > 0,
                "cel-properties" => width is >= 0 and <= 255 && height is 0 or 1,
                "palette-editor" => width is 0 or 1 && height is >= 0 and <= 7,
                _ => width > 0 && height > 0
            };
            if (!valid) return false;

            _studioDialogRequest = requestId;
            if (closeRequest)
            {
                _ = CloseStudioDocumentAsync(
                    kind == "close-document" ? width : null,
                    kind == "close-all-documents");
            }
            else if (kind == "cel-properties")
            {
                _ = ShowStudioCelPropertiesAsync();
            }
            else if (kind == "palette-editor")
            {
                _ = ShowStudioPaletteEditorAsync(backgroundTarget: width == 1, requestFlags: height);
            }
            else
            {
                _ = ShowStudioFilterDialogAsync(kind, width, height);
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
