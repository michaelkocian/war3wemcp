using System.Text.RegularExpressions;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.ObjectEditor;

internal sealed partial class ObjectEditorDriver
{
    /// <summary>
    /// The controls of an asset picker (models, icons, ...): three radio buttons (Preset, Import,
    /// Custom) and three combo boxes (imports, preset categories, presets), in dialog order.
    /// </summary>
    private sealed record AssetPicker(IntPtr PresetRadioButton, IntPtr ImportRadioButton,
        IntPtr ImportsComboBox, IntPtr CategoriesComboBox, IntPtr PresetsComboBox);

    [GeneratedRegex(@"\.\w{2,4}$")]
    private static partial Regex FileExtensionPattern();

    private static AssetPicker? FindAssetPicker(IntPtr dialog)
    {
        var children = WindowInspector.GetChildren(dialog);
        var radioButtons = children.Where(child => WindowInspector.GetClassName(child) == "Button"
                                                   && WindowInspector.GetButtonType(child) is ButtonStyle.RadioButton or ButtonStyle.AutoRadioButton).ToList();
        var comboBoxes = children.Where(child => WindowInspector.GetClassName(child) == "ComboBox").ToList();
        if (radioButtons.Count != 3 || comboBoxes.Count != 3)
        {
            return null;
        }
        return new AssetPicker(radioButtons[0], radioButtons[1], comboBoxes[0], comboBoxes[1], comboBoxes[2]);
    }

    private AssetPicker RequireAssetPicker(IntPtr dialog, string field) =>
        FindAssetPicker(dialog) ?? throw new EditorException($"The value dialog of '{field}' is no longer an asset picker.");

    /// <summary>
    /// The preset names of one category as the dialog lists them, with the category picked: read
    /// once per editor version, then cached. The cache is shared by every field of the type, but
    /// pickers differ: an ability icon's starts with a "NONE" entry, an item icon's does not. So
    /// the cached list is aligned to the live one, and read again if that does not work out.
    /// </summary>
    private List<string> GetPresets(IntPtr dialog, AssetPicker picker, ValueOptions options, string category)
    {
        options.Presets ??= [];
        ComboBoxControl.Pick(dialog, picker.CategoriesComboBox, options.Categories!.IndexOf(category));
        if (options.Presets.TryGetValue(category, out var cached) && AlignToLive(cached, picker.PresetsComboBox) is { } aligned)
        {
            return aligned;
        }
        return ReadPresets(picker, options, category);
    }

    /// <summary>
    /// A cached preset list matched to the live combo box: as is when the lengths agree, else
    /// with one leading entry dropped or added (the live first item tells which); null otherwise.
    /// </summary>
    private static List<string>? AlignToLive(List<string> cached, IntPtr presetsComboBox)
    {
        var liveCount = ComboBoxControl.GetCount(presetsComboBox);
        if (cached.Count == liveCount)
        {
            return cached;
        }
        if (liveCount == 0 || Math.Abs(cached.Count - liveCount) != 1)
        {
            return null;
        }
        var liveFirst = ComboBoxControl.GetItemText(presetsComboBox, 0);
        if (cached.Count > liveCount)
        {
            return cached[0] != liveFirst && cached[1] == liveFirst ? cached[1..] : null;
        }
        return cached.Count == 0 || cached[0] != liveFirst ? [liveFirst, .. cached] : null;
    }

    /// <summary>Reads the shown category's presets from the dialog and caches them.</summary>
    private List<string> ReadPresets(AssetPicker picker, ValueOptions options, string category)
    {
        var presets = ComboBoxControl.GetItems(picker.PresetsComboBox);
        options.Presets![category] = presets;
        GetValueOptionsStore().Save();
        return presets;
    }

