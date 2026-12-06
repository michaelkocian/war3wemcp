namespace War3weMcp.Features.ObjectEditor;

/// <summary>
/// The Object Editor's internal field clipboard: filled by Copy, consumed by Paste, never the
/// system clipboard. Offsets are from the start of the field code.
/// </summary>
internal static class FieldClipboardLayout
{
    public const int Size = 0x48;
    /// <summary>Four-character field code, e.g. "uhpm".</summary>
    public const int FieldCodeOffset = 0x00;
    public const int TypeOffset = 0x04;
    /// <summary>int32, or float32 twice.</summary>
    public const int NumberOffset = 0x10;
    public const int SecondNumberOffset = 0x14;
    public const int StringPointerOffset = 0x18;
    public const int StringLengthOffset = 0x20;
    /// <summary>Capacity; bit 63 set means the inline buffer is used.</summary>
    public const int StringCapacityOffset = 0x28;
    public const int InlineBufferOffset = 0x30;
    public const int InlineBufferSize = 16;
    /// <summary>The object the value was copied from (left zero for fields modified on a custom object).</summary>
    public const int SourceObjectIdOffset = 0x40;
    public const long InlineCapacityMarker = unchecked((long)0x800000000000000F);
}

/// <summary>The clipboard's field type codes. Enums and lists use other codes and take a raw string.</summary>
internal static class FieldTypeCode
{
    public const uint Integer = 0;
    public const uint Real = 1;
    public const uint Unreal = 2;
    public const uint String = 3;
    public const uint Boolean = 4;

    private static readonly Dictionary<uint, string> PlainTypeNames = new()
    {
        [Integer] = "int",
        [Real] = "real",
        [Unreal] = "unreal",
        [String] = "string",
        [Boolean] = "bool",
    };

    /// <summary>
    /// Int-backed enum and flag types (Attacks Enabled, Death Type, Team Color, ability Target
    /// Type, Required Spell Detail, ability Options) whose value the editor's own Paste always
    /// stores as 0, even in a native copy from object to object. They cannot be set or copied.
    /// </summary>
    private static readonly HashSet<uint> UnsupportedTypes = [24, 46, 50, 66, 69, 73];

    public static bool IsPlain(uint type) => PlainTypeNames.ContainsKey(type);

    public static bool IsUnsupported(uint type) => UnsupportedTypes.Contains(type);

    public static bool IsNumber(uint type) => type is Integer or Boolean or Real or Unreal;

    public static bool IsInteger(uint type) => type is Integer or Boolean;

    public static string? GetPlainName(uint type) => PlainTypeNames.GetValueOrDefault(type);

    /// <summary>The type as list_fields shows it.</summary>
    public static string Describe(uint type) =>
        IsUnsupported(type) ? "UNSUPPORTED (cannot be set)" : GetPlainName(type) ?? "enum/list";
}
