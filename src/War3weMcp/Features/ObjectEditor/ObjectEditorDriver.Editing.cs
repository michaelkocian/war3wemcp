using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Memory;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.ObjectEditor;

internal sealed partial class ObjectEditorDriver
{
    [GeneratedRegex(@"\{(\w+):([^{}]+)\}")]
    private static partial Regex ObjectReferencePattern();

    [GeneratedRegex(@"^\s*Level \d+( -\s*)?", RegexOptions.IgnoreCase)]
    private static partial Regex LevelPrefixPattern();

    [GeneratedRegex(@"^[A-Za-z0-9]{4}$")]
    private static partial Regex ObjectIdPattern();

    [GeneratedRegex(@"Level \* -?", RegexOptions.IgnoreCase)]
    private static partial Regex LevelWildcardPattern();

    /// <summary>
    /// Sets any field by writing the value into the internal field clipboard and pasting it: no
    /// dialog, no foreground. Copying the target field first loads its field code and type; the
    /// clipboard is restored afterwards so the editor's own string bookkeeping is never disturbed.
    /// Text, enums and lists take the raw string; choice/flag fields also take display names
    /// ("Strength", "Ground, Enemy"). A value is tried as given first; only if the editor does not
    /// recognize it is the field type's option list learned (once per editor version) and the
    /// value translated, or rejected with the valid options. Returns the field's shown value.
    /// </summary>
    public string SetField(long treeItem, string field, string value, bool translate = true)
    {
        if (LevelWildcardPattern().IsMatch(field))
        {
            return SetLeveledField(treeItem, field, value);
        }
        CloseStrayDialogs();                                     // a leftover dialog would swallow the command
        treeItem = SelectObject(treeItem);
        var fieldList = GetFieldList();
        var clipboard = LocateClipboard();
        treeItem = SelectObject(treeItem);                       // locating the clipboard may move the selection
        var (row, displayName) = FindFieldRow(fieldList, field);
        var saved = CopyField(fieldList, row);
        var type = saved.ReadUInt32(FieldClipboardLayout.TypeOffset);
        if (FieldTypeCode.IsUnsupported(type))
        {
            throw new UnsupportedFieldException(displayName, type);
        }
        if (translate && !FieldTypeCode.IsPlain(type))
        {
            var options = GetValueOptionsStore().Get(type);
            if (options is null)                                 // options not learned: try the value as given
            {
                if (ReadClipboardString(saved) == value)          // already stored: nothing to set or learn
                {
                    return fieldList.GetText(row, 1);
                }
                var shown = SetField(treeItem, field, value, translate: false);
                if (!IsUnrecognized(value, shown))
                {
                    return shown;
                }
                GetValues(treeItem, field, null, "");            // needed now: the editor did not know the value
                options = GetValueOptionsStore().Get(type)!;
                if (options.Kind == ValueOptionKind.None)
                {
                    return shown;
                }
                if (options.Kind == ValueOptionKind.Asset && IsFilePath(value))
                {
                    return DescribeAssetPath(treeItem, field, value, shown);
                }
                if (options.Kind != ValueOptionKind.Asset)
                {
                    return SetField(treeItem, field, Translate(displayName, options, value), translate: false);
                }
            }
            if (options.Kind == ValueOptionKind.Asset && IsFilePath(value))
            {
                return DescribeAssetPath(treeItem, field, value, SetField(treeItem, field, value, translate: false));
            }
            if (options.Kind == ValueOptionKind.Asset && !IsFilePath(value))
            {
                ChooseAsset(treeItem, field, options, value);
                TrackMove(treeItem);
                return GetField(treeItem, field);
            }
            if (options.Kind is ValueOptionKind.Choice or ValueOptionKind.Flags)
            {
                value = Translate(displayName, options, value);
            }
        }
        var staged = EncodeValue(saved, clipboard, type, displayName, value);
        process.Write(clipboard, staged);
        try
        {
            RunPaneCommand(fieldList.Handle, ObjectEditorCommand.Paste);
        }
        finally
        {
            process.Write(clipboard, saved);
        }
        TrackMove(treeItem);
        // Some fields re-lay out the list when changed (Stats - Levels adds or removes the
        // "Level N" rows), so the field is found again by name before reading it back.
        (row, _) = FindFieldRow(fieldList, displayName);
        if (!FieldTypeCode.IsPlain(type) && value.Trim() is not ("" or "_" or "0"))
        {
            VerifyPasted(treeItem, fieldList, row, displayName, type);
        }
        var stored = fieldList.GetText(row, 1);
        return IsClamped(type, value, stored) ? $"{stored} (warning: {value.Trim()} was requested; the editor clamped it to its limit)" : stored;
    }

