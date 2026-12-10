Fixed: Quest steps showing 0 in their text
Some quest steps read "Take Photo of 0 in", "Defeat 0 and Collect 0 in" or "Catch 0 in" in the quest helper and the quest book. The server now sends the game the step's target, place and count for every kind of step, not only for defeat, collect and use steps.
Where: Quest helper and quest book, photo, catch and collect steps.
Test: Take the photo quest "Ready, Aim, Shoot!" and check that the step names who to photograph and where.
