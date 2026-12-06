using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Server;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Editor;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>
/// The Object Editor tools. Fully generic: every tab, every field type, no built-in field
/// knowledge. Parameter names are the public tool API (snake_case).
/// </summary>
[McpServerToolType]
internal sealed class ObjectEditorTools(EditorGateway gateway, ObjectEditorSession objectEditor)
{
    [McpServerTool(Name = "list_objects", ReadOnly = true), Description(ObjectEditorToolDescriptions.ListObjects)]
    public List<string> ListObjects(string category = "", string name = "", Dictionary<string, JsonElement>? where = null,
        string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("list_objects", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            if (category.Length == 0 && name.Length == 0 && (where is null || where.Count == 0))
            {
                return driver.ListObjects();
            }
            return SelectTargets(driver, null, category, name, where).Select(editorObject => editorObject.Label).ToList();
        });

    [McpServerTool(Name = "object_ids", ReadOnly = true), Description(ObjectEditorToolDescriptions.ObjectIds)]
    public Dictionary<string, string> ObjectIds(List<string>? objects = null, string category = "", string name = "",
        Dictionary<string, JsonElement>? where = null, string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("object_ids", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            return SelectTargets(driver, objects, category, name, where)
                .ToDictionaryLastWins(editorObject => editorObject.Label, editorObject => driver.GetObjectId(editorObject.TreeItem));
        });

    [McpServerTool(Name = "list_fields", ReadOnly = true), Description(ObjectEditorToolDescriptions.ListFields)]
    public Dictionary<string, Dictionary<string, string>> ListFields(string @object, string prefix = "", string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("list_fields", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            return driver.GetFieldInfo(driver.FindObject(@object), prefix);
        });

    [McpServerTool(Name = "list_values"), Description(ObjectEditorToolDescriptions.ListValues)]
    public object ListValues(string @object, string field, string category = "", string name = "", string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("list_values", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            return driver.GetValues(driver.FindObject(@object), field, category.Length > 0 ? category : null, name);
        });

    [McpServerTool(Name = "get_field", ReadOnly = true), Description(ObjectEditorToolDescriptions.GetField)]
    public string GetField(string @object, string field, bool raw = false, string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("get_field", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var treeItem = driver.FindObject(@object);
            return raw ? driver.GetRaw(treeItem, field) : driver.GetField(treeItem, field);
        });

    [McpServerTool(Name = "read_fields", ReadOnly = true), Description(ObjectEditorToolDescriptions.ReadFields)]
    public Dictionary<string, Dictionary<string, string>> ReadFields(List<string> fields, List<string>? objects = null,
        string category = "", string name = "", Dictionary<string, JsonElement>? where = null, bool raw = false,
        string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("read_fields", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            return SelectTargets(driver, objects, category, name, where).ToDictionaryLastWins(
                editorObject => editorObject.Label,
                editorObject => fields.ToDictionaryLastWins(field => field, field => TryField(() =>
                    raw ? driver.GetRaw(editorObject.TreeItem, field) : driver.GetField(editorObject.TreeItem, field))));
        });

    [McpServerTool(Name = "set_fields"), Description(ObjectEditorToolDescriptions.SetFields)]
    public Dictionary<string, Dictionary<string, string>> SetFields(Dictionary<string, JsonElement> fields,
        List<string>? objects = null, string category = "", string name = "", Dictionary<string, JsonElement>? where = null,
        string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("set_fields", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var values = fields.ToDictionaryLastWins(entry => entry.Key, entry => FieldValue.FromJson(entry.Key, entry.Value).Map(driver.ResolveReferences));
            return SelectTargets(driver, objects, category, name, where).ToDictionaryLastWins(
                editorObject => editorObject.Label,
                editorObject => values.ToDictionaryLastWins(entry => entry.Key, entry => TryField(() =>
                    driver.SetField(editorObject.TreeItem, entry.Key, entry.Value.ForObject(editorObject)))));
        });

    [McpServerTool(Name = "reset_fields"), Description(ObjectEditorToolDescriptions.ResetFields)]
    public Dictionary<string, Dictionary<string, string>> ResetFields(List<string> fields, List<string>? objects = null,
        string category = "", string name = "", Dictionary<string, JsonElement>? where = null, string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("reset_fields", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            return SelectTargets(driver, objects, category, name, where).ToDictionaryLastWins(
                editorObject => editorObject.Label,
                editorObject => fields.ToDictionaryLastWins(field => field, field => TryField(() => driver.ResetField(editorObject.TreeItem, field))));
        });

    [McpServerTool(Name = "reset_objects", Destructive = true), Description(ObjectEditorToolDescriptions.ResetObjects)]
    public List<string> ResetObjects(List<string>? objects = null, string category = "", string name = "",
        Dictionary<string, JsonElement>? where = null, string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("reset_objects", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var objectIds = SelectTargets(driver, objects, category, name, where)
                .Select(editorObject => driver.GetObjectId(editorObject.TreeItem)).ToList();
            foreach (var objectId in objectIds)                  // resetting may rename (and re-label) objects: find by id
            {
                driver.ResetObject(FindByObjectId(driver, objectId, customOnly: false));
            }
            return objectIds;
        });

    [McpServerTool(Name = "set_field_ladder"), Description(ObjectEditorToolDescriptions.SetFieldLadder)]
    public Dictionary<string, string> SetFieldLadder(string field, double start, double? end = null, double? step = null,
        List<string>? objects = null, string category = "", string name = "", Dictionary<string, JsonElement>? where = null,
        string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("set_field_ladder", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var targets = SelectTargets(driver, objects, category, name, where);
            var increment = step ?? (end is not null && targets.Count > 1 ? (end.Value - start) / (targets.Count - 1) : 0);
            var wholeNumbers = double.IsInteger(start) && double.IsInteger(increment);
            var results = new Dictionary<string, string>();
            for (var position = 0; position < targets.Count; position++)
            {
                var value = start + increment * position;
                var text = wholeNumbers
                    ? ((long)Math.Round(value, MidpointRounding.ToEven)).ToString(CultureInfo.InvariantCulture)
                    : Math.Round(value, 4).ToString(CultureInfo.InvariantCulture);
                results[targets[position].Label] = TryField(() => driver.SetField(targets[position].TreeItem, field, text));
            }
            return results;
        });

