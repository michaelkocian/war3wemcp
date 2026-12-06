using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.ObjectEditor;

internal sealed partial class ObjectEditorDriver
{
    private static readonly HashSet<string> PlainDialogControlClasses = ["Static", "ComboBox", "Button", "Edit", "ComboLBox"];
    private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DialogPollInterval = TimeSpan.FromMilliseconds(20);

    private ValueOptionsStore? valueOptionsStore;

    /// <summary>The controls of a plain option dialog, as <see cref="ReadDialogOptions"/> finds them.</summary>
    private sealed record DialogOptions(string Kind, IntPtr ComboBox, List<IntPtr> CheckBoxes, List<string> Labels);

    private ValueOptionsStore GetValueOptionsStore() => valueOptionsStore ??= new ValueOptionsStore(connection.FileVersion);

    /// <summary>
    /// What the editor offers for a field, read from the field's own Modify dialog:
    /// choice/flag fields return their options, learned the first time the field type is met on
    /// this editor version (each option picked once, its raw value read back, the field restored);
    /// asset fields (models, icons, ...) return their picker's categories and live imports, and
    /// with <paramref name="category"/> that category's preset names filtered by <paramref name="name"/>;
    /// anything else has kind "none".
    /// </summary>
    public object GetValues(long treeItem, string field, string? category, string name)
    {
        var (currentItem, displayName, copied) = CopyFieldOf(treeItem, field);
        var type = copied.ReadUInt32(FieldClipboardLayout.TypeOffset);
        if (FieldTypeCode.IsPlain(type))
        {
            throw new EditorException($"'{displayName}' is a plain {FieldTypeCode.GetPlainName(type)} field; it has no option list.");
        }
        if (FieldTypeCode.IsUnsupported(type))
        {
            throw new UnsupportedFieldException(displayName, type);
        }
        var store = GetValueOptionsStore();
        var options = store.Get(type);
        if (options is null)
        {
            options = LearnValues(currentItem, field);
            store.Add(type, options);
        }
        return options.Kind == ValueOptionKind.Asset ? ListAssets(currentItem, field, options, category, name) : options;
    }

    private ValueOptions LearnValues(long treeItem, string field)
    {
        var original = GetRaw(treeItem, field);
        var dialog = OpenModifyDialog(treeItem, field);
        var title = WindowInspector.GetTitle(dialog);
        var separator = title.IndexOf(" - ", StringComparison.Ordinal);
        var typeName = separator >= 0 ? title[(separator + 3)..] : title;
        var dialogOptions = ReadDialogOptions(dialog);
        if (dialogOptions.Kind == ValueOptionKind.Asset)
        {
            var categories = ComboBoxControl.GetItems(FindAssetPicker(dialog)!.CategoriesComboBox);
            CloseDialog(dialog, ObjectEditorControl.CancelButton);
            return new ValueOptions { TypeName = typeName, Kind = ValueOptionKind.Asset, Categories = categories, Presets = [] };
        }
        CloseDialog(dialog, ObjectEditorControl.CancelButton);
        var labels = dialogOptions.Labels;
        var values = new List<string[]>();
        try
        {
            if (dialogOptions.Kind == ValueOptionKind.Choice && IsIdentityChoice(treeItem, field, labels))
            {
                // Long lists whose labels are their raw values (order strings: hundreds of
                // options, hotkeys): a dialog per option would take minutes. Only the first
                // option is learned, since it is often a "None" standing for "".
                values.Add([labels[0], PickOption(treeItem, field, dialogOptions.Kind, 0)]);
                values.AddRange(labels.Skip(1).Select(label => new[] { label, label }));
            }
            else
            {
                for (var optionIndex = 0; optionIndex < labels.Count; optionIndex++)
                {
                    values.Add([labels[optionIndex], PickOption(treeItem, field, dialogOptions.Kind, optionIndex)]);
                }
            }
        }
        finally                                                  // put the field back exactly (a default stays default)
        {
            ResetField(treeItem, field);
            if (GetRaw(treeItem, field) != original)
            {
                SetField(treeItem, field, original, translate: false);
            }
        }
        return new ValueOptions { TypeName = typeName, Kind = dialogOptions.Kind, Values = values };
    }

    /// <summary>
    /// True when a choice list stores each option as its own label: three options spread over
    /// the list are picked and read back. Lists too short to be worth it are learned in full.
    /// </summary>
    private bool IsIdentityChoice(long treeItem, string field, List<string> labels)
    {
        const int worthSamplingFrom = 8;
        if (labels.Count < worthSamplingFrom)
        {
            return false;
        }
        int[] samples = [1, labels.Count / 2, labels.Count - 1];
        return samples.All(index => PickOption(treeItem, field, ValueOptionKind.Choice, index) == labels[index]);
    }

    /// <summary>Picks one option in the field's value dialog, confirms it, and returns the raw value stored.</summary>
    private string PickOption(long treeItem, string field, string kind, int optionIndex)
    {
        var dialog = OpenModifyDialog(treeItem, field);
        var current = ReadDialogOptions(dialog);
        if (current.Kind != kind)
        {
            CloseDialog(dialog, ObjectEditorControl.CancelButton);
            throw new EditorException($"The value dialog of '{field}' changed while its options were being learned.");
        }
        if (current.Kind == ValueOptionKind.Choice)
        {
            ComboBoxControl.Pick(dialog, current.ComboBox, optionIndex);
        }
        else
        {
            for (var boxIndex = 0; boxIndex < current.CheckBoxes.Count; boxIndex++)
            {
                WindowControl.Send(current.CheckBoxes[boxIndex], ButtonMessage.SetCheck, boxIndex == optionIndex ? 1 : 0);
            }
        }
        CloseDialog(dialog, ObjectEditorControl.OkButton);
        return GetRaw(treeItem, field);
    }

