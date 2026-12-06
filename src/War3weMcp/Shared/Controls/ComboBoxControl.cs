using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Controls;

/// <summary>A ComboBox of an editor dialog. Item text comes back through a local buffer, which Windows marshals.</summary>
public static class ComboBoxControl
{
    public static int GetCount(IntPtr comboBox) => (int)WindowControl.Send(comboBox, ComboBoxMessage.GetCount);

    /// <summary>
    /// Every item's text: one message per item (about 20 ms each) into a buffer large enough for
    /// the editor's longest labels, without asking each item's length first.
    /// </summary>
    public static List<string> GetItems(IntPtr comboBox)
    {
        var items = new List<string>();
        var count = GetCount(comboBox);
        for (var index = 0; index < count; index++)
        {
            items.Add(GetItemText(comboBox, index));
        }
        return items;
    }

    /// <summary>One item's text.</summary>
    public static string GetItemText(IntPtr comboBox, int index)
    {
        const int itemCapacity = 4096;
        return WindowControl.SendReadingText(comboBox, ComboBoxMessage.GetItemText, index, itemCapacity);
    }

    /// <summary>Selects an item and tells the dialog, as if the user had picked it (CB_SETCURSEL + CBN_SELCHANGE).</summary>
    public static void Pick(IntPtr dialog, IntPtr comboBox, int index)
    {
        WindowControl.Send(comboBox, ComboBoxMessage.SetCurrentSelection, index);
        var notification = ((long)ComboBoxMessage.SelectionChangeNotification << 16) | (uint)WindowInspector.GetControlId(comboBox);
        WindowControl.Send(dialog, WindowMessage.Command, notification, (long)comboBox);
    }
}
