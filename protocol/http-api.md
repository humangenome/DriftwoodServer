# HTTP API

The host mod answers HTTP on the **game port plus one**, TCP (22004 for a server on 22003). The Driftwood app uses it for the online badge, the Console tab and World backups, and a control panel can use it the same way. How to Fish servers don't answer Steam's server query, so this is also how a tool checks whether a server is online.

Requests and replies are JSON, except for the world zips. There's no HTTPS.

## Routes

| Route | Who can call it | What it does |
|---|---|---|
| `GET /api/v1/health` | anyone | Is the server online, its name and player count |
| `GET /api/v1/players` | anyone | Player names and time on the server |
| `GET /api/v1/manifest` | anyone | The mods the server has loaded |
| `POST /api/v1/identity` | anyone with a game connection | Tells the server which Steam account is joining |
| `GET /api/v1/status` | signed, or from the same computer | Everything a control panel needs, Steam IDs included |
| `POST /api/v1/save` | signed, or from the same computer | Saves the world now |
| `POST /api/v1/console` | signed | Runs one console command |
| `GET /api/v1/snapshots` | signed | Lists the backups |
| `POST /api/v1/snapshots` | signed | Saves the world and takes a backup |
| `GET /api/v1/snapshots/{id}/download` | signed | Downloads a backup |
| `POST /api/v1/snapshots/{id}/restore` | signed | Restores a backup, then stops the server |
| `POST /api/v1/snapshots/import-restore` | signed | Uploads a world zip and restores it, then stops the server |

Any other path is `404`. The routes anyone can call never return a Steam ID.

## Signing a request

Send two headers:

```
X-Driftwood-Timestamp: <unix seconds>
X-Driftwood-Signature: <signature>
```

The signature is lowercase hex:

```
key       = SHA256(admin password)               32 raw bytes, not hex
text      = METHOD + "\n" + path + "\n" + timestamp + "\n" + hex(SHA256(body))
signature = hex(HMAC-SHA256(key, text))
```

- The admin password is `authToken` in `appsettings.json`. With none set, every signed route answers `401`.
- `path` has no host and no query string: `/api/v1/console`.
- With no body, use the SHA-256 of nothing.
- The timestamp may be up to 300 seconds off, and each signature works once.

To test your code: password `driftwoodgolden01`, `POST`, `/api/v1/save`, timestamp `1700000000` and no body give the signature `71de34180e92f178131f264f640c09c8cd1f6df83645eba6abf364182c403be0`.

**Large requests.** Also send `X-Driftwood-Content-Sha256: <hex(SHA256(body))>`. From another computer it's required for a world upload and for any body over 16 KB. The server checks the signature before it reads the body, then checks that the body matches.

## Limits

| What | Limit | Reply |
|---|---|---|
| Body on a route anyone can call | 4 KB | `413` |
| Body on other routes | 64 KB | `413` |
| World upload | 64 MB | `413` |
| Body hash missing on a large request | | `428` |
| No `Content-Length` (chunked) | | `411` |
| Wrong signatures from one address | 5 in 10 minutes | `429` with `Retry-After` |
| Connections from other computers | 16, and 4 per address | closed |
| Uploads and downloads at once | 4 | `503` |

After 5 wrong signatures the address can't use signed routes for 1 minute, then 2, 4 and so on up to 15. A right signature clears the count. An old timestamp, a missing signature or a repeated one doesn't count. The same computer is never blocked, and the routes anyone can call keep working.

## `GET /api/v1/health`

```json
{
  "ok": true,
  "instance": "Gull Rock",
  "server_name": "Driftwood Cove",
  "driftwood_version": "0.1.19",
  "driftwood_build": "1.1.3",
  "gameplay_port": 22003,
  "max_players": 4,
  "player_count": 2,
  "password_protected": false,
  "phase": "Hosting"
}
```

`200` means players can join right now. While the world is loading, or if the server is stuck, the answer is `503` with `"ok": false` and `"player_count": -1`.

`instance` is the world name, and `driftwood_build` is How to Fish's version. `password_protected` is always `false`, because Driftwood servers have no join password.

## `GET /api/v1/players`

```json
{
  "instance": "Gull Rock",
  "count": 1,
  "players": [{ "name": "Wren", "connected_seconds": 412, "ping_ms": 38 }]
}
```

`ping_ms` is left out when the server can't measure it. The list is empty while the world isn't running.

## `GET /api/v1/manifest`

