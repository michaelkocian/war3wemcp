using System.Text.RegularExpressions;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Controls;

namespace War3weMcp.Features.ObjectEditor;

internal sealed partial class ObjectEditorDriver
{
    /// <summary>{(tab, row count): {field display name: row}}; hero, unit and building layouts differ.</summary>
    private readonly Dictionary<(int Tab, int RowCount), Dictionary<string, int>> fieldRowsByLayout = [];
    /// <summary>Address of the internal field clipboard, or 0 until located.</summary>
    private long clipboardAddress;

    [GeneratedRegex(@"^-?\d+$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^\s*Level 1 - ", RegexOptions.IgnoreCase)]
    private static partial Regex FirstLevelPrefix();

    // ---- field rows ----

    /// <summary>
    /// Cached {field display name: row} for the field list, one per layout keyed by row count,
    /// so alternating layouts don't rebuild. Different layouts can share a row count, so a
    /// cached map is spot-checked on three rows first.
    /// </summary>
    private Dictionary<string, int> GetFieldRows(RemoteListView fieldList)
    {
        var rowCount = fieldList.GetRowCount();
        var layout = (CurrentTab, rowCount);
        if (fieldRowsByLayout.TryGetValue(layout, out var cached) && rowCount > 0)
        {
            var namesByRow = cached.ToDictionary(entry => entry.Value, entry => entry.Key);
            int[] probedRows = [rowCount / 3, 2 * rowCount / 3, rowCount - 1];
            if (probedRows.Distinct().Any(row => fieldList.GetText(row) != namesByRow.GetValueOrDefault(row)))
            {
                cached = null;
            }
        }
        if (cached is null)
        {
            cached = ReadFieldRows(fieldList, rowCount);
            fieldRowsByLayout[layout] = cached;
        }
        return cached;
    }

    private static Dictionary<string, int> ReadFieldRows(RemoteListView fieldList, int rowCount)
    {
        var rows = new Dictionary<string, int>();
        for (var row = 0; row < rowCount; row++)
        {
            rows[fieldList.GetText(row)] = row;
        }
        return rows;
    }

