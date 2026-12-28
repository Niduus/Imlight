# Example customs

These are standalone Ahziael Share-format examples. They use existing game
templates and client presentation, and contain only original configuration
data. No extra mod loader, game assets or code is required.

| Example | What it demonstrates |
| --- | --- |
| [Spiral Observatory Trial](SpiralObservatoryTrial/SpiralObservatoryTrial.ahziael) | A disabled, private area variant and custom enemy encounter. |
| [Meridian Mend](MeridianMend/MeridianMend.ahziael) | A Blood Moon card with an authored heal and an amulet that carries it. |

Use **Customs → Share or import customs → Import** in Ahziael, select one
of the files, review the entries and conflicts, then confirm if appropriate.
The Share importer backs up changed files so its undo feature is available.
These examples are not automatically installed or enabled by the server.
Use a separate private test installation rather than a live world.

## Spiral Observatory Trial

This variant uses the existing Hall of Heroes arena, a modified two-minion
encounter and no reinforcements. The variant remains disabled. Importing it
does not modify the shared base zone or create an entrance. To test it,
review the variant in the Custom areas editor and configure a suitable sigil
in a dedicated test environment before enabling it. Template references and
the battle circle position come from the existing
`data/imlight/ZoneObjects/Lemuria-Interiors-LM_Z00_I08_HallofHeroesInner.json`.

## Meridian Mend

The original card definition has two pips, 90% accuracy and a 160-point
Life self-heal. The Observatory Lens amulet carries the card without extra
stats. It uses the existing Pixie card presentation (spell template
74836240, listed in `data/imlight/QuestSpellRewards.json`) and existing
amulet carrier. The original client may still show the original card
picture, name, animation and item tooltip. Importing the two definitions
does not grant gear or spells to an account.

Verify that the sample identifiers are unused when importing into an
existing installation; the example uses local custom IDs, not new game
template IDs. Use the ordinary Blood Moon editor and item-grant workflow
only in a private test environment.

## Verification scope

The actual managed Share parser and importer recognized all three entries
in fresh isolated install folders. The two card/gear entries were also
checked with the actual server data parsers, preserving the effects,
school, pip cost, accuracy and card linkage. No game launch, equipment
grant, cast or encounter completion was performed.
