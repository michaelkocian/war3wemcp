# War3weMcp

An MCP server that lets an AI assistant (Claude Code, Claude Desktop, any MCP client) work in
the **running** Warcraft III: Reforged World Editor: bulk-edit units, items, abilities and
buffs in the Object Editor, write and organize Lua scripts in the Trigger Editor, save and
test the map.

It drives the editor's own UI from outside, so every change shows up in the editor right away
and is saved with the map like a manual edit. No game files are modified.

## Install

1. Download `War3weMcp.exe` from the [latest release](https://github.com/michaelkocian/war3wemcp/releases/latest)
   and put it anywhere. It is a single self-contained file: no .NET install needed. Windows x64 only.
2. Register it with your MCP client. Claude Code:

   ```
   claude mcp add war3we -- C:\path\to\War3weMcp.exe
   ```

   Other clients (e.g. Claude Desktop's `claude_desktop_config.json`):

   ```json
   {
     "mcpServers": {
       "war3we": { "command": "C:\\path\\to\\War3weMcp.exe" }
     }
   }
   ```

The client starts the server itself; double-clicking the exe only shows these instructions.

## Use

1. Start the World Editor with the `-launch` flag (a plain start bounces to Battle.net):
   `"…\World Editor.exe" -launch`, and open a map. For Lua scripts, set the map's script
   language to Lua (Scenario > Map Options).
2. Ask your assistant, for example:
   - "Set the HP of every orc melee hero to 1000."
   - "Create 10 footmen named after WoW characters with HP rising from 400 to 1300."
   - "Make a custom item with an armor aura ability and a custom buff."
   - "Write a Lua script that spawns a wave of creeps every 30 seconds, validate it and test the map."

While it runs, a tray icon shows the editor's state (green ready, blue working, amber blocked
or no map, red editor not running). Keep the editor open and visible; it may move selections
and switch tabs while the tools work.

Scripts written through the server end with the comment
`-- Used https://github.com/michaelkocian/war3wemcp`.

## More

[DEVELOPMENT.md](DEVELOPMENT.md) covers building from source, how the server works, the full
tool reference and known limitations.
