using System.Text.Encodings.Web;
using System.Text.Json;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>
/// Learned option lists, keyed by clipboard field type code, in
/// %LOCALAPPDATA%\War3weMcp\values\&lt;World Editor version&gt;.json. A patch changes the version,
/// so lists are relearned instead of going stale.
/// </summary>
internal sealed class ValueOptionsStore
{
    private static readonly JsonSerializerOptions FileFormat = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string filePath;
    private readonly Dictionary<uint, ValueOptions> optionsByType;

    public ValueOptionsStore(string editorVersion)
    {
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (localApplicationData.Length == 0)
        {
            localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        filePath = Path.Combine(localApplicationData, "War3weMcp", "values", $"{editorVersion}.json");
        optionsByType = Load(filePath);
    }

    public ValueOptions? Get(uint fieldType) => optionsByType.GetValueOrDefault(fieldType);

    public void Add(uint fieldType, ValueOptions options)
    {
        optionsByType[fieldType] = options;
        Save();
    }

    /// <summary>Writes the cache file; called after an entry gained presets too.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var sorted = optionsByType.OrderBy(entry => entry.Key)
            .ToDictionary(entry => entry.Key.ToString(), entry => entry.Value);
        File.WriteAllText(filePath, JsonSerializer.Serialize(sorted, FileFormat));
    }

    private static Dictionary<uint, ValueOptions> Load(string path)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, ValueOptions>>(File.ReadAllText(path)) ?? [];
            return stored.Where(entry => uint.TryParse(entry.Key, out _))
                .ToDictionary(entry => uint.Parse(entry.Key), entry => entry.Value);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];                                           // missing or unreadable: relearn
        }
    }
}