```json
{
  "manifest_version": 1,
  "instance": "Gull Rock",
  "driftwood_version": "0.1.19",
  "generated_unix": 1755900000,
  "server_mods": [
    { "id": "com.humangenome.driftwood.host", "name": "Driftwood Host", "version": "0.1.19", "ours": true }
  ],
  "required": [],
  "recommended": [],
  "blocked": []
}
```

`server_mods` is what BepInEx really loaded. The other three lists are always empty for now.

## `GET /api/v1/status`

Version, phase, reason, port, slots, world and `roster` (`"<SteamID64>:<name>"`), plus:

```json
{
  "players": 1,
  "worldRunning": true,
  "pending_restore": "",
  "island": 2,
  "islandTotal": 5,
  "islandUnlocked": 3,
  "islandChanging": false,
  "wallet": 1234,
  "walletEuro": 0,
  "islandCentre": [-200, 598.7],
  "islandRadius": 55,
  "uptimeSeconds": 4210.5,
  "positions": [
    { "id": "76561190000100001", "name": "Wren", "connected_seconds": 412, "x": -196.9, "y": -1, "z": 612 }
  ]
}
```

- `players` is `-1` while the world isn't running. Don't treat that as an empty server.
- `island` counts from 1. `0` means unknown.
- `wallet` and `walletEuro` are the crew's shared money. `-1` means unknown, or a game version without euros.
- `islandCentre` is `[x, z]`, and `null` when no island is loaded. With `islandRadius` you can place `positions` on a map picture.
- A player the server can't place has no `x`, `y` and `z`.
- `pending_restore` names a backup that's waiting for the next start.
- `leaderboard`, `leaderboardState` and `playerChatCommands` are described below.

## `POST /api/v1/save`

Answers `{"saved": true}` once the world file holds the save. If it didn't work, the answer is `500` with `"saved": false` and an `error`.

## `POST /api/v1/console`

Send `{"command": "status"}`. The answer is `{"ok": true, "output": "..."}`.

A command that's refused or unknown also answers `200`, with `"ok": false` and the reason in `output`.

| Command | What it does |
|---|---|
| `help` | Lists the commands |
| `status`, `version`, `world` | The server, the versions, the world and its auto-save time |
| `players` | Who is on, with SteamID64 and time |
| `save` | Saves the world |
| `snapshot`, `snapshots` | Takes a backup, lists the backups |
| `kick <who>` | Removes a player. They can join again |
| `block <who>`, `unblock <id>`, `blocked` | Keeps a player out, lets them back in, shows the list |
| `say <text>` | Sends a `[Server]` line to everyone's chat |
| `money`, `money add <n>`, `money remove <n>` | Shows or changes the crew's shared money, up to 1,000,000 at a time |
| `island`, `island next`, `island prev`, `island set <n>` | Shows the crew's island or moves everyone. `set` unlocks the island if the crew hasn't reached it |
| `spawn <item>` | Drops an item next to a player. Use the in-game name |
| `killboss` | Ends the boss fight as a normal kill |
| `rescue <who>` | Sends a player back to the island spawn |
| `top [n]` | The catch leaderboard, 10 rows unless you say how many |
| `audit [n]` | The last owner actions, 20 unless you say how many |

- `<who>` is a SteamID64 or the name of a connected player. If two players share a name, use the SteamID64.
- Blocks go by SteamID64, never by name. The list is in `<server folder>\Driftwood\blocklist.txt`, so a restored world doesn't undo a block. A blocked player who joins is removed within about 2 seconds. A player whose app doesn't send a Steam ID (Driftwood app older than 0.1.4) can't be matched.
- Every command that changes something for players is written to `<server folder>\Logs\owner-actions.log`, with the time and who did it: `console` for a signed request from another computer, `panel` for one from the same computer, `chat` for a player's `!stuck`, and `server` for the block list.
- `stop` and `restart` aren't here. Stop the server through DriftwoodServer.exe or your control panel, so the world is saved and backed up.

## `POST /api/v1/identity`

How to Fish doesn't tell the server which Steam account is joining. The Driftwood app and the DriftwoodConnect mod send it here before the player spawns, so each player loads their own character.

```json
{ "clientId": "3", "steamId": "76561190000100001", "name": "Wren", "ticket": "<hex>" }
```

`clientId` and `steamId` are numbers sent as text. `ticket` is optional: a Steam Web API ticket from the player's own Steam, made with `SteamUser.GetAuthTicketForWebApi("driftwood")`, as hex and up to 3,000 characters.

