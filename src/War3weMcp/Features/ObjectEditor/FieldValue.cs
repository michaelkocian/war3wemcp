using System.Text.Json;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>
/// A value given for a field: one value for every object, a {object: value} dictionary giving
/// each selected object its own value, or a list with one value per new object (create_objects).
/// </summary>
internal sealed class FieldValue
{
    private readonly string? singleValue;
    private readonly IReadOnlyDictionary<string, string>? valuesByObject;
    private readonly IReadOnlyList<string>? valuesByIndex;

    private FieldValue(string? singleValue, IReadOnlyDictionary<string, string>? valuesByObject, IReadOnlyList<string>? valuesByIndex)
    {
        this.singleValue = singleValue;
        this.valuesByObject = valuesByObject;
        this.valuesByIndex = valuesByIndex;
    }

    /// <summary>Joins per-level values into one value for a "Level * - X" field (a control character no field holds).</summary>
    public const char LevelSeparator = '\u001F';

    /// <summary>
    /// The value given for <paramref name="field"/>. For a "Level * - X" field a list gives one
    /// value per level (for every object), not one per new object.
    /// </summary>
    public static FieldValue FromJson(string field, JsonElement element) =>
        element.ValueKind == JsonValueKind.Array && field.Contains("Level *", StringComparison.OrdinalIgnoreCase)
            ? new FieldValue(string.Join(LevelSeparator, element.EnumerateArray().Select(item => item.ToPlainString())), null, null)
            : FromJson(element);

    public static FieldValue FromJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new FieldValue(null,
            element.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.ToPlainString()), null),
        JsonValueKind.Array => new FieldValue(null, null,
            element.EnumerateArray().Select(item => item.ToPlainString()).ToList()),
        _ => new FieldValue(element.ToPlainString(), null, null),
    };

    /// <summary>The same shape with every string transformed (e.g. {type:object} references resolved).</summary>
    public FieldValue Map(Func<string, string> transform) => new(
        singleValue is null ? null : transform(singleValue),
        valuesByObject?.ToDictionary(entry => entry.Key, entry => transform(entry.Value)),
        valuesByIndex?.Select(transform).ToList());

    /// <summary>The value for one selected object; a dictionary is matched by label, key or name.</summary>
    public string ForObject(EditorObject editorObject)
    {
        if (valuesByIndex is not null)
        {
            throw new EditorException("A list value gives one value per new object and is only valid in create_objects; "
                                      + "give a list field as a comma-separated string, e.g. \"AHtb,AHtc\".");
        }
        if (valuesByObject is null)
        {
            return singleValue!;
        }
        foreach (var reference in new[] { editorObject.Label, editorObject.Key, editorObject.Name })
        {
            if (valuesByObject.TryGetValue(reference, out var value))
            {
                return value;
            }
        }
        throw new EditorException($"No value given for '{editorObject.Label}'.");
    }

    /// <summary>The value for the <paramref name="index"/>-th new object.</summary>
    public string ForIndex(int index)
    {
        if (valuesByObject is not null)
        {
            throw new EditorException("A {object: value} dictionary is not valid when creating objects; give one value or a list.");
        }
        if (valuesByIndex is null)
        {
            return singleValue!;
        }
        if (index >= valuesByIndex.Count)
        {
            throw new EditorException($"The value list has {valuesByIndex.Count} entries, but {index + 1} objects are being created.");
        }
        return valuesByIndex[index];
    }
}
