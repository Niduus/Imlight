Fixed: The server's memory keeps growing all day
Every place in the world anyone had walked into stayed loaded until the server restarted, so the server grew from about 2 GB after a start to over 4 GB by night. A place nobody has been in for 20 minutes now closes, and the next wizard to go there loads it again, fresh, as after a restart. Dungeons already worked this way, and the places players log into stay loaded. The player database also keeps less memory set aside.
Where: the server; Ahziael tab > Memory > Close empty places after (minutes), where 0 keeps every place loaded as before.
Test: walk somewhere, leave it for 20 minutes, then go back; it loads like new. The server log shows a "Memory:" line every 30 minutes with how many places are loaded.
