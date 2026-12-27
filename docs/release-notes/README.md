# Release notes

Every change that players will notice adds one small file here, named after its branch or topic
(`bazaar-sell-confirm.md`). The release turns these into its "What's new" list (`tools/release-notes.ps1`), and
Ahziael's What's New page and pop-up show them.

A change without a file here still shows up, as its pull request's title, under "Everything else".

## What players see

The release page and the What's New pop-up read the same way, biggest first:

1. One line that counts the update, such as "This update has 6 new things, 3 changes and 24 fixes."
2. **Highlights**: the few changes most players care about.
3. **New**, **Changed** and **Fixed**, each split into areas (Quests, Battles, Ahziael app…), one short line per change.
4. The detail of each change, where to find it and how to test it, folded away under "More about each change" on the
   release page, and behind a "More" button in the pop-up. The What's New page shows it all.

So each note's title has to make sense on its own, as one line in a list.

## How to write one

One note per change, notes split by an empty line:

```
Fixed: The Bazaar Sell button sells again
Area: Shops and items
Clicking Sell now asks "Are you sure?" and pays the gold, instead of resetting the button.
Where: Elik's Bazaar in Olde Town, Sell tab
Test: Pick any gear on the Sell tab, press Sell, answer Yes, and check that your gold went up.
```

- **Title line**: `New:`, `Fixed:` or `Changed:`, then a short title, 80 characters or fewer. Say what the player gets
  or what works now ("The Bazaar Sell button sells again"), not what was broken inside.
- **`Area:`** (needed): one of `Ahziael app`, `AI helpers`, `Game overlay`, `Customs`, `Updates and backups`,
  `Speed and stability`, `Quests`, `Battles`, `Worlds and travel`, `Shops and items`, `Pets`, `Housing`, `Other`.
- **What it does** (optional): one or two plain sentences, 300 characters or fewer. What the player sees now. Leave out
  why it broke, how it was fixed, code, file, setting and pull request names.
- **`Highlight: yes`** (optional): for one of the few biggest changes of the update. The release shows at most six; with
  none marked, its first three new things stand in.
- **`Where:`** (optional): the page and tab, as the side bar shows them, split by `>`. The last part must be a tab's
  name for the Show me button to appear.
- **`Test:`** (optional): how to try it, in one or two sentences, 250 characters or fewer.
- A big change is several notes, each with its own title line. No `#` headings, `-` bullets, numbered steps or
  `**bold**` in a note.
- Never write Niduus's real first name, and never quote anyone's messages.

## The check

Every pull request runs `Patch notes read well` (`.github/workflows/build-check.yml`), which holds each note file it
adds or changes to the rules above and points at the line to fix. To run it yourself:

```
pwsh tools/release-notes.ps1 -Check -From origin/quality-assurance -To HEAD
pwsh tools/release-notes.ps1 -Check -Files docs/release-notes/my-change.md
```

To see a release page before it goes out:

```
pwsh tools/release-notes.ps1 -From v0.10.997 -To HEAD -Format Release
```

Older notes, written before areas and the check, still read as they did: they are listed under "Everything else".

## Bot-only changes

A change that only touches the bots (the `bots/` folder) puts its note in `bots/bot-notes/` instead. Those notes go
out with a bot update ("Publish bot update" on GitHub), not in Ahziael's patch notes.
