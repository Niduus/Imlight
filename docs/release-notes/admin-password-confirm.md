Fixed: Setup asks for the admin password twice
Setting up the server now asks for the admin password a second time and only goes on when both match. A typo can no longer lock you out of your own admin account.
Where: Setup, step 6 of 7 (and the server installer's Admin account page).
Test: run Setup on a fresh folder, type two different passwords and see it ask again; type the same one twice and it goes on.
