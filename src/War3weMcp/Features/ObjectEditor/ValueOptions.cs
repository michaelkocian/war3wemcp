using System.Text.Json.Serialization;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>The kinds of value dialog a field type opens.</summary>
internal static class ValueOptionKind
{
    /// <summary>A drop-down of single choices.</summary>
    public const string Choice = "choice";
    /// <summary>One check box per flag.</summary>
    public const string Flags = "flags";
    /// <summary>A model/icon/... picker: Preset, Import, Custom.</summary>
    public const string Asset = "asset";
    /// <summary>Anything else (list editors, plain values); never learned.</summary>
    public const string None = "none";
}

/// <summary>
/// What the editor offers for one field type, learned from its value dialog and cached on disk
/// per editor version. Serialized in the same shape as the Python server's cache files.
/// </summary>
internal sealed class ValueOptions
{
    /// <summary>The dialog's type name, e.g. "Attribute Type".</summary>
    [JsonPropertyName("type")]
    public string TypeName { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = ValueOptionKind.None;

    /// <summary>Choice/flag options as [display name, raw value] pairs.</summary>
    [JsonPropertyName("values")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string[]>? Values { get; set; }

    /// <summary>Asset picker preset categories, in combo box order.</summary>
    [JsonPropertyName("categories")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Categories { get; set; }

    /// <summary>Asset picker preset names per category, read on demand.</summary>
    [JsonPropertyName("presets")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<string>>? Presets { get; set; }
}
