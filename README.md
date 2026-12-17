# Skylight — Lightweight Skyrim SE Mod Manager & MCP Server

**Skylight** is a native desktop mod manager for **The Elder Scrolls V: Skyrim Special Edition** built with C#, .NET 10, and **[Goo](https://github.com/obselate/goo)** (`Goo` + `Goo.Widgets`, hardware-accelerated Vulkan UI with automatic CPU fallback and an isolated `WebView2` Mini-Browser helper). It combines near-instant parallel hardlink deployment, a visual override graph, FOMOD installer support, Nexus Mods integration with an isolated mini-browser queue, Git-backed configuration checkpoints, and a full **Model Context Protocol (MCP)** server so AI coding assistants can inspect, optimize, and manage your modded setup directly.

![Skylight Mods View](docs/screenshots/mods.png)

---

## Key Features

### Mod & Deployment Management
- **Parallel Hardlink & Copy Deployment**: Deploys mods asynchronously using NTFS hardlinks (`Hardlink`) on the same volume or multi-threaded file copies (`Copy`), cleanly purging disabled/removed files from `Data` without touching unmanaged game files. Includes dirty-state tracking so `Deploy •` highlights whenever toggles, priorities, or profiles have unapplied changes.
- **Full FOMOD Installer Wizard**: Parses `fomod/ModuleConfig.xml` with multi-step dependency rules, plugin flags (`Recommended`, `Required`, `Optional`, `CouldBeUsable`, `NotUsable`), conditional installs, and live preview images/descriptions. Both interactive GUI and headless/MCP (`fomodSelections`) installs are supported.
- **Profiles & Per-Profile Themes**: Switch between independent mod lists, priorities, and plugin load orders in one click while sharing Staging files cleanly; each profile remembers its own UI theme.
- **Categories, Resizable & Hideable Columns, Shortcuts & Context Menu**: Organize mods with colored category badges, drag column headers to resize widths, right-click any column header to show/hide columns, edit mod display names & notes, and use whole-row right-click menus or keyboard shortcuts (`Ctrl+A`, `Ctrl+I`, `Ctrl+T` / `Space`, `Ctrl+O`, `Ctrl+Shift+O`, `Ctrl+Up` / `Ctrl+Down`, `Ctrl+D`).
- **Top-Left Configurable Quick Launch + Auto-Deploy**: Pin `SKSE64`, `SkyrimSE.exe`, `SSEEdit`, `BodySlide`, or any custom executable with arguments and working directory, plus optional automatic deployment right before launching the game.
- **Global Bottom Activity Bar**: Shows `100%` **green** when Ready, **orange** during deployment, and **blue** during Nexus downloads/installs.

### Visual Override Graph & Conflict Matrix
- Switch between an interactive pan/zoom **Node Graph** (`Winner`, `Mixed`, `Overridden`) and a searchable **Conflict Matrix** table.
- Click any mod node or override arrow to inspect conflicting file paths and adjust priorities directly from the side inspector.

![Visual Override Graph](docs/screenshots/override-graph.png)

### Plugins & LOOT Load Order
- Parses `.esm`, `.esp`, and `.esl` headers natively (`TesPluginParser`) to display flags, masters, missing-master warnings, and authentic Skyrim SE load order slots (`00`–`FD` for ESM+ESP with 254-slot overflow warning, and `FE 000`–`FE FFF` for ESL-flagged plugins).
- Includes a built-in topological **LOOT** sorter with masterlist rule support, whole-row right-click actions, keyboard reordering (`Space`, `Ctrl+Up`/`Ctrl+Down`), plus one-click launching of external `LOOT.exe` and `plugins.txt` / `loadorder.txt` writing.

![Plugins and LOOT](docs/screenshots/plugins-loot.png)

### Git Configuration Checkpoints
- Maintains an isolated Git repository (`%LOCALAPPDATA%\SkylightModManager\config-history`) tracking `profile.json`, `plugins.txt`, `loadorder.txt`, categories, and settings—never raw mod archives or multi-gigabyte asset folders.
- Automatically creates checkpoints on deploy (configurable) or manually with custom labels, complete with human-readable diff summaries, raw config diffs, and one-click revert.

