using War3weMcp.Extensions;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Memory;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Controls;

/// <summary>A SysListView32 control of the editor, read and driven through LVITEMW structures staged in its memory.</summary>
public sealed class RemoteListView(RemoteProcess process, IntPtr controlHandle)
{
    private const int ListItemSize = 0x60;
    /// <summary>Characters read per cell; the text buffer ends where the long string area begins.</summary>
    public const int TextCapacity = 1500;
    private const int SelectedAndFocused = 3;                    // LVIS_SELECTED | LVIS_FOCUSED

    public IntPtr Handle { get; } = controlHandle;

    public int GetRowCount() => (int)WindowControl.Send(Handle, ListViewMessage.GetCount);

    /// <summary>The text of a cell; column 0 is the row label.</summary>
    public string GetText(int row, int column = 0)
    {
        var item = new byte[ListItemSize];
        item.WriteInt32(0x08, column);                           // iSubItem
        item.WriteInt64(0x18, process.TextBufferAddress);        // pszText
        item.WriteInt32(0x20, TextCapacity);                     // cchTextMax
        var itemAddress = process.StageStructure(item);
        WindowControl.Send(Handle, ListViewMessage.GetItemText, row, itemAddress);
        return process.ReadUtf16String(process.TextBufferAddress, TextCapacity * 2);
    }

    /// <summary>Selects and focuses a row directly, with no arrow-key walking.</summary>
    public void SelectRow(int row)
    {
        var item = new byte[ListItemSize];
        item.WriteInt32(0x0C, SelectedAndFocused);               // state
        item.WriteInt32(0x10, SelectedAndFocused);               // stateMask
        var itemAddress = process.StageStructure(item);
        WindowControl.Send(Handle, ListViewMessage.SetItemState, row, itemAddress);
    }
}
