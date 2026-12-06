using System.Runtime.InteropServices;
using War3weMcp.Shared.Interop;

namespace War3weMcp.Shared.Windows;

/// <summary>
/// Messages that drive windows. Windows marshals text-carrying messages (WM_SETTEXT, WM_GETTEXT,
/// CB_GETLBTEXT, EM_REPLACESEL) across processes itself, so they take a local buffer.
/// </summary>
public static class WindowControl
{
    public static long Send(IntPtr windowHandle, uint message, long wordParameter = 0, long longParameter = 0) =>
        (long)NativeMethods.SendMessageW(windowHandle, message, (IntPtr)wordParameter, (IntPtr)longParameter);

    public static void Post(IntPtr windowHandle, uint message, long wordParameter = 0, long longParameter = 0) =>
        NativeMethods.PostMessageW(windowHandle, message, (IntPtr)wordParameter, (IntPtr)longParameter);

    /// <summary>Runs a menu command synchronously (SendMessage WM_COMMAND).</summary>
    public static void SendCommand(IntPtr windowHandle, int commandId) =>
        Send(windowHandle, WindowMessage.Command, commandId);

    /// <summary>Queues a menu command (PostMessage WM_COMMAND), for commands that open a modal dialog.</summary>
    public static void PostCommand(IntPtr windowHandle, int commandId) =>
        Post(windowHandle, WindowMessage.Command, commandId);

    public static void PostClick(IntPtr buttonHandle) => Post(buttonHandle, ButtonMessage.Click);

    public static void PostClose(IntPtr windowHandle) => Post(windowHandle, WindowMessage.Close);

    /// <summary>Sends a message whose longParameter points to a local, null-terminated copy of <paramref name="text"/>.</summary>
    public static long SendWithText(IntPtr windowHandle, uint message, long wordParameter, string text)
    {
        var buffer = Marshal.StringToHGlobalUni(text);
        try
        {
            return (long)NativeMethods.SendMessageW(windowHandle, message, (IntPtr)wordParameter, buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Sends a message that fills a local buffer of <paramref name="capacity"/> characters, and returns the text.</summary>
    public static string SendReadingText(IntPtr windowHandle, uint message, long wordParameter, int capacity)
    {
        var buffer = Marshal.AllocHGlobal((capacity + 1) * sizeof(char));
        try
        {
            Marshal.WriteInt16(buffer, 0, 0);
            NativeMethods.SendMessageW(windowHandle, message, (IntPtr)wordParameter, buffer);
            Marshal.WriteInt16(buffer, capacity * sizeof(char), 0);
            return Marshal.PtrToStringUni(buffer) ?? "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static void SetText(IntPtr windowHandle, string text) =>
        SendWithText(windowHandle, WindowMessage.SetText, 0, text);

    public static string GetText(IntPtr windowHandle)
    {
        var length = (int)Send(windowHandle, WindowMessage.GetTextLength);
        return SendReadingText(windowHandle, WindowMessage.GetText, length + 1, length + 1);
    }

    /// <summary>
    /// Gives keyboard focus to a control of another process by attaching to its input queue, and
    /// returns whether the control really has it (read from the owner thread's GUI state:
    /// GetFocus on our side is unreliable across threads).
    /// SetFocus only works inside the owner thread's active window. While the editor is in front
    /// it activates that window itself; while the editor is in the background (the user works in
    /// another app) and its active window is another module, the module is activated within the
    /// editor's own thread, with foreground changes locked meanwhile so the editor does not come
    /// to the front; should the foreground move anyway, it goes straight back to the window the
    /// user had, so they are not interrupted.
    /// </summary>
    public static bool Focus(IntPtr controlHandle)
    {
        var ownThread = NativeMethods.GetCurrentThreadId();
        var controlThread = NativeMethods.GetWindowThreadProcessId(controlHandle, out _);
        NativeMethods.AttachThreadInput(ownThread, controlThread, true);
        try
        {
            NativeMethods.SetFocus(controlHandle);
            if (HasFocus(controlThread, controlHandle))
            {
                return true;
            }
            var previousForeground = NativeMethods.GetForegroundWindow();
            // the lock keeps the activation inside the editor's thread: without it the editor came to the front
            NativeMethods.LockSetForegroundWindow(ForegroundLock.Lock);
            try
            {
                NativeMethods.SetActiveWindow(NativeMethods.GetAncestor(controlHandle, AncestorFlag.Root));
            }
            finally
            {
                NativeMethods.LockSetForegroundWindow(ForegroundLock.Unlock);
            }
            NativeMethods.SetFocus(controlHandle);
            var focused = HasFocus(controlThread, controlHandle);
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != previousForeground && previousForeground != IntPtr.Zero
                && NativeMethods.GetWindowThreadProcessId(previousForeground, out _) != controlThread)
            {
                NativeMethods.SetForegroundWindow(previousForeground);   // allowed: our input is attached to the foreground thread now
            }
            return focused;
        }
        finally
        {
            NativeMethods.AttachThreadInput(ownThread, controlThread, false);
        }
    }

    /// <summary>Whether <paramref name="controlHandle"/> is the focus window of <paramref name="threadId"/>'s GUI state.</summary>
    private static bool HasFocus(uint threadId, IntPtr controlHandle)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return NativeMethods.GetGUIThreadInfo(threadId, ref info) && info.Focus == controlHandle;
    }

    /// <summary>Restores a minimized window without activating it.</summary>
    public static void RestoreWithoutActivating(IntPtr windowHandle) =>
        NativeMethods.ShowWindow(windowHandle, ShowWindowCommand.ShowWithoutActivating);
}