![Git Configuration Checkpoints](docs/screenshots/checkpoints-git.png)

### Nexus Mods & Guided Mini-Browser
- Search Nexus Mods via GraphQL v2 (works without a Nexus Premium key) and inspect mod files.
- Supports direct `nxm://` downloads (Nexus Premium API key) **and** an isolated in-app **WebView2 Mini-Browser Queue** for free Nexus accounts—keeping your main browser clean while automatically intercepting `"Slow Download"` / `nxm://` links and installing queued mods with your chosen categories and FOMOD options.
- Includes a sidebar queue badge and alert pill when downloads are pending or waiting.

### Themes & Responsive Layout
- Themes are JSON files in `%LOCALAPPDATA%\SkylightModManager\themes` (seeded on first run from `Skylight.App/Themes/*.json`). Each profile remembers its own theme, applied live across all pages and modals. The five starter themes are **Midnight Slate**, **Obsidian Frost**, **Nordic Daylight** (light), **Dwemer Brass**, and **Nightingale Plum**.
- Edit a theme file to change its colors, `cornerRadius`, or set `"rounding": "none"`. Copy a file to add a new theme, then click **Reload Themes** in Settings & Themes. The **Disable rounding** option sets all corner radii to 0.
- New top-bar layout with tool launchers, **Manually Deploy**, Purge, profile switcher and theme cycler; sidebar keeps grouped navigation and Settings at the bottom. Mods has multi-select category chips that collapse into a Categories dropdown with a count bubble on narrow windows. Install Mod accepts Nexus Mods page links or `nxm://` links, opens the Mini-Browser preview, and queues the file when you close it.

![Settings and Themes](docs/screenshots/settings-themes.png)

### Logs, Startup Dialog Capture & Import/Export
- Unified viewer for `skse64.log`, SKSE plugin logs, Papyrus script logs, crash logs, and Skylight's audit log, with severity filters.
- Captures Windows startup warning/error popups (such as SKSE version mismatch dialogs) alongside loaded/failed plugin status.
- Export and import portable JSON profiles (`Skylight JSON`), or migrate existing setups non-destructively from **Vortex** (`state.v2` backups, `vortex.deployment.json`, or staging folders).

---

## Basic Guide

