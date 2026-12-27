# Custom Overrides: your own changes to Ahziael's data

This folder is yours. Ahziael's updates never change or delete your files here (only this guide and AGENTS.md are
Ahziael's, and they may be refreshed by an update).

## The one rule

Put a file here at **the same place and with the same name** as one of Ahziael's own data files, and the server uses
yours instead. Ahziael's own data files are in the server's `spiraldb-extra` folder, next to this one.

| You want to change | Ahziael's file (in spiraldb-extra) | Your copy goes here (in Custom Overrides) |
|---|---|---|
| A shop's list | `Shops\live-shop-lists.json` | `Shops\live-shop-lists.json` |
| A boss's cheats | `BossCheats\12345.json` | `BossCheats\12345.json` |
| A quest | `QuestTemplates\questtemplates_WC-TUT-C01-001.json` | `QuestTemplates\questtemplates_WC-TUT-C01-001.json` |

- **Change something:** copy Ahziael's file here (same sub-folder, same name), then change your copy.
- **Add something new:** put a new file in one of the data folders below (a new quest file in `QuestTemplates`, a new
  drop table in `DropTables`). It is added to Ahziael's.
- **Undo:** delete your file. Ahziael's own comes back.
- **Check whether a problem is yours:** in Ahziael, Create > Custom Overrides, switch "Use my overrides" off. The server
  goes back to Ahziael's own files; switch it on again to get yours back.

Changes go in by themselves: the server looks at this folder every few seconds and reads it again while it runs, so
nobody has to log out. A file that is not whole JSON is skipped (Ahziael's own is used) and the server log says why;
Ahziael's Custom Overrides page shows it in red.

## What you can override

Records in SpiralDB's format (one file per record; a file replaces the record of the same name, a new one is added):
`QuestTemplates`, `DropTables`, `CreatureSpellbook`, `NpcInventory`, `NpcSpellInventory`, `NpcDropTable`,
`TreasureCardInventory`, `NpcSeamstress`, `BadgeDefinitions`, `ZoneTransfer`, `DungeonTeleports`.

Ahziael's own files (the whole file is replaced by yours):

| File | What it is | Live? |
|---|---|---|
| `BossCheats\<id>.json` | A boss's cheats | Live |
| `Shops\live-shop-lists.json` | Shop keepers' item lists | Live |
| `Shops\npc-zones.json` | Where each vendor stands (vendor guide) | Next server start |
| `VanillaTrainers\Trainers.json`, `TradeTrainers\Trainers.json` | Spell trainers | Live |
| `Gardening\Spells.json`, `Gardening\Harvests.json` | Gardening spells and harvests | Live |
| `Packs\SagaSpellements.json` | Pack spellements | Live |
| `Zones\zone-details.json`, `zone-links.json`, `zone-encounters.json` | Zone names, connections, encounters | Live |
| `WoodenChests\WoodenChests.json` | Wooden chest loot | Live |
| `DungeonExits.json` | Where dungeon exits lead | Live |
| `QuestFixes.json`, `QuestGoalEvents.json`, `QuestSpellRewards.json`, `QuestStepRenames.json`, `QuestsCountedDone.json`, `QuestCodeAliases.json` | Quest repairs | Live |
| `Housing\gauntlet-sigils.json` | House gauntlet sigil places | Live |
| `CrownShop\GameFileItems.json` | Extra Crown Shop items | Next server start |
| `GuildMuseum\Galleries.json` | Guild Museum galleries | Next server start |
| `Presets\VanillaTrainers.json` | Vendor and trainer presets (Customs tab) | Next server start |
| `Routes\proven-routes.json` | Walking routes | Next server start |

## What does not go here

- **The things you make in Ahziael** (Customs tab, boss changes, player cheats, quest changes, drop odds): they are
  already yours, saved in `spiraldb-extra\Customs`, `BossOverrides` and so on, and kept through every update. A copy
  here would be ignored.
- **Settings:** those are `Config\Imlight.ini`, already yours (Server > Settings in Ahziael).
- **Zone objects** (`ZoneObjects`) and the **Loyalty Store**: change them in Ahziael (Game Rules, Shops and Codes).
- **The server program itself:** compiled code cannot be overridden. Code goes in the Plugins folder (see Help > Guides).
- **The game's own files:** never. Ahziael never changes Wizard101's files, and nothing in this folder can.

Your files here are saved in Ahziael's backups (Ahziael > Backups) with the rest of your server.