    /// <summary>
    /// The map's imported files, read live. With no imports the editor shows one placeholder
    /// line in a disabled combo box.
    /// </summary>
    private static List<string> GetImports(AssetPicker picker) =>
        WindowInspector.IsEnabled(picker.ImportsComboBox) ? ComboBoxControl.GetItems(picker.ImportsComboBox) : [];

    /// <summary>
    /// The shown value for a file path set on an asset field, with the path appended (the display
    /// lists every preset sharing the file, which alone is ambiguous). The editor shows a path it
    /// does not know verbatim; unless the map imports that file, it most likely does not exist and
    /// the game would show a missing model or icon, so that comes back as a warning.
    /// </summary>
    private string DescribeAssetPath(long treeItem, string field, string path, string shown)
    {
        var normalized = path.Trim().Replace('/', '\\');
        if (!shown.Trim().Replace('/', '\\').Equals(normalized, StringComparison.OrdinalIgnoreCase))
        {
            return shown.Equals(path, StringComparison.Ordinal) ? shown : $"{shown} [{path}]";
        }
        var dialog = OpenModifyDialog(treeItem, field);
        List<string> imports;
        try
        {
            imports = GetImports(RequireAssetPicker(dialog, field));
        }
        finally
        {
            CloseDialog(dialog, ObjectEditorControl.CancelButton);
        }
        var imported = imports.Any(import => import.Replace('/', '\\').Trim().EndsWith(normalized, StringComparison.OrdinalIgnoreCase)
                                             || normalized.EndsWith(import.Replace('/', '\\').Trim(), StringComparison.OrdinalIgnoreCase));
        return imported
            ? $"{shown} (imported file)"
            : $"{shown} (warning: no game asset or map import has this path; it probably does not exist and would show as missing in game)";
    }

    private static string FindCategory(ValueOptions options, string category)
    {
        var categories = options.Categories ?? [];
        return categories.FirstOrDefault(known => known.EqualsIgnoringCase(category.Trim()))
               ?? throw new EditorException($"No category '{category}'; categories: {string.Join(", ", categories)}.");
    }

    private Dictionary<string, object> ListAssets(long treeItem, string field, ValueOptions options, string? category, string name)
    {
        var dialog = OpenModifyDialog(treeItem, field);
        try
        {
            var picker = RequireAssetPicker(dialog, field);
            var listing = new Dictionary<string, object>
            {
                ["type"] = options.TypeName,
                ["kind"] = ValueOptionKind.Asset,
                ["imports"] = GetImports(picker),
            };
            if (!string.IsNullOrEmpty(category))
            {
                var knownCategory = FindCategory(options, category);
                listing["category"] = knownCategory;
                listing["presets"] = GetPresets(dialog, picker, options, knownCategory)
                    .Where(preset => preset.ContainsIgnoringCase(name)).ToList();
            }
            else
            {
                var presetCounts = new Dictionary<string, int>();
                var categories = options.Categories ?? [];
                for (var index = 0; index < categories.Count; index++)
                {
                    ComboBoxControl.Pick(dialog, picker.CategoriesComboBox, index);
                    presetCounts[categories[index]] = ComboBoxControl.GetCount(picker.PresetsComboBox);
                }
                listing["categories"] = presetCounts;
            }
            return listing;
        }
        finally
        {
            CloseDialog(dialog, ObjectEditorControl.CancelButton);
        }
    }

