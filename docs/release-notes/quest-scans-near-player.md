Fixed: Lag from quests looking at the whole area
Every object and person in an area looked at every player's quests once or twice a second, however far away that player was, so quests that show or hide things (fetch quest items, people who appear for one step) slowed down battles and monsters for everyone there. Things near you still look at your quests just as often. Things far away look only now and then, and they all look again as soon as your quests change, so quest items and people still appear as you get near them.
Where: everywhere in the game.
Test: take a fetch quest and walk around a busy street; battles and monsters should move smoothly. The quest's items should still appear as you get close, and quest marks over people should change as soon as you take or finish a step.