    /// <summary>True when a number field shows a different value than was pasted: the editor enforces per-field limits silently.</summary>
    private static bool IsClamped(uint type, string requested, string stored)
    {
        if (!(FieldTypeCode.IsInteger(type) || type is FieldTypeCode.Real or FieldTypeCode.Unreal)
            || !ObjectFilters.TryParseNumber(requested, out var wanted) || !ObjectFilters.TryParseNumber(stored, out var got))
        {
            return false;
        }
        if (FieldTypeCode.IsInteger(type))
        {
            wanted = Math.Truncate(wanted);
        }
        return Math.Abs(wanted - got) > 0.0005 * Math.Max(1, Math.Abs(wanted));
    }

    /// <summary>
    /// Sets "Level * - X" on every level the object has: one value for all levels, or values
    /// joined by <see cref="FieldValue.LevelSeparator"/> (a JSON list), one per level, the last
    /// repeated for any further levels. An object with a single level shows its fields without
    /// the "Level 1 - " prefix; then the plain field is set. Returns "Level 1: shown | Level 2: ...".
    /// </summary>
    private string SetLeveledField(long treeItem, string pattern, string value)
    {
        var values = value.Split(FieldValue.LevelSeparator);
        var plainField = LevelWildcardPattern().Replace(pattern, "").Trim();
        var namePattern = new Regex(Regex.Escape(pattern).Replace(@"Level\ \*", @"Level\ (\d+)", StringComparison.OrdinalIgnoreCase),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        treeItem = SelectObject(treeItem);
        var levels = GetFieldRows(GetFieldList()).Keys
            .Select(name => (Name: name, Match: namePattern.Match(name)))
            .Where(entry => entry.Match.Success)
            .GroupBy(entry => int.Parse(entry.Match.Groups[1].Value, CultureInfo.InvariantCulture))
            .OrderBy(group => group.Key)
            .Select(group => (Level: group.Key, Field: group.MinBy(entry => entry.Name.Length).Name))
            .ToList();
        if (levels.Count == 0)
        {
            return SetField(treeItem, plainField, values[0]);
        }
        var results = new List<string>();
        foreach (var (level, field) in levels)
        {
            var shown = SetField(treeItem, field, values[Math.Min(level - 1, values.Length - 1)]);
            results.Add($"Level {level}: {shown}");
        }
        if (values.Length > levels.Count)
        {
            results.Add($"warning: {values.Length} values for {levels.Count} levels; the extra values were ignored");
        }
        return string.Join(" | ", results);
    }

    /// <summary>The clipboard bytes with <paramref name="value"/> written in the encoding its field type needs.</summary>
    private byte[] EncodeValue(byte[] saved, long clipboard, uint type, string displayName, string value)
    {
        var staged = (byte[])saved.Clone();
        if (FieldTypeCode.IsInteger(type))
        {
            var integer = value.Trim().ToLowerInvariant() switch
            {
                "true" => 1,
                "false" => 0,
                _ => ToInteger(displayName, ParseNumber(displayName, type, value)),
            };
            staged.WriteInt32(FieldClipboardLayout.NumberOffset, integer);
            staged.WriteInt32(FieldClipboardLayout.SecondNumberOffset, 0);
        }
        else if (type is FieldTypeCode.Real or FieldTypeCode.Unreal)
        {
            var real = (float)ParseNumber(displayName, type, value);
            if (!float.IsFinite(real))
            {
                throw new EditorException($"'{value}' is out of range for '{displayName}'.");
            }
            staged.WriteSingle(FieldClipboardLayout.NumberOffset, real);
            staged.WriteSingle(FieldClipboardLayout.SecondNumberOffset, real);
        }
        else
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            long pointer;
            long capacity;
            if (bytes.Length < FieldClipboardLayout.InlineBufferSize)
            {
                pointer = clipboard + FieldClipboardLayout.InlineBufferOffset;
                capacity = FieldClipboardLayout.InlineCapacityMarker;
                Array.Clear(staged, FieldClipboardLayout.InlineBufferOffset, FieldClipboardLayout.InlineBufferSize);
                bytes.CopyTo(staged, FieldClipboardLayout.InlineBufferOffset);
            }
            else                                                 // staged in the scratch block; detached on restore
            {
                if (bytes.Length >= RemoteProcess.ScratchSize - RemoteProcess.LongStringOffset)
                {
                    throw new EditorException($"Value too long ({bytes.Length} bytes).");
                }
                pointer = process.LongStringAddress;
                capacity = bytes.Length;
                process.Write(pointer, [.. bytes, 0]);
            }
            staged.WriteInt64(FieldClipboardLayout.StringPointerOffset, pointer);
            staged.WriteInt64(FieldClipboardLayout.StringLengthOffset, bytes.Length);
            staged.WriteInt64(FieldClipboardLayout.StringCapacityOffset, capacity);
        }
        return staged;
    }

