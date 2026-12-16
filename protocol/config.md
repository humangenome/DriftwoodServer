# The host mod's settings file

`<game folder>\BepInEx\config\com.humangenome.driftwood.host.cfg`

**DriftwoodServer.exe writes this file from `appsettings.json` on every start, so edits here don't last.** Change `appsettings.json` instead ([Settings](../README.md#settings)). This page is for anyone who starts the game with a tool of their own and writes this file themselves.

## Example

```ini
[Server]
BindAddress = 0.0.0.0
Port = 22003
Slots = 8
ServerName = Driftwood Cove
SaveRoot = C:\Driftwood\my-server\Saves

[Http]
Port = 22004
Password = change-me

[World]
Name = Driftwood
AutoSaveMinutes = 5

[Paths]
StateDirectory = C:\Driftwood\my-server\host-state
InstanceRoot = C:\Driftwood\my-server
```

Put comments on their own line, starting with `;` or `#`. A comment after a value becomes part of the value.

## Every setting

The last column is the name in `appsettings.json`. A dash means `appsettings.json` has no setting for it, so a server started with DriftwoodServer.exe uses the default.

### [Server]

| Key | Default | What it does | `appsettings.json` |
|---|---|---|---|
| `Enabled` | `true` | `false` refuses to start | - |
| `BindAddress` | `0.0.0.0` | The address the game port listens on | - |
| `Port` | `22003` | Game port, UDP | `gamePort` |
| `Slots` (or `MaxPlayers`) | `8` | Most players at once, 1 to 100 | `slots` |
| `StartDelaySeconds` | `10` | Wait before the world loads, 0 to 300 | - |
| `WorldReadyTimeoutSeconds` | `240` | How long the world may take to load, 30 to 1800 | `worldReadyTimeoutSeconds` |
| `ServerName` | empty | The name the Driftwood app shows. Empty shows the world name | `serverName` |
| `SaveRoot` | none | **Required.** The save folder, as a full path | `saveRoot` |
| `MuteAudio` | `true` | Keeps the game silent on the server | - |
| `CountHostPlayer` | `false` | Counts the server's own connection as a player | - |

### [Http]

| Key | Default | What it does | `appsettings.json` |
|---|---|---|---|
| `Port` | game port + 1 | Status and admin port, TCP | `httpPort` |
| `Password` | empty | The admin password. Empty turns off every route that needs it. Players don't use it to join | `authToken` |

### [World] and [Gameplay]

| Key | Default | What it does | `appsettings.json` |
|---|---|---|---|
| `[World] Name` | `Driftwood` | The world's file name: `<SaveRoot>\<Name>.txt`. Not `local`, which the game uses itself | `worldName` |
| `[World] AutoSaveMinutes` | `5` | 1 to 60 | `autoSaveMinutes` |
| `[Gameplay] FriendlyFire` | `true` | Players can hurt each other | `friendlyFire` |
| `[Gameplay] OneShotKills` | `false` | The game's One Shot option | `oneShotKills` |

### [Host] and [Performance]

| Key | Default | What it does | `appsettings.json` |
|---|---|---|---|
| `[Host] SuppressGhostHost` | `true` | Keeps the server's own character out of the world | `suppressGhostHost` |
| `[Performance] TargetFrameRate` | `0` | Frame rate cap. `0` is no cap, otherwise 20 to 1000 | `targetFrameRate` |
| `[Performance] IdleFrameRate` | `0` | Frame rate while nobody is on. `0` is off, otherwise 1 to 1000 | `idleFrameRate` |
| `[Performance] PauseWorldWhenEmpty` | `false` | Saves the world and stops it while nobody is on | `pauseWorldWhenEmpty` |
| `[Performance] PhysicsStepSeconds` | `0` | `0` keeps the game's own 0.01 seconds, otherwise 0.01 to 0.1. Higher saves little CPU and makes physics worse | - |
| `[Performance] NetworkTickRate` | `0` | `0` keeps the game's own 50 a second, otherwise 10 to 128 | - |

CPU figures for these are in [Running a Driftwood server](../docs/operations.md#cpu-use).

### [Identity], [Discord], [Chat] and [Leaderboard]

| Key | Default | What it does | `appsettings.json` |
|---|---|---|---|
| `[Identity] SteamWebApiKeyFile` | empty | A text file that holds only a Steam Web API key. Turns on the [Steam account check](http-api.md#post-apiv1identity) and real player names | `steamWebApiKeyFile` |
| `[Identity] SteamWebApiKey` | empty | The key itself. The file wins when both are set | - |
| `[Discord] WebhookUrl` | empty | The address Discord gives you for a webhook, `https://discord.com/api/webhooks/...`. `<server folder>\Driftwood\discord-webhook.txt` wins when both are set | `discordWebhookUrl` |
| `[Discord] AlertJoinLeave`, `AlertBoss`, `AlertIsland`, `AlertBlocked` | `true` | Which alerts are sent | - |
| `[Chat] PlayerCommands` | `true` | `!help`, `!stuck`, `!playtime` and `!top` in the game's chat | - |
| `[Chat] StuckCooldownSeconds` | `60` | How long a player waits between two `!stuck`. `0` is no wait | - |
| `[Leaderboard] Enabled` | `true` | The catch leaderboard | - |

### [Paths]

| Key | Default | What it does | `appsettings.json` |
|---|---|---|---|
| `StateDirectory` | `BepInEx\config\driftwood-state` in the game folder | Where `host-ready.json` goes and where `stop.requested` is read | `stateRoot` |
| `InstanceRoot` | the folder above the game folder | The server folder. `Logs\`, `Snapshots\` and `Driftwood\` are made here | `instanceRoot` |

## How the file is read

- The section counts: `[Http] Password` and `[Server] Password` are two different settings. A key without its section still works when no key with the right section is there.
- A key the host mod doesn't know is ignored. It's named in the log and listed in `unrecognisedConfigKeys` in [`host-ready.json`](readiness.md).
- A setting outside its range stops the start, with the reason in `host-ready.json`.
- A join password (`[Server] Password` or `JoinPassword`) also stops the start, because Driftwood servers can't check one yet.
- `SaveRoot` has no default on purpose. Without it, every server on the same Windows account would save into one folder and overwrite the others.
