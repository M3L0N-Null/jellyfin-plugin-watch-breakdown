# Jellyfin Watch Breakdown Plugin

An admin-only plugin for **Jellyfin 12.4.x (.NET 10)** that answers two questions at a glance:

1. **Who has watched what?** (Across all movies, TV shows, and users)
2. **Did they watch all of the show?** (Clear `Watched All` / `In Progress` / `Not Started` verdict, per-season progress bars, episode pills, and an all-users Episode Matrix)

It also injects a native **"Watch Breakdown"** shortcut directly into Jellyfin Web's **More (`⋮`)** context menu (for server administrators only), opening the breakdown page pre-filtered to that exact movie or TV show.

---

## Features

- **More (`⋮`) Context Menu Shortcut (Admins Only):** Works from poster card hover menus, right-click menus, list rows, and item detail pages. Clicking **Watch Breakdown** on a movie, show, season, or episode jumps straight to its breakdown (seasons and episodes automatically open their parent TV show and highlight that season/episode).
- **Zero-Dependency Script Injection:** Uses an in-memory ASP.NET Core `IStartupFilter` middleware to inject the lightweight client script into Jellyfin Web's `index.html`—no editing disk files, Docker/read-only-FS safe, and survives Jellyfin upgrades.
- **Per-Item Detail View:**
  - Instant summary: how many users **Watched All**, are **In Progress**, or **Haven't Started**, plus an **"Everyone finished"** indicator.
  - **By User (Expandable):** Shows progress bars, episode counts, last watched episode/date, up-next episode, and expandable per-season episode grids.
  - **Episode Matrix:** Side-by-side table comparing every user across every episode and season.
  - Smart handling of **Specials (Season 0)** (excluded from "Watched All" by default so missing DVD extras don't break 100% completion, toggleable anytime) and **Library Access** (only counts users who can actually see that library by default).
- **All Media Overview & By User Views:** Search, filter by library/type/user/completion status, sort by recently watched or least completed, or inspect everything a specific user has finished or is currently watching.
- **Admin-Only Security:** All API endpoints enforce `[Authorize(Policy = "RequiresElevation")]`, and the context menu script verifies `IsAdministrator` via `ApiClient` before injecting the menu option.

---

## Installation (Jellyfin 12.4.x)

### Option A: Install via Jellyfin Plugin Repository (GitHub)

1. Open **Dashboard → Plugins → Repositories → `+` (Add)** in Jellyfin.
2. **Repository Name:** `Watch Breakdown`
3. **Repository URL:**
   ```text
   https://raw.githubusercontent.com/M3L0N-Null/jellyfin-plugin-watch-breakdown/main/manifest.json
   ```
4. Click **Save**, open the **Catalog** tab, install **Watch Breakdown**, and **restart Jellyfin**.

#### Publishing Future Updates
Push a 4-part version tag (e.g., `git tag v1.0.1.0 && git push origin v1.0.1.0`) or run **Actions → Release Plugin → Run workflow**. GitHub Actions automatically builds, runs unit tests, publishes the release `.zip`, and updates `manifest.json` with the new download URL and MD5 checksum.

---

### Option B: Manual Installation (No GitHub Needed)

The ready-to-install folder is already built at `dist/WatchBreakdown_1.0.0.0/` (and zipped at `dist/Jellyfin.Plugin.WatchBreakdown_1.0.0.0.zip`).

### 1. Copy the plugin folder into your Jellyfin `plugins` directory

Copy the entire `WatchBreakdown_1.0.0.0` folder (containing `Jellyfin.Plugin.WatchBreakdown.dll` and `meta.json`) into your server's `plugins` folder:

- **Windows (Service / Tray install):**
  `C:\ProgramData\Jellyfin\Server\plugins\WatchBreakdown_1.0.0.0\`
- **Windows (Portable / User install):**
  `%LOCALAPPDATA%\jellyfin\plugins\WatchBreakdown_1.0.0.0\`
- **Linux (native package):**
  `/var/lib/jellyfin/plugins/WatchBreakdown_1.0.0.0/`
- **Docker:**
  `<your-jellyfin-config-volume>/plugins/WatchBreakdown_1.0.0.0/`

Final structure:
```text
plugins/
└── WatchBreakdown_1.0.0.0/
    ├── Jellyfin.Plugin.WatchBreakdown.dll
    └── meta.json
```

On Linux/Docker, make sure Jellyfin can read the folder:
```bash
sudo chown -R jellyfin:jellyfin /var/lib/jellyfin/plugins/WatchBreakdown_1.0.0.0
sudo chmod -R 755 /var/lib/jellyfin/plugins/WatchBreakdown_1.0.0.0
```

### 2. Restart Jellyfin

Restart your Jellyfin server or Docker container so it loads the new plugin.

### 3. Verify & Use

1. Refresh your Jellyfin Web browser tab (the plugin automatically strips stale `index.html` cache validators, though a quick reload loads the newly injected script).
2. Open **Dashboard → Watch Breakdown** in the left sidebar for the **All Media** and **By User** views (and **Settings** tab).
3. Browse any library, click the **More (`⋮`)** button on any Movie, TV Show, Season, or Episode, and click **Watch Breakdown** (right below **Media Info**).

---

## Troubleshooting

- **I don't see "Watch Breakdown" in the More (`⋮`) menu:**
  - Confirm you are signed in with a **Jellyfin Administrator** account (non-admin users never see the option).
  - Do a hard refresh (`Ctrl+F5`) once after installing.
  - If you serve `jellyfin-web` statically from Nginx/Caddy *instead of* letting Jellyfin serve `/web/index.html`, the Kestrel middleware won't see `index.html`—in that case, load `<your-jellyfin-url>/WatchBreakdown/client.js` via Jellyfin's **JavaScript Injector** / **File Transformation** plugin or Nginx `sub_filter`.
- **Plugin shows "Not Supported" in Dashboard → Plugins:**
  - Verify your server is running **Jellyfin 12.4.x** (.NET 10) for v1.1.0.0+, or **Jellyfin 10.11.x** (.NET 9) for v1.0.0.0.

---

## Building From Source & Running Tests

Requires **.NET 10 SDK**:

```powershell
dotnet restore Jellyfin.Plugin.WatchBreakdown.sln --configfile NuGet.Config
dotnet build Jellyfin.Plugin.WatchBreakdown/Jellyfin.Plugin.WatchBreakdown.csproj -c Release
dotnet test Jellyfin.Plugin.WatchBreakdown.Tests/Jellyfin.Plugin.WatchBreakdown.Tests.csproj -c Release
```
