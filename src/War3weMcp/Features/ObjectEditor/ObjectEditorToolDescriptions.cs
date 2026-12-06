namespace War3weMcp.Features.ObjectEditor;

/// <summary>The Object Editor tools' descriptions, as the MCP client reads them.</summary>
internal static class ObjectEditorToolDescriptions
{
    public const string Selection = """

            Selecting objects — give `objects` and/or any of these (all must hold):
              objects:  names or keys, e.g. ["Grunt", "Neutral Hostile/Melee/Units/Gnoll#2"].
              category: terms, all must hold, each naming a folder of the object tree as the editor
                        shows it (e.g. units: "orc", "melee", "heroes"; items: "permanent", "charged";
                        abilities: "items", "heroes"; any tab: "standard", "custom"). Plurals are fine.
                        "a|b" = either, "!a" = not. E.g. "orc, melee, units|heroes".
              name:     substring of the object name.
              where:    {field: condition} on any field, condition = value or "<op>value" with op in
                        > >= < <= = != ~ (contains) !~, e.g. {"Attack 1 - Range": ">300"}.
            object_type: units (default), items, destructibles, doodads, abilities, buffs, upgrades —
            the Object Editor tab to work on.
            Fields are named by a substring of their display name, as list_fields shows them
            (leveled fields: "Level 2 - Stats - Mana Cost"). Objects are processed in tree display
            order; names repeated in the map are reported by their unique key.
        """;

    public const string Values = """

            Values: int/float/bool/str by the field's type; text/enum/list fields take the raw stored
            string (see get_field raw=True), e.g. ability lists "AHtb,A000", colored text
            "|cffff0000Red|r". Choice/flag fields also take the editor's display names, e.g.
            "Strength" or "Ground, Enemy, Organic" (see list_values); an unrecognized value is
            rejected with the valid options. Model/icon fields take a file path, or a name from
            list_values ("Impale <Normal>", "Abilities: Impale <Normal>"), which is then chosen in
            the editor's own picker dialog. A value may contain {type:object} references that are
            replaced by that object's raw id — e.g. "{abilities:Ruby Armor (+900)}" -> "A002" — to
            link objects across tabs (buffs into abilities, abilities into units/items, ...); a raw
            id ("{buffs:B000}") stands for itself. A value may also be a dict {object: value} giving
            each selected object its own value.
            UNSUPPORTED fields (list_fields marks them): a few int-backed enum/flag fields — Combat -
            Attacks Enabled, Combat - Death Type, Art - Team Color, ability Data - Target Type and
            Data - Options, buff Art - Required Spell Detail. The World Editor's own Paste always
            stores 0 for them, so they cannot be set or copied; each comes back as
            "error: UNSUPPORTED ..." and is left unchanged, while the other fields are still set.
        """;

    public const string ListObjects = """
        List objects matching a selection, in tree order; with no arguments, every object of
        the tab (sorted). `where` reads a field per object (~20ms each) — narrow first.
        """ + Selection;

    public const string ObjectIds = """
        Raw 4-char ids of objects, e.g. {"Footman": "hfoo"} — the codes list fields hold.
        """ + Selection;

    public const string ListFields = """
        Every field of one object with its value and type, optionally only fields whose
        display name starts with `prefix` (e.g. "Stats", "Level 1", "Text").
        Returns {field: {"value": display text, "type": int|real|unreal|string|bool|enum/list|
        "UNSUPPORTED (cannot be set)"}} — the latter are fields the MCP cannot set or copy.
        """;

    public const string ListValues = """
        What the running editor offers for a field — nothing is built in; it is read from the
        field's own value dialog (which pops up briefly).
        - Choice/flag fields (e.g. "Stats - Primary Attribute", "Stats - Targets Allowed"):
          {"type", "kind": "choice" | "flags", "values": [[display name, raw value], ...]}.
          Learned the first time per World Editor version (~0.3 s per option), then cached on disk.
        - Asset fields (models, icons, ...): {"type", "kind": "asset", "imports": [the map's
          imported files, read live], "categories": {category: preset count}}. Give `category`
          (e.g. "Abilities") to get "presets": that category's preset names, optionally filtered
          by `name` (substring). Preset names are read once per category and editor version.
          To use one, set the field to its name — "Impale <Normal>" or "Abilities: Impale <Normal>"
          (faster: no search) — and it is chosen in the editor's picker; file paths still work too.
        - Anything else: "kind": "none".
        """;

    public const string GetField = """
        Read one field of one object (name or key; exact match preferred, else substring).
        raw: the stored value instead of the display text — e.g. ability codes "AHtc,AHtb"
             instead of "Thunder Clap, Storm Bolt", "|cff..|r" color codes in text.
        """;

    public const string ReadFields = """
        Read fields across a selection. Returns {object: {field: value}}; raw as in get_field.
        A field an object lacks (e.g. a hero-only field on a normal unit) reads "error: ...".
        """ + Selection;

    public const string SetFields = """
        Set fields on a selection — dialog-free, through the editor's internal field
        clipboard. fields: {field: value}. Returns {object: {field: new display value}}.
        """ + Values + Selection;

    public const string ResetFields = """
        Reset fields to their defaults (the editor's Reset Selected Field, Ctrl+R).
        Returns {object: {field: value after reset}}.
        """ + Selection;

    public const string ResetObjects = """
        Reset every field of the selected objects to the standard defaults (File > Reset
        Selected ... To Defaults; a custom object reverts to its base object's standard values,
        including its name). Returns the reset objects' raw ids.
        """ + Selection;

    public const string SetFieldLadder = """
        Set `field` across a selection to evenly spaced values, in order: either start..end
        (inclusive) or start, start+step, ... E.g. "1000 + order" = start=1001, step=1.
        """ + Selection;

    public const string EditListField = """
        Add/remove entries of a list field by raw code, keeping each object's other entries
        (e.g. field="Abilities - Hero", add=["AHtb"]; or add=["{buffs:My Buff}"] to link a
        custom buff). Returns {object: new raw value}; objects without the field -> "error: ...".
        """ + Values + Selection;

    public const string CopyField = """
        Copy one object's field value and paste it onto others (`targets` and/or a selection)
        with the editor's native Copy/Paste. Returns {target: resulting value}.
        """ + Values + Selection;

    public const string CreateObjects = """
        Create custom objects as copies of `base` (whole-object Copy/Paste), setting fields
        on each. A field value may be a list of `count` values, one per new object, e.g.
        {"Text - Name": ["Ruby", "Opal"]}, count=2. id: optional raw id (count=1); by default the
        editor assigns the next free id. Returns [{"key", "id"}], plus "errors": {field: message}
        for fields that could not be set (the object is still created). The editor's id prompt
        pops up briefly during each paste and is confirmed automatically.
        """ + Values;

    public const string DeleteObjects = "Delete custom objects (names or keys; standard objects cannot be deleted).";
}
