# Skylight UI Concept — interactive HTML alternative

Open `index.html` in Chrome or Edge (no build step, works from `file://`).

## What changed compared to the current Goo UI

- **Launch at the top left**: the sidebar brand icon is now the primary Launch button (`SKSE64`). The top bar keeps the small tool launchers (Skyrim SE, SSEEdit, BodySlide, LOOT) and a gear for launch options.
- **Top bar for actions**: profile switcher, theme cycler, pending-changes chip, **Manually Deploy** (mods also deploy automatically when you launch the game) and Purge.
- **Cleaner sidebar**: brand + grouped navigation (Library / Tools / System) with live badges, Settings at the bottom of the rail, plus a compact icon-only mode.
- **Mods**: trailing icon buttons replaced by a search box, colored category filter chips and sort menu. Chips toggle categories and collapse into a **Categories** dropdown with a count bubble when the window is narrow. Each row shows a win/loss micro-bar. Selection opens a floating batch bar. Clicking a mod name opens a right-side details drawer with conflict files, category, notes and actions.
- **Install Mod**: paste a Nexus Mods page link or an `nxm://` link. It opens the Mini-Browser on that mod. Close the Mini-Browser and the selected file goes into the download queue; Fast Download installs it directly.
- **Override Graph**: same node graph and conflict matrix, with pan/zoom, edge highlighting for the selected node, a richer inspector, and stats.
- **Plugins & LOOT**: slot usage, light plugin and master-check summary cards; slot badges, flag badges, master chips with missing masters in red; batch reorder.
- **Checkpoints / Logs / Nexus / Import / Settings**: two-pane layouts with summary cards, severity filter chips, queue actions and live theme preview cards.

## Things to try

- Click a theme card in **Settings & Themes** (or the palette icon in the top bar) to preview all five themes live.
- Toggle mods in **Mods**, then check **Override Graph** and **Conflict Matrix** — conflicts are recalculated live from sample file lists.
- Reorder mods up/down or "Let win" by moving a mod down; delete/disable a mod to see stats change.
- Select a row (click), press `Space` to toggle, right-click for the context menu, `/` to focus search, `Esc` to close overlays.
- Click **Manually Deploy** to see the orange progress state, the dirty chip clear, and a new auto checkpoint appear in **Checkpoints**.
- Click **Install Mod** and paste a link, for example `https://www.nexusmods.com/skyrimspecialedition/mods/3863` or `nxm://skyrimspecialedition/mods/3863/files/12345`. Close the Mini-Browser and check **Nexus Mods** — the file is in the queue.
- Make the window narrower on **Mods** to see the category chips collapse into the Categories dropdown. Click a few categories to see the count bubble.
- In **Nexus Mods**, click **Install** on a queued item, try **Direct**, or paste an `nxm://` link.
- Collapse the sidebar with the bottom button.

Hash links for opening a specific page: `index.html#page=graph`, `#page=plugins`, `#page=settings&theme=daylight`, `#page=graph&mode=matrix`, etc.

All data is sample data held in memory. Nothing is saved and no real files are touched.
