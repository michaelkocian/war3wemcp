namespace War3weMcp.Shared.Interop;

// Win32 message and flag values, named for what they do; the Win32 name follows each one.

internal static class WindowMessage
{
    public const uint SetText = 0x000C;            // WM_SETTEXT
    public const uint GetText = 0x000D;            // WM_GETTEXT
    public const uint GetTextLength = 0x000E;      // WM_GETTEXTLENGTH
    public const uint Close = 0x0010;              // WM_CLOSE
    public const uint Command = 0x0111;            // WM_COMMAND
    public const uint InitMenuPopup = 0x0117;      // WM_INITMENUPOPUP: the owner updates checks/grays before a menu shows
}

internal static class ForegroundLock
{
    public const uint Lock = 1;                    // LSFW_LOCK: SetForegroundWindow calls are refused
    public const uint Unlock = 2;                  // LSFW_UNLOCK
}

internal static class AncestorFlag
{
    public const uint Root = 2;                    // GA_ROOT: the top-level window
}

/// <summary>GUITHREADINFO: a thread's active and focus windows.</summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal struct GuiThreadInfo
{
    public int Size;
    public int Flags;
    public IntPtr Active;
    public IntPtr Focus;
    public IntPtr Capture;
    public IntPtr MenuOwner;
    public IntPtr MoveSize;
    public IntPtr Caret;
    public int CaretLeft, CaretTop, CaretRight, CaretBottom;
}

internal static class MenuFlag
{
    public const uint ByPosition = 0x0400;         // MF_BYPOSITION
    public const uint Grayed = 0x0001;             // MF_GRAYED
    public const uint Disabled = 0x0002;           // MF_DISABLED
    public const uint Checked = 0x0008;            // MF_CHECKED
}

internal static class ButtonMessage
{
    public const uint SetCheck = 0x00F1;           // BM_SETCHECK
    public const uint Click = 0x00F5;              // BM_CLICK
}

internal static class ButtonStyle
{
    public const int TypeMask = 0xF;               // BS_TYPEMASK
    public const int CheckBox = 2;                 // BS_CHECKBOX
    public const int AutoCheckBox = 3;             // BS_AUTOCHECKBOX
    public const int RadioButton = 4;              // BS_RADIOBUTTON
    public const int ThreeState = 5;               // BS_3STATE
    public const int AutoThreeState = 6;           // BS_AUTO3STATE
    public const int AutoRadioButton = 9;          // BS_AUTORADIOBUTTON
}

internal static class EditMessage
{
    public const uint SetSelection = 0x00B1;       // EM_SETSEL
    public const uint ReplaceSelection = 0x00C2;   // EM_REPLACESEL
}

internal static class ComboBoxMessage
{
    public const uint GetItemText = 0x0148;        // CB_GETLBTEXT
    public const uint GetItemTextLength = 0x0149;  // CB_GETLBTEXTLEN
    public const uint GetCount = 0x0146;           // CB_GETCOUNT
    public const uint SetCurrentSelection = 0x014E;// CB_SETCURSEL
    public const int SelectionChangeNotification = 1;  // CBN_SELCHANGE
}

internal static class TreeViewMessage
{
    public const uint Expand = 0x1102;             // TVM_EXPAND
    public const uint GetNextItem = 0x110A;        // TVM_GETNEXTITEM
    public const uint SelectItem = 0x110B;         // TVM_SELECTITEM
    public const uint GetEditControl = 0x110F;     // TVM_GETEDITCONTROL
    public const uint EndEditLabelNow = 0x1116;    // TVM_ENDEDITLABELNOW
    public const uint GetItem = 0x113E;            // TVM_GETITEMW
    public const uint EditLabel = 0x1141;          // TVM_EDITLABELW
}

internal static class TreeViewNext
{
    public const int Root = 0;                     // TVGN_ROOT
    public const int Caret = 9;                    // TVGN_CARET
}

internal static class TreeViewExpand
{
    public const int Expand = 2;                   // TVE_EXPAND
}

internal static class ListViewMessage
{
    public const uint GetCount = 0x1004;           // LVM_GETITEMCOUNT
    public const uint SetItemState = 0x102B;       // LVM_SETITEMSTATE
    public const uint GetItemText = 0x1073;        // LVM_GETITEMTEXTW
}

internal static class TabControlMessage
{
    public const uint GetCurrentSelection = 0x130B;// TCM_GETCURSEL
    public const uint SetCurrentFocus = 0x1330;    // TCM_SETCURFOCUS
}

internal static class WindowRelationship
{
    public const uint Owner = 4;                   // GW_OWNER
}

internal static class WindowLongIndex
{
    public const int Style = -16;                  // GWL_STYLE
}

internal static class ShowWindowCommand
{
    public const int ShowWithoutActivating = 4;    // SW_SHOWNOACTIVATE
}

internal static class ProcessAccess
{
    public const uint All = 0x1F0FFF;              // PROCESS_ALL_ACCESS
}

internal static class MemoryAllocation
{
    public const uint CommitAndReserve = 0x3000;   // MEM_COMMIT | MEM_RESERVE
    public const uint Release = 0x8000;            // MEM_RELEASE
    public const uint Committed = 0x1000;          // MEM_COMMIT (state)
    public const uint Private = 0x20000;           // MEM_PRIVATE (type)
}

internal static class MemoryProtection
{
    public const uint ReadWrite = 0x04;            // PAGE_READWRITE
    public const uint ExecuteReadWrite = 0x40;     // PAGE_EXECUTE_READWRITE
}

internal static class StandardHandle
{
    public const int Input = -10;                  // STD_INPUT_HANDLE
}

internal static class FileType
{
    public const uint Disk = 1;                    // FILE_TYPE_DISK
    public const uint Pipe = 3;                    // FILE_TYPE_PIPE
}

internal static class DialogClass
{
    public const string Name = "#32770";           // the window class of standard dialogs
}