### Download
Grab `Skylight-win-x64.zip` from [Releases](https://github.com/TobinCavanaugh/skylight/releases), extract it anywhere, and run `Skylight.App.exe`. It is under 50 MB and needs no .NET install. **Latest build** is rebuilt on every push to `master`; versioned releases are created from `v*` tags.

### Prerequisites (building from source)
- **Windows 10 / 11** (hardware-accelerated Vulkan 1.3 GPU or Goo's built-in CPU software renderer)
- **.NET 10 SDK** (`10.0.403+`, to build everything)
- **Microsoft Edge WebView2 Runtime** (preinstalled on most Windows 10/11 systems; used for `Skylight.MiniBrowser`)
- **Git** on `PATH` (optional, enables Git Configuration Checkpoints)

### Build, Test & Run
```powershell
# Clone / enter the repository
dotnet build Skylight.sln -c Release

# Run unit tests (Skylight.Core & Skylight.Mcp)
dotnet test Skylight.Tests\Skylight.Tests.csproj -c Release --no-build

# Launch the Goo desktop app
.\Skylight.App\bin\Release\net10.0-windows\Skylight.App.exe
```

### First-Time Setup
1. **Verify Paths**: Open **Settings & Themes** and click **Detect** next to `Skyrim SE Folder` if needed. Choose **Hardlink** (recommended when Staging and Skyrim live on the same NTFS drive) or **Copy**.
2. **Import Existing Mods (Optional)**:
   - Open **Import / Export** → **Auto-Detect Vortex** to import an existing Vortex deployment non-destructively (links directly to your Vortex staging folders without duplicating files), or import a Skylight `.json` profile.
3. **Install New Mods**:
   - In **Mods**, click **Install** for `.zip`, `.7z`, or `.rar` archives (the FOMOD wizard opens automatically if `ModuleConfig.xml` is detected), or use **Add Folder** for extracted mods.
   - Drag/move priorities (`▲` / `▼`) or right-click mods to assign color categories and group them.
4. **Sort Plugins & Deploy**:
   - Open **Plugins & LOOT** and click **Sort LOOT** to order `.esm`/`.esl`/`.esp` files and check master dependencies.
   - Return to **Mods** and click **Deploy** (top-right). Skylight writes hardlinks and `plugins.txt`, turns the bottom activity bar orange while working, creates a Git checkpoint, and returns to full green **Ready**.
5. **Launch the Game**:
   - Use **Launch SKSE64** in the top-left Quick Launch card, or click the gear icon next to it to add/configure `skse64_loader.exe`, `SkyrimSE.exe`, `SSEEdit`, or other tools.

### Nexus Mods Setup
- Go to **Settings & Themes → Nexus Mods Integration**:
  - Click **Register nxm:// Protocol** so Nexus links open directly in Skylight.
  - Paste your Nexus Mods **Personal API Key** and click **Validate & Save** (required for Nexus v1 metadata / Premium direct downloads; free accounts can still search via GraphQL and download effortlessly through **Nexus Mods → Open Mini-Browser Queue**).

---

## MCP Server (`Skylight.Mcp`)

`Skylight.Mcp` exposes **36 JSON-RPC 2.0 tools** over standard input/output (`stdio`) so AI assistants (Antigravity, Claude Desktop, Cursor, etc.) can inspect conflicts, switch profiles & themes, diagnose startup errors, read SKSE logs, tune `Skyrim.ini` / `SkyrimPrefs.ini` for your hardware, queue Nexus downloads, sort with LOOT, and deploy safely with Git checkpoints.

### Client Configuration
Copy the ready-made snippet from **Settings & Themes → MCP Server**, or add this to your MCP client config:

```json
{
  "mcpServers": {
    "skylight": {
      "command": "C:\\path\\to\\Skylight\\Skylight.Mcp.exe",
      "args": [
        "--state",
        "%LOCALAPPDATA%\\SkylightModManager\\state.json"
      ]
    }
  }
}
```

> Set `SKYLIGHT_HOME` to a folder to keep a completely separate workspace (portable setups, testing).
>
> You can also set the `SKYLIGHT_STATE_PATH` environment variable instead of passing `--state`. While `Skylight.App.exe` is open, its file watcher automatically refreshes the UI whenever `Skylight.Mcp` updates `state.json`.

### Available MCP Tools (36)

| Category | Tool | Purpose |
| :--- | :--- | :--- |
| **Mods & FOMOD** | `list_mods` | List all mods in priority order (`enabledOnly` filter). |
| | `set_mod_enabled` | Enable or disable a mod by ID or exact name. |
| | `set_mod_priority` | Move a mod to a zero-based priority index. |
| | `set_mod_category` | Assign a category name and optional `#RRGGBB` color tag. |
| | `inspect_fomod_archive` | Inspect a mod archive for `ModuleConfig.xml` steps/groups/options. |
| | `install_mod_archive` | Extract and install `.zip`/`.7z`/`.rar` with optional `fomodSelections`. |
| **Overrides** | `analyze_conflicts` | Compute override nodes, directed edges, and file-level conflicts. |
| | `get_file_winner` | Check which enabled mod wins a specific `Data\` relative file path. |
| **Plugins & LOOT** | `list_plugins` | Discover `.esm`/`.esl`/`.esp` plugins, flags, masters, and missing masters. |
| | `sort_load_order_loot` | Run built-in LOOT topological sorting (`writeFiles` optional). |
| **Deployment** | `deploy_mods` | Deploy winning files to Skyrim `Data\` and write load order files. |
| | `purge_mods` | Remove Skylight-deployed files from Skyrim `Data\`. |
| **Diagnostics** | `list_logs` | Discover SKSE, Papyrus, crash, and Skylight logs with counts. |
| | `read_log` | Tail, search, and filter log lines by severity (`Error`/`Warning`/`Info`). |
| | `get_startup_dialogs` | Read captured Windows startup dialogs and SKSE64 plugin load failures. |
| **Hardware & INI** | `get_hardware_info` | Inspect CPU, GPU, VRAM, RAM, resolution, and Skyrim drive space. |
| | `read_skyrim_ini` | Read parsed sections/keys from `Skyrim.ini`, `SkyrimPrefs.ini`, `SkyrimCustom.ini`. |
| | `update_skyrim_ini` | Update or add settings in `Skyrim.ini`, `SkyrimPrefs.ini`, or `SkyrimCustom.ini`. |
| **Nexus Mods** | `nexus_search_mods` | Search Nexus Mods via GraphQL v2 (by keyword, endorsements, downloads). |
| | `nexus_get_mod` | Fetch mod details and file list (`modId`). |
| | `nexus_download_mod` | Download and install via `nxm://` URI or `modId` + `fileId`. |
| | `queue_nexus_downloads` | Queue mods/files for Skylight's isolated Mini-Browser auto-installer. |
| | `list_download_queue` | Inspect queued Nexus downloads and their status. |
| | `clear_download_queue` | Clear completed/skipped/failed items (or all items). |
| **Checkpoints (Git)** | `list_config_checkpoints` | List Git configuration history commits. |
| | `create_config_checkpoint` | Save a named Git checkpoint of the current setup. |
| | `diff_config_checkpoint` | Show readable summary and raw Git diff for a commit. |
| | `revert_config_checkpoint` | Revert mod list, priorities, categories, and plugin order to a checkpoint. |
| **Profiles & Vortex** | `list_profiles` | List profiles with active flag, theme, mod/plugin counts, and timestamps. |
| | `switch_profile` | Switch to another profile cleanly while sharing Staging files. |
| | `create_profile` | Create (and optionally clone/switch to) a new profile with a chosen theme. |
| | `set_profile_theme` | Set or update the UI theme for a specific or active profile. |
| | `diagnose_setup` | Run a full health check: slots (254/4096), pending deploy, missing masters, DLL/startup crashes. |
| | `export_profile_json` | Export the current profile, priorities, and load order as JSON. |
| | `import_profile_json` | Import a Skylight JSON profile from file or raw JSON string. |
| | `import_from_vortex` | Import from Vortex backups, `vortex.deployment.json`, or staging folders. |

### Example MCP Workflows
- **Diagnose a Crash or Startup Popup**: Ask your AI client to call `get_startup_dialogs` and `list_logs` / `read_log` to spot version-mismatched SKSE DLLs or missing masters automatically.
- **Optimize Performance for Your Hardware**: Ask it to run `get_hardware_info` + `read_skyrim_ini`, back up with `create_config_checkpoint`, tune `Skyrim.ini`/`SkyrimPrefs.ini` via `update_skyrim_ini`, and `deploy_mods`.
- **Batch Mod Recommendations (Free Nexus Account)**: Ask it to search mods with `nexus_search_mods`, queue compatible files with `queue_nexus_downloads`, then click **Open Mini-Browser Queue** in Skylight to install each mod in one click.

---

## Project Structure

```text
Skylight.sln
├── Skylight.Core/          # Deployment engine, FOMOD parser, LOOT sorter, TES plugin parser,
│                           # conflict graph, Vortex/JSON importers, Nexus client, Git checkpoints
├── Skylight.App/           # Declarative C# + Goo + Goo.Widgets desktop UI (.NET 10, Vulkan/CPU)
├── Skylight.MiniBrowser/   # Isolated Goo + WebView2 Mini-Browser with FOMOD installs
├── Skylight.Mcp/           # Stdio JSON-RPC 2.0 MCP server exposing 31 tools
├── Skylight.Tests/         # xUnit test suite covering Core services and MCP protocol
└── docs/screenshots/       # Live Goo UI screenshots embedded in README
```
