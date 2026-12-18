# Bazaar Sell

- Forum: #🐞┃bugs in Ahziael
- Post: https://discord.com/channels/1576117907186782278/1580976329778536478
- Started by: ANON1
- Created: 2026-12-11T15:55:30.139Z
- Tags: NPC, Not Fixed
- Status: open
- Messages: 8, attachments: 5
- Saved: 2026-12-18T17:12:15.699Z

## Opening post
**ANON1** · 2026-12-11T15:55:30.139Z · edited 2026-12-11T15:59:00.285Z

The issue with marketplace sales still persists. Have you managed to resolve this, or does it require some configuration in the panel? Nothing is selling—not clothing, household items, or anything else.
Interactions occur in multiple sales, but in a single sales interaction, a problem cycle develops.

![attachment 1.png](files/1580976329778536478-1.png)

## Reply 1
**ANON2** · 2026-12-11T21:33:08.024Z

_(no text)_

Attachment: [attachment 1.zip](files/1581061297506881617-1.zip)

## Reply 2
**ANON2** · 2026-12-11T21:38:13.813Z
_Replying to the opening post_

fastest unblock without rebuilding: panel Game Rules → [Bazaar]: set Enabled = true, Mode = Unlimited, restart the game server (confirm via their log for Bazaar: category … but the Bazaar is Closed/Disabled). The packaged patch makes it permanent regardless of bot/config state — apply, rebuild dotnet publish src/Imlight.Director -c Release, deploy DLLs, restart.

## Reply 3
**ANON3** · 2026-12-11T22:23:10.892Z
_Replying to reply 1_

is it possible to patch this if you dont build from source?

## Reply 4
**ANON2** · 2026-12-11T22:31:57.636Z
_Replying to reply 3_

Dmed you the answer.

## Reply 5
**ANON3** · 2026-12-12T01:33:22.304Z

no luck still sadly

![attachment 1.png](files/1581121755378876477-1.png)

## Reply 6
**ANON2** · 2026-12-12T05:46:17.631Z
_Replying to reply 5_

I’m working on it

## Reply 7
**ANON2** · 2026-12-12T05:56:41.093Z

working after this variation

Attachment: [attachment 1.zip](files/1581188020302905365-1.zip)

Attachment: [attachment 2.mov](files/1581188020302905365-2.mov)