    /// <summary>
    /// The index of the item a name chooses: the whole text or one of its comma-separated entries
    /// ("Impale &lt;Normal&gt;" in "Impale &lt;Normal&gt;, Impale &lt;Research&gt;, ..."); <paramref name="loose"/>:
    /// a unique substring. Null if nothing matches; an error if a substring is ambiguous.
    /// </summary>
    private static int? MatchItem(List<string> items, string value, bool loose)
    {
        var wanted = value.Trim().ToLowerInvariant();
        if (!loose)
        {
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index].ToLowerInvariant();
                if (item == wanted || item.Split(',').Any(entry => entry.Trim() == wanted))
                {
                    return index;
                }
            }
            return null;
        }
        var hits = Enumerable.Range(0, items.Count).Where(index => items[index].ToLowerInvariant().Contains(wanted)).ToList();
        if (hits.Count > 1)
        {
            throw new EditorException($"'{value}' matches {hits.Count} entries, e.g. "
                                      + string.Join("; ", hits.Take(5).Select(index => items[index].Truncate(60))));
        }
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>
    /// Chooses an asset in the field's picker by name ("Category: name", or just a name: imports
    /// first, then the categories) and presses OK. Exact names anywhere beat substrings.
    /// </summary>
    private void ChooseAsset(long treeItem, string field, ValueOptions options, string value)
    {
        var separator = value.LastIndexOf(':');
        var category = separator >= 0 ? value[..separator] : "";
        var name = separator >= 0 ? value[(separator + 1)..] : value;
        var hasCategory = category.Trim().Length > 0;
        var categories = hasCategory
            ? [FindCategory(options, category)]
            : (options.Categories ?? []).OrderBy(known => options.Presets?.ContainsKey(known) != true).ToList();   // already read first
        var dialog = OpenModifyDialog(treeItem, field);
        try
        {
            var picker = RequireAssetPicker(dialog, field);
            var imports = hasCategory ? [] : GetImports(picker);
            foreach (var loose in new[] { false, true })
            {
                var importIndex = MatchItem(imports, name, loose);
                if (importIndex is not null)
                {
                    WindowControl.Send(picker.ImportRadioButton, ButtonMessage.Click);
                    ComboBoxControl.Pick(dialog, picker.ImportsComboBox, importIndex.Value);
                    CloseDialog(dialog, ObjectEditorControl.OkButton);
                    return;
                }
                foreach (var knownCategory in categories)
                {
                    var presets = GetPresets(dialog, picker, options, knownCategory);
                    var presetIndex = MatchItem(presets, name, loose);
                    if (presetIndex is not null)
                    {
                        WindowControl.Send(picker.PresetRadioButton, ButtonMessage.Click);
                        ComboBoxControl.Pick(dialog, picker.CategoriesComboBox, options.Categories!.IndexOf(knownCategory));
                        ComboBoxControl.Pick(dialog, picker.PresetsComboBox, LivePresetIndex(picker, options, knownCategory, presets[presetIndex.Value], presetIndex.Value));
                        CloseDialog(dialog, ObjectEditorControl.OkButton);
                        return;
                    }
                }
            }
            throw new EditorException($"No model/icon/... named '{name.Trim()}' in "
                                      + (hasCategory ? categories[0] : "the imports or any category") + "; see list_values.");
        }
        finally
        {
            if (WindowInspector.Exists(dialog))
            {
                CloseDialog(dialog, ObjectEditorControl.CancelButton);
            }
        }
    }

    /// <summary>
    /// The index the dialog shows <paramref name="preset"/> at. A cached list of the same length
    /// can still be ordered differently from the live one, and picking by a stale index chooses
    /// a neighbour, so the item is checked and, if it differs, the category is read again.
    /// </summary>
    private int LivePresetIndex(AssetPicker picker, ValueOptions options, string category, string preset, int cachedIndex)
    {
        if (ComboBoxControl.GetItemText(picker.PresetsComboBox, cachedIndex) == preset)
        {
            return cachedIndex;
        }
        var liveIndex = ReadPresets(picker, options, category).IndexOf(preset);
        return liveIndex >= 0
            ? liveIndex
            : throw new EditorException($"'{preset}' is no longer listed in {category} in this field's picker; see list_values.");
    }

    /// <summary>A file path (pasted as is) rather than a preset/import name (chosen in the picker).</summary>
    private static bool IsFilePath(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 0 || trimmed.Contains('\\') || trimmed.Contains('/') || FileExtensionPattern().IsMatch(trimmed);
    }
}
