Fixed: Pet heals going to an enemy
Pet May Cast heals such as the Healing Current talent were cast on an enemy instead of on the pet's owner. The game's own copy of that pet spell carries an empty extra step aimed at an enemy, and the server used to aim the whole spell there. Empty steps no longer decide who a pet spell, a delayed spell or a boss cheat spell is cast on.
Where: Battles, pet May Cast talents.
Test: Fight with a pet that has Energizing or another healing May Cast and watch the heal land on your wizard.
