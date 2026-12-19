# Terraria Items

A searchable, cross-linked database of every Terraria item. The data is synced from the [Official Terraria Wiki](https://terraria.wiki.gg/wiki/) and browsed in a static website that works offline.

- **Instant search** as you type: name, tooltip, category or item ID.
- **Type and Kind filters**: Type is the broad kind of item (weapon, tool, armor, furniture…); Kind narrows it (Broadswords, Yoyos, Pickaxes, Bullets, Paints…). Both are tidied from the wiki's lists: spellings differing only in capitals are merged, and categories about how an item is obtained are left to the How to get filter.
- **Recipes**: what an item is crafted from, what it is used to craft, and what it is a crafting station for. Recipe groups such as "Any Iron Bar" are expanded.
- **Related items**: taken from the wiki's own navboxes, e.g. Diamond Staff → Gem staves → Ruby Staff.
- **Drops**: which mobs drop an item (with chance, amount and Expert/Master-only drops), and which treasure bags, crates or chests contain it. Click a mob to see everything it drops; searching a mob's name lists its drops too.
- **How to get it**: a one-line summary on every item (sold by, crafted, dropped by, found in, fishing), vendor pages listing everything a town NPC sells with prices, and the wiki's how-to-obtain note for weapons.
- **Sorting** by damage, estimated DPS (damage × 60 ÷ use time), defense, sell value, best drop chance or progression.
- **Progression**: every item gets an estimated earliest stage (Pre-boss, Post-Skeletron, Early Hardmode, Post-Plantera …). Filter with *Available by* to see everything you can get at that point. The wiki doesn't record this, so it is worked out from drops, recipes, shops and fishing, starting from a table of bosses, events and key materials in `Linking/Progression.cs`.
- **Total raw materials**: crafted items show everything to gather for the full crafting tree (e.g. Terra Blade → 120 Chlorophyte Ore, 60 Hellstone, …), the stations needed, and the tree itself.
- **My list**: mark items ☆ Want and ○ Have. The *My list* page shows what you still need with a combined shopping list of raw materials. Saved in the browser.
- **Compare** up to 6 items side by side, with the best value in each row highlighted.
- **Armor sets**: each piece shows its set, total defense and set bonus; set pages list the materials for the whole set. **Group armor into sets** (sidebar) shows one Browse card per set instead of each piece; all filters and sorts still apply, and a set shows when any of its pieces matches.
- **Biome / event filter**: items dropped by mobs that live there, or fished there.
- **Fishing**: where each catch is found, its catch quality and conditions.
- **Updates page**: every sync is compared with the previous one. New game versions, added and removed items, and changed stats, tooltips, recipes, shops, drops and history notes are listed per sync (the last 60 syncs that changed something).
- **Shareable links**: *Copy link to these filters* gives a URL that opens the site with the same filters.
- **Best modifier** for weapons and tools, as stated on the item's wiki page (e.g. Blood Rain Bow → Unreal).
- **Versions**: filter by the Desktop version an item was introduced or changed in. The *What's new* page lists new and changed items for each update or patch, with the change notes.
- **Icons** are downloaded once and served locally. Every item links to its wiki page.
- **Unobtainable and removed items** are included and badged. They are hidden by default; turn on "Show unobtainable / removed" to see them.
- **Vanity items** (vanity clothing, vanity accessories and vanity sets) are hidden by default; untick "Hide vanity items" to see them. Banners (enemy and decorative) are hidden the same way by "Hide banners", and statues that do nothing when wired (the wiki's decorative and text statues) by "Hide decorative statues". "Hide coins" hides the four coins (Copper to Platinum). "Hide consumable weapons" (off by default) hides weapons that are used up, like Shuriken, throwing knives, javelins, grenades and bombs.

## Sharing it

```powershell
.\build-release.ps1          # sync from the wiki, export the site, zip it
.\build-release.ps1 -SkipSync # re-zip using the existing dataset
```

This produces `TerrariaItems-<date>.zip`. Whoever receives it unzips it and double-clicks `index.html`; nothing needs installing and no server is required. The same `dist/` folder can also be hosted as-is, e.g. on GitHub Pages.

## Hosting it with Docker (e.g. Unraid)

The Docker image serves the same website and keeps it up to date by itself: it syncs from the wiki when it first starts and then on a schedule (daily by default). Visitors always see a complete site; a new sync replaces it all at once when it has finished, and a failed or suspicious sync leaves the current data in place and is retried an hour later.

```sh
docker run -d --name terraria-items -p 8080:8080 \
  -v /mnt/user/appdata/terraria-items:/data \
  ghcr.io/jason2li/terraria-items:latest
```

Then open `http://<server>:8080`. Until the first sync has finished (about 30 minutes) the page shows its progress and refreshes by itself.

| Variable | Default | Meaning |
| --- | --- | --- |
| `SYNC_INTERVAL_HOURS` | `24` | Hours between syncs. `0` = only the first sync. Minimum 1. A random delay of up to 15 minutes is added so installs don't all hit the wiki at once. |
| `SYNC_MAX_DROP_PERCENT` | `10` | Reject a sync whose counts fall by more than this (see *Sanity check* below). |
| `PUID` / `PGID` | `99` / `100` | Owner of the files in `/data` (Unraid's `nobody:users`). The server runs as this user, not root. |
| `UMASK` | `022` | File creation mask. |
| `TZ` | UTC | Time zone for log times (Unraid sets this automatically). |

`/data` holds the dataset, icons, the wiki cache and `sync-report.txt` (about 30 MB). Other endpoints: `/api/status` (last sync, next sync, last error) and `/healthz` (used by the image's health check).

Build and run it locally with `docker build -t terraria-items .` To run the server without Docker: `dotnet run --project src/TerrariaItems.Server` (set `DATA_DIR`, `ASPNETCORE_HTTP_PORTS` and the variables above as environment variables).

### Publishing the image and listing it in Unraid Community Applications

1. Push this repository to GitHub as `terraria-items`. The workflow in `.github/workflows/docker.yml` runs the tests and publishes `ghcr.io/<you>/terraria-items` for amd64 and arm64 on every push to `main`. Tags like `v1.2.0` also publish `1.2.0` and `1.2`, and the image is rebuilt weekly to pick up security updates.
2. On GitHub, open the package's settings and set its visibility to **Public** (new packages are private).
3. Test the template in `unraid/terraria-items.xml` on your server by saving it as `/boot/config/plugins/dockerMan/templates-user/my-terraria-items.xml`, then *Docker → Add Container* and pick it from the template list.
4. To list it in Community Applications, follow the current submission instructions in the Community Applications support thread on the Unraid forums. You will need the GitHub repository holding the template and a support link (the repository's issues page works).

The image contains only the program; each installation downloads the wiki's data itself, under the wiki's CC BY-NC-SA 3.0 licence.

## Syncing yourself

Requires the .NET 10 SDK.

```powershell
dotnet run --project src/TerrariaItems.Sync -c Release -- all      # sync + export (default)
dotnet run --project src/TerrariaItems.Sync -c Release -- sync     # only refresh data/terraria-items.json
dotnet run --project src/TerrariaItems.Sync -c Release -- export   # only rebuild dist/ from the JSON
```

| Option | Meaning |
| --- | --- |
| `--data <dir>` | Data folder (default `./data`): the JSON dataset, icons, API cache and sync report |
| `--out <dir>` | Website output folder (default `./dist`) |
| `--cache-hours <n>` | Reuse cached wiki responses younger than *n* hours (default 12; `0` always refetches) |
| `--skip-icons` / `--refresh-icons` | Skip icon downloads, or re-download every icon |
| `--force` | Save the result even if it fails the sanity check (see below) |

The first sync downloads about 6,000 icons and takes about half an hour, because requests are throttled to be gentle on the wiki. Later syncs only download icons whose image changed and take a few minutes. Each run writes `data/sync-report.txt`, listing counts and any ingredients or stations that could not be matched to an item.

**Sanity check.** Before replacing the dataset, a sync compares itself with the previous one. If the number of items, recipes, icons, related groups or versions falls by more than 10%, the new result is saved to `data/terraria-items.rejected.json` instead and the old data is kept (exit code 2). This protects against the wiki changing its data layout. Use `--force` to accept the result anyway.

## How it works

| Data | Wiki source |
| --- | --- |
| Items and stats | Cargo table `Items` |
| Recipes (current, Desktop) | Cargo table `Recipes` (`legacy = 0`) |
| Version history | Cargo table `History` (`Desktop …` patches, English) |
| Version dates and names | *Desktop version history* page |
| Recipe groups ("Any Wood") | *Alternative crafting ingredients* page |
| Related items | Navbox templates in *Category:Navigational templates* |
| Drops | Cargo table `Drops` (Desktop rows only) |
| Mobs | Cargo table `NPCs` (variants with the same name are merged) |
| Vendors | `vendor:<NPC>` tags in the `Items` table |
| How to obtain (weapons) | Cargo table `Weapon_source` |
| Best modifier | `{{modifier\|key}}` on item pages + the sentences in *Template:Modifier/l10n* |
| Armor sets | `Items` rows without an item ID (set defense) + each set page's pieces and "full set grants" list |
| Fishing | The catch tables on the *Fishing catches* page |
| Progression | Estimated: see `Linking/Progression.cs` |
| Icons | `imageinfo` API for each item's sprite |

Some items share one wiki page, e.g. armor sets. For those, the item gets only the history notes that mention it by name. Short generic notes such as "Introduced." also count when the page covers only a few items. An item's *introduced* version is the earliest Desktop history entry saying it was introduced. When the wiki records none, the version is estimated from neighbouring item IDs (the game numbers items in release order) and shown as "est."; if that isn't possible either, the site shows "Version unknown".

```
src/TerrariaItems.Sync/       command-line tool (also the library the server uses)
  SyncRunner.cs  one full sync, plus the sanity check
  Wiki/          API client (throttling, retries, disk cache) and wikitext parsing
  Import/        one importer per wiki source, plus icon downloads
  Linking/       resolves names to item ids and builds the dataset; Progression (stages), ChangeTracker (Updates log)
  Data/          JSON read/write
  Export/        builds the site files and writes the static site
  site/          index.html, app.js, styles.css (vanilla JS, no build step)
src/TerrariaItems.Server/     web server for Docker: serves the site from memory, syncs on a schedule
docker/, Dockerfile           container image (runs as PUID:PGID)
unraid/                       Community Applications template and icon
tests/TerrariaItems.Tests/    dotnet test
```

Data and images © the Terraria Wiki contributors, licensed CC BY-NC-SA 3.0. Terraria © Re-Logic.