    private static double ParseNumber(string displayName, uint type, string value) =>
        ObjectFilters.TryParseNumber(value, out var number)
            ? number
            : throw new EditorException($"'{value}' is not a number, but '{displayName}' is a {FieldTypeCode.GetPlainName(type)} field.");

    private static int ToInteger(string displayName, double number)
    {
        var truncated = Math.Truncate(number);
        return truncated is >= int.MinValue and <= int.MaxValue
            ? (int)truncated
            : throw new EditorException($"{number} is out of range for '{displayName}' (a 32-bit integer).");
    }

    /// <summary>
    /// Safety net for a value the editor dropped (an invalid code, or an unsupported type not yet
    /// known): read the field back; if it came out empty, reset it (better than a stray 0) and fail loudly.
    /// </summary>
    private void VerifyPasted(long treeItem, RemoteListView fieldList, int row, string displayName, uint type)
    {
        SelectObject(treeItem);
        var copied = CopyField(fieldList, row);
        var stored = ReadClipboardString(copied).Trim('\0', ' ', '_');
        if (stored.Length == 0 && copied.ReadInt32(FieldClipboardLayout.NumberOffset) == 0)
        {
            RunPaneCommand(fieldList.Handle, ObjectEditorCommand.ResetField);
            throw new EditorException($"'{displayName}' did not take the value: either it is invalid, or the field type ({type}) "
                                      + "is one the editor's Paste always stores as 0. The field was reset to its default.");
        }
    }

    /// <summary>The string a clipboard entry holds (UTF-8), or "".</summary>
    private string ReadClipboardString(byte[] clipboardBytes)
    {
        const long maximumStringLength = 1 << 20;
        var pointer = clipboardBytes.ReadInt64(FieldClipboardLayout.StringPointerOffset);
        var length = clipboardBytes.ReadInt64(FieldClipboardLayout.StringLengthOffset);
        if (length <= 0 || length > maximumStringLength)
        {
            return "";
        }
        return Encoding.UTF8.GetString(process.Read(pointer, (int)length));
    }

    /// <summary>Resets a field to its default (Edit > Reset Selected Field, Ctrl+R) and returns the shown value.</summary>
    public string ResetField(long treeItem, string field)
    {
        CloseStrayDialogs();
        treeItem = SelectObject(treeItem);
        var fieldList = GetFieldList();
        var (row, _) = FindFieldRow(fieldList, field);
        fieldList.SelectRow(row);
        RunPaneCommand(fieldList.Handle, ObjectEditorCommand.ResetField);
        TrackMove(treeItem);
        return fieldList.GetText(row, 1);
    }

    /// <summary>
    /// Resets every field of an object (File > Reset Selected ... To Defaults); for a custom object
    /// that is its base object's standard values, name included.
    /// </summary>
    public void ResetObject(long treeItem)
    {
        CloseStrayDialogs();
        SelectObject(treeItem);
        var windowsBefore = SnapshotTopLevelWindows();
        WindowControl.PostCommand(GetWindow(), ObjectEditorCommand.ResetObject);
        var confirmation = Poll.Until(() => connection.GetTopLevelWindows()
                .FirstOrDefault(window => !windowsBefore.Contains(window.Handle) && window.ClassName == DialogClass.Name).Handle,
            TimeSpan.FromSeconds(1.5), TimeSpan.FromMilliseconds(50));
        if (confirmation != IntPtr.Zero)                         // in case the editor asks to confirm
        {
            var confirmButton = WindowInspector.GetChildren(confirmation)
                .FirstOrDefault(child => WindowInspector.GetControlId(child) is 6 or 1);   // Yes / OK
            if (confirmButton == IntPtr.Zero)
            {
                var title = WindowInspector.GetTitle(confirmation);
                WindowControl.PostClose(confirmation);
                throw new EditorException($"Unexpected dialog '{title}' while resetting.");
            }
            WindowControl.PostClick(confirmButton);
            Poll.Until(() => !WindowInspector.Exists(confirmation), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(20));
        }
        ForgetObjects();                                         // the name may have changed
    }

