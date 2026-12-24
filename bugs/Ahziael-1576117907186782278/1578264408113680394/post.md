# Unable to Talk to Lady Oriel

- Forum: #🐞┃bugs in Ahziael
- Post: https://discord.com/channels/1576117907186782278/1578264408113680394
- Started by: ANON1
- Created: 2026-12-04T04:19:17.629Z
- Tags: NPC, Dialogue, Fixed, Quests
- Status: no longer tagged
- Messages: 7, attachments: 2
- GitHub issue: https://github.com/Niduus/Imlight/issues/1778
- Saved: 2026-12-24T03:54:12.209Z

## Opening post
**ANON1** · 2026-12-04T04:19:17.629Z

In the Main story quest "Monsters and Mazes," I am unable to get the Interact Prompt to pop up to talk to her for my quest.

![attachment 1.png](files/1578264408113680394-1.png)

![attachment 2.png](files/1578264408113680394-2.png)

## Reply 1
**ANON2** · 2026-12-04T08:22:08.165Z
_Replying to the opening post_

you can, the big problem is that the interaction is displaced behind her

## Reply 2
**ANON1** · 2026-12-04T08:24:20.249Z
_Replying to reply 1_

Gotcha

## Reply 3
**ANON3** · 2026-12-04T11:25:14.748Z
_Replying to reply 1_

Its the radius

## Reply 4
**ANON4** · 2026-12-10T04:30:19.902Z

It seems to still be broken

## Reply 5
**ANON5** · 2026-12-10T18:58:11.250Z

Walking behind her cues the talking to her the fix is making the proximity actually answer upon walking into the zone. It can be fixed by using m_proximityTag

## Reply 6
**ANON5** · 2026-12-11T13:04:44.408Z
_Replying to reply 4_

Sent the fix to Niduus and Momi for this.
