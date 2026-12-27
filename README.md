<p align="center">
  <img src=".github/assets/ahziael-logo.svg" alt="Ahziael" width="520" />
</p>

<h3 align="center">Your own private wizard adventure server. One app, one click.</h3>

<p align="center"><sub>This page is home to two apps by Niduus: <b>Ahziael</b>, the server app, and <b>Hellhound</b>, the bots' app.</sub></p>

<p align="center">
  <a href="https://github.com/Niduus/Imlight/releases/latest"><b>Download</b></a> ·
  <a href="#get-started">Get started</a> ·
  <a href="#whats-in-the-app">The app</a> ·
  <a href="#whats-in-the-game">The game</a> ·
  <a href="#hellhound">Hellhound</a> ·
  <a href="#for-developers">Developers</a> ·
  <a href="https://discord.gg/FtVU6dEerP"><b>Discord</b></a>
</p>

<p align="center">
  <a href="https://discord.gg/FtVU6dEerP"><img src="https://img.shields.io/badge/Discord-news%20%C2%B7%20updates%20%C2%B7%20bug%20reports-5865F2?logo=discord&logoColor=white" alt="Join the Discord"></a>
  <br>
  <sub>Join the <a href="https://discord.gg/FtVU6dEerP">Ahziael Discord</a> for news, updates and bug reports.</sub>
</p>

<p align="center">
  <a href="https://github.com/Niduus/Imlight/releases/latest"><img src="https://img.shields.io/github/v/release/Niduus/Imlight?label=latest%20version" alt="latest version"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-blue" alt="Windows 10 and 11">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Niduus/Imlight" alt="license"></a>
</p>

---

> [!CAUTION]
> **Please read before using Ahziael**
>
> Ahziael is a fan project for learning and fun. It is not made by, linked to, or supported by the original game's developer or publisher.
>
> Ahziael works hard to leave the original game's files unchanged and to block connections to the official live servers, but no tool can cover every case. By using Ahziael, you accept these risks:
> - Niduus, the contributors and the team are not responsible for anything that happens to your game files, or for any action the official game's staff may take against your account.
> - No support is given for problems caused by such actions.
> - We take no responsibility for anything outside this project and its Discord.
>
> **Use Ahziael at your own risk.**

**Ahziael** sets up and runs a private server for a classic wizard adventure game, right on your own PC. Press **Play** and the game opens on your server, not the official one.

It's built on [Imlight](https://github.com/Revive101/Imlight), the open source server by the Revive101 team, and adds thousands of quests, the game systems Imlight was still missing, new game modes, and an app that does all the technical work for you.

- **No game files are shared.** Ahziael reads what it needs from your own copy of the game.
- **Private servers only.** It refuses to connect to the official game.
- **Nothing to set up by hand.** No code, no command line, no config files.

## One page, two apps

