using War3weMcp.Shared.Interop;

namespace War3weMcp.Shared.Windows;

/// <summary>Read-only questions about windows: class, title, children, owner, style.</summary>
public static class WindowInspector
{
    public static string GetClassName(IntPtr windowHandle)
    {
        var buffer = new char[128];
        var length = NativeMethods.GetClassNameW(windowHandle, buffer, buffer.Length);
        return new string(buffer, 0, Math.Max(length, 0));
    }

    public static string GetTitle(IntPtr windowHandle)
    {
        var buffer = new char[256];
        var length = NativeMethods.GetWindowTextW(windowHandle, buffer, buffer.Length);
        return new string(buffer, 0, Math.Max(length, 0));
    }

    /// <summary>Every descendant window, in the order Windows enumerates them (dialog order).</summary>
    public static List<IntPtr> GetChildren(IntPtr parentHandle)
    {
        var children = new List<IntPtr>();
        NativeMethods.EnumChildWindows(parentHandle, (childHandle, _) =>
        {
            children.Add(childHandle);
            return true;
        }, IntPtr.Zero);
        return children;
    }

    /// <summary>The visible top-level windows of a process.</summary>
    public static List<TopLevelWindow> GetTopLevelWindows(uint processId)
    {
        var windows = new List<TopLevelWindow>();
        NativeMethods.EnumWindows((windowHandle, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(windowHandle, out var windowProcessId);
            if (windowProcessId == processId && NativeMethods.IsWindowVisible(windowHandle))
            {
                windows.Add(new TopLevelWindow(windowHandle, GetTitle(windowHandle), GetClassName(windowHandle)));
            }
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>Every top-level window (visible or not) of the given class.</summary>
    public static List<IntPtr> FindTopLevelWindowsOfClass(string className)
    {
        var windows = new List<IntPtr>();
        NativeMethods.EnumWindows((windowHandle, _) =>
        {
            if (GetClassName(windowHandle) == className)
            {
                windows.Add(windowHandle);
            }
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    public static uint GetProcessId(IntPtr windowHandle)
    {
        NativeMethods.GetWindowThreadProcessId(windowHandle, out var processId);
        return processId;
    }

    public static IntPtr GetOwner(IntPtr windowHandle) =>
        NativeMethods.GetWindow(windowHandle, WindowRelationship.Owner);

    public static int GetControlId(IntPtr controlHandle) => NativeMethods.GetDlgCtrlID(controlHandle);

    /// <summary>The button type of a Button control (check box, radio button, ...).</summary>
    public static int GetButtonType(IntPtr buttonHandle) =>
        NativeMethods.GetWindowLong(buttonHandle, WindowLongIndex.Style) & ButtonStyle.TypeMask;

    public static IntPtr FindChildByControlId(IntPtr parentHandle, int controlId) =>
        GetChildren(parentHandle).FirstOrDefault(child => GetControlId(child) == controlId);

    public static bool Exists(IntPtr windowHandle) =>
        windowHandle != IntPtr.Zero && NativeMethods.IsWindow(windowHandle);

    public static bool IsVisible(IntPtr windowHandle) => NativeMethods.IsWindowVisible(windowHandle);

    public static bool IsEnabled(IntPtr windowHandle) => NativeMethods.IsWindowEnabled(windowHandle);

    public static bool IsMinimized(IntPtr windowHandle) => NativeMethods.IsIconic(windowHandle);
}
