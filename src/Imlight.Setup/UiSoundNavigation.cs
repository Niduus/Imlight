namespace Imlight.Setup;

// Chapter selections remain themed. The main group expander plays the softer
// navigation sound separately (PlayTabNavigation), not the chapter cue.
internal static class UiSoundNavigation {
    internal static UiSoundCue ChapterCue(string page) => page switch {
        "Gear" => UiSoundCue.Gear,
        "Spells" => UiSoundCue.SpellCard,
        "Monstrology" => UiSoundCue.TreasureCard,
        "Collect Spells" or "Unlearn Spells" or "Spell Quests" => UiSoundCue.Spellbook,
        "Items" => UiSoundCue.Inventory,
        "Quests" or "My Quests" or "Quest Tree" or "Quest Editor" => UiSoundCue.QuestLog,
        "Furniture" => UiSoundCue.Furniture,
        "Recipes" => UiSoundCue.Crafting,
        "Vendors" or "Shops and Codes" => UiSoundCue.Vendor,
        "Badges" => UiSoundCue.Badge,
        "Locations" => UiSoundCue.WorldMap,
        "Teleport Rooms" => UiSoundCue.MapTransition,
        "Bosses" or "Best Gear" => UiSoundCue.RareItemInspect,
        "Pet Talents" or "Pet Derby" => UiSoundCue.Pet,
        _ => UiSoundCue.Navigate,
    };

    internal static void PlayChapter(string page) {
        var cue = ChapterCue(page);
        if (cue == UiSoundCue.Furniture) UiSounds.PlayFurniture();
        else UiSounds.Play(cue);
    }
}
