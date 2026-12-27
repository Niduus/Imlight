# Instructions for AI agents

You are working on an Ahziael (Imlight) Wizard101 server for its owner. **Make every data change in this folder,
`Custom Overrides`. Never edit Ahziael's base files.**

## Hard rules

1. Do not edit, add or delete files in the server's `spiraldb-extra` folder, the server program files, `Config\Imlight.ini`
   (unless the owner asks for a setting), or anything in the Wizard101 game folders. The game's own files are never
   changed, by anyone.
2. To change one of Ahziael's data files: copy it from `..\spiraldb-extra\<same path>` to the same path in this folder,
   then edit the copy. Keep the same sub-folder and file name: that is how the server knows it replaces Ahziael's file.
3. To add a record (a quest, a drop table, a creature deck): add a new file in the matching SpiralDB folder here
   (`QuestTemplates`, `DropTables`, `CreatureSpellbook`, ...). Use the same JSON shape as Ahziael's files in that folder.
4. JSON must stay valid. In every object that has a `"$type"` key, `"$type"` must be the **first** key, or the file is
   skipped. A file that does not parse is skipped and Ahziael's own file is used; the server log says which and why.
5. To undo a change, delete your file from this folder. Do not "restore" anything in `spiraldb-extra`.
6. Do not put files here for: the Customs tab's saves, boss changes, player cheats, quest changes or drop odds
   (`spiraldb-extra\Customs`, `BossOverrides`, `PlayerCheats.json`, `QuestOptions.json`, `DropOdds.json`). Those are
   the owner's already and are ignored here; change them with Ahziael or its tools.
7. Do not write guides, notes or scratch files in the data folders here. Notes may go in a `Notes` folder here, which the
   server does not read.

## How it is read

- Every file here at the same relative path as a file of `spiraldb-extra` is read instead of it. SpiralDB-format records
  are read after Ahziael's and SpiralDB's, so a record with the same name (`m_questName`, a drop table's `Name`, ...)
  replaces theirs, and a new name is added.
- The server looks here every few seconds and reads the game data again while it runs; nobody is disconnected. A few
  files are read only at server start (see README.md, column "Live?").
- `[Custom Overrides] Enabled = false` in Imlight.ini (Ahziael: Create > Custom Overrides, "Use my overrides") turns the
  whole folder off, live. Use it to check whether a problem comes from a file here.
- The list of files you can override, with what each is, is in README.md next to this file.

## Before you finish

- Say which files you added or changed here, and what each change does, in plain words.
- If what the owner wants cannot be done with data files (it needs code), say so; do not edit the server's code or
  binaries. Code goes in the Plugins folder as source the server compiles, only if the owner asks for it.