This page is now shared by two apps that work together. Both are made by Niduus and come out here, on the [releases page](https://github.com/Niduus/Imlight/releases).

| App | What it is | Download |
|---|---|---|
| **Ahziael** | The server app: it sets up, runs and updates your own server, and opens the game on it. Start here. | `ImlightManager.exe` from the [latest version](https://github.com/Niduus/Imlight/releases/latest) |
| **Hellhound** | The bots' app: computer-played wizards that quest and battle on your server, and everything you need to watch and run them. Optional. | `Hellhound.exe` from the [Hellhound releases](https://github.com/Niduus/Imlight/releases?q=hellhound&expanded=true) |

You only need Ahziael to play. Hellhound is an extra you can add any time.


## Get started

You need a Windows PC with **the game installed** and opened at least once.

1. Download **`ImlightManager.exe`** from the [latest version](https://github.com/Niduus/Imlight/releases/latest).
2. Open it. The first setup takes a few minutes. It finds your game, builds your server, asks you to make an admin account, and puts an **Ahziael** shortcut on your desktop.
3. Open **Ahziael** and press **Play**.

Want the bots too? Download **`Hellhound.exe`** (see [Hellhound](#hellhound)) and open it next to Ahziael.

Ahziael updates itself each time it opens, and keeps your settings, accounts and characters. To remove it, uninstall it from **Windows Settings > Apps**. It asks before deleting any characters, and never touches your game install.

## What's in the app

One window, eight pages, and a search box that finds any page, setting, command, spell, item, creature, place or quest.

| Page | What it's for |
|---|---|
| **Play** | Play on your server or on other private servers you save. Design your own game overlay. Browse every chat command. |
| **Quests** | Follow your wizard's quests and every world's main story. Start, teleport to or finish any quest, or write your own. |
| **Progress** | Jump to a level or world with the real rewards, find the best gear for your level, and collect or unlearn spells. |
| **Database** | A searchable wiki of the whole game: spells drawn like the game draws them, gear, items, bosses, pets, and every place with one-click teleport. |
| **Create** | Make your own creatures, areas and cheats, and share them with other servers. |
| **Game Rules** | Pick game modes and change how battles, trainers, shops and events work. Turn any NPC, creature, zone or world off. |
| **Server** | Start and stop, change settings, manage accounts, read logs, see who's online, and manage a server on another PC. |
| **Help** | Step-by-step guides, what's new in each version, and credits. |

Almost every setting takes effect right away, with no restart.

## What's in the game

| | |
|---|---|
| **Quests** | 2,400+ extra quests across every world ([full list](data/quest-index.csv)), plus fixes to many more. Type `.stuck` if a quest ever stops you. |
| **Combat** | Criticals and blocks, Archmastery, Shadow magic, school pips, minions, Spell Fusion, spell upgrades, enchantments, treasure cards, real boss cheats (editable), and ranked PvP. |
| **Pets** | Care, snacks, levels, talents, jewels, hatching and the hatch kiosk, pet games and the Pet Derby. |
| **Housing and hobbies** | Houses, Castle Magic, crafting, gardening, fishing, the seamstress, Photomancy, cantrips, and mounts (including two-seaters). |
| **Friends and shopping** | Groups, Team Up, trading, guilds, mail, the Bazaar, the Crown Shop, the Loyalty Store and promo codes. |
| **Endgame** | Dungeons, Deckathalon towers, guild raids and the Guild Museum. |
| **Game modes** | **Randomizer** (shuffles schools, spells, drops and creatures, with seeds, a race mode and a quest-safe Tame mode), **Die = Delete**, Astral schools, open every door, and more. |
| **Your creations** | Custom creatures with their own stats, deck, cheats and drops (`.joinme <creature> <number>`), and custom areas with their own exits, NPCs and bosses. |
| **Commands** | Dozens of chat commands. Type `.help` to list them, or `.tp` and a place's name (even part of it) to go there. |

<sub>Some content comes from data the game doesn't include, like quests, drops and shop lists. It's filled in from <a href="https://github.com/Revive101/spiraldb">SpiralDB</a> and this repository's <a href="data">data folder</a>, so a few areas may still be missing pieces.</sub>

## Hellhound

**Hellhound** is the bots' own app, created by **Niduus**. Bots are wizards played by the server itself: they quest through the story, fight, and learn as they go. Everything to do with them lives in Hellhound, so Ahziael stays light for everyone who just wants to play.

- See every bot on your server live: where it is, its quests, its map and its battle hand.
- Switch each bot on or off, and change their settings and commands.
- Watch what the bots have learned, live, with no new download.

To start, set up Ahziael first, then download **`Hellhound.exe`** from the [Hellhound releases](https://github.com/Niduus/Imlight/releases?q=hellhound&expanded=true) and open it. It finds your Ahziael server by itself and updates itself from this page.

## Playing with friends

- Friends install Ahziael and add your server's address on the **Play** page.
- It works on the same PC, on your home network, and over the internet.
- Other admins can manage your server from their own PC (**Server > Remote**, encrypted, admins only).
- Players can move their account to another server with **Account Transfer**.

---

## How it's made

Ahziael is **vibecoded**: it's built by describing what it should do in plain words, with the code written by **various AI models**, such as Claude, GPT, DeepSeek, Gemini, etc. If you want to keep building on it, Claude Opus 5.5 is the recommended model.

## For developers

You don't need anything below to play.

<details>
<summary><b>Run the server by hand</b> (Linux, or without the app)</summary>

<br>

You'll need the [.NET 10 SDK](https://dotnet.microsoft.com/download), your own copy of the game client, and a patch server such as [Aurorium](https://github.com/Revive101/Aurorium) (set `PatchServerInternalUrl` in `[Patch Server]`). Player data uses [RavenDB](https://ravendb.net/); leave `PlayerDatabaseUrl` empty and an embedded one starts by itself.

Settings are in `Imlight.ini` (`src/Imlight.Director/Config/`, copied to `Config/` on build), and each one is explained in the file. **Change `AdminAccountUsername` and `AdminAccountPassword` before the first start.**

```bash
dotnet run --project src/Imlight.Director
```

When the log says `Imlight may now be connected to.`, start the game with `-L 127.0.0.1 12000`.

</details>

<details>
<summary><b>Build from source</b></summary>

<br>

```bash
git clone --recurse-submodules https://github.com/Niduus/Imlight.git
```

[Imcodec](https://github.com/Jooty/Imcodec) (a submodule) generates code from the game's own definitions, which aren't shared here. Before building:

1. Copy a type dump JSON (the newest in `data/typedump/`, or one from [wiztype](https://github.com/wizspoil/wiztype)) into `submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/`.
2. Unpack your `Root.wad` with `imcodec wad unpack` and copy the `*Messages*.xml` files into `submodule/Imcodec/src/Imcodec.MessageLayer/GeneratorInput/`.

```bash
# The server
dotnet build src/Imlight.sln

# The Ahziael app
dotnet publish src/Imlight.Setup -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:ImlightEdition=Manager
```

App details and installer options: [src/Imlight.Setup/README.md](src/Imlight.Setup/README.md).

</details>

<details>
<summary><b>What's where</b></summary>

<br>

| Folder | Contents |
|---|---|
| [`src/`](src) | The server and the Ahziael app |
| [`data/`](data) | Quests, drops, decks, shops, zone exits and boss cheats added on top of SpiralDB ([guide](data/README.md)) |
| [`overlay-addons/`](overlay-addons) | Overlay add-ons you can download inside Ahziael |
| [`installer/`](installer) | A lighter installer for dedicated server hosts |
| [`tools/`](tools) | Scripts that build the records in `data/` |
| [`docs/`](docs) | How the server works, and the patch notes |

</details>

## Credits

Ahziael stands on the work of a lot of people. Thank you all.

| Who | For |
|---|---|
| **Niduus** | Ahziael and Hellhound |
| **Revive101 team** | [Imlight](https://github.com/Revive101/Imlight), the server this project is built on, and [SpiralDB](https://github.com/Revive101/spiraldb), its world data |
| **Phill** | [Aurorium](https://github.com/Revive101/Aurorium), the open source patch server |
| **Jooty** | [Imcodec](https://github.com/Jooty/Imcodec), which reads the game's file formats |
| **Atmoplex** | Wizard404, for its wiki data |
| **J3** ([j3txgh](https://github.com/j3txgh)) | The Astral Observatory design of Ahziael |
| **Kronos team** | The [Grimoire](https://kronos-project.github.io/grimoire/foreword.html), notes on how the game works |
| **Revive101 community and QA** | Finding and hunting down bugs |
| **Mitsu** | Being the first person to break Ahziael so badly it had to be reinstalled. Top-tier QA! |

<p align="center"><b>Created by Niduus</b></p>

## License

Like Imlight, Ahziael and Hellhound are licensed under the [GNU Affero General Public License v3.0](LICENSE).