    [McpServerTool(Name = "edit_list_field"), Description(ObjectEditorToolDescriptions.EditListField)]
    public Dictionary<string, string> EditListField(string field, List<string>? add = null, List<string>? remove = null,
        List<string>? objects = null, string category = "", string name = "", Dictionary<string, JsonElement>? where = null,
        string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("edit_list_field", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var added = (add ?? []).Select(driver.ResolveReferences).ToList();
            var removed = (remove ?? []).Select(driver.ResolveReferences).ToList();
            return SelectTargets(driver, objects, category, name, where).ToDictionaryLastWins(
                editorObject => editorObject.Label,
                editorObject => TryField(() => driver.EditList(editorObject.TreeItem, field, added, removed)));
        });

    [McpServerTool(Name = "copy_field"), Description(ObjectEditorToolDescriptions.CopyField)]
    public Dictionary<string, string> CopyField(string source, string field, List<string>? targets = null, string category = "",
        string name = "", Dictionary<string, JsonElement>? where = null, string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("copy_field", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var sourceTreeItem = driver.FindObject(source);
            return driver.CopyFieldTo(sourceTreeItem, field, SelectTargets(driver, targets, category, name, where));
        });

    [McpServerTool(Name = "create_objects"), Description(ObjectEditorToolDescriptions.CreateObjects)]
    public List<Dictionary<string, object>> CreateObjects(string @base, Dictionary<string, JsonElement>? fields = null, int count = 1,
        string id = "", string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("create_objects", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var values = (fields ?? []).ToDictionaryLastWins(entry => entry.Key, entry => FieldValue.FromJson(entry.Key, entry.Value).Map(driver.ResolveReferences));
            var created = new List<Dictionary<string, object>>();
            for (var index = 0; index < count; index++)
            {
                var fieldValues = values.ToDictionaryLastWins(entry => entry.Key, entry => entry.Value.ForIndex(index));
                var newObject = driver.CreateObject(driver.FindObject(@base), fieldValues, count == 1 && id.Length > 0 ? id : null);
                var entry = new Dictionary<string, object> { ["key"] = newObject.Key, ["id"] = newObject.ObjectId };
                if (newObject.Fields.Count > 0)
                {
                    entry["fields"] = newObject.Fields;
                }
                if (newObject.FieldErrors.Count > 0)
                {
                    entry["errors"] = newObject.FieldErrors;
                }
                created.Add(entry);
            }
            return created;
        });

    [McpServerTool(Name = "delete_objects", Destructive = true), Description(ObjectEditorToolDescriptions.DeleteObjects)]
    public List<string> DeleteObjects(List<string> objects, string object_type = "units", CancellationToken cancellationToken = default) =>
        gateway.Run("delete_objects", cancellationToken, session =>
        {
            var driver = objectEditor.GetDriver(session, object_type);
            var objectIds = objects.Select(reference => (Reference: reference, ObjectId: driver.GetObjectId(driver.FindObject(reference)))).ToList();
            foreach (var (_, objectId) in objectIds)             // each delete rebuilds the Custom subtree: re-find by id
            {
                driver.DeleteObject(FindByObjectId(driver, objectId, customOnly: true));
            }
            return objectIds.Select(entry => entry.Reference).ToList();
        });

    // ---- helpers ----

    /// <summary>The objects named explicitly and/or matching a selection, in order.</summary>
    private static List<EditorObject> SelectTargets(ObjectEditorDriver driver, List<string>? objects, string category, string name,
        Dictionary<string, JsonElement>? where)
    {
        var conditions = where?.ToDictionaryLastWins(entry => entry.Key, entry => entry.Value.ToPlainString());
        var hasSelection = category.Length > 0 || name.Length > 0 || conditions is { Count: > 0 };
        if (objects is { Count: > 0 })
        {
            var treeItems = objects.Select(driver.FindObject).ToList();
            var picked = treeItems.Select(treeItem => driver.GetObject(treeItem)
                                                      ?? throw new EditorException("The object tree changed while reading it; run refresh and retry."))
                .ToList();
            if (hasSelection)
            {
                var kept = driver.Select(category, name, conditions).Select(editorObject => editorObject.TreeItem).ToHashSet();
                picked = picked.Where(editorObject => kept.Contains(editorObject.TreeItem)).ToList();
            }
            return picked;
        }
        if (!hasSelection)
        {
            throw new EditorException("Give objects and/or a category/name/where selection.");
        }
        return driver.Select(category, name, conditions);
    }

    private static long FindByObjectId(ObjectEditorDriver driver, string objectId, bool customOnly) =>
        driver.GetObjects()
            .Where(editorObject => !customOnly || editorObject.IsCustom)
            .FirstOrDefault(editorObject => driver.TryGetObjectId(editorObject.TreeItem) == objectId)?.TreeItem
        ?? throw new EditorException($"Lost track of object '{objectId}' in the tree; run refresh and retry.");

    /// <summary>A field operation's result, or "error: ..." so one bad field does not abort the rest.</summary>
    private static string TryField(Func<string> operation)
    {
        try
        {
            return operation();
        }
        catch (EditorException exception) when (exception is not EditorConnectionLostException)
        {
            return $"error: {exception.Message}";
        }
    }
}