    /// <summary>
    /// Replaces {type:object} references in a value with that object's raw id, e.g.
    /// "{abilities:Ruby Armor (+900)}" -> "A002", to link objects across tabs. An exact name
    /// wins; otherwise a raw id ("{buffs:B000}", as create_objects returns it) stands for itself;
    /// otherwise a name substring is looked up.
    /// </summary>
    public string ResolveReferences(string value)
    {
        if (!ObjectReferencePattern().IsMatch(value))
        {
            return value;
        }
        var originalType = CurrentObjectType;
        try
        {
            return ObjectReferencePattern().Replace(value, match =>
            {
                UseObjectType(match.Groups[1].Value);
                var reference = match.Groups[2].Value.Trim();
                var named = TryFindObject(reference, exactOnly: true);
                if (named is not null)
                {
                    return GetObjectId(named.Value);
                }
                return ObjectIdPattern().IsMatch(reference) ? reference : GetObjectId(FindObject(reference));
            });
        }
        finally
        {
            UseObjectType(originalType);
        }
    }

    /// <summary>
    /// An object's four-character raw id (e.g. "hfoo"): a field Copy records its source object,
    /// except for fields modified on a custom object (left zero), so rows are tried until one has it.
    /// </summary>
    public string GetObjectId(long treeItem)
    {
        treeItem = SelectObject(treeItem);
        foreach (var row in GetFieldRows(GetFieldList()).Values.Order())
        {
            var objectId = CopyObjectField(treeItem, row).AsSpan(FieldClipboardLayout.SourceObjectIdOffset, 4);
            if (((ReadOnlySpan<byte>)objectId).IsPrintableAscii())
            {
                return Encoding.ASCII.GetString(objectId);
            }
        }
        throw new EditorException($"Could not read the id of '{GetObject(treeItem)?.Label ?? treeItem.ToString(CultureInfo.InvariantCulture)}'.");
    }

    /// <summary>An object's raw id, or null when it cannot be read: scans over many objects skip such a node instead of failing.</summary>
    public string? TryGetObjectId(long treeItem)
    {
        try
        {
            return GetObjectId(treeItem);
        }
        catch (EditorException exception) when (exception is not EditorConnectionLostException)
        {
            return null;
        }
    }

