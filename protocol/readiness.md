# `host-ready.json`

The host mod writes this file into its state folder (`host-state\` in the README's setup) every time something changes, and at least every two seconds while it runs. Each write replaces the whole file at once, so you never read half of one.

Use it to tell whether players can join. The game port opens before the world has loaded, so an open port or a running game doesn't prove that.

DriftwoodServer.exe reads this file and writes its own `status.json` beside it, with the same reason plus its own checks.

## How to read it

1. Check `timestampUtc` first. If the game freezes, the last file stays on disk and still says `Hosting`. DriftwoodServer.exe treats a file older than 30 seconds as unknown (`readinessStaleSeconds`).
2. Use `worldRunning` to decide whether the server is up, not `phase`.
3. If `bootAssertionsPassed` is false or `patchesFailed` isn't empty, the start failed.
4. `players` is `-1` when the number isn't known. Never read that as an empty server.
5. If `schema` isn't `1`, the format has changed. Don't guess.

## Is it up?

| Field | Type | What it says |
|---|---|---|
| **`worldRunning`** | bool | **True only when the world has loaded and players can join.** |
| `phase` | text | `Starting`, `Hosting`, `WillNotHost`, `Stopping` or `Stopped` |
| `reason` | text | One plain sentence. With `WillNotHost`, it's why the server didn't start |
| `timestampUtc` | date | When this file was written |
| `schema`, `product` | number, text | `1` and `Driftwood` |
| `pluginVersion`, `gameVersion` | text | The host mod's version and How to Fish's version |
| `serverStarted`, `localClientStarted`, `worldObjectPresent`, `islandLoaded`, `islandLoading` | bool | The steps behind `worldRunning`. The first false one shows where a start is stuck |
| `bootAssertionsPassed` | bool | Every needed change to the game went in, and the settings, save folder and player limit were read back |
| `uptimeSeconds` | number | Seconds since this start |

## Players

| Field | Type | What it says |
|---|---|---|
| `players` | number | Players on the server, or `-1` when the world isn't running |
| `slots` | number | The player limit you set |
| `transportMaxClients` | number | The limit the game's network layer uses. It should be `slots` + 1, because the server's own connection takes one |
| `connectedTransportClients` | number | Every connection, the server's own included |
| `roster` | list | `"<SteamID64>:<name>"` for each player |
| `displayNamesResolved`, `steamNameResolution` | bool, text | Whether every player has a real name, and why not |
| `identityVerified`, `identityUnverified`, `identityRefused`, `identityUnchecked` | number | How [Steam account checks](http-api.md#post-apiv1identity) went since the start |
| `blockedPlayers` | number | Entries on the block list |

## World

| Field | Type | What it says |
|---|---|---|
| `worldName`, `saveDirectory` | text | The world and the save folder really in use |
| `gameDir`, `instanceRoot`, `logsDirectory` | text | The folders the host mod found |
| `island`, `islandTotal`, `islandUnlocked` | number | The crew's island (counted from 1), how many there are, and how many are unlocked. `0` is unknown |
| `wallet` | number | The crew's shared money, or `-1` when unknown |
| `playerChatCommands`, `discordAlerts`, `leaderboardState` | text | `on`, `ok`, `off` or `failing`, with the reason |
| `leaderboard` | list | The top ten, in [this format](http-api.md#the-catch-leaderboard) |

## Speed

| Field | Type | What it says |
|---|---|---|
| `effectiveTargetFrameRate`, `frameLimiterActive` | number, bool | The frame rate cap in force, and whether it's working |
| `actualFrameRate` | number | Measured over about the last 512 frames |
| `frameTimeMeanMs`, `frameTimeP95Ms`, `frameTimeWorstMs` | number | How long a frame takes. A high worst time is a stall every player feels |
| `effectivePhysicsStepSeconds`, `effectiveNetworkTickRate`, `effectiveBindAddress` | number, number, text | The values in force |
| `loopIdling`, `idleTransitions` | bool, number | Whether the server is slowed down because nobody is on, and how often that changed |
| `worldPaused`, `worldResumeCount`, `worldSavesOnPause`, `worldSaveOnPauseFailures` | bool, number | Pause when empty: on now, times resumed, saves made before a pause, and saves that failed |

## Problems

| Field | Type | What it says |
|---|---|---|
| `patchesApplied`, `patchesMissing`, `patchesFailed` | list | Changes to the game that went in, weren't found, or failed |
| `featuresStoodDown` | list | Features that are off because this game version doesn't fit them |
| `gameApiDrift` | list | Game functions that changed shape since this release was built. Normally empty |
| `unrecognisedConfigKeys` | list | Settings in the file that the host mod doesn't know |
| `swallowedTotal`, `swallowed` | number, list | Game errors the host mod caught, in all and per function. Should be 0 |
| `logLinesHeldBack` | number | Repeated error lines left out of the log. The same line is written at most 5 times a minute, and 300 error lines a minute in all. If this keeps rising, the game is failing over and over |
