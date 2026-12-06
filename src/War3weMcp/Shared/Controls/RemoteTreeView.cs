using War3weMcp.Extensions;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Memory;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Controls;

/// <summary>
/// One item of a tree view, read straight from comctl32's TREEITEM structure in the editor's
/// memory. An HTREEITEM is a pointer to it: +0x08 next sibling, +0x10 first child, +0x20 text
/// pointer, +0x28 lParam.
/// </summary>
public readonly record struct TreeItemNode(long Handle, long NextSibling, long FirstChild, long TextPointer, long Parameter)
{
    /// <summary>False for LPSTR_TEXTCALLBACK items, whose text must be asked for with a message.</summary>
    public bool HasTextInMemory => TextPointer > 0x10000 && TextPointer < 1L << 47;
}

/// <summary>
/// A SysTreeView32 control of the editor. Every cross-process TVM_* message takes about 10 ms,
/// because the editor's UI thread is slow to answer, so the tree is walked through memory instead.
/// </summary>
public sealed class RemoteTreeView(RemoteProcess process, IntPtr controlHandle)
{
    private const int TreeItemReadSize = 0x30;
    private const int TreeItemExtendedSize = 0x50;
    private const int TextCapacity = 255;

    public IntPtr Handle { get; } = controlHandle;

    public long GetRoot() => WindowControl.Send(Handle, TreeViewMessage.GetNextItem, TreeViewNext.Root);

    /// <summary>The selected item, or 0.</summary>
    public long GetCaret() => WindowControl.Send(Handle, TreeViewMessage.GetNextItem, TreeViewNext.Caret);

    /// <summary>Selects an item. Synchronous: the editor shows the item's panel by the time this returns.</summary>
    public void Select(long itemHandle)
    {
        if (GetCaret() != itemHandle)
        {
            WindowControl.Send(Handle, TreeViewMessage.SelectItem, TreeViewNext.Caret, itemHandle);
        }
    }

    /// <summary>Expands an item, which makes the owner insert children it adds lazily.</summary>
    public void Expand(long itemHandle) => WindowControl.Send(Handle, TreeViewMessage.Expand, TreeViewExpand.Expand, itemHandle);

    public TreeItemNode ReadNode(long itemHandle)
    {
        var bytes = process.Read(itemHandle, TreeItemReadSize);
        return new TreeItemNode(itemHandle, bytes.ReadInt64(0x08), bytes.ReadInt64(0x10), bytes.ReadInt64(0x20), bytes.ReadInt64(0x28));
    }

    /// <summary>An item's label: from memory, or by TVM_GETITEMW for callback items.</summary>
    public string GetText(TreeItemNode node) =>
        node.HasTextInMemory ? process.ReadUtf16String(node.TextPointer) : GetTextByMessage(node.Handle);

    /// <summary>An item's label by TVM_GETITEMW (a TVITEMEXW staged in the editor's memory).</summary>
    public string GetTextByMessage(long itemHandle)
    {
        var item = new byte[TreeItemExtendedSize];
        item.WriteUInt32(0x00, 1);                              // mask = TVIF_TEXT
        item.WriteInt64(0x08, itemHandle);                      // hItem
        item.WriteInt64(0x18, process.TextBufferAddress);       // pszText
        item.WriteInt32(0x20, TextCapacity);                    // cchTextMax
        var itemAddress = process.StageStructure(item);
        WindowControl.Send(Handle, TreeViewMessage.GetItem, 0, itemAddress);
        return process.ReadUtf16String(process.TextBufferAddress);
    }

    /// <summary>The in-place label edit box, or 0 while no label is being edited.</summary>
    public IntPtr GetEditControl() => (IntPtr)WindowControl.Send(Handle, TreeViewMessage.GetEditControl);

    /// <summary>Commits any label being edited.</summary>
    public void EndLabelEdit() => WindowControl.Send(Handle, TreeViewMessage.EndEditLabelNow);

    /// <summary>Starts editing an item's label; returns the edit box, or 0 if the item cannot be renamed.</summary>
    public IntPtr BeginLabelEdit(long itemHandle) =>
        (IntPtr)WindowControl.Send(Handle, TreeViewMessage.EditLabel, 0, itemHandle);
}