    /// <summary>
    /// {field display name: {"value": shown text, "type": int|real|unreal|string|bool|enum/list|UNSUPPORTED}}
    /// for every field, or those whose display name starts with <paramref name="prefix"/>.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> GetFieldInfo(long treeItem, string prefix)
    {
        treeItem = SelectObject(treeItem);
        var fieldList = GetFieldList();
        // Live labels, never the cached map: layouts sharing a row count can pass its spot check
        // (Channel and Flame Strike differ only in their Data rows).
        var rowCount = fieldList.GetRowCount();
        var liveRows = ReadFieldRows(fieldList, rowCount);
        fieldRowsByLayout[(CurrentTab, rowCount)] = liveRows;
        if (!liveRows.Keys.Any(name => name.StartsWithIgnoringCase("Level ")))
        {
            prefix = LevelPrefixPattern().Replace(prefix, "");   // a single-level object shows its fields without "Level 1 - "
        }
        var information = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (name, row) in liveRows)
        {
            if (!name.StartsWithIgnoringCase(prefix))
            {
                continue;
            }
            var type = CopyObjectField(treeItem, row).ReadUInt32(FieldClipboardLayout.TypeOffset);
            information[name] = new Dictionary<string, string>
            {
                ["value"] = fieldList.GetText(row, 1),
                ["type"] = FieldTypeCode.Describe(type),
            };
        }
        return information;
    }

    /// <summary>
    /// A field's raw stored value (what the editor copies), e.g. "AHtc,AHtb,AHbh,AHav" for a list
    /// of abilities shown as "Thunder Clap, Storm Bolt, ...".
    /// </summary>
    public string GetRaw(long treeItem, string field)
    {
        var (_, _, copied) = CopyFieldOf(treeItem, field);
        var type = copied.ReadUInt32(FieldClipboardLayout.TypeOffset);
        if (FieldTypeCode.IsInteger(type))
        {
            return copied.ReadInt32(FieldClipboardLayout.NumberOffset).ToString(CultureInfo.InvariantCulture);
        }
        if (type is FieldTypeCode.Real or FieldTypeCode.Unreal)
        {
            return FormatReal(copied.ReadSingle(FieldClipboardLayout.NumberOffset));
        }
        return ReadClipboardString(copied);
    }

    /// <summary>Selects an object's field and copies it: (current tree item, display name, clipboard bytes).</summary>
    private (long TreeItem, string DisplayName, byte[] Copied) CopyFieldOf(long treeItem, string field)
    {
        SelectObject(treeItem);
        var fieldList = GetFieldList();
        LocateClipboard();
        treeItem = SelectObject(treeItem);                       // locating the clipboard may move the selection
        var (row, displayName) = FindFieldRow(fieldList, field);
        return (treeItem, displayName, CopyField(fieldList, row));
    }

    /// <summary>A real value rounded to 6 decimals, written like Python's repr ("100.0", "0.3").</summary>
    private static string FormatReal(float value)
    {
        var text = Math.Round((double)value, 6).ToString("R", CultureInfo.InvariantCulture).Replace('E', 'e');
        return text.Contains('.') || text.Contains('e') || !double.IsFinite(value) ? text : text + ".0";
    }

    /// <summary>
    /// Adds/removes entries of a comma-separated list field (abilities, buffs, ...) by raw code,
    /// keeping the others and their order. An empty list is stored as "" or "_" depending on the
    /// field; that marker is kept. Returns the new raw value.
    /// </summary>
    public string EditList(long treeItem, string field, IReadOnlyCollection<string> add, IReadOnlyCollection<string> remove)
    {
        var old = GetRaw(treeItem, field);
        var entries = old.Split(',').Where(entry => entry.Length > 0 && entry != "_").ToList();
        entries = entries.Where(entry => !remove.Contains(entry)).Concat(add.Where(entry => !entries.Contains(entry))).ToList();
        var joined = string.Join(',', entries);
        SetField(treeItem, field, joined.Length > 0 ? joined : old is "" or "_" ? old : "");
        return GetRaw(treeItem, field);
    }

    /// <summary>
    /// Copies the source's field value and pastes it onto each target with the editor's native
    /// Copy/Paste, dialog-free. Returns {target label: resulting shown value}.
    /// </summary>
    public Dictionary<string, string> CopyFieldTo(long sourceTreeItem, string field, IEnumerable<EditorObject> targets)
    {
        CloseStrayDialogs();
        var (_, displayName, copied) = CopyFieldOf(sourceTreeItem, field);
        var type = copied.ReadUInt32(FieldClipboardLayout.TypeOffset);
        if (FieldTypeCode.IsUnsupported(type))
        {
            throw new UnsupportedFieldException(displayName, type);
        }
        var fieldList = GetFieldList();
        var results = new Dictionary<string, string>();
        foreach (var target in targets)
        {
            SelectObject(target.TreeItem);
            var (row, _) = FindFieldRow(fieldList, field);
            fieldList.SelectRow(row);
            RunPaneCommand(fieldList.Handle, ObjectEditorCommand.Paste);
            results[target.Label] = fieldList.GetText(row, 1);
        }
        return results;
    }

    /// <summary>Deletes a custom object (File > Delete Custom ...; the editor does not confirm).</summary>
    public void DeleteObject(long treeItem)
    {
        var editorObject = GetObject(treeItem);
        if (editorObject is null || !editorObject.IsCustom)
        {
            throw new EditorException($"'{editorObject?.Label ?? treeItem.ToString(CultureInfo.InvariantCulture)}' is not a custom object.");
        }
        SelectObject(treeItem);
        WindowControl.SendCommand(GetWindow(), ObjectEditorCommand.DeleteCustomObject);
        ForgetObjects();
    }
}
