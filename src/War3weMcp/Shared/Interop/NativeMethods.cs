using System.Runtime.InteropServices;

namespace War3weMcp.Shared.Interop;

/// <summary>The Win32 functions used to drive the editor: windows, messages and remote process memory.</summary>
internal static class NativeMethods
{
    public delegate bool EnumerateWindowsCallback(IntPtr windowHandle, IntPtr parameter);

    // ---- menus (menu handles are system-wide: readable from another process) ----
    [DllImport("user32.dll")]
    public static extern IntPtr GetMenu(IntPtr windowHandle);

    [DllImport("user32.dll")]
    public static extern int GetMenuItemCount(IntPtr menuHandle);

    [DllImport("user32.dll")]
    public static extern uint GetMenuItemID(IntPtr menuHandle, int position);

    [DllImport("user32.dll")]
    public static extern IntPtr GetSubMenu(IntPtr menuHandle, int position);

    [DllImport("user32.dll")]
    public static extern uint GetMenuState(IntPtr menuHandle, uint item, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetMenuStringW(IntPtr menuHandle, uint item, char[] buffer, int bufferLength, uint flags);

    // ---- activation and focus ----
    [DllImport("user32.dll")]
    public static extern IntPtr SetActiveWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool LockSetForegroundWindow(uint lockCode);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr windowHandle, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    // ---- windows ----
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumerateWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumChildWindows(IntPtr parentHandle, EnumerateWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassNameW(IntPtr windowHandle, char[] buffer, int bufferLength);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr windowHandle, char[] buffer, int bufferLength);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowEnabled(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr windowHandle, int showCommand);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr windowHandle, uint relationship);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDlgItem(IntPtr dialogHandle, int controlId);

    [DllImport("user32.dll")]
    public static extern int GetDlgCtrlID(IntPtr controlHandle);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    public static extern int GetWindowLong(IntPtr windowHandle, int index);

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessageW(IntPtr windowHandle, uint message, IntPtr wordParameter, IntPtr longParameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessageW(IntPtr windowHandle, uint message, IntPtr wordParameter, IntPtr longParameter);

    // ---- keyboard focus ----
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AttachThreadInput(uint attachingThreadId, uint attachedToThreadId, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr windowHandle);

    [DllImport("user32.dll")]
    public static extern IntPtr GetFocus();

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    // ---- processes and remote memory ----
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr VirtualAllocEx(IntPtr processHandle, IntPtr address, nuint size, uint allocationType, uint protection);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool VirtualFreeEx(IntPtr processHandle, IntPtr address, nuint size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReadProcessMemory(IntPtr processHandle, IntPtr address, byte[] buffer, nuint size, out nuint bytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WriteProcessMemory(IntPtr processHandle, IntPtr address, byte[] buffer, nuint size, out nuint bytesWritten);

    [DllImport("kernel32.dll")]
    public static extern nuint VirtualQueryEx(IntPtr processHandle, IntPtr address, out MemoryBasicInformation information, nuint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryFullProcessImageNameW(IntPtr processHandle, uint flags, char[] buffer, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetExitCodeProcess(IntPtr processHandle, out uint exitCode);

    // ---- standard handles (is stdin connected to an MCP client?) ----
    [DllImport("kernel32.dll")]
    public static extern IntPtr GetStdHandle(int standardHandle);

    [DllImport("kernel32.dll")]
    public static extern uint GetFileType(IntPtr fileHandle);
}

/// <summary>MEMORY_BASIC_INFORMATION (64-bit layout).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MemoryBasicInformation
{
    public ulong BaseAddress;
    public ulong AllocationBase;
    public uint AllocationProtect;
    public ushort PartitionId;
    public ulong RegionSize;
    public uint State;
    public uint Protect;
    public uint Type;
}
