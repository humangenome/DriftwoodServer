# Start marker files

The host mod writes two files into `<server folder>\Logs\` on every start. A control panel can read them to check that a server really started the way it should. Both are deleted when a start begins, so an old file never counts for a new start.

Treat a missing file as a failed start.

## `.driftwood-saveroot`

One line: the save folder the server is really using.

```
C:/Driftwood/my-server/Saves
```

How to Fish keeps its saves in one folder per Windows user. Without a save folder of its own, every server on the same Windows account would read and overwrite the same worlds. The host mod points the game at `SaveRoot`, reads the setting back, and writes the result here. Compare it with the folder you asked for.

## `.driftwood-guards`

The changes the host mod made to the game, one per line:

```
Steamworks.SteamUser.GetSteamID
Steamworks.SteamFriends.GetPersonaName
Steamworks.SteamFriends.GetFriendPersonaName
...
```

Only changes that were really applied are listed. These three must be there: without them players can connect but never appear in the world.
