# Broken quests

- Forum: #🐞┃bugs in Ahziael
- Post: https://discord.com/channels/1576117907186782278/1580933538088362014
- Started by: ANON1
- Created: 2026-12-11T13:05:27.805Z
- Tags: Fixed, Quests
- Status: no longer tagged
- Messages: 23, attachments: 4
- GitHub issue: https://github.com/Niduus/Imlight/issues/1798
- Saved: 2026-12-24T03:59:05.360Z

## Opening post
**ANON1** · 2026-12-11T13:05:27.805Z

_(no text)_

![attachment 1.png](files/1580933538088362014-1.png)

## Reply 1
**ANON2** · 2026-12-11T13:17:57.753Z

All three quest.

Attachment: [attachment 1.zip](files/1580936683598123078-1.zip)

## Reply 2
**ANON1** · 2026-12-11T14:03:37.209Z · edited 2026-12-11T14:03:47.208Z
_Replying to reply 1_

This is not only a Zamunda problem. This touches a lot of quests

## Reply 3
**ANON3** · 2026-12-11T16:22:05.933Z
_Replying to reply 2_

What quest are those

## Reply 4
**ANON1** · 2026-12-11T16:22:46.650Z
_Replying to reply 3_

A lot of Arc 2 quests apparently

## Reply 5
**ANON3** · 2026-12-11T16:22:58.351Z

Are those main quests

## Reply 6
**ANON1** · 2026-12-11T16:23:08.389Z

There's a mix of main quests and secondary quests

## Reply 7
**ANON3** · 2026-12-11T16:23:28.602Z

Uhm i may have missed some

## Reply 8
**ANON2** · 2026-12-11T19:13:05.846Z
_Replying to reply 6_

Well all you need to do is tell me what quest they are.

## Reply 9
**ANON1** · 2026-12-11T19:14:23.571Z
_Replying to reply 8_

A lot of those and that likely extends to quests I don't have

## Reply 10
**ANON1** · 2026-12-11T19:14:38.352Z

Checkout for Celestia Zafaria and Azteca

## Reply 11
**ANON2** · 2026-12-11T19:15:51.493Z

Okay no problem

## Reply 12
**ANON2** · 2026-12-11T19:15:59.578Z

Give me a bit

## Reply 13
**ANON2** · 2026-12-11T20:53:01.553Z

Still working on this specifically hang tight.

## Reply 14
**ANON2** · 2026-12-11T21:21:09.037Z

_(no text)_

Attachment: [attachment 1.zip](files/1581058281856831620-1.zip)

## Reply 15
**ANON1** · 2026-12-12T06:47:34.987Z
_Replying to reply 14_

What should I do to ensure Ahziael recognises those? I know the quest files location but still, I'm not sure they would recognise if there's clones or whatever.
Unless this .zip contains every quests as well as the fixed one, which would be the best way to do

## Reply 16
**ANON1** · 2026-12-12T06:47:43.920Z

Hadn't checked yet but I will soon

## Reply 17
**ANON2** · 2026-12-12T06:53:58.225Z
_Replying to reply 15_

Good question — you don't need a zip with every quest, and you don't need to do anything special for Ahziael to recognise them. Here's how it works:

Your server loads your base SpiralDB quest templates first, then everything in spiraldb-extra/QuestTemplates/, indexed by the m_questName inside each file. An extra file with the same name replaces the base quest wholesale; one your base doesn't have loads on its own. So the zip only ships the 23 fixed quest overlays — your SpiralDB capture supplies the other ~4,270 quests and these slot in by name. Ahziael reads the same files from disk, so what loads here is what it shows. Resyncing your base SpiralDB later is fine, spiraldb-extra is never touched by that.

The only way it breaks is clones — files load in parallel, so if two files carry the same m_questName, which one wins is basically random:

1. Exactly one file per quest in spiraldb-extra/QuestTemplates/ — delete older copies from earlier packages, *-copy files, backups in that folder, etc.
2. Put the overlays only in spiraldb-extra, never also into your base SpiralDB folder.
3. Each file's m_questName must equal its quest code (already fixed in these copies — empty name = quest silently never appears, no error).
4. In QuestFixes.json, delete older entries for these 23 quests before merging the new 48.

After restarting the game server, check the boot log for Quest fixes: N dialog lines with N > 0, confirm the quests show goals in Ahziael, and test one in-game (Were-Dunnit is a good one). If a quest is missing entirely, it's almost always rule 1 or 3.

## Reply 18
**ANON1** · 2026-12-12T07:12:27.057Z · edited 2026-12-12T07:12:29.630Z

Doesn't work

![attachment 1.png](files/1581207087458029610-1.png)

## Reply 19
**ANON1** · 2026-12-12T07:20:21.450Z

That doesn't change anything. I used the exact same .json syntax for merging the files yet it doesn't change. The problem remains there. I don't get what I've done wrong, I've just did what the .readme told me to do

## Reply 20
**ANON2** · 2026-12-12T07:30:14.357Z

Got time for a vc?

## Reply 21
**ANON1** · 2026-12-12T07:31:41.585Z
_Replying to reply 20_

Yes

## Reply 22
**ANON2** · 2026-12-12T07:45:43.191Z
_Replying to reply 21_

I’m in the vc here in the discord.
