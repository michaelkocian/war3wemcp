using System.Text.Json;

namespace War3weMcp.Extensions;

public static class JsonElementExtensions
{
    /// <summary>
    /// A scalar JSON value as the editor takes it: strings as they are, numbers as written,
    /// booleans as "true"/"false", null as "".
    /// </summary>
    public static string ToPlainString(this JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => element.GetRawText(),
    };
}