    /// <summary>Opens the field's Modify dialog (the editor brings it up by itself) and returns it.</summary>
    private IntPtr OpenModifyDialog(long treeItem, string field)
    {
        CloseStrayDialogs();
        SelectObject(treeItem);
        var fieldList = GetFieldList();
        fieldList.SelectRow(FindFieldRow(fieldList, field).Row);
        var windowsBefore = SnapshotTopLevelWindows();
        RunPaneCommand(fieldList.Handle, ObjectEditorCommand.ModifyField, post: true);
        var dialog = Poll.Until(() => connection.GetTopLevelWindows()
                .FirstOrDefault(window => !windowsBefore.Contains(window.Handle) && window.ClassName == DialogClass.Name).Handle,
            DialogTimeout, DialogPollInterval);
        return dialog != IntPtr.Zero ? dialog : throw new EditorException($"The editor did not open the value dialog for '{field}'.");
    }

    /// <summary>Presses a dialog button (or closes it) and waits until it is gone.</summary>
    private void CloseDialog(IntPtr dialog, int buttonId)
    {
        var button = WindowInspector.FindChildByControlId(dialog, buttonId);
        if (button != IntPtr.Zero)
        {
            WindowControl.PostClick(button);
        }
        else
        {
            WindowControl.PostClose(dialog);
        }
        if (!Poll.Until(() => !WindowInspector.Exists(dialog), DialogTimeout, DialogPollInterval))
        {
            CloseStrayDialogs();                                 // OK refused, e.g. a warning popped up
            WindowControl.PostClose(dialog);
        }
    }

    /// <summary>
    /// The kind of a value dialog. Only plain option dialogs count (a label, the options,
    /// OK/Cancel); anything else (list editors) is "none" and never learned.
    /// </summary>
    private DialogOptions ReadDialogOptions(IntPtr dialog)
    {
        if (FindAssetPicker(dialog) is not null)
        {
            return new DialogOptions(ValueOptionKind.Asset, IntPtr.Zero, [], []);
        }
        var children = WindowInspector.GetChildren(dialog);
        if (children.Any(child => !PlainDialogControlClasses.Contains(WindowInspector.GetClassName(child))))
        {
            return new DialogOptions(ValueOptionKind.None, IntPtr.Zero, [], []);
        }
        var comboBox = children.FirstOrDefault(child => WindowInspector.GetClassName(child) == "ComboBox");
        if (comboBox != IntPtr.Zero)
        {
            return new DialogOptions(ValueOptionKind.Choice, comboBox, [], ComboBoxControl.GetItems(comboBox));
        }
        var checkBoxes = children.Where(child => WindowInspector.GetClassName(child) == "Button"
                                                 && WindowInspector.GetButtonType(child) is ButtonStyle.CheckBox or ButtonStyle.AutoCheckBox
                                                     or ButtonStyle.ThreeState or ButtonStyle.AutoThreeState).ToList();
        if (checkBoxes.Count > 0)
        {
            return new DialogOptions(ValueOptionKind.Flags, IntPtr.Zero, checkBoxes,
                checkBoxes.Select(box => WindowInspector.GetTitle(box).Replace("&", "")).ToList());
        }
        return new DialogOptions(ValueOptionKind.None, IntPtr.Zero, [], []);
    }

    /// <summary>
    /// Translates display names to raw values for a choice/flag field; raw values pass through.
    /// An unknown name is rejected with the valid options.
    /// </summary>
    private static string Translate(string displayName, ValueOptions options, string value)
    {
        var known = new Dictionary<string, string>();
        foreach (var option in options.Values ?? [])
        {
            known[option[0].Trim().ToLowerInvariant()] = option[1];
        }
        foreach (var option in options.Values ?? [])
        {
            known[option[1].Trim().ToLowerInvariant()] = option[1];
        }
        string TranslateOne(string token) =>
            known.TryGetValue(token.Trim().ToLowerInvariant(), out var raw)
                ? raw
                : throw new EditorException($"'{token.Trim()}' is not an option of '{displayName}'; options: "
                                            + string.Join(", ", (options.Values ?? []).Select(option => $"{option[0]} ({option[1]})")));
        var text = value.Trim();
        if (text is "" or "_")
        {
            return value;
        }
        return options.Kind == ValueOptionKind.Choice
            ? TranslateOne(text)
            : string.Join(',', text.Split(',').Where(token => token.Trim().Length > 0).Select(TranslateOne));
    }

    /// <summary>
    /// True if the editor echoed a token verbatim: values it knows are shown by their label
    /// ("AGI" -> "Agility"), unknown ones as typed ("Strength" -> "Strength").
    /// </summary>
    private static bool IsUnrecognized(string value, string shown)
    {
        var shownTokens = shown.Split(',').Select(token => token.Trim()).ToHashSet();
        return value.SplitCommaSeparated().Any(shownTokens.Contains);
    }
}
