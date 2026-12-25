using Pinpoint.Core.Models;

namespace Pinpoint.App.Editor;

public enum EditorTool
{
    Pin = 0,
    Box = 1,
    Arrow = 2,
    Mosaic = 3
}

public static class EditorToolExtensions
{
    public static string DisplayName(this EditorTool tool) => tool switch
    {
        EditorTool.Pin => L.Tr("单点", "Pin"),
        EditorTool.Box => L.Tr("框选", "Box"),
        EditorTool.Arrow => L.Tr("箭头", "Arrow"),
        EditorTool.Mosaic => L.Tr("打码", "Redact"),
        _ => tool.ToString()
    };

    /// <summary>Compact 16×16 stroke path data.</summary>
    public static string PathData(this EditorTool tool) => tool switch
    {
        EditorTool.Pin => "M8,2 A4,4 0 1,1 7.99,2 M8,6 L8,14 M5.5,14 L10.5,14",
        EditorTool.Box => "M3,5 L3,3 L5,3 M11,3 L13,3 L13,5 M13,11 L13,13 L11,13 M5,13 L3,13 L3,11 M7,3 L9,3 M13,7 L13,9 M7,13 L9,13 M3,7 L3,9",
        EditorTool.Arrow => "M3,13 L13,3 M8,3 L13,3 L13,8",
        EditorTool.Mosaic => "M2,3 L14,3 L14,13 L2,13 Z M6,3 L6,13 M10,3 L10,13 M2,8 L14,8",
        _ => ""
    };
}