The server accepts the Steam ID only when:

- it's a real personal account ID,
- the request comes from the same IP address as that game connection, and
- nobody else on the server has that ID. If the same address already has an older connection with it (a crashed game that hasn't timed out), the older one is removed.

A connection keeps the first ID it gets.

The answer is `{"ok": true}`, also for a caller with no game connection, so the route can't be used to find out who is on. A player on their own connection also gets `"claim": "accepted"` or `"claim": "refused"`. A request that isn't in this format gets `400`.

A refused player can still play, on a temporary character, and a `[Server]` line in chat says why.

### The Steam account check

With a Steam Web API key on the server (`steamWebApiKeyFile`), the server asks Steam whose ticket it is:

| Ticket | First time this server sees the ID | This server has checked the ID before |
|---|---|---|
| Belongs to that Steam ID | accepted | accepted |
| Belongs to someone else, or Steam rejects it | refused | refused |
| None (older app) | accepted, not checked | refused |
| Steam can't be reached, or no key | accepted, not checked | accepted only from the address of the last checked join |
| Too many checks (2 per connection, 30 per server in 10 minutes) | accepted, not checked | refused |

The IDs a server has checked are kept in `verified-steam-ids.txt` in its state folder, each with a salted hash of the address.

## Backups: `/api/v1/snapshots`

A backup is a zip of the server's save folder, kept in `<server folder>\Snapshots`. None is ever deleted for you.

- `GET /api/v1/snapshots` answers `{"snapshots": [{"id": "...", "taken_unix": 0, "size_bytes": 0, "sha256": "..."}]}`, newest first.
- `POST /api/v1/snapshots` saves the world, takes a backup and answers `{"snapshot": {"id": "..."}}`. If the world can't be saved, or the drive would have less than 2 GB free, no backup is taken and `error` says why.
- `GET /api/v1/snapshots/{id}/download` sends the zip, with its SHA-256 in `X-Driftwood-Sha256`.
- `POST /api/v1/snapshots/{id}/restore` and `POST /api/v1/snapshots/import-restore` replace the world.

### How a restore works

1. The zip is unpacked and checked. It's refused if it's damaged, holds more than 64 MB or 1,000 files, has a path outside the folder, has a file name Windows can't save, or would leave less than 2 GB free on the drive.
2. The world file is renamed to this server's world name if it's the only one in the zip. With several worlds and none of that name, the restore is refused.
3. The current world is saved and backed up.
4. The answer is `{"ok": true}`, and then the server stops.
5. At the next start, the new world is moved into place before it loads. If that fails, the old world is put back. If even that fails, the server refuses to start instead of making an empty world.

A refused restore leaves the world as it was. An uploaded zip also stays in the backup list. **DriftwoodServer.exe doesn't start the server again after a restore.** Start it yourself, or have your control panel do it.

## Player chat commands

Players type these into How to Fish's own chat:

| Command | What it does |
|---|---|
| `!help` | Lists the commands |
| `!stuck` | Sends the player back to the island spawn |
| `!playtime` | Their time on this server, this visit and in total |
| `!top` | The top three on the catch leaderboard, and their own place |

- The game has no private chat from the server, so everyone sees the answer. The command itself isn't shown.
- A player gets one answer every 3 seconds, and the whole crew at most 12 in 10 seconds.
- `!stuck` works once a minute per player. It's refused during a boss fight, while the crew is changing islands, while the player is down, and while they're driving the boat.

## The catch leaderboard

`leaderboard` in `/status` and in [`host-ready.json`](readiness.md) holds the top ten:

```json
[
  {
    "rank": 1,
    "steamId": "76561190000100001",
    "name": "Wren",
    "catches": 12,
    "earnings": 3450,
    "bosses": 1,
    "playtimeSeconds": 8040,
    "bestCatch": "Tuna",
    "bestCatchWorth": 800,
    "lastSeenUnix": 1756100000
  }
]
```

- A catch counts for the player who hooked the fish, even if someone else picks it up.
- Earnings count when the fish is sold at the sell box, for the player who caught it.
- A boss counts for the player who lands the last hit. Bosses killed by an explosion or by `killboss` count for nobody.
- Only players who joined with the Driftwood app or DriftwoodConnect are on the board.

The board is kept beside the world in `<SaveRoot>\<world>.leaderboard.tsv`, so backups include it and a restored world brings its own board back.
