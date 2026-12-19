/* Terraria Items — static single-page app. Data comes from data.js (window.TERRARIA_DATA). */
(function () {
  'use strict';

  const D = window.TERRARIA_DATA;
  const main = document.getElementById('main');
  if (!D) {
    main.innerHTML = '<div class="empty">data.js is missing. Run <code>TerrariaItems.Sync all</code> to build the site.</div>';
    return;
  }

  // ---------------------------------------------------------------- helpers
  const $ = (sel) => document.querySelector(sel);
  const ESC = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };
  const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ESC[c]);
  const PAGE_SIZE = 240;
  const STORAGE_KEY = 'terraria-items-filters-v1';

  // ---------------------------------------------------------------- indexes
  const items = D.items;
  const byId = new Map();

  // Combat classes: a weapon's damage type, plus armor and accessories whose tooltip boosts that class.
  const CLASSES = ['Melee', 'Ranged', 'Magic', 'Summon'];
  const CLASS_GEAR = {
    Melee: /\bmelee (damage|speed|critical|crit|knockback|weapons|attacks)\b|size of melee/i,
    Ranged: /\branged (damage|critical|crit|velocity)\b|\bammo\b|\barrow (damage|speed)|bullet damage/i,
    Magic: /\bmagic (damage|critical|crit)\b|\bmana\b/i,
    Summon: /\bsummon damage|\bminions?\b|\bsentr(y|ies)\b|\bwhip (range|speed)/i,
  };
  function itemClasses(it) {
    const found = new Set();
    const m = /\((Melee|Ranged|Magic|Summon)\)/.exec(it.stats.Damage || '');
    if (m) found.add(m[1]);
    if (it.types.includes('armor') || it.types.includes('accessory')) {
      for (const c of CLASSES) if (CLASS_GEAR[c].test(it.tooltip || '')) found.add(c);
    }
    return CLASSES.filter((c) => found.has(c));
  }

  // The wiki's item "categories" (listcat) mix how an item is obtained with what kind of thing it is, in
  // inconsistent capitals. "Kinds" keep only the second sort (Broadswords, Yoyos, Pickaxes…), merged by case.
  // The others are covered by How to get, Class, Type or "Show unobtainable".
  const NOT_A_KIND = new Set([
    'craftable items', 'drop items', 'plunder items', 'bag loot items', 'treasure bag loot items', 'loot items',
    'fished items', 'unobtainable items', 'melee weapons', 'ranged weapons', 'magic weapons', 'summon weapons',
    'weapon items', 'mechanism items', 'storage items', 'light source items', 'ammunition',
  ]);
  const KIND_NAMES = { buffs: 'Gives buffs', debuffs: 'Inflicts debuffs' };
  const capitalize = (s) => s.charAt(0).toUpperCase() + s.slice(1);
  function itemKinds(categories) {
    const kinds = new Set();
    for (const c of categories) {
      const key = String(c).split('|')[0].trim().toLowerCase(); // "souls|Light" → "souls"
      if (key && !NOT_A_KIND.has(key)) kinds.add(KIND_NAMES[key] || capitalize(key));
    }
    return [...kinds];
  }

  for (const it of items) {
    it.types = [...new Set((it.types || []).map((t) => String(t).toLowerCase()))]; // "light Source" = "light source"
    it.categories = it.categories || [];
    it.kinds = itemKinds(it.categories);
    it.tags = it.tags || [];
    it.history = it.history || [];
    it.related = it.related || [];
    it.stats = it.stats || {};
    it.hidden = !!(it.unobtainable || it.removed);
    // Enemy banners and decorative banners (Red Banner, Dungeon banners): all furniture named "… Banner".
    it.banner = / Banner$/.test(it.name) && it.types.includes('furniture');
    // Weapons used up on use: Shuriken, Bone Throwing Knife, Javelin, Grenade, Bomb…
    it.consumableWeapon = it.types.includes('weapon') && /^yes/i.test(it.stats.Consumable || '');
    it.classes = itemClasses(it);
    it.soldBy = it.soldBy || [];
    // "23 (Magic)" → 23, for sorting by damage.
    const dmg = parseFloat(String(it.stats.Damage || '').replace(/,/g, ''));
    it.damage = Number.isFinite(dmg) ? dmg : null;
    it.searchName = it.name.toLowerCase();
    it.searchExtra = [it.internalName, it.tooltip, it.classes.join(' '), it.types.join(' '), it.categories.join(' '), it.tags.join(' '), it.page]
      .filter(Boolean).join(' ').toLowerCase();
    byId.set(it.id, it);
  }

  const versions = D.versions || [];
  const versionById = new Map(versions.map((v) => [v.id, v]));
  for (const it of items) {
    const v = it.introduced && versionById.get(it.introduced);
    it.introOrder = v ? v.order : -1;
  }

  // Update lines (1.2, 1.3, 1.4.4 …), newest first, each with its patches.
  const lineMap = new Map();
  for (const v of versions) {
    if (!lineMap.has(v.line)) lineMap.set(v.line, { id: v.line, versions: [] });
    lineMap.get(v.line).versions.push(v);
  }
  const lines = [...lineMap.values()];
  for (const l of lines) {
    l.versions.sort((a, b) => a.order - b.order);
    const base = versionById.get(l.id) || l.versions[0];
    l.name = base && base.name && base.name !== 'Hotfixes' ? base.name : '';
    l.released = l.versions[0].released || '';
    l.maxOrder = l.versions[l.versions.length - 1].order;
  }
  lines.sort((a, b) => b.maxOrder - a.maxOrder);

  const recipeGroups = D.recipeGroups || {};
  const groupsById = new Map((D.relatedGroups || []).map((g) => [g.id, g]));
  const recipesByResult = new Map();
  const usedIn = new Map(); // item id -> [{recipe, qty, via}]
  const stationFor = new Map(); // item id -> [recipe]
  const push = (map, key, val) => { if (!map.has(key)) map.set(key, []); map.get(key).push(val); };

  for (const r of D.recipes || []) {
    r.stations = r.stations || [];
    r.ingredients = r.ingredients || [];
    push(recipesByResult, r.result, r);
    for (const ing of r.ingredients) {
      if (ing.group) {
        for (const id of recipeGroups[ing.name] || []) push(usedIn, id, { recipe: r, qty: ing.qty, via: ing.name });
      } else if (ing.item != null) {
        push(usedIn, ing.item, { recipe: r, qty: ing.qty });
      }
    }
    for (const st of r.stations) for (const id of st.items || []) push(stationFor, id, r);
  }

  // Drops: mob → items, item → mobs and containers (treasure bags, crates, chests).
  const npcByName = new Map((D.npcs || []).map((n) => [n.name, n]));
  const dropsByItem = new Map();
  const dropsByNpc = new Map();
  const dropsBySource = new Map();
  for (const d of D.drops || []) {
    d.modes = d.modes || [];
    push(dropsByItem, d.item, d);
    if (d.npc) push(dropsByNpc, d.npc, d);
    if (d.sourceItem != null) push(dropsBySource, d.sourceItem, d);
  }
  // Vendors: town NPC → items they sell.
  const soldByNpc = new Map();
  for (const it of items) for (const v of it.soldBy) push(soldByNpc, v, it.id);
  // Typing a mob's name also finds what it drops; a vendor's name finds what they sell.
  for (const it of items) if (it.soldBy.length) it.searchExtra += ' ' + it.soldBy.join(' ').toLowerCase();
  for (const [id, list] of dropsByItem) {
    const it = byId.get(id);
    const names = [...new Set(list.map((d) => d.npc).filter(Boolean))];
    if (it && names.length) it.searchExtra += ' ' + names.join(' ').toLowerCase();
  }
  // Fishing: item → the catch tables it appears in.
  const fishingByItem = new Map();
  for (const f of D.fishing || []) { f.heights = f.heights || []; f.conditions = f.conditions || []; push(fishingByItem, f.item, f); }

  // Armor sets: piece → sets it belongs to.
  const armorSets = (D.armorSets || []).map((s) => Object.assign(s, { bonus: s.bonus || [] }));
  const setByName = new Map(armorSets.map((s) => [s.name, s]));
  const setsByPiece = new Map();
  for (const s of armorSets) for (const id of s.pieces) push(setsByPiece, id, s);

  // Progression stages (estimated by the sync).
  const stages = D.stages || [];
  const stageName = (i) => (i != null && stages[i] ? stages[i].name : '');

  // Biomes and events, from the environments of the mobs that drop an item and the fishing tables it is in.
  const FISHING_POOL_BIOME = { 'Glowing Mushroom biome': 'Glowing Mushroom', 'Pure biome': 'Forest', Hallow: 'Hallow' };
  const NOT_A_BIOME = new Set(['Valid house', 'Junk', 'Crate', 'Rare items', 'Enemy', 'Truffle Worm', 'Quest fish (Remix)', 'Lava', 'Honey', 'Surface', 'Day', 'Night', 'Rain', 'Windy Day']);
  function biomeName(raw) {
    let b = String(raw || '').trim().replace(/^The /, '').replace(/ \(biome\)$/, '').replace(/ biome$/, '');
    if (b === 'Ice') b = 'Snow';
    return b;
  }
  const npcBiomes = (n) => (n && n.environment ? n.environment.split(/[\/+]/).map(biomeName).filter((b) => b && !NOT_A_BIOME.has(b)) : []);

  // How each item can be obtained, for the "How to get" filter; numbers for sorting.
  const num = (v) => { const n = parseFloat(String(v == null ? '' : v).replace(/,/g, '')); return Number.isFinite(n) ? n : null; };
  for (const it of items) {
    const drops = dropsByItem.get(it.id) || [];
    const fish = fishingByItem.get(it.id) || [];
    it.sources = [];
    if (recipesByResult.has(it.id)) it.sources.push('crafted');
    if (drops.some((d) => d.npc)) it.sources.push('dropped');
    if (drops.some((d) => !d.npc)) it.sources.push('found');
    if (it.soldBy.length) it.sources.push('sold');
    if (fish.length || it.tags.some((t) => /^fished$/i.test(t))) it.sources.push('fished');
    const biomes = new Set();
    for (const d of drops) if (d.npc) for (const b of npcBiomes(npcByName.get(d.npc))) biomes.add(b);
    for (const f of fish) { const b = FISHING_POOL_BIOME[f.pool] || biomeName(f.pool); if (!NOT_A_BIOME.has(f.pool) && !NOT_A_BIOME.has(b)) biomes.add(b); }
    it.biomes = [...biomes];
    // The wiki misses the Hardmode flag on a few items (Enchanted Pixie Dust). When an item's only sources are
    // mobs that appear in Hardmode, or drops gated behind a Hardmode boss, it is Hardmode too. Items with any
    // other source are left alone: world-found sources (Dungeon shelves, chests) are missing from the data.
    const crafts = (recipesByResult.get(it.id) || []).some((r) => !r.stations.some((st) => /Shimmer|Extractinator/i.test(st.name)));
    if (!it.hardmode && drops.length && !fish.length && !it.soldBy.length && !crafts &&
        drops.every((d) => d.npc && ((npcByName.get(d.npc) || {}).stage >= 4 || /only after .*(mechanical boss|plantera|golem|moon lord)/i.test(d.note || '')))) {
      it.hardmode = true;
    }
    it.useTime = num(it.stats['Use time']);
    it.dps = it.damage != null && it.useTime ? Math.round((it.damage * 60) / it.useTime) : null;
    it.defense = num(it.stats.Defense);
    const chances = drops.map((d) => d.chance).filter((c) => c != null);
    it.bestChance = chances.length ? Math.max(...chances) : null;
    if (armorSets.length && setsByPiece.has(it.id)) it.searchExtra += ' ' + setsByPiece.get(it.id).map((s) => s.name).join(' ').toLowerCase();
  }
  // One sortable row per armor set, for "Group armor into sets" on the Browse page.
  // Sort values come from the set's pieces: total defense, latest stage, newest piece, best price/odds.
  const max = (vals) => { const v = vals.filter((x) => x != null); return v.length ? Math.max(...v) : null; };
  const setRows = new Map();
  for (const s of armorSets) {
    const pieces = s.pieces.map((id) => byId.get(id)).filter(Boolean);
    if (!pieces.length) continue;
    // "Adamantite Headgear 32 / Adamantite Helmet 50" → 50; "4 (3+1)" → 4.
    const listed = (String(s.defense || '').replace(/\([^)]*\)/g, '').match(/\d+/g) || []).map(Number);
    // Short summary for the card: the bonus lines other than defense (already shown), or
    // the number of helmet variants. The wiki's prose fallback is too long for a card.
    const variants = s.bonus.filter((l) => /:$/.test(l)).length;
    const perks = s.bonus.filter((l) => !/:$/.test(l) && !/^\+\s*[\d,]*\s*defense\b/i.test(l) && l.length < 80).map((l) => l.replace(/\s*\([^)]*\)/g, ''));
    const firstBonus = variants > 1 ? `Bonus depends on the headpiece (${variants} variants)` : perks.join(' · ');
    setRows.set(s, {
      isSet: true, set: s, name: s.name, searchName: s.name.toLowerCase(), searchExtra: '',
      id: Math.min(...pieces.map((p) => p.id)), icon: pieces[0].icon,
      rarity: max(pieces.map((p) => p.rarity)),
      damage: null, dps: null,
      defense: listed.length ? Math.max(...listed) : max(pieces.map((p) => p.defense)) != null ? pieces.reduce((t, p) => t + (p.defense || 0), 0) : null,
      sell: max(pieces.map((p) => p.sell)),
      bestChance: max(pieces.map((p) => p.bestChance)),
      stage: max(pieces.map((p) => p.stage)),
      introOrder: max(pieces.map((p) => p.introOrder)) ?? -1,
      bonusLine: firstBonus, pieceCount: pieces.length,
    });
  }

  const byChance = (a, b) => (b.chance ?? -1) - (a.chance ?? -1);
  const allBiomes = (() => {
    const counts = new Map();
    for (const it of items) for (const b of it.biomes) counts.set(b, (counts.get(b) || 0) + 1);
    return [...counts.entries()].filter(([, c]) => c >= 3).sort((a, b) => a[0].localeCompare(b[0]));
  })();

  // ---------------------------------------------------------------- crafting trees
  /**
   * Recipes that make real progress: no Shimmer or Extractinator conversions, and no recipe that can be undone
   * (Stone Block ↔ Stone Wall). Used to expand an item into its raw materials.
   */
  const treeRecipes = (() => {
    const ok = (r) => !r.stations.some((st) => /Shimmer|Extractinator/i.test(st.name));
    const made = new Set();
    for (const r of D.recipes || []) if (ok(r)) for (const i of r.ingredients) if (i.item != null) made.add(i.item + '>' + r.result);
    const map = new Map();
    for (const r of D.recipes || []) {
      if (!ok(r) || r.ingredients.some((i) => i.item != null && made.has(r.result + '>' + i.item))) continue;
      push(map, r.result, r);
    }
    // Prefer the recipe reachable earliest, then the one with the fewest ingredients.
    const stageOf = (r) => Math.max(0, ...r.ingredients.map((i) => (i.item != null && byId.get(i.item) ? byId.get(i.item).stage ?? 0 : 0)));
    for (const list of map.values()) list.sort((a, b) => stageOf(a) - stageOf(b) || a.ingredients.length - b.ingredients.length);
    return map;
  })();

  // Crafted items whose every recipe needs a Hardmode ingredient or station (Jungle Juice needs a Life Fruit) are
  // Hardmode too, when crafting is their only source. Repeated so it carries through chains of recipes.
  (() => {
    const hm = (id) => byId.has(id) && byId.get(id).hardmode;
    const hardIngredient = (ing) => (ing.group ? (recipeGroups[ing.name] || []).length > 0 && recipeGroups[ing.name].every(hm) : ing.item != null && hm(ing.item));
    const hardStation = (st) => (st.items || []).length > 0 && st.items.every(hm);
    for (let changed = true; changed;) {
      changed = false;
      for (const [id, list] of treeRecipes) {
        const it = byId.get(id);
        if (!it || it.hardmode || it.soldBy.length || dropsByItem.has(id) || fishingByItem.has(id)) continue;
        if (list.every((r) => r.ingredients.some(hardIngredient) || r.stations.some(hardStation))) { it.hardmode = true; changed = true; }
      }
    }
  })();

  /**
   * Expands items into what has to be gathered: { tree, raw: Map(key → {id|group, qty}), stations: Map(name → ids) }.
   * want: [{ id, qty }]. Items in stopAt (e.g. ones the player already has) are not expanded.
   */
  /**
   * When two recipes for the same item differ only by swapping ingredients of the same quantities
   * (10 Demonite Bar + 5 Shadow Scale vs 10 Crimtane Bar + 5 Tissue Sample), returns the pairs
   * [[chosen id, alternative id], …]; otherwise null.
   */
  function recipeSwaps(r1, r2) {
    if (r1.ingredients.length !== r2.ingredients.length || (r1.amount || 1) !== (r2.amount || 1)) return null;
    const key = (i) => (i.item != null ? 'i' + i.item : 'n' + i.name) + 'x' + i.qty;
    const k1 = new Set(r1.ingredients.map(key));
    const k2 = new Set(r2.ingredients.map(key));
    const a = r1.ingredients.filter((i) => !k2.has(key(i)));
    const b = r2.ingredients.filter((i) => !k1.has(key(i)));
    if (!a.length || a.length !== b.length || [...a, ...b].some((i) => i.item == null)) return null;
    const qa = a.map((i) => i.qty).sort((x, y) => x - y);
    const qb = b.map((i) => i.qty).sort((x, y) => x - y);
    if (qa.some((q, n) => q !== qb[n] || q === qa[n + 1])) return null; // quantities must pair up one-to-one
    return a.map((i) => [i.item, b.find((j) => j.qty === i.qty).item]);
  }

  function craftPlan(want, stopAt) {
    const raw = new Map();
    const stations = new Map();
    const otherWays = new Set(); // items whose other recipes aren't simple swaps (listed separately)
    const stationAlts = new Set(); // "Demon Altar\nCrimson Altar"
    const rawAlts = new Map(); // raw item id → Set of item ids that can be gathered instead
    const isRaw = (id) => (stopAt && stopAt.has(id)) || !(treeRecipes.get(id) || []).length;
    // Follows a swap (Demonite Bar → Crimtane Bar) down to the raw materials (Demonite Ore → Crimtane Ore).
    function swapToRaw(a, b, depth) {
      if (isRaw(a)) return [[a, b]];
      const ra = treeRecipes.get(a)[0];
      const rb = (treeRecipes.get(b) || [])[0];
      const sw = rb && depth < 6 ? recipeSwaps(ra, rb) : null;
      return sw ? sw.flatMap(([x, y]) => swapToRaw(x, y, depth + 1)) : [];
    }
    const addRaw = (key, entry, qty) => {
      if (!raw.has(key)) raw.set(key, Object.assign({ qty: 0 }, entry));
      raw.get(key).qty += qty;
    };
    function expand(id, qty, path) {
      const recipe = !stopAt || !stopAt.has(id) ? (treeRecipes.get(id) || [])[0] : null;
      const node = { id, qty, children: [], recipe };
      if (!recipe || path.has(id)) { addRaw('i' + id, { id }, qty); node.recipe = null; return node; }
      const crafts = Math.ceil(qty / (recipe.amount || 1));
      node.crafts = crafts;
      for (const st of recipe.stations) if (!stations.has(st.name)) stations.set(st.name, st.items || []);
      const next = new Set(path).add(id);
      // Other recipes that only swap ingredients (Corruption vs Crimson materials) are shown as "or".
      const swaps = new Map();
      for (const other of treeRecipes.get(id).slice(1)) {
        const sw = recipeSwaps(recipe, other);
        if (!sw || sw.some(([, b]) => !byId.has(b))) { otherWays.add(id); continue; }
        for (const [x, y] of sw) {
          if (!swaps.has(x)) swaps.set(x, new Set());
          swaps.get(x).add(y);
          for (const [a, b] of swapToRaw(x, y, 0)) {
            if (!rawAlts.has(a)) rawAlts.set(a, new Set());
            rawAlts.get(a).add(b);
          }
        }
        // Demon Altar vs Crimson Altar: one station swapped for another.
        const mine = recipe.stations.filter((x) => !other.stations.some((y) => y.name === x.name));
        const theirs = other.stations.filter((y) => !recipe.stations.some((x) => x.name === y.name));
        if (mine.length === 1 && theirs.length === 1) stationAlts.add(mine[0].name + '\n' + theirs[0].name);
      }
      for (const ing of recipe.ingredients) {
        const need = ing.qty * crafts;
        if (ing.group) { addRaw('g' + ing.name, { group: ing.name }, need); node.children.push({ group: ing.name, qty: need, children: [] }); }
        else if (ing.item != null && byId.has(ing.item)) { const child = expand(ing.item, need, next); if (swaps.has(ing.item)) child.alts = [...swaps.get(ing.item)]; node.children.push(child); }
        else { addRaw('n' + ing.name, { name: ing.name }, need); node.children.push({ name: ing.name, qty: need, children: [] }); }
      }
      return node;
    }
    const tree = want.map((w) => expand(w.id, w.qty, new Set()));
    for (const r of raw.values()) if (r.id != null && rawAlts.has(r.id)) r.alts = [...rawAlts.get(r.id)].filter((b) => b !== r.id);
    const altStations = new Map();
    for (const pair of stationAlts) { const [a, b] = pair.split('\n'); if (!stations.has(b)) { if (!altStations.has(a)) altStations.set(a, []); altStations.get(a).push(b); } }
    return { tree, raw, stations, altStations, otherWays: [...otherWays] };
  }

  // Filter dropdown values.
  const allTypes = [...new Set(items.flatMap((i) => i.types))].sort((a, b) => a.localeCompare(b));
  const allKinds = [...new Set(items.flatMap((i) => i.kinds))].sort((a, b) => a.localeCompare(b));

  // ---------------------------------------------------------------- state
  const defaults = { q: '', vmode: 'any', version: '', type: '', category: '', mode: '', cls: [], source: [], stage: '', biome: '', list: '', craft: '', sort: 'relevance', showHidden: false, hideVanity: true, hideBanners: true, hideStatues: true, hideCoins: true, hideThrowables: false, groupSets: false };
  const state = Object.assign({}, defaults, loadState(), { limit: PAGE_SIZE });
  // cls is a list of classes; older saved filters stored a single string.
  if (!Array.isArray(state.cls)) state.cls = state.cls ? [String(state.cls)] : [];
  if (!Array.isArray(state.source)) state.source = [];

  // ---------------------------------------------------------------- my list & compare (saved in the browser)
  const LIST_KEY = 'terraria-items-list-v1';
  const COMPARE_KEY = 'terraria-items-compare-v1';
  const MAX_COMPARE = 6;
  function loadJson(key, fallback) { try { return JSON.parse(localStorage.getItem(key)) || fallback; } catch (e) { return fallback; } }
  function saveJson(key, value) { try { localStorage.setItem(key, JSON.stringify(value)); } catch (e) { /* unavailable on some file:// pages */ } }
  const myList = (() => {
    const saved = loadJson(LIST_KEY, {});
    return { want: new Set((saved.want || []).filter((id) => byId.has(id))), have: new Set((saved.have || []).filter((id) => byId.has(id))) };
  })();
  const saveList = () => saveJson(LIST_KEY, { want: [...myList.want], have: [...myList.have] });
  let compareIds = loadJson(COMPARE_KEY, []).filter((id) => byId.has(id)).slice(0, MAX_COMPARE);
  const saveCompare = () => saveJson(COMPARE_KEY, compareIds);
  let listHash = '#/';
  let currentRoute = null;
  let listDirty = false; // list state changed while the detail panel was open

  function loadState() {
    try { return JSON.parse(localStorage.getItem(STORAGE_KEY)) || {}; } catch (e) { return {}; }
  }
  function saveState() {
    try {
      const { limit, ...rest } = state;
      localStorage.setItem(STORAGE_KEY, JSON.stringify(rest));
    } catch (e) { /* storage may be unavailable on file:// in some browsers */ }
  }

  // ---------------------------------------------------------------- version selection
  /** "line:1.4.4" or "v:1.4.4.9" → { label, ids:Set, maxOrder } */
  function resolveVersionSel(sel) {
    if (!sel) return null;
    const [kind, id] = [sel.slice(0, sel.indexOf(':')), sel.slice(sel.indexOf(':') + 1)];
    if (kind === 'line' && lineMap.has(id)) {
      const l = lineMap.get(id);
      return { kind, id, label: id + (l.name ? ' — ' + l.name : ''), ids: new Set(l.versions.map((v) => v.id)), maxOrder: l.maxOrder, line: l };
    }
    const v = versionById.get(id);
    if (!v) return null;
    return { kind: 'v', id, label: v.id + (v.name ? ' — ' + v.name : ''), ids: new Set([v.id]), maxOrder: v.order, version: v, line: lineMap.get(v.line) };
  }

  /**
   * With counts (from versionCounts), versions and lines without a matching item are left out
   * and each option shows how many items match.
   */
  function versionOptionsHtml(selected, counts) {
    const n = (map, key) => (counts ? map.get(key) || 0 : null);
    const suffix = (c) => (c == null ? '' : ` (${c.toLocaleString()})`);
    return lines.map((l) => {
      const lineCount = n(counts && counts.byLine, l.id);
      if (lineCount === 0) return '';
      const opts = [`<option value="line:${esc(l.id)}"${selected === 'line:' + l.id ? ' selected' : ''}>${esc(l.id)} — all${l.name ? ', ' + esc(l.name) : ''}${suffix(lineCount)}</option>`];
      for (const v of [...l.versions].reverse()) {
        const c = n(counts && counts.byVersion, v.id);
        if (c === 0) continue;
        const val = 'v:' + v.id;
        opts.push(`<option value="${esc(val)}"${selected === val ? ' selected' : ''}>&nbsp;&nbsp;${esc(v.id)}${v.released ? ' · ' + esc(v.released) : ''}${suffix(c)}</option>`);
      }
      return `<optgroup label="${esc(l.id)}${l.name ? ' – ' + esc(l.name) : ''}">${opts.join('')}</optgroup>`;
    }).join('');
  }

  /**
   * How many items each version and update line would show in the given version mode.
   * The other sidebar filters apply; the search text doesn't, so the list doesn't shift while typing.
   */
  function versionCounts(mode) {
    if (mode === 'any') return null;
    const byVersion = new Map();
    const byLine = new Map();
    const inc = (map, key) => map.set(key, (map.get(key) || 0) + 1);
    const pool = filteredItems({ ignoreVersion: true, ignoreSearch: true });
    if (mode === 'in') {
      for (const it of pool) {
        const v = it.introduced && versionById.get(it.introduced);
        if (v) { inc(byVersion, v.id); inc(byLine, v.line); }
      }
    } else if (mode === 'changed') {
      for (const it of pool) {
        const seenVersions = new Set();
        const seenLines = new Set();
        for (const h of it.history) {
          const v = versionById.get(h.version);
          if (v) { seenVersions.add(v.id); seenLines.add(v.line); }
        }
        for (const id of seenVersions) inc(byVersion, id);
        for (const id of seenLines) inc(byLine, id);
      }
    } else if (mode === 'upto') {
      const perOrder = new Map();
      for (const it of pool) if (it.introOrder >= 0) inc(perOrder, it.introOrder);
      let total = 0;
      for (const v of [...versions].sort((a, b) => a.order - b.order)) {
        total += perOrder.get(v.order) || 0;
        byVersion.set(v.id, total);
      }
      for (const l of lines) byLine.set(l.id, byVersion.get(l.versions[l.versions.length - 1].id) || 0);
    }
    return { byVersion, byLine };
  }

  /** Rebuilds the sidebar's version list for the current mode and filters, keeping a valid selection. */
  function refreshVersionOptions() {
    const select = $('#f-version');
    select.innerHTML = versionOptionsHtml(state.version, versionCounts(state.vmode));
    const values = [...select.options].map((o) => o.value);
    if (values.length && !values.includes(state.version)) state.version = values[0];
  }

  // ---------------------------------------------------------------- search & filter
  function tokenize(q) { return q.toLowerCase().trim().split(/\s+/).filter(Boolean); }

  function wordStart(text, token) {
    let idx = text.indexOf(token);
    while (idx !== -1) {
      if (idx === 0 || /[\s\-'(]/.test(text[idx - 1])) return true;
      idx = text.indexOf(token, idx + 1);
    }
    return false;
  }

  function score(it, q, tokens) {
    if (!tokens.length) return 1;
    const n = it.searchName;
    if (String(it.id) === q) return 1000;
    if (n === q) return 900;
    if (n.startsWith(q)) return 800 - n.length / 100;
    if (tokens.every((t) => n.includes(t))) {
      return (tokens.every((t) => wordStart(n, t)) ? 700 : (n.includes(q) ? 600 : 500)) - n.length / 100;
    }
    if (tokens.every((t) => n.includes(t) || it.searchExtra.includes(t))) return 100;
    return 0;
  }

  /**
   * Replaces matching armor pieces with one row per set. A set shows when any of its pieces
   * passed the filters; `matched` lists those pieces.
   */
  function groupIntoSets(out, q, tokens) {
    const groups = new Map();
    const rest = [];
    for (const x of out) {
      const sets = (setsByPiece.get(x.it.id) || []).filter((s) => setRows.has(s) && !(state.hideVanity && s.vanity));
      if (!sets.length) { rest.push(x); continue; }
      for (const s of sets) {
        let g = groups.get(s);
        if (!g) groups.set(s, (g = { s: 0, matched: [] }));
        g.matched.push(x.it.id);
        g.s = Math.max(g.s, x.s);
      }
    }
    for (const [s, g] of groups) {
      const row = setRows.get(s);
      rest.push({ it: Object.assign({}, row, { matched: g.matched }), s: Math.max(g.s, tokens.length ? score(row, q, tokens) : 0) });
    }
    return rest;
  }

  function filteredItems(opts) {
    const q = opts && opts.ignoreSearch ? '' : state.q.toLowerCase().trim();
    const tokens = tokenize(q);
    const vsel = opts && opts.ignoreVersion ? null : (state.vmode !== 'any' ? resolveVersionSel(state.version) : null);
    let out = [];
    for (const it of items) {
      if (opts && opts.onlyHidden ? !it.hidden : (!state.showHidden && it.hidden)) continue;
      if (state.hideVanity && it.types.includes('vanity')) continue;
      if (state.hideBanners && it.banner) continue;
      if (state.hideStatues && it.decorativeStatue) continue;
      if (state.hideCoins && it.categories.includes('coins')) continue;
      if (state.hideThrowables && it.consumableWeapon) continue;
      if (state.type && !it.types.includes(state.type)) continue;
      if (state.category && !it.kinds.includes(state.category)) continue;
      if (state.cls.length && !state.cls.some((c) => it.classes.includes(c))) continue;
      if (state.source.length && !state.source.some((s) => it.sources.includes(s))) continue;
      if (state.stage !== '' && !(it.stage != null && it.stage <= Number(state.stage))) continue;
      if (state.biome && !it.biomes.includes(state.biome)) continue;
      if (state.list === 'want' && !myList.want.has(it.id)) continue;
      if (state.list === 'have' && !myList.have.has(it.id)) continue;
      if (state.list === 'need' && (!myList.want.has(it.id) || myList.have.has(it.id))) continue;
      if (state.mode === 'hm' && !it.hardmode) continue;
      if (state.mode === 'pre' && it.hardmode) continue;
      if (state.craft === 'craftable' && !recipesByResult.has(it.id)) continue;
      if (state.craft === 'ingredient' && !usedIn.has(it.id)) continue;
      if (state.craft === 'station' && !stationFor.has(it.id)) continue;
      if (vsel) {
        if (state.vmode === 'in' && !vsel.ids.has(it.introduced)) continue;
        if (state.vmode === 'upto' && (it.introOrder < 0 || it.introOrder > vsel.maxOrder)) continue;
        if (state.vmode === 'changed' && !it.history.some((h) => vsel.ids.has(h.version))) continue;
      }
      const s = score(it, q, tokens);
      if (s > 0) out.push({ it, s });
    }
    if (opts && opts.groupSets) out = groupIntoSets(out, q, tokens);
    const byName = (a, b) => a.it.name.localeCompare(b.it.name) || a.it.id - b.it.id;
    const sorters = {
      relevance: (a, b) => b.s - a.s || byName(a, b),
      name: byName,
      id: (a, b) => a.it.id - b.it.id,
      rarity: (a, b) => (b.it.rarity ?? -99) - (a.it.rarity ?? -99) || byName(a, b),
      damage: (a, b) => (b.it.damage ?? -1) - (a.it.damage ?? -1) || byName(a, b),
      dps: (a, b) => (b.it.dps ?? -1) - (a.it.dps ?? -1) || byName(a, b),
      defense: (a, b) => (b.it.defense ?? -1) - (a.it.defense ?? -1) || byName(a, b),
      sell: (a, b) => (b.it.sell ?? -1) - (a.it.sell ?? -1) || byName(a, b),
      chance: (a, b) => (b.it.bestChance ?? -1) - (a.it.bestChance ?? -1) || byName(a, b),
      stage: (a, b) => (a.it.stage ?? 99) - (b.it.stage ?? 99) || byName(a, b),
      version: (a, b) => b.it.introOrder - a.it.introOrder || byName(a, b),
    };
    out.sort(sorters[state.sort] || sorters.relevance);
    return out.map((x) => x.it);
  }

  // ---------------------------------------------------------------- rendering pieces
  const rarityClass = (it) => (it && it.rarity != null ? 'r-' + it.rarity : '');
  const RARITY_NAMES = {
    '-13': 'Master', '-12': 'Expert (Rainbow)', '-11': 'Quest (Amber)', '-1': 'Gray', 0: 'White', 1: 'Blue', 2: 'Green',
    3: 'Orange', 4: 'Light Red', 5: 'Pink', 6: 'Light Purple', 7: 'Lime', 8: 'Yellow', 9: 'Cyan', 10: 'Red', 11: 'Purple',
  };

  function iconImg(it, size) {
    if (!it || !it.icon) return `<span style="width:${size}px;height:${size}px;display:inline-block"></span>`;
    return `<img class="icon" loading="lazy" src="${esc(it.icon)}" alt="" style="max-width:${size}px;max-height:${size}px">`;
  }

  function badges(it) {
    let b = '';
    if (it.hardmode) b += '<span class="badge hm">Hardmode</span>';
    if (it.removed) b += '<span class="badge warn">Removed</span>';
    else if (it.unobtainable) b += '<span class="badge warn">Unobtainable</span>';
    return b;
  }

  /** The value being sorted on, shown on each card. */
  function sortNote(it) {
    switch (state.sort) {
      case 'damage': return it.damage != null ? it.damage + ' damage' : '';
      case 'dps': return it.dps != null ? '~' + it.dps + ' DPS' : '';
      case 'defense': return it.defense != null ? it.defense + ' defense' : '';
      case 'sell': return it.sell != null ? 'sells for ' + coinText(it.sell) : '';
      case 'chance': return it.bestChance != null ? 'best drop ' + it.bestChance + '%' : '';
      case 'stage': return stageName(it.stage);
      default: return '';
    }
  }

  function card(it, sub) {
    const subtitle = sub != null ? sub : [
      sortNote(it),
      it.types.slice(0, 2).join(', '),
      it.introduced ? 'v' + it.introduced + (it.introducedEstimated ? ' (est.)' : '') : '',
    ].filter(Boolean).join(' · ');
    return `<a class="card" href="#/item/${it.id}" title="${esc(it.name)}">
      <span class="icon-box">${iconImg(it, 40)}</span>
      <span class="text"><div class="name ${rarityClass(it)}">${esc(it.name)}</div><div class="sub">${esc(subtitle)}${it.hidden ? ' · ' + (it.removed ? 'removed' : 'unobtainable') : ''}</div></span>
    </a>`;
  }

  /** A Browse card for a whole armor set (see groupIntoSets). */
  function setCard(row) {
    const s = row.set;
    const note = sortNote(row);
    const sub = [
      note,
      s.vanity ? 'Vanity set' : '',
      row.defense != null && state.sort !== 'defense' ? row.defense + ' defense' : '',
      row.stage != null && state.sort !== 'stage' ? stageName(row.stage) : '',
    ].filter(Boolean).join(' · ');
    const partial = row.matched && row.matched.length < row.pieceCount
      ? `${row.matched.length} of ${row.pieceCount} pieces match: ${row.matched.map((id) => byId.get(id).name).join(', ')}` : '';
    const title = [s.name, s.bonus.join('\n'), partial].filter(Boolean).join('\n\n');
    return `<a class="card set-card" href="#/set/${encodeURIComponent(s.name)}" title="${esc(title)}">
      <span class="icon-box">${iconImg(row, 40)}</span>
      <span class="text"><div class="name ${rarityClass(row)}">${esc(s.name)}</div><div class="sub">${esc(sub)}</div>${row.bonusLine ? `<div class="sub bonus">${esc(row.bonusLine)}</div>` : ''}${partial ? `<div class="sub partial">${row.matched.length} of ${row.pieceCount} pieces match</div>` : ''}</span>
    </a>`;
  }

  function chip(id, extra) {
    const it = byId.get(id);
    if (!it) return '';
    return `<a class="chip" href="#/item/${it.id}" title="${esc(it.name)}">${iconImg(it, 24)}<span class="${rarityClass(it)}">${esc(it.name)}</span>${extra || ''}</a>`;
  }

  const npcHref = (name) => '#/npc/' + encodeURIComponent(name);

  function npcImg(n, size) {
    if (!n || !n.icon) return `<span style="width:${size}px;height:${size}px;display:inline-block"></span>`;
    return `<img class="icon" loading="lazy" src="${esc(n.icon)}" alt="" style="max-width:${size}px;max-height:${size}px">`;
  }

  function npcChip(name, extra) {
    const n = npcByName.get(name);
    return `<a class="chip npc" href="${npcHref(name)}" title="${esc(name)} — see everything it drops">${npcImg(n, 24)}<span>${esc(name)}</span>${extra || ''}</a>`;
  }

  /** "6 drops", "sells 24", or both. */
  function mobSummary(name) {
    const d = (dropsByNpc.get(name) || []).length;
    const s = (soldByNpc.get(name) || []).length;
    return [d ? `${d} drop${d === 1 ? '' : 's'}` : '', s ? `sells ${s}` : ''].filter(Boolean).join(', ');
  }

  const MODE_NAMES = { normal: 'Classic', expert: 'Expert', master: 'Master' };

  /** Rate, amount, difficulty modes and condition for one drop. */
  function dropInfo(d) {
    return (d.quantity ? `<span class="qty">×${esc(d.quantity)}</span>` : '') +
      (d.rate ? `<span class="rate">${esc(d.rate)}</span>` : '') +
      d.modes.map((m) => `<span class="badge mode-${esc(m)}" title="Only in ${esc(MODE_NAMES[m] || m)} mode${d.modes.length > 1 ? ' (and the others listed)' : ''}">${esc(MODE_NAMES[m] || m)}</span>`).join('') +
      (d.note ? `<span class="drop-note">${esc(d.note)}</span>` : '');
  }

  /** A list of drops, each shown with the chip from sourceFn (the mob, container or item). */
  function dropList(drops, sourceFn) {
    return `<ul class="drops">${drops.map((d) => `<li>${sourceFn(d)}${dropInfo(d)}</li>`).join('')}</ul>`;
  }

  function coinText(c) {
    if (c == null) return '';
    const parts = [[Math.floor(c / 1000000), 'PC'], [Math.floor(c / 10000) % 100, 'GC'], [Math.floor(c / 100) % 100, 'SC'], [c % 100, 'CC']];
    return parts.filter((p) => p[0] > 0).map((p) => p[0] + ' ' + p[1]).join(' ') || '0';
  }

  function coins(c) {
    if (c == null) return '';
    if (c === 0) return 'No value';
    const parts = [[Math.floor(c / 1000000), 'p', 'PC'], [Math.floor(c / 10000) % 100, 'g', 'GC'], [Math.floor(c / 100) % 100, 's', 'SC'], [c % 100, 'c', 'CC']];
    return '<span class="coins">' + parts.filter((p) => p[0] > 0).map((p) => `<span class="coin-${p[1]}">${p[0]} ${p[2]}</span>`).join('') + '</span>';
  }

  // ---------------------------------------------------------------- views
  function renderBrowse() {
    const list = filteredItems({ groupSets: state.groupSets });
    const shown = list.slice(0, state.limit);
    const setCount = state.groupSets ? list.filter((x) => x.isSet).length : 0;
    const itemCount = list.length - setCount;
    const countText = `<strong>${itemCount.toLocaleString()}</strong> item${itemCount === 1 ? '' : 's'}` +
      (setCount ? ` and <strong>${setCount.toLocaleString()}</strong> armor set${setCount === 1 ? '' : 's'}` : '');
    const hiddenCount = state.showHidden ? 0 : filteredItems({ onlyHidden: true }).length;
    const vsel = state.vmode !== 'any' ? resolveVersionSel(state.version) : null;
    const filterNote = vsel ? ({ in: 'introduced in ', upto: 'introduced up to ', changed: 'changed in ' }[state.vmode] + vsel.label) : '';
    const tokens = tokenize(state.q);
    const mobs = tokens.length ? [...npcByName.values()].filter((n) => tokens.every((t) => n.name.toLowerCase().includes(t))).slice(0, 12) : [];
    main.innerHTML = `
      ${mobs.length ? `<div class="mob-matches"><span class="label">Mobs</span><div class="chips">${mobs.map((n) => npcChip(n.name, `<span class="count">${mobSummary(n.name)}</span>`)).join('')}</div></div>` : ''}
      <div class="result-bar">
        <span>${countText}${filterNote ? ' ' + esc(filterNote) : ''}</span>
        <span class="result-right">
          ${hiddenCount ? `<span>${hiddenCount.toLocaleString()} unobtainable/removed hidden</span>` : ''}
          <label class="top-sort">Sort by <select id="top-sort">${$('#f-sort').innerHTML}</select></label>
        </span>
      </div>
      ${list.length ? `<div class="grid">${shown.map((it) => (it.isSet ? setCard(it) : card(it))).join('')}</div>` : '<div class="empty">No items match. Try a shorter search or reset the filters.</div>'}
      ${list.length > shown.length ? `<button class="more" id="more">Show more (${(list.length - shown.length).toLocaleString()} remaining)</button>` : ''}
    `;
    const more = $('#more');
    if (more) more.onclick = () => { state.limit += PAGE_SIZE * 2; renderBrowse(); };
    // The sort menu above the results mirrors the sidebar's: changing it goes through the same filter handler.
    const topSort = $('#top-sort');
    topSort.value = state.sort;
    topSort.onchange = () => { const side = $('#f-sort'); side.value = topSort.value; side.dispatchEvent(new Event('change')); };
  }

  function renderWhatsNew(sel) {
    const v = resolveVersionSel(sel) || resolveVersionSel('line:' + (lines[0] && lines[0].id));
    if (!v) { main.innerHTML = '<div class="empty">No version data.</div>'; return; }
    const q = state.q.toLowerCase().trim();
    const tokens = tokenize(q);
    const visible = (it) => (state.showHidden || !it.hidden) && score(it, q, tokens) > 0;

    const introduced = items.filter((it) => v.ids.has(it.introduced) && visible(it)).sort((a, b) => a.name.localeCompare(b.name));
    const introducedIds = new Set(introduced.map((i) => i.id));
    const changed = [];
    for (const it of items) {
      if (introducedIds.has(it.id) || !visible(it)) continue;
      const entries = it.history.filter((h) => v.ids.has(h.version));
      if (entries.length) changed.push({ it, entries });
    }
    changed.sort((a, b) => a.it.name.localeCompare(b.it.name));

    const line = v.line;
    const released = v.version ? v.version.released : line && line.released;
    const meta = [released ? 'Released ' + released : '', v.kind === 'line' ? line.versions.length + ' patch' + (line.versions.length === 1 ? '' : 'es') : ''].filter(Boolean).join(' · ');
    const wikiPage = D.wikiBase + encodeURIComponent((v.version ? v.version.id : v.id));

    main.innerHTML = `
      <div class="timeline">${lines.map((l) => `<a href="#/new/line/${esc(l.id)}" class="${v.line === l && v.kind === 'line' ? 'active' : ''}">${esc(l.id)}${l.name ? ` <small>${esc(l.name)}</small>` : ''}</a>`).join('')}</div>
      <div class="version-head">
        <h1>What's new in ${esc(v.label)}</h1>
        <select id="nv-select" aria-label="Version">${versionOptionsHtml(v.kind + ':' + v.id)}</select>
      </div>
      <div class="version-sub">${esc(meta)}${meta ? ' · ' : ''}<a href="${esc(wikiPage)}" target="_blank" rel="noopener">Version page on the wiki ↗</a>${q ? ` · filtered by “${esc(state.q)}”` : ''}</div>

      <h2 class="section-title">New items (${introduced.length})</h2>
      ${introduced.length ? `<div class="grid">${introduced.map((it) => card(it)).join('')}</div>` : '<div class="empty">No new items recorded for this version.</div>'}

      <h2 class="section-title">Changed items (${changed.length})</h2>
      ${changed.length ? `<div class="changes">${changed.map(({ it, entries }) => `
        <div class="change">
          ${card(it)}
          <div>${entries.map((h) => `${v.kind === 'line' ? `<div class="ver">${esc(h.version)}</div>` : ''}<ul>${h.notes.map((n) => `<li>${esc(n)}</li>`).join('')}</ul>`).join('')}</div>
        </div>`).join('')}</div>` : '<div class="empty">No item changes recorded for this version.</div>'}
    `;
    $('#nv-select').onchange = (e) => { location.hash = '#/new/' + e.target.value.replace(':', '/'); };
  }

  // ---------------------------------------------------------------- detail panel
  function recipeHtml(r, opts) {
    const result = byId.get(r.result);
    const ings = r.ingredients.map((ing) => {
      const qty = `<span class="qty">×${ing.qty}</span>`;
      if (ing.group) {
        const members = recipeGroups[ing.name] || [];
        const first = byId.get(members[0]);
        return `<span class="chip group" title="${esc(ing.name)}: ${esc(members.map((id) => byId.get(id) ? byId.get(id).name : id).join(', '))}">${iconImg(first, 24)}<span>${esc(ing.name)}</span>${qty}</span>`;
      }
      if (ing.item != null && byId.has(ing.item)) return chip(ing.item, qty);
      return `<span class="chip plain">${esc(ing.name)} ${qty}</span>`;
    }).join('');
    const stations = r.stations.map((st) => {
      if (st.items && st.items.length) return st.items.map((id) => chip(id)).join('<span style="color:var(--muted)">or</span>');
      return `<span class="chip plain">${esc(st.name)}</span>`;
    }).join('<span style="color:var(--muted)">+</span>');
    const groups = r.ingredients.filter((i) => i.group).map((i) =>
      `<div class="group-members">${esc(i.name)}: ${(recipeGroups[i.name] || []).map((id) => byId.get(id)).filter(Boolean).map((m) => `<a href="#/item/${m.id}">${esc(m.name)}</a>`).join(', ')}</div>`).join('');
    return `<div class="recipe">
      ${opts && opts.showResult ? `<div class="row"><span class="label">Makes</span>${chip(r.result, `<span class="qty">×${r.amount}</span>`)}</div>` : (r.amount > 1 ? `<div class="row"><span class="label">Makes</span><span class="chip plain">${esc(result ? result.name : '')} <span class="qty">×${r.amount}</span></span></div>` : '')}
      <div class="row"><span class="label">Needs</span><div class="chips">${ings}</div></div>
      ${groups}
      <div class="row"><span class="label">At</span><div class="chips">${stations}</div></div>
    </div>`;
  }

  /** One-line answer to "how do I get this?" */
  function waysFor(it) {
    const drops = dropsByItem.get(it.id) || [];
    const fromMobs = drops.filter((d) => d.npc);
    const fromContainers = drops.filter((d) => !d.npc);
    const fish = fishingByItem.get(it.id) || [];
    const ways = [];
    if (it.soldBy.length) ways.push('Sold by ' + it.soldBy.join(', '));
    if (recipesByResult.has(it.id)) ways.push('Crafted');
    if (fromMobs.length) { const n = new Set(fromMobs.map((d) => d.npc)); ways.push(n.size === 1 ? 'Dropped by ' + fromMobs[0].npc : `Dropped by ${n.size} mobs`); }
    if (fromContainers.length) ways.push(fromContainers.length === 1 ? 'Found in ' + (byId.get(fromContainers[0].sourceItem) || { name: fromContainers[0].source || 'a container' }).name : `Found in ${fromContainers.length} containers`);
    if (fish.length) { const pools = [...new Set(fish.map((f) => f.pool))]; ways.push('Fishing (' + pools.slice(0, 3).join(', ') + (pools.length > 3 ? '…' : '') + ')'); }
    else if (it.tags.some((t) => /^fished$/i.test(t))) ways.push('Fishing');
    if (it.tags.some((t) => /quest reward/i.test(t))) ways.push('Angler quest reward');
    return ways;
  }

  /** The likeliest drop: highest chance, then the mob reachable earliest. */
  function bestOdds(it) {
    const drops = (dropsByItem.get(it.id) || []).filter((d) => d.chance != null);
    if (drops.length < 2 && !(drops.length === 1 && drops[0].npc)) return null;
    const stageOfDrop = (d) => (d.npc ? (npcByName.get(d.npc) || {}).stage : d.sourceItem != null && byId.get(d.sourceItem) ? byId.get(d.sourceItem).stage : null) ?? 99;
    const best = drops.slice().sort((a, b) => b.chance - a.chance || stageOfDrop(a) - stageOfDrop(b))[0];
    const from = best.npc || (byId.get(best.sourceItem) || { name: best.source || '' }).name;
    return { text: `${best.rate || best.chance + '%'} from ${from}`, drop: best };
  }

  const stationItems = new Map((D.recipes || []).flatMap((r) => r.stations).map((st) => [st.name, st.items || []]));

  function planHtml(plan, opts) {
    const rawChips = [...plan.raw.values()].sort((a, b) => b.qty - a.qty).map((r) => {
      const qty = `<span class="qty">×${r.qty.toLocaleString()}</span>`;
      if (r.id != null) {
        if (!r.alts || !r.alts.length) return chip(r.id, qty);
        return `<span class="alt-group" title="Either works">${[r.id, ...r.alts].map((id) => chip(id)).join('<span class="muted">or</span>')}${qty}</span>`;
      }
      if (r.group) {
        const members = recipeGroups[r.group] || [];
        return `<span class="chip group" title="${esc(r.group)}: ${esc(members.map((id) => (byId.get(id) || { name: id }).name).join(', '))}">${iconImg(byId.get(members[0]), 24)}<span>${esc(r.group)}</span>${qty}</span>`;
      }
      return `<span class="chip plain">${esc(r.name)} ${qty}</span>`;
    }).join('');
    const stationChip = (name, ids) => (ids && ids.length ? ids.map((id) => chip(id)).join('<span class="muted">or</span>') : `<span class="chip plain">${esc(name)}</span>`);
    const stationChips = [...plan.stations.entries()].map(([name, ids]) => {
      const alts = (plan.altStations && plan.altStations.get(name)) || [];
      if (!alts.length) return ids && ids.length > 1 ? `<span class="alt-group">${stationChip(name, ids)}</span>` : stationChip(name, ids);
      return `<span class="alt-group">${[stationChip(name, ids), ...alts.map((a) => stationChip(a, stationItems.get(a)))].join('<span class="muted">or</span>')}</span>`;
    }).join('');
    const tree = (nodes) => `<ul class="tree">${nodes.map((n) => `<li>${n.id != null ? chip(n.id, `<span class="qty">×${n.qty.toLocaleString()}</span>`) + (n.alts || []).map((id) => `<span class="muted">or</span>${chip(id)}`).join('') : `<span class="chip plain">${esc(n.group || n.name)} <span class="qty">×${n.qty.toLocaleString()}</span></span>`}${n.children && n.children.length ? tree(n.children) : ''}</li>`).join('')}</ul>`;
    return `<div class="plan">
      <div class="row"><span class="label">Gather</span><div class="chips">${rawChips || '<span class="muted">Nothing</span>'}</div></div>
      ${stationChips ? `<div class="row"><span class="label">Stations</span><div class="chips">${stationChips}</div></div>` : ''}
      ${plan.otherWays && plan.otherWays.length ? `<div class="row"><span class="label">Other ways</span><div class="chips">${plan.otherWays.map((id) => chip(id, `<span class="count">${(treeRecipes.get(id) || []).length} recipes</span>`)).join('')}<span class="muted">These can also be crafted from different materials; the list above uses the first recipe. Open one to see all its recipes.</span></div></div>` : ''}
      ${opts && opts.noTree ? '' : `<details><summary>Crafting tree</summary>${tree(plan.tree)}</details>`}
    </div>`;
  }

  function fishingHtml(fish) {
    return `<ul class="drops fishing">${fish.map((f) => `<li>
      <span class="chip plain">${esc(f.pool)}</span>
      ${f.quality ? `<span class="badge">${esc(f.quality)}</span>` : ''}
      ${f.rate ? `<span class="rate">${esc(f.rate)}</span>` : ''}
      ${f.heights.length ? `<span class="drop-note">${esc(f.heights.join(', '))}</span>` : ''}
      ${f.conditions.length ? `<span class="drop-note">${esc(f.conditions.join(' · '))}</span>` : ''}
    </li>`).join('')}</ul>`;
  }

  function setSummaryHtml(set, currentId) {
    return `<div class="armor-set">
      <div class="title"><a href="#/set/${encodeURIComponent(set.name)}">${esc(set.name)}</a>${set.defense ? ` <span class="muted">· ${esc(set.defense)} defense</span>` : ''}</div>
      <div class="chips">${set.pieces.map((id) => chip(id, byId.get(id) && byId.get(id).defense != null ? `<span class="qty">${byId.get(id).defense}</span>` : '')).join('')}</div>
      ${set.bonus.length ? bonusHtml(set.bonus) : ''}
    </div>`;
  }

  /** Set bonus lines; a line ending in ':' heads a headpiece variant. */
  function bonusHtml(lines) {
    let html = '<ul class="set-bonus">';
    let open = false;
    for (const l of lines) {
      if (/:$/.test(l)) { if (open) html += '</ul></li>'; html += `<li><b>With the ${esc(l.slice(0, -1))}</b><ul>`; open = true; }
      else html += `<li>${esc(l)}</li>`;
    }
    if (open) html += '</ul></li>';
    return html + '</ul>';
  }

  /** Want / Have / Compare toggles for an item. */
  function actionButtons(it) {
    const on = (b) => (b ? ' on' : '');
    return `<div class="actions" data-item="${it.id}">
      <button type="button" class="toggle${on(myList.want.has(it.id))}" data-act="want" title="Add to My list">${myList.want.has(it.id) ? '★ Wanted' : '☆ Want'}</button>
      <button type="button" class="toggle${on(myList.have.has(it.id))}" data-act="have" title="Mark as obtained">${myList.have.has(it.id) ? '✓ Have it' : '○ Have'}</button>
      <button type="button" class="toggle${on(compareIds.includes(it.id))}" data-act="compare" title="Compare side by side (up to ${MAX_COMPARE})">${compareIds.includes(it.id) ? '⇄ Comparing' : '⇄ Compare'}</button>
    </div>`;
  }

  function renderDetail(id) {
    const it = byId.get(id);
    const panel = $('#detail');
    if (!it) { closeDetailUi(); return; }

    const stats = Object.entries(it.stats);
    if (it.rarity != null) stats.unshift(['Rarity', `<span class="${rarityClass(it)}">${esc(it.rarity)}${RARITY_NAMES[it.rarity] ? ' · ' + RARITY_NAMES[it.rarity] : ''}</span>`]);
    if (it.buy != null) stats.push(['Buy', coins(it.buy)]);
    if (it.sell != null) stats.push(['Sell', coins(it.sell)]);
    const best = it.bestModifier;
    let modifierNote = '';
    if (best) {
      // "Its best modifier is X. More detail…" → value "X", note "More detail…".
      const m = /^Its best modifier is (.+?)\.(?:\s+([\s\S]*))?$/.exec(best.text || '');
      const value = best.cannotReforge ? 'None — cannot be reforged' : m ? m[1] : (best.names || []).join(' or ');
      stats.push(['Best modifier', value]);
      if (!best.cannotReforge) modifierNote = m ? (m[2] || '') : (best.text || '');
    }
    const drops = dropsByItem.get(it.id) || [];
    const fromMobs = drops.filter((d) => d.npc).sort(byChance);
    const fromContainers = drops.filter((d) => !d.npc).sort(byChance);
    const contains = (dropsBySource.get(it.id) || []).slice().sort(byChance);
    const crafted = recipesByResult.get(it.id) || [];
    const ways = waysFor(it);
    const odds = bestOdds(it);
    const fish = fishingByItem.get(it.id) || [];
    const sets = setsByPiece.get(it.id) || [];
    const plan = treeRecipes.has(it.id) ? craftPlan([{ id: it.id, qty: 1 }]) : null;

    const uses = usedIn.get(it.id) || [];
    const usedResults = new Map();
    for (const u of uses) if (!usedResults.has(u.recipe.result)) usedResults.set(u.recipe.result, u);
    const station = stationFor.get(it.id) || [];
    const stationResults = [...new Set(station.map((r) => r.result))];
    const related = it.related.map((gid) => groupsById.get(gid)).filter(Boolean).sort((a, b) => a.items.length - b.items.length);

    const section = (title, count, body) => `<h2>${title}${count != null ? ` <span class="count">(${count})</span>` : ''}</h2>${body}`;
    const chipList = (ids, extraFn) => `<div class="chips">${ids.map((rid) => chip(rid, extraFn ? extraFn(rid) : '')).join('')}</div>`;
    const collapsible = (count, limit, html) => (count > limit ? `<details><summary>Show ${count} items</summary>${html}</details>` : html);

    panel.innerHTML = `
      <button class="close" id="detail-close" title="Close (Esc)" aria-label="Close">×</button>
      <div class="detail-head">
        <div class="big-icon">${it.icon ? `<img class="icon" src="${esc(it.icon)}" alt="">` : ''}</div>
        <div>
          <h1 class="${rarityClass(it)}">${esc(it.name)}</h1>
          <div class="ids">ID ${it.id}${it.internalName ? ' · ' + esc(it.internalName) : ''}</div>
          <div class="links">
            <a href="${esc(it.url)}" target="_blank" rel="noopener">Open on wiki ↗</a>
            ${it.introduced
              ? (it.introducedEstimated
                ? `<a class="badge ver" href="#/new/v/${esc(it.introduced)}" title="Estimated from neighbouring item IDs — the wiki does not record when this item was added">Since ~${esc(it.introduced)} (est.)</a>`
                : `<a class="badge ver" href="#/new/v/${esc(it.introduced)}" title="Introduced in Desktop ${esc(it.introduced)}">Since ${esc(it.introduced)}</a>`)
              : '<span class="badge" title="No introduction version recorded on the wiki">Version unknown</span>'}
            ${badges(it)}
            ${it.stage != null ? `<a class="badge stage" href="#/" data-filter-stage="${it.stage}" title="Estimated earliest point in a playthrough to get it (${esc(stages[it.stage] ? stages[it.stage].unlock : '')}). Click to list everything available by then.">${esc(stageName(it.stage))}</a>` : ''}
          </div>
          ${actionButtons(it)}
        </div>
      </div>
      ${it.tooltip ? `<div class="tooltip-text">${esc(it.tooltip)}</div>` : ''}
      ${ways.length ? `<div class="obtain-summary"><span class="label">How to get it</span> ${ways.map(esc).join(' · ')}${odds ? `<div class="best-odds">Best odds: ${esc(odds.text)}</div>` : ''}</div>` : ''}
      ${stats.length ? `<dl class="stats">${stats.map(([k, v]) => `<dt>${esc(k)}</dt><dd${k === 'Best modifier' ? ' class="best-modifier"' : ''}>${k === 'Buy' || k === 'Sell' || k === 'Rarity' ? v : esc(v)}</dd>`).join('')}</dl>` : ''}
      ${modifierNote ? `<div class="modifier-note">${esc(modifierNote)}</div>` : ''}
      ${it.classes.length || it.types.length || it.kinds.length ? `<div class="chips" style="margin-top:10px">${it.classes.map((c) => `<a class="chip tag class-chip" href="#/" data-filter-class="${esc(c)}" title="Show all ${esc(c)} items">${esc(c)}</a>`).join('')}${it.types.map((t) => `<a class="chip tag" href="#/" data-filter-type="${esc(t)}" title="Show all items of this type">${esc(capitalize(t))}</a>`).join('')}${it.kinds.map((c) => `<a class="chip tag" href="#/" data-filter-category="${esc(c)}" title="Show all items of this kind">${esc(c)}</a>`).join('')}</div>` : ''}

      ${it.obtain ? section('How to obtain', null, `<div class="obtain-text">${esc(it.obtain)}</div>`) : ''}
      ${it.soldBy.length ? section('Sold by', it.soldBy.length, dropList(it.soldBy.map((v) => ({ npc: v, modes: [] })), (d) => npcChip(d.npc) + (it.buy != null ? coins(it.buy) : ''))) : ''}
      ${crafted.length ? section('Crafted from', crafted.length, crafted.map((r) => recipeHtml(r)).join('')) : ''}
      ${fromMobs.length ? section('Dropped by', fromMobs.length, collapsible(fromMobs.length, 40, dropList(fromMobs, (d) => npcChip(d.npc)))) : ''}
      ${fromContainers.length ? section('Found in', fromContainers.length, collapsible(fromContainers.length, 40, dropList(fromContainers, (d) => (d.sourceItem != null && byId.has(d.sourceItem) ? chip(d.sourceItem) : `<span class="chip plain">${esc(d.source || '')}</span>`)))) : ''}
      ${fish.length ? section('Fishing', fish.length, fishingHtml(fish)) : ''}
      ${sets.length ? section('Armor set', null, sets.map((st) => setSummaryHtml(st, it.id)).join('')) : ''}
      ${plan && plan.tree[0].children.some((c) => c.recipe) ? section('Total raw materials', null, planHtml(plan)) : ''}
      ${contains.length ? section('Contains', contains.length, collapsible(contains.length, 60, dropList(contains, (d) => chip(d.item)))) : ''}
      ${usedResults.size ? section('Used to craft', usedResults.size, collapsible(usedResults.size, 80, chipList([...usedResults.keys()], (rid) => {
        const u = usedResults.get(rid);
        return `<span class="qty">×${u.qty}</span>${u.via ? `<span class="badge" title="as ${esc(u.via)}">any</span>` : ''}`;
      }))) : ''}
      ${stationResults.length ? section('Crafting station for', stationResults.length, collapsible(stationResults.length, 60, chipList(stationResults))) : ''}
      ${related.length ? section('Related items', null, related.map((g) => {
        const others = g.items.filter((x) => x !== it.id && byId.has(x));
        const title = `<b>${esc(g.navbox)}</b>${g.group ? ' › ' + esc(g.group) : ''} <span>(${others.length})</span>`;
        const body = chipList(others);
        return `<div class="related-group"><div class="title">${title}</div>${collapsible(others.length, 40, body)}</div>`;
      }).join('')) : ''}
      ${it.history.length ? section('History (Desktop)', null, `
        ${it.page && it.page !== it.name ? `<div class="from">Taken from the <a href="${esc(it.url)}" target="_blank" rel="noopener">${esc(it.page)}</a> page.</div>` : ''}
        <ul class="history">${it.history.map((h) => `<li><a href="#/new/v/${esc(h.version)}">${esc(h.version)}</a>${versionById.get(h.version) && versionById.get(h.version).released ? ` <span class="from">${esc(versionById.get(h.version).released)}</span>` : ''}<ul>${h.notes.map((n) => `<li>${esc(n)}</li>`).join('')}</ul></li>`).join('')}</ul>`) : ''}
    `;
    panel.hidden = false;
    $('#detail-backdrop').hidden = false;
    panel.scrollTop = 0;
    $('#detail-close').onclick = closeDetail;
    document.title = it.name + ' — Terraria Items';
  }

  function renderNpc(name) {
    const n = npcByName.get(name);
    const panel = $('#detail');
    if (!n) { closeDetailUi(); return; }
    const itemName = (d) => (byId.get(d.item) || { name: '' }).name;
    const drops = (dropsByNpc.get(name) || []).slice().sort((a, b) => byChance(a, b) || itemName(a).localeCompare(itemName(b)));
    const sells = (soldByNpc.get(name) || []).filter((id) => byId.has(id))
      .sort((a, b) => byId.get(a).name.localeCompare(byId.get(b).name));
    const stats = [];
    if (n.life) stats.push(['Life', n.life]);
    if (n.defense) stats.push(['Defense', n.defense]);
    if (n.damage) stats.push(['Damage', n.damage]);
    if (n.environment) stats.push(['Environment', n.environment]);
    if (n.types && n.types.length) stats.push(['Type', n.types.join(', ')]);
    const coinHtml = n.coins != null ? coins(n.coins) : '';

    panel.innerHTML = `
      <button class="close" id="detail-close" title="Close (Esc)" aria-label="Close">×</button>
      <div class="detail-head">
        <div class="big-icon npc-image">${n.icon ? `<img class="icon" src="${esc(n.icon)}" alt="">` : ''}</div>
        <div>
          <h1>${esc(n.name)}</h1>
          <div class="ids">${n.npcIds && n.npcIds.length ? 'NPC ID ' + n.npcIds.slice(0, 6).join(', ') + (n.npcIds.length > 6 ? ` +${n.npcIds.length - 6} variants` : '') : 'Mob'}</div>
          <div class="links"><a href="${esc(n.url)}" target="_blank" rel="noopener">Open on wiki ↗</a></div>
        </div>
      </div>
      ${stats.length || coinHtml ? `<dl class="stats">${stats.map(([k, v]) => `<dt>${esc(k)}</dt><dd>${esc(v)}</dd>`).join('')}${coinHtml ? `<dt>Coins</dt><dd>${coinHtml}</dd>` : ''}</dl>` : ''}
      <div class="mode-note">Stats are for Classic mode.</div>
      ${sells.length ? `<h2>Sells <span class="count">(${sells.length})</span></h2>
      ${dropList(sells.map((id) => ({ item: id, modes: [] })), (d) => chip(d.item) + coins(byId.get(d.item).buy))}` : ''}
      ${drops.length || !sells.length ? `<h2>Drops <span class="count">(${drops.length})</span></h2>
      ${drops.length ? dropList(drops, (d) => chip(d.item)) : '<div class="empty">No drops recorded.</div>'}` : ''}
    `;
    panel.hidden = false;
    $('#detail-backdrop').hidden = false;
    panel.scrollTop = 0;
    $('#detail-close').onclick = closeDetail;
    document.title = n.name + ' — Terraria Items';
  }

  function renderSet(name) {
    const set = setByName.get(name);
    const panel = $('#detail');
    if (!set) { closeDetailUi(); return; }
    const pieces = set.pieces.filter((id) => byId.has(id));
    const first = byId.get(pieces[0]);
    const plan = craftPlan(pieces.filter((id) => treeRecipes.has(id)).map((id) => ({ id, qty: 1 })));
    const stage = Math.max(...pieces.map((id) => byId.get(id).stage ?? 0));
    panel.innerHTML = `
      <button class="close" id="detail-close" title="Close (Esc)" aria-label="Close">×</button>
      <div class="detail-head">
        <div class="big-icon">${first && first.icon ? `<img class="icon" src="${esc(first.icon)}" alt="">` : ''}</div>
        <div>
          <h1>${esc(set.name)}</h1>
          <div class="ids">${set.vanity ? 'Vanity set' : 'Armor set'} · ${pieces.length} pieces</div>
          <div class="links">
            <a href="${esc(set.url)}" target="_blank" rel="noopener">Open on wiki ↗</a>
            ${set.hardmode ? '<span class="badge hm">Hardmode</span>' : ''}
            ${pieces.length ? `<span class="badge stage">${esc(stageName(stage))}</span>` : ''}
          </div>
        </div>
      </div>
      ${set.defense ? `<dl class="stats"><dt>Defense (full set)</dt><dd>${esc(set.defense)}</dd></dl>` : ''}
      <h2>Pieces <span class="count">(${pieces.length})</span></h2>
      ${dropList(pieces.map((id) => ({ item: id, modes: [] })), (d) => chip(d.item) + (byId.get(d.item).defense != null ? `<span class="rate">${byId.get(d.item).defense} defense</span>` : '') + `<span class="drop-note">${esc(waysFor(byId.get(d.item)).join(' · '))}</span>`)}
      ${set.bonus.length ? `<h2>Set bonus</h2>${bonusHtml(set.bonus)}` : ''}
      ${plan.tree.length ? `<h2>Materials for ${plan.tree.length === pieces.length ? 'the whole set' : 'the craftable pieces'}</h2>${pieces.length > 3 ? '<div class="from">Includes every headpiece variant.</div>' : ''}${planHtml(plan)}` : ''}
    `;
    panel.hidden = false;
    $('#detail-backdrop').hidden = false;
    panel.scrollTop = 0;
    $('#detail-close').onclick = closeDetail;
    document.title = set.name + ' — Terraria Items';
  }

  // ---------------------------------------------------------------- my list
  function renderMyList() {
    const byStage = (a, b) => (a.stage ?? 99) - (b.stage ?? 99) || a.name.localeCompare(b.name);
    const wanted = [...myList.want].map((id) => byId.get(id)).filter(Boolean).sort(byStage);
    const need = wanted.filter((it) => !myList.have.has(it.id));
    const got = [...myList.have].map((id) => byId.get(id)).filter(Boolean).sort(byStage);
    const plan = need.length ? craftPlan(need.map((it) => ({ id: it.id, qty: 1 })), myList.have) : null;
    const row = (it) => `<div class="list-row">${card(it, [stageName(it.stage), waysFor(it).join(' · ')].filter(Boolean).join(' · '))}${actionButtons(it)}</div>`;
    main.innerHTML = `
      <div class="version-head"><h1>My list</h1></div>
      <div class="version-sub">Mark items with ☆ Want and ○ Have on their page. The list is saved in this browser only.${wanted.length || got.length ? ' <button class="link-button" id="list-clear" type="button">Clear list</button>' : ''}</div>
      ${!wanted.length && !got.length ? '<div class="empty">Your list is empty. Open an item and press ☆ Want to plan what to get next.</div>' : ''}
      ${need.length ? `<h2 class="section-title">Still needed (${need.length})</h2><div class="list-rows">${need.map(row).join('')}</div>` : ''}
      ${plan ? `<h2 class="section-title">Shopping list</h2><div class="from">Everything to gather to craft what you still need. Items you already have are not broken down.</div>${planHtml(plan, { noTree: true })}` : ''}
      ${got.length ? `<h2 class="section-title">Have (${got.length})</h2><div class="list-rows">${got.map(row).join('')}</div>` : ''}
    `;
    const clear = $('#list-clear');
    if (clear) clear.onclick = () => {
      if (!confirm('Remove every item from My list?')) return;
      myList.want.clear(); myList.have.clear(); saveList(); updateNav(); renderList();
    };
  }

  // ---------------------------------------------------------------- compare
  function renderCompare() {
    const its = compareIds.map((id) => byId.get(id)).filter(Boolean);
    if (!its.length) {
      main.innerHTML = '<div class="version-head"><h1>Compare</h1></div><div class="empty">Nothing to compare yet. Open an item and press ⇄ Compare (up to ' + MAX_COMPARE + ' items).</div>';
      return;
    }
    const statKeys = [];
    for (const it of its) for (const k of Object.keys(it.stats)) if (!statKeys.includes(k) && k !== 'Research') statKeys.push(k);
    const rows = [
      ['Stage', (it) => esc(stageName(it.stage))],
      ['Rarity', (it) => (it.rarity != null ? `<span class="${rarityClass(it)}">${esc(RARITY_NAMES[it.rarity] || it.rarity)}</span>` : '')],
      ['Class', (it) => esc(it.classes.join(', '))],
      ['Est. DPS', (it) => (it.dps != null ? '~' + it.dps : ''), (it) => it.dps],
      ...statKeys.map((k) => [k, (it) => esc(it.stats[k] || ''), (it) => (/Damage|Knockback|Critical|Defense|power|Velocity/.test(k) ? num(it.stats[k]) : /Use time/.test(k) ? -num(it.stats[k]) : null)]),
      ['Best modifier', (it) => esc(it.bestModifier ? (it.bestModifier.cannotReforge ? 'None' : (it.bestModifier.names || []).join(' / ')) : '')],
      ['Buy', (it) => (it.buy != null ? coins(it.buy) : '')],
      ['Sell', (it) => (it.sell != null ? coins(it.sell) : '')],
      ['How to get it', (it) => esc(waysFor(it).join(' · '))],
      ['Armor set', (it) => (setsByPiece.get(it.id) || []).map((st) => `<a href="#/set/${encodeURIComponent(st.name)}">${esc(st.name)}</a>`).join(', ')],
    ];
    main.innerHTML = `
      <div class="version-head"><h1>Compare</h1><button class="link-button" id="cmp-clear" type="button">Clear</button></div>
      <div class="version-sub">The best value in each numeric row is highlighted. Est. DPS is damage × 60 ÷ use time, before modifiers and crits.</div>
      <div class="compare-wrap"><table class="compare">
        <thead><tr><th></th>${its.map((it) => `<th><a href="#/item/${it.id}" class="cmp-item">${iconImg(it, 40)}<span class="${rarityClass(it)}">${esc(it.name)}</span></a><button type="button" class="cmp-remove" data-id="${it.id}" title="Remove">×</button></th>`).join('')}</tr></thead>
        <tbody>${rows.map(([label, fn, score]) => {
          const cells = its.map(fn);
          if (cells.every((c) => !c)) return '';
          const scores = score ? its.map(score) : [];
          const best = scores.filter((v) => v != null).length > 1 ? Math.max(...scores.filter((v) => v != null)) : null;
          return `<tr><th>${esc(label)}</th>${cells.map((c, i) => `<td${best != null && scores[i] === best ? ' class="best"' : ''}>${c}</td>`).join('')}</tr>`;
        }).join('')}</tbody>
      </table></div>`;
    $('#cmp-clear').onclick = () => { compareIds = []; saveCompare(); updateNav(); renderList(); };
    for (const b of document.querySelectorAll('.cmp-remove')) b.onclick = () => { compareIds = compareIds.filter((x) => x !== Number(b.dataset.id)); saveCompare(); updateNav(); renderList(); };
  }

  // ---------------------------------------------------------------- updates (sync log)
  function renderUpdates() {
    const log = D.changes || [];
    const fmt = (d) => new Date(d).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
    const fieldHtml = (f) => {
      if (/^History /.test(f.field)) return `<li><b>New note for ${esc(f.field.slice(8))}:</b> ${esc(f.after || '')}</li>`;
      const label = f.field.replace(/^Stat: /, '');
      if (f.before == null) return `<li><b>${esc(label)}</b> added: ${esc(f.after)}</li>`;
      if (f.after == null) return `<li><b>${esc(label)}</b> removed (was ${esc(f.before)})</li>`;
      return `<li><b>${esc(label)}</b>: <del>${esc(f.before)}</del> → <ins>${esc(f.after)}</ins></li>`;
    };
    main.innerHTML = `
      <div class="version-head"><h1>Updates</h1></div>
      <div class="version-sub">What changed on the wiki between syncs${D.generatedAt ? ' · last synced ' + esc(fmt(D.generatedAt)) : ''}.</div>
      ${!log.length ? '<div class="empty">No changes recorded yet. Each sync is compared with the previous one, so changes appear here after the next sync that finds something new.</div>' : ''}
      ${log.map((c, idx) => {
        const added = (c.added || []).map((id) => byId.get(id)).filter(Boolean);
        const changed = (c.changed || []).filter((x) => byId.has(x.id));
        return `<section class="sync-entry">
          <h2 class="section-title">${esc(fmt(c.date))}${idx === 0 ? ' <span class="badge ver">latest</span>' : ''}</h2>
          ${(c.newVersions || []).length ? `<div class="from">New game versions: ${c.newVersions.map((v) => `<a href="#/new/v/${esc(v)}">${esc(v)}</a>`).join(', ')}</div>` : ''}
          ${added.length ? `<h3>Added (${added.length})</h3><div class="grid">${added.map((it) => card(it)).join('')}</div>` : ''}
          ${(c.removed || []).length ? `<h3>Removed (${c.removed.length})</h3><div class="from">${c.removed.map((r) => esc(r.name)).join(', ')}</div>` : ''}
          ${changed.length ? `<h3>Changed (${(c.changedTotal || changed.length).toLocaleString()})</h3>
            <details${changed.length <= 30 ? ' open' : ''}><summary>Show changes</summary><div class="changes">${changed.map((x) => `
              <div class="change">${card(byId.get(x.id))}<ul>${x.fields.map(fieldHtml).join('')}</ul></div>`).join('')}</div>
            ${c.changedTotal > changed.length ? `<div class="from">…and ${(c.changedTotal - changed.length).toLocaleString()} more.</div>` : ''}</details>` : ''}
        </section>`;
      }).join('')}`;
  }

  function closeDetailUi() {
    $('#detail').hidden = true;
    $('#detail-backdrop').hidden = true;
    document.title = 'Terraria Items';
  }

  function closeDetail() { location.hash = listHash; }

  // ---------------------------------------------------------------- filters UI
  function initFilters() {
    $('#f-type').insertAdjacentHTML('beforeend', allTypes.map((t) => `<option value="${esc(t)}">${esc(capitalize(t))}</option>`).join(''));
    $('#f-category').insertAdjacentHTML('beforeend', allKinds.map((t) => `<option value="${esc(t)}">${esc(t)}</option>`).join(''));
    // Saved filters from before the lists were tidied may name an old spelling ("Drop items", "light Source").
    if (state.type && !allTypes.includes(state.type)) state.type = allTypes.includes(state.type.toLowerCase()) ? state.type.toLowerCase() : '';
    if (state.category && !allKinds.includes(state.category)) state.category = allKinds.find((k) => k.toLowerCase() === state.category.toLowerCase()) || '';
    $('#f-stage').insertAdjacentHTML('beforeend', stages.map((st) => `<option value="${st.id}" title="${esc(st.unlock)}">${esc(st.name)}</option>`).join(''));
    $('#f-biome').insertAdjacentHTML('beforeend', allBiomes.map(([b, c]) => `<option value="${esc(b)}">${esc(b)} (${c})</option>`).join(''));
    if (state.biome && !allBiomes.some(([b]) => b === state.biome)) state.biome = '';
    updateNav();
    if (!state.version && lines.length) state.version = 'line:' + lines[0].id;
    refreshVersionOptions();
    syncFilterInputs();

    const setFilter = (key, value) => {
      state[key] = value;
      state.limit = PAGE_SIZE;
      if (key !== 'version' && key !== 'sort') refreshVersionOptions();
      saveState();
      syncFilterInputs();
      // Filters drive the Browse list: changing one from another page goes back to it.
      const onOtherPage = currentRoute && (currentRoute.view === 'new' || LIST_VIEWS.includes(currentRoute.view));
      if (onOtherPage && key !== 'showHidden') { location.hash = '#/'; return; }
      renderList();
    };
    const bind = (sel, key, prop) => {
      $(sel).addEventListener('change', (e) => setFilter(key, prop === 'checked' ? e.target.checked : e.target.value));
    };
    bind('#f-version-mode', 'vmode');
    bind('#f-version', 'version');
    bind('#f-type', 'type');
    bind('#f-category', 'category');
    for (const group of document.querySelectorAll('.segmented[data-key]')) {
      group.addEventListener('click', (e) => {
        const b = e.target.closest('button[data-value]');
        if (!b) return;
        const key = group.dataset.key;
        const value = b.dataset.value;
        if ('multi' in group.dataset) {
          // Multi-select: buttons toggle; "All" (empty value) clears the selection.
          const current = state[key];
          const next = value === '' ? [] : current.includes(value) ? current.filter((v) => v !== value) : [...current, value];
          setFilter(key, next);
        } else if (value !== state[key]) {
          setFilter(key, value);
        }
      });
    }
    bind('#f-craft', 'craft');
    bind('#f-stage', 'stage');
    bind('#f-biome', 'biome');
    bind('#f-sort', 'sort');
    bind('#f-hidden', 'showHidden', 'checked');
    bind('#f-group-sets', 'groupSets', 'checked');
    bind('#f-hide-vanity', 'hideVanity', 'checked');
    bind('#f-hide-banners', 'hideBanners', 'checked');
    bind('#f-hide-statues', 'hideStatues', 'checked');
    bind('#f-hide-coins', 'hideCoins', 'checked');
    bind('#f-hide-throwables', 'hideThrowables', 'checked');

    $('#filters-toggle').onclick = () => {
      const open = $('#filters').classList.toggle('open');
      $('#filters-toggle').setAttribute('aria-expanded', open ? 'true' : 'false');
    };

    $('#filters-done').onclick = () => {
      $('#filters').classList.remove('open');
      $('#filters-toggle').setAttribute('aria-expanded', 'false');
      $('#filters-toggle').scrollIntoView({ block: 'start' });
    };

    $('#f-reset').onclick = () => {
      // Reset clears the filters but keeps the chosen sort order.
      Object.assign(state, defaults, { sort: state.sort, version: lines.length ? 'line:' + lines[0].id : '', limit: PAGE_SIZE });
      $('#search').value = '';
      refreshVersionOptions();
      saveState();
      syncFilterInputs();
      renderList();
    };

    const search = $('#search');
    search.value = state.q;
    search.addEventListener('input', () => {
      state.q = search.value;
      state.limit = PAGE_SIZE;
      saveState();
      if (currentRoute && isPanel(currentRoute.view)) { listDirty = true; location.hash = LIST_VIEWS.includes(parseListHash().view) ? '#/' : listHash; return; }
      if (currentRoute && LIST_VIEWS.includes(currentRoute.view)) { location.hash = '#/'; return; }
      renderList();
    });

    // Clicking a type/category chip in the detail panel filters the list.
    document.addEventListener('click', (e) => {
      const a = e.target.closest('[data-filter-type],[data-filter-category],[data-filter-class],[data-filter-stage]');
      if (!a) return;
      e.preventDefault();
      Object.assign(state, { type: '', category: '', cls: [], q: '', limit: PAGE_SIZE });
      if (a.dataset.filterStage != null) { state.stage = a.dataset.filterStage; state.sort = 'stage'; }
      if (a.dataset.filterType) state.type = a.dataset.filterType;
      if (a.dataset.filterCategory) state.category = a.dataset.filterCategory;
      if (a.dataset.filterClass) state.cls = [a.dataset.filterClass];
      $('#search').value = '';
      refreshVersionOptions();
      saveState();
      syncFilterInputs();
      listDirty = true;
      location.hash = '#/';
    });

    // Want / Have / Compare buttons (item panel, My list).
    document.addEventListener('click', (e) => {
      const b = e.target.closest('.actions [data-act]');
      if (!b) return;
      const id = Number(b.closest('.actions').dataset.item);
      const act = b.dataset.act;
      if (act === 'want') { if (myList.want.has(id)) myList.want.delete(id); else myList.want.add(id); saveList(); }
      else if (act === 'have') { if (myList.have.has(id)) myList.have.delete(id); else myList.have.add(id); saveList(); }
      else if (act === 'compare') {
        if (compareIds.includes(id)) compareIds = compareIds.filter((x) => x !== id);
        else { compareIds.push(id); if (compareIds.length > MAX_COMPARE) compareIds.shift(); }
        saveCompare();
      }
      b.closest('.actions').outerHTML = actionButtons(byId.get(id));
      updateNav();
      // Lists that depend on these marks are refreshed when the panel closes, or now when they are on screen.
      const lr = isPanel((currentRoute || {}).view) ? parseListHash().view : (currentRoute || {}).view;
      if (lr === 'list' || lr === 'compare' || state.list) { if (isPanel((currentRoute || {}).view)) listDirty = true; else renderList(); }
    });

    $('#f-share').onclick = async () => {
      const url = location.href.split('#')[0] + '#/?' + shareQuery();
      try { await navigator.clipboard.writeText(url); flash('#f-share', 'Link copied'); }
      catch (err) { prompt('Copy this link:', url); }
    };

    const g = D.generatedAt ? new Date(D.generatedAt) : null;
    $('#meta').innerHTML = `
      <p>${items.length.toLocaleString()} items · ${(D.recipes || []).length.toLocaleString()} recipes</p>
      ${g ? `<p>Synced ${esc(g.toLocaleDateString())}</p>` : ''}
      <p>Data and images from the <a href="${esc(D.source)}" target="_blank" rel="noopener">Official Terraria Wiki</a> (CC BY-NC-SA 3.0).</p>`;
  }

  function syncFilterInputs() {
    $('#f-version-mode').value = state.vmode;
    $('#f-version').disabled = state.vmode === 'any';
    if (state.version) $('#f-version').value = state.version;
    $('#f-type').value = state.type;
    $('#f-category').value = state.category;
    for (const b of document.querySelectorAll('.segmented[data-key] button')) {
      const group = b.parentElement;
      const current = state[group.dataset.key];
      if ('multi' in group.dataset) {
        const on = b.dataset.value === '' ? current.length === 0 : current.includes(b.dataset.value);
        b.classList.toggle('active', on);
        b.setAttribute('aria-pressed', on ? 'true' : 'false');
      } else {
        const on = b.dataset.value === (current || '');
        b.classList.toggle('active', on);
        b.setAttribute('aria-checked', on ? 'true' : 'false');
      }
    }
    $('#f-craft').value = state.craft;
    $('#f-stage').value = state.stage;
    $('#f-biome').value = state.biome;
    $('#f-sort').value = state.sort;
    $('#f-hidden').checked = state.showHidden;
    $('#f-group-sets').checked = state.groupSets;
    $('#f-hide-vanity').checked = state.hideVanity;
    $('#f-hide-banners').checked = state.hideBanners;
    $('#f-hide-statues').checked = state.hideStatues;
    $('#f-hide-coins').checked = state.hideCoins;
    $('#f-hide-throwables').checked = state.hideThrowables;
    // Phones show the filters behind a button; it says how many differ from the defaults.
    const active = Object.keys(defaults).filter((k) => !['q', 'sort', 'version'].includes(k) &&
      (Array.isArray(defaults[k]) ? state[k].length > 0 : state[k] !== defaults[k])).length;
    $('#filters-count').textContent = active ? active + ' active' : '';
  }

  // ---------------------------------------------------------------- share links & nav
  const SHARE_KEYS = ['q', 'mode', 'stage', 'cls', 'source', 'biome', 'vmode', 'version', 'type', 'category', 'craft', 'sort', 'showHidden', 'hideVanity', 'hideBanners', 'hideStatues', 'hideCoins', 'hideThrowables', 'groupSets'];

  /** Filters that differ from the defaults, as a query string: #/?mode=pre&cls=Summon,Magic */
  function shareQuery() {
    const p = new URLSearchParams();
    for (const k of SHARE_KEYS) {
      const v = state[k];
      if (Array.isArray(v) ? v.length : v !== defaults[k] && v !== '' && v != null) {
        if (k === 'version' && state.vmode === 'any') continue;
        p.set(k, Array.isArray(v) ? v.join(',') : String(v));
      }
    }
    return p.toString();
  }

  /** Applies filters from a shared link; returns true when the link had any. */
  function applyShareQuery(query) {
    const p = new URLSearchParams(query);
    let any = false;
    for (const k of SHARE_KEYS) {
      if (!p.has(k)) continue;
      any = true;
      const v = p.get(k);
      if (Array.isArray(defaults[k])) state[k] = v ? v.split(',').filter(Boolean) : [];
      else if (typeof defaults[k] === 'boolean') state[k] = v === 'true';
      else state[k] = v;
    }
    if (any) {
      // A shared link sets the whole filter state: anything it doesn't mention goes back to its default.
      for (const k of SHARE_KEYS) if (!p.has(k)) state[k] = Array.isArray(defaults[k]) ? [] : defaults[k];
      state.limit = PAGE_SIZE;
      saveState();
    }
    return any;
  }

  function flash(sel, text) {
    const el = $(sel);
    const old = el.textContent;
    el.textContent = text;
    setTimeout(() => { el.textContent = old; }, 1500);
  }

  /** Counts on the My list and Compare tabs. */
  function updateNav() {
    const need = [...myList.want].filter((id) => !myList.have.has(id)).length;
    $('#nav-list-count').textContent = need ? String(need) : '';
    $('#nav-compare-count').textContent = compareIds.length ? String(compareIds.length) : '';
    const latest = (D.changes || [])[0];
    $('#nav-updates-count').textContent = latest && (latest.added || []).length ? '+' + latest.added.length : '';
  }

  // ---------------------------------------------------------------- routing
  /** Views shown in the side panel over the list. */
  const isPanel = (view) => view === 'item' || view === 'npc' || view === 'set';
  const LIST_VIEWS = ['list', 'compare', 'updates'];

  function parseRoute() {
    const h = location.hash.replace(/^#\/?/, '').replace(/\?.*$/, '');
    const parts = h.split('/').map(decodeURIComponent);
    if (parts[0] === 'item' && parts[1]) return { view: 'item', id: Number(parts[1]) };
    if (parts[0] === 'npc' && parts[1]) return { view: 'npc', name: parts.slice(1).join('/') };
    if (parts[0] === 'set' && parts[1]) return { view: 'set', name: parts.slice(1).join('/') };
    if (LIST_VIEWS.includes(parts[0])) return { view: parts[0] };
    if (parts[0] === 'new') return { view: 'new', sel: parts[1] && parts[2] ? parts[1] + ':' + parts.slice(2).join('/') : '' };
    return { view: 'browse' };
  }

  function renderList() {
    const r = parseRoute();
    const listRoute = isPanel(r.view) ? parseListHash() : r;
    const tab = listRoute.view === 'new' || LIST_VIEWS.includes(listRoute.view) ? listRoute.view : 'browse';
    document.querySelectorAll('.tabs a').forEach((a) => a.classList.toggle('active', a.dataset.tab === tab));
    document.body.dataset.tab = tab; // phones hide the Filters button on pages the filters don't apply to
    if (listRoute.view === 'new') renderWhatsNew(listRoute.sel);
    else if (listRoute.view === 'list') renderMyList();
    else if (listRoute.view === 'compare') renderCompare();
    else if (listRoute.view === 'updates') renderUpdates();
    else renderBrowse();
  }

  function parseListHash() {
    const h = listHash.replace(/^#\/?/, '').split('/');
    if (h[0] === 'new') return { view: 'new', sel: h[1] && h[2] ? h[1] + ':' + h.slice(2).join('/') : '' };
    return LIST_VIEWS.includes(h[0]) ? { view: h[0] } : { view: 'browse' };
  }

  function onRoute() {
    const r = parseRoute();
    const prev = currentRoute;
    currentRoute = r;
    if (isPanel(r.view)) {
      // Keep the list behind the panel; only render it if nothing is there yet.
      if (!prev || !main.innerHTML) renderList();
      if (r.view === 'npc') renderNpc(r.name);
      else if (r.view === 'set') renderSet(r.name);
      else renderDetail(r.id);
    } else {
      listHash = location.hash || '#/';
      closeDetailUi();
      // Returning from the detail panel to the same list keeps its scroll position and "show more" state.
      const sameList = prev && isPanel(prev.view) && JSON.stringify(parseListHash()) === JSON.stringify(r) && main.innerHTML;
      if (!sameList) { renderList(); window.scrollTo(0, 0); }
      else if (listDirty) renderList();
      listDirty = false;
    }
  }

  // ---------------------------------------------------------------- boot
  // Shareable searches: index.html#/?q=diamond
  const shared = location.hash.match(/\?(.*)$/);
  if (shared && applyShareQuery(shared[1])) history.replaceState(null, '', location.href.split('#')[0] + '#/');
  initFilters();
  window.addEventListener('hashchange', onRoute);
  $('#detail-backdrop').onclick = closeDetail;
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && !$('#detail').hidden) closeDetail();
    else if (e.key === '/' && document.activeElement !== $('#search') && !/input|select|textarea/i.test(document.activeElement.tagName)) {
      e.preventDefault();
      $('#search').focus();
    }
  });
  onRoute();
})();
