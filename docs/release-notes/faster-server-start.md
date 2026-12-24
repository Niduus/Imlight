Fixed: The server starts twice as fast
The server took about 20 seconds before you could log in. It now takes about 10.
- The names of what stands in each zone are kept in Server/zone-tags.json, so the server no longer reads 767 zone files at every start. After a game patch it reads them once again.
- Root.wad is kept as a plain file in Server/wad-files, which reads faster than taking it out of the cache file. A patched Root.wad is written again and the old one removed.
- The spells are read side by side, and the login warm-up no longer holds the start.
Where: Server start.
Test: Restart the server twice and compare the time from "Imlight configuration loaded" to "Imlight may now be connected to": about 10 seconds the second time.
