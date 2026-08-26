# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

An SPT (Single Player Tarkov) **server-only** mod: appends a "Required Keys:" section, listing every key
needed somewhere in the quest, to the end of each affected quest's task description text.

**Why:** vanilla task descriptions don't mention which quests need a key you'd otherwise have no reason to
keep (e.g. Customs' Machinery key, needed only for a couple of quests). The user already has BetterKeys
installed (`user\mods\betterkeys`), which surfaces this per-key in item tooltips, but wanted the same
information visible directly in the quest description, so it shows up while reading/accepting a task, not only
when hovering the key itself.

Like NoMoreKillZones and ItemCountTooltip, this needs no client half — the whole thing is a one-time,
in-memory mutation of a locale string at server startup.

## SPT version

Targets SPT 4.1.3, same as the user's other mods (SkillPointsMod, ItemCountTooltip, TaskItemIndicator fork,
NoMoreKillZones — see their own CLAUDE.md files under `C:\Dev\`). Reference source for verifying real server
APIs: `C:\Dev\spt-reference\server-csharp` and `\server-mod-examples`.

## Build

```
dotnet build
```

Single project, `net10.0`, `Microsoft.NET.Sdk.Web` (matching every official `server-mod-examples` template and
this author's other server mods), output at `bin\Debug\QuestKeyInfo\QuestKeyInfo.dll`. No test or lint
scripts.

## Architecture

One file (`QuestKeyInfoHook.cs`) plus two shipped data files:

- **`QuestKeyInfoHook.cs`** — `[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)] : IOnLoad`, the exact
  pattern from `server-mod-examples/14AfterDBLoadHook`, reused directly from NoMoreKillZonesHook.cs's
  structure. `OnLoadAsync` reads `config/config.json` (`headerText`, default `"Required Keys:"`) and
  `config/quest-keys.json` (61 entries, see below), then for each entry does a one-off read of
  `"<questId> description"` from `LocaleService.GetLocaleDb("en")` (a fresh, correctly-deserialized snapshot of
  the *original* text — fine to read once) to compute `\n\n{headerText}\n- Key 1\n- Key 2\n...` appended to it.
  **Append, not replace** — the user's explicit instruction — so the original quest lore/flavor text is always
  preserved in full, with the key list added as a distinct trailing section.
  - Confirmed via direct inspection of the live `quests.json`/`en.json` that `Quest.Description` is itself just
    a locale key (literally `"<questId> description"`), matching the same key-based pattern already established
    for condition text in NoMoreKillZones.
  - **Persistence goes through `LocaleTable.Global["en"].AddTransformer`, not a direct write into
    `GetLocaleDb()`'s returned dictionary — this was a real bug, found and fixed 2026-08-26.** The original
    version wrote straight into the dictionary `GetLocaleDb()` returned; that dictionary is discarded and
    freshly rebuilt on every single call (`LazyLoad<T>.Value` re-deserializes from scratch every access, no
    memoization — confirmed by reading `LazyLoad.cs`/`LocaleTable.cs` in `SPTarkov.Server.Core`), so the write
    was silently lost the instant `OnLoadAsync` returned, regardless of whether the quest had been accepted —
    confirmed in-game on a **brand new profile**: freshly-encountered quests (Background Check, Provide
    Viewership) showed no appended text either. Fix: build a `Dictionary<questDescriptionKey, finalText>` for
    all entries, then register **one** transformer on `localeTable.Global["en"]` that applies every override on
    each fresh deserialize — the same pattern the server's own `CustomQuestService.AddQuestLocales` uses. See
    NoMoreKillZones' own CLAUDE.md "Known gaps" for the full investigation trail (same bug, found via that
    mod's parallel symptom first).
  - Logs a warning (not a hard failure) for any quest ID whose description key isn't found — meaning a game/SPT
    update changed that quest's ID, and this mod's data needs regenerating, not that the mod should crash.
  - No `templateTable` (quest database) injection needed at all — unlike NoMoreKillZones, this mod only ever
    touches locale strings, never quest structure/conditions/rewards.
  - Never writes to disk. Removing the mod (or an SPT update replacing the DB files) means the very next server
    start serves unmodified descriptions again — no cleanup needed.
- **`config/config.json`** — `{ "headerText": "Required Keys:" }`. Missing/unparsable file logs a warning and
  falls back to this default, same defensive pattern as every other mod in this family
  (`ModHelper.GetAbsolutePathToModFolder` + `FileUtil` + `JsonUtil`, reused directly).
- **`config/quest-keys.json`** — the 61-entry table: `{ quest (human label, for logging only), questId,
  keys: [{ id, name }] }`. **Auto-generated**, not hand-curated (unlike NoMoreKillZones' 31 zone-quest text
  strings) — the data here is purely mechanical (a list of real item names reversed straight out of BetterKeys'
  own data, no free-text writing/rewording involved), so a generator script was the right call rather than
  hand-typing 61 quests' worth of key lists.
    - Source: **BetterKeys' own live data** (`user\mods\betterkeys\db\<Map>.json`, one file per map), not the
      older `SPT-Expanded-Task-Text` TypeScript mod (`C:\Dev\spt-reference\SPT-Expanded-Task-Text`) — that repo
      was investigated first since the user linked it as a possible base, but it's built against the old
      pre-C# SPT server framework (TypeScript/Node.js, no C# equivalent to port), and its own bundled data
      (`db/QuestInfo.json`) only covers 455 of the live server's 558 quests (~82%) — evidently not updated for
      quests added since. BetterKeys is both currently installed/compatible and has more complete data, so it
      was used instead; the older repo remains useful only as a design reference for the richer per-objective/
      OR-grouped structure it used (`src/IQuestInfoModel.ts`), not adopted here since this mod works at
      quest-description granularity, not per-objective.
    - Generated via a one-off Python script (not checked into this repo) that reads every file in BetterKeys'
      `db\` folder except `_constants.json`, inverts each key's own `Quests: [questId, ...]` list into a
      `questId -> {keyId, ...}` mapping (a single key file only lists quests relevant to that key, so scanning
      all 11 map files and inverting covers every map uniformly), resolves each key's display name via the
      standard `<id> Name` / `<id> ShortName` locale lookup, and **dedupes by resolved display name** (not just
      by ID) — found during generation that some quests reference two different key template IDs which happen
      to share the exact same in-game name (e.g. two separate "Machinery key" items), which would otherwise
      print as a literal duplicate line in the appended text; the final list keeps one entry per unique name.
    - **Filters out stale quest IDs**: BetterKeys' own `Quests` lists referenced 3 quest IDs
      (`66058ccbc7f3584787181478`, `66058cd19f59e625462acc90`, `66058ccf06ef1d50a60c1f48`) that no longer exist
      in the live server's `quests.json` — skipped rather than shipped, so this mod never logs a false "not
      found" warning at startup for data that was already known-bad at generation time.
    - Covers **all 61 quests** BetterKeys has key data for — no curation/exclusion, matching the user's
      explicit "All of them" answer when asked about coverage.
    - If BetterKeys' own data changes (updated, more quests added) or the live quest database changes (SPT
      update), this file needs regenerating the same way it was built the first time — read `quests.json`,
      `en.json`, and BetterKeys' `db\*.json` fresh, don't hand-patch individual entries.

## Design decisions (confirmed with the user, not guessed)

- **Standalone new mod**, not bolted onto NoMoreKillZones or another existing mod — explicit user choice when
  asked, keeping this feature independently installable/removable.
- **Append to the existing description, never replace it** — the user's explicit instruction ("just appended to
  the end"). The original quest text (lore, briefing, hints) is always fully preserved.
- **All 61 quests BetterKeys has data for**, not a curated subset — explicit user choice ("All of them
  (Recommended)") over hand-picking which quests are "actually worth flagging."
- **BetterKeys chosen as the data source over the linked SPT-Expanded-Task-Text repo** — the user offered either
  option (clone/update that repo, or build fresh using BetterKeys' own data). Investigated both before
  deciding: the old repo is TypeScript against an incompatible server framework and only 82% complete against
  the live database; BetterKeys is already installed, actively maintained, and covers more quests. Not a
  guess — confirmed by actually cloning and reading the old repo's source and comparing quest counts against
  the live `quests.json` before choosing.
- **Quest-level granularity, not per-objective** — the old TS repo's richer model (`requiredKeys` per
  objective, OR-grouped alternatives) wasn't adopted; a single flat key list per quest matches what the user
  actually asked for ("Required Keys: and list any required keys for a quest") and is simpler to generate
  correctly from BetterKeys' own per-key (not per-objective) `Quests` field.

## Known gaps

- **Deployed to the live server, 2026-08-26, after fixing a real locale-persistence bug** (see the
  `LocaleTable.AddTransformer` note above) — the original `GetLocaleDb()`-direct-write version was installed
  and tested first, and silently didn't work (confirmed on a fresh profile: Background Check and Provide
  Viewership both showed no appended text despite correct source data). Fixed version is built and copied to
  `user\mods\QuestKeyInfo\`; not yet re-confirmed in-game after the fix.
- **English-only.** Same reasoning as NoMoreKillZones: only one real, verified source language, no attempt to
  guess translations for the other 15+ languages this server ships.
- **No per-objective granularity.** If a quest has multiple stages/objectives and a key is only needed for one
  of them, the appended list doesn't distinguish which — it's a flat "here's everything you might need a key
  for in this quest," not tied to a specific step. Matches the user's request as given; could be revisited if
  it turns out to be confusing in practice.
