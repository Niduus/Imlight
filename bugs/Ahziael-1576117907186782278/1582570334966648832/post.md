# Reagents disappearing between zones

- Forum: #🐞┃bugs in Ahziael
- Post: https://discord.com/channels/1576117907186782278/1582570334966648832
- Started by: ANON1
- Created: 2026-12-16T01:29:30.591Z
- Tags: Items, Not Fixed
- Status: open
- Messages: 2, attachments: 0
- GitHub issue: https://github.com/Niduus/Imlight/issues/1815
- Saved: 2026-12-29T11:20:18.478Z

## Opening post
**ANON1** · 2026-12-16T01:29:30.591Z · edited 2026-12-16T17:01:40.425Z

certain reagents in my inventory/backpack disappear when moving between zones. it doesn't matter how i get them ether like buying, harvesting or giving me them through Ahziael they still disappear.

## Reply 1
**ANON2** · 2026-12-29T11:20:12.187Z
_Replying to the opening post_

```WizardReagentCollection.AddReagent()``` and ```SetReagentQuantity()``` locate existing database stacks by character ID and reaent template ID. if an older stack exists, they update its quantity without synchronizing its global item ID with the new backpack stack. however, ```WizardCollection.LoadWizard()``` reconstructs the reagent bag by matching the database's global IDs against the character's saved ReagentItemIds list.

this means a reagent can appear correctly in the current zone, bt disappear on transfer because the database stack has an older ID. there's also a related removal bug: when the final unit is removed, RemoveReagent() can receive a stack whose quantity is already zero, potentially leaving its old database record behind.

could you provide the names of a few affected reagents and confirm whether they previously reached zero or were moved through the shared bank? the most useful reproduction is to acquire one, consme or remove the entire stack, acquire it again, then change zones.

the fix should make reagent stack persistence and the backpack's ID list consistent in the same transaction, with careful reconciiation of existing orphaned stacks