    /// <summary>
    /// A field's row and display name, by a case-insensitive substring of its display name; the
    /// most specific (shortest) match wins. The row's label is verified live, so a stale cache
    /// can never make an edit land on the wrong field.
    /// </summary>
    private (int Row, string DisplayName) FindFieldRow(RemoteListView fieldList, string field)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var best = GetFieldRows(fieldList)
                .Where(entry => entry.Key.ContainsIgnoringCase(field))
                .OrderBy(entry => entry.Key.Length)
                .FirstOrDefault();
            if (best.Key is not null && fieldList.GetText(best.Value) == best.Key)
            {
                return (best.Value, best.Key);
            }
            fieldRowsByLayout.Remove((CurrentTab, fieldList.GetRowCount()));
        }
        var firstLevel = FirstLevelPrefix().Match(field);
        if (firstLevel.Success)                                  // a single-level object shows "Stats - X", not "Level 1 - Stats - X"
        {
            return FindFieldRow(fieldList, field[firstLevel.Length..]);
        }
        throw new EditorException($"No field matching '{field}'.");
    }

    /// <summary>A field's shown value (the display text, up to 1500 characters).</summary>
    public string GetField(long treeItem, string field)
    {
        SelectObject(treeItem);
        var fieldList = GetFieldList();
        var (row, _) = FindFieldRow(fieldList, field);
        return fieldList.GetText(row, 1);
    }

    // ---- the internal field clipboard ----

    /// <summary>Copies one field into the internal clipboard and returns its bytes.</summary>
    private byte[] CopyField(RemoteListView fieldList, int row)
    {
        fieldList.SelectRow(row);
        RunPaneCommand(fieldList.Handle, ObjectEditorCommand.Copy);
        return process.Read(clipboardAddress, FieldClipboardLayout.Size);
    }

    /// <summary>Copies one field of an object into the internal clipboard and returns its bytes.</summary>
    private byte[] CopyObjectField(long treeItem, int row)
    {
        var fieldList = GetFieldList();
        LocateClipboard();
        SelectObject(treeItem);
        return CopyField(fieldList, row);
    }

    /// <summary>
    /// The internal field clipboard's address, located without knowing any field: Copy two
    /// fields with distinct integer values and keep the one memory entry with the clipboard
    /// layout (printable 4cc code, type 0, the value) that followed both. Cached; the tab is
    /// switched back afterwards.
    /// </summary>
    private long LocateClipboard()
    {
        if (clipboardAddress != 0)
        {
            return clipboardAddress;
        }
        var originalTab = CurrentTab;
        try
        {
            clipboardAddress = FindClipboard();
            return clipboardAddress;
        }
        finally
        {
            UseObjectType(ObjectType.TabNames[originalTab]);
        }
    }

    /// <summary>
    /// One buffer serves every tab: try the selected object of each tab, then its first five
    /// objects. Some tabs (buffs) have no integer fields at all, so a whole tab is never walked.
    /// </summary>
    private long FindClipboard()
    {
        var startTab = CurrentTab;
        var tabOrder = new[] { startTab }.Concat(Enumerable.Range(0, ObjectType.TabNames.Count).Where(tab => tab != startTab));
        foreach (var tab in tabOrder)
        {
            UseObjectType(ObjectType.TabNames[tab]);
            var fieldList = GetFieldList();
            var caret = GetTree().GetCaret();
            var candidates = (caret != 0 ? [caret] : Array.Empty<long>()).Concat(GetObjects().Take(5).Select(editorObject => editorObject.TreeItem));
            foreach (var candidate in candidates)
            {
                SelectObject(candidate);
                var integerRows = ReadDistinctIntegerFields(fieldList);
                if (integerRows.Count >= 2)
                {
                    return LocateClipboardWith(fieldList, integerRows);
                }
            }
        }
        throw new EditorException("No object has two integer fields with distinct values; cannot locate the Object Editor field clipboard.");
    }

    /// <summary>{value: first row showing it} for the selected object's integer fields with |value| &gt; 1.</summary>
    private Dictionary<int, int> ReadDistinctIntegerFields(RemoteListView fieldList)
    {
        var rowsByValue = new Dictionary<int, int>();
        foreach (var row in GetFieldRows(fieldList).Values.Order())
        {
            var shown = fieldList.GetText(row, 1);
            if (IntegerPattern().IsMatch(shown) && int.TryParse(shown, out var value) && Math.Abs((long)value) > 1)
            {
                rowsByValue.TryAdd(value, row);
            }
        }
        return rowsByValue;
    }

    private long LocateClipboardWith(RemoteListView fieldList, Dictionary<int, int> integerRows)
    {
        var rarest = integerRows.OrderByDescending(entry => Math.Abs((long)entry.Key)).Take(2).ToList();
        var candidates = FindClipboardCandidates(fieldList, rarest[0].Key, rarest[0].Value);
        candidates.IntersectWith(FindClipboardCandidates(fieldList, rarest[1].Key, rarest[1].Value));
        if (candidates.Count != 1)
        {
            throw new EditorException($"Could not locate the Object Editor field clipboard ({candidates.Count} candidates).");
        }
        return candidates.Single();
    }

    /// <summary>
    /// Copies a field, then finds every memory entry with the value at +0x10 behind a printable
    /// field code and a zero type. (+0x08 may hold a level index, so only code and type are matched.)
    /// </summary>
    private HashSet<long> FindClipboardCandidates(RemoteListView fieldList, int value, int row)
    {
        fieldList.SelectRow(row);
        RunPaneCommand(fieldList.Handle, ObjectEditorCommand.Copy);
        var pattern = BitConverter.GetBytes(value);
        var candidates = new HashSet<long>();
        foreach (var address in process.Scan(pattern))
        {
            var entryStart = address - FieldClipboardLayout.NumberOffset;
            var header = process.TryRead(entryStart, 8);
            if (header is { Length: 8 }
                && ((ReadOnlySpan<byte>)header.AsSpan(0, 4)).IsPrintableAscii()
                && header.ReadUInt32(FieldClipboardLayout.TypeOffset) == 0)
            {
                candidates.Add(entryStart);
            }
        }
        return candidates;
    }
}
