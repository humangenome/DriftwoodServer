<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/HumanGenome/Driftwood/main/docs/img/driftwood-logo-dark.png">
    <img src="https://raw.githubusercontent.com/HumanGenome/Driftwood/main/docs/img/driftwood-logo-light.png" alt="Driftwood" width="460">
  </picture>
</p>

<p align="center">
  <a href="#what-you-need"><img src="https://img.shields.io/badge/Platform-Windows_x64-blue.svg" alt="Platform"></a>
  <a href="https://store.steampowered.com/app/4001890/"><img src="https://img.shields.io/badge/Game-How_to_Fish-4aa3df.svg" alt="Game"></a>
  <a href="https://github.com/HumanGenome/Driftwood"><img src="https://img.shields.io/badge/Player_App-Driftwood-444.svg" alt="Player App"></a>
  <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img src="https://img.shields.io/badge/.NET-10.0-blueviolet.svg" alt=".NET 10"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-yellow.svg" alt="License: MIT"></a>
</p>

# DriftwoodServer

How to Fish has no dedicated server. Its co-op runs in a Steam lobby on one player's PC. DriftwoodServer runs How to Fish as a dedicated server on Windows. Players join by IP with the [Driftwood app](https://github.com/HumanGenome/Driftwood), or with its DriftwoodConnect mod from [Thunderstore](https://thunderstore.io/c/how-to-fish/p/HumanGenome/DriftwoodConnect/).

## Features

### 🧭 Join by IP
Players add your server's IP and port in the Driftwood app and press **Connect**, or type it into How to Fish's own **Join Game** box. Each player loads the character saved under their own Steam account, whatever order the crew joins in.

### 💾 World backups
The server saves the world and zips it while it runs. In the app's **World backups** window, the owner takes, downloads and restores backups and uploads a save from their PC. A restore takes effect when the server next starts.

### 🖥️ Server console
The owner connects the app's Console tab with the server's admin password: status, players, saves and backups, kick and block, a `[Server]` line in everyone's chat, the crew's shared wallet, moving the crew to another island, and sending a stuck player back to the island spawn.

### 💬 Chat commands and a catch leaderboard
Players type `!help`, `!stuck` (back to the island spawn), `!playtime` and `!top` into the game's own chat. The leaderboard credits each sale at the sell box to the player who caught the fish and keeps catches, earnings, bosses and playtime.

### 🔔 Discord alerts
Point the server at a Discord webhook and it posts joins and leaves, boss kills, island moves and blocked players trying to join.

### 🛡️ Game update check
The server starts only on the game version you checked it against. If a How to Fish update changed something the server needs, it won't start and names what changed, instead of running a server nobody can join.

### ⏸️ Pause when empty
Optional. With nobody on, the world stands still and the server uses much less CPU. The world is saved first, and the first player to join starts it again.

## What you need

- Windows 10, 11 or Server, x64
- Your own Steam copy of How to Fish, installed
- [Git](https://git-scm.com/downloads) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), both free. Step 4 uses both, and DriftwoodServer.exe needs .NET 10 every time it runs.
- Two open ports: one UDP port for the game, plus the TCP port directly above it

**Known problem:** since How to Fish 1.0.10, a copy taken straight from Steam can close as DriftwoodServer.exe starts it (exit code 53), because the game checks that Steam started it. We don't have a tested fix yet. If you see exit code 53 in step 7, the steps below can't get past it.

## Set it up

### 1. Make the folders

```
C:\Driftwood\my-server\
  How to Fish\        your copy of the game's files
  Saves\              the world lives here
  host-state\         status, logs, the stop file
  Backups\
  bin\                DriftwoodServer.exe
  appsettings.json
```

The world, the logs and the state live outside the game folder, so nothing that replaces game files can touch your world. (`appsettings.json` is created in step 5.)

### 2. Copy the game

Copy your installed game folder, by default `C:\Program Files (x86)\Steam\steamapps\common\How to Fish`, to `C:\Driftwood\my-server\How to Fish`. Copy it; never point the server at the Steam install itself. Steam updates the original whenever it likes, and a server should take a game update when you decide to (step 5 makes that a checked decision instead of an accident).

Optional: also copy `steamapps\appmanifest_4001890.acf` into `C:\Driftwood\my-server\steamapps\`. The build check in step 5 then reads Steam's own install record too.

### 3. Add the server files to the game

Download `DriftwoodServer-<version>.zip` from the [latest release](https://github.com/HumanGenome/DriftwoodServer/releases/latest) and extract it somewhere temporary, not into the game folder. Everything in the zip sits under `DriftwoodServer\bepinex\`. Extracted straight into the game folder, nothing loads and the game starts unmodded with no error.

Copy the pieces in from where you extracted them:

```powershell
$overlay = "C:\Driftwood\overlay\DriftwoodServer\bepinex"   # wherever you extracted it
$game    = "C:\Driftwood\my-server\How to Fish"
Copy-Item "$overlay\winhttp.dll"         $game
Copy-Item "$overlay\doorstop_config.ini" $game
Copy-Item "$overlay\BepInEx"             $game -Recurse -Force
```

Done when `winhttp.dll` and `doorstop_config.ini` sit next to `How to Fish.exe`, and `BepInEx\plugins\DriftwoodHost.dll` exists.

### 4. Build DriftwoodServer.exe

DriftwoodServer.exe starts the server, watches it and takes the backups. The release zip doesn't include it. Build it from this repo in PowerShell:

```powershell
cd C:\Driftwood
git clone https://github.com/HumanGenome/DriftwoodServer.git
dotnet publish DriftwoodServer/src/DriftwoodServer/DriftwoodServer.csproj -c Release -o C:\Driftwood\my-server\bin
```

### 5. Fill in the config and pin the build

Copy [`appsettings.example.json`](appsettings.example.json) from the folder you just cloned (`C:\Driftwood\DriftwoodServer`) to `C:\Driftwood\my-server\appsettings.json`, open it in any text editor, and set:

- `INSTANCE_ID`, everywhere it appears: replace it with `my-server`, your folder name from step 1. Keep the double backslashes in the paths.
- `steamAppsDirectory`: your `steamapps` copy from step 2, or `""` if you skipped it
- `serverName`: what players see in the Driftwood app
- `authToken`: the admin password for this server's Console tab and World backups in the Driftwood app. Set one. Without it, neither works.
- `gamePort`: the UDP port players connect to. `httpPort` stays `0`: the status and admin port then takes the port directly above `gamePort` on its own.
- `discordWebhookUrl` (optional): see [Settings](#settings).
- `steamWebApiKeyFile` (optional): the path to a text file that holds only your [Steam Web API key](https://steamcommunity.com/dev/apikey). With it, the server checks with Steam that each joining player owns the Steam account they claim.

Leave `worldName` alone once the server has run. Renaming it later starts a fresh world under the new name; the old world stays in `Saves\` under the old one.

Last, pin the game build. The server won't start until you pin the build you copied, so a Steam update can't break your server without you knowing. Set `pinnedBuild.assemblySha256` to 64 zeros, then ask the install for its real values:

```powershell
C:\Driftwood\my-server\bin\DriftwoodServer.exe --verify-build C:\Driftwood\my-server\appsettings.json
```

It prints `BUILD_PIN_FAILED`, a line that says the game's code has changed (expected this first time), and the real values:

```
assemblySha256=<64 letters and digits>
steamBuildId=<Steam's build number>
```

In `pinnedBuild`, set `assemblySha256` to the first value and `buildId` to the second (leave `buildId` as `""` if you skipped the steamapps copy). Run the command again and expect `BUILD_PIN_OK`.

The first lines of `build-check.txt` on the [latest release](https://github.com/HumanGenome/DriftwoodServer/releases/latest) list the `assemblySha256` values that release was checked on. If yours is one of them, the release was tested with your version of the game.

When Steam updates the game: update your Steam copy, copy the game folder again, run `--verify-build` again, and paste in the new values. If the update changed something the server needs, it names what changed and won't start. Wait for the next DriftwoodServer release.

### 6. Open the ports

Search for PowerShell in the Start menu, right-click it, choose **Run as administrator** and run:

```powershell
New-NetFirewallRule -DisplayName "Driftwood game" -Direction Inbound -Protocol UDP -LocalPort 22003 -Action Allow
New-NetFirewallRule -DisplayName "Driftwood api"  -Direction Inbound -Protocol TCP -LocalPort 22004 -Action Allow
```

Use your `gamePort` and `gamePort + 1` (see [Ports](#ports)). For players outside your home, also forward both to this PC on your router.

### 7. Start it

```powershell
C:\Driftwood\my-server\bin\DriftwoodServer.exe --config C:\Driftwood\my-server\appsettings.json
```

Two lines mean it worked. First `BUILD_PIN_OK`, then, after the world loads (give a fresh world a few minutes):

```
DRIFTWOOD_HOSTING port=22003 slots=8 world=Driftwood pid=4242
```

Everyone joins from the Driftwood app: add `<your address>:22003`, then **Connect**. After a player's first Connect, the same address also works in How to Fish's own **Join Game** box. Players with the DriftwoodConnect mod from Thunderstore use that box straight away.

### 8. Stop, back up, keep it running

- **Stop:** `Ctrl+C` in the console, or create a file named `stop.requested` in `host-state\`. Either way the world is saved, then zipped into `Backups\`.
- **Back up, while it runs:** `C:\Driftwood\my-server\bin\DriftwoodServer.exe --snapshot C:\Driftwood\my-server\appsettings.json` saves the world and zips it into `Backups\`.
- **After you restore or upload a world in the app:** the server stops so the new world can load. Run the step 7 command again.
- **It won't start?** Read `host-state\status.json`. `reason` is one plain sentence, and the common ones are explained in [docs/operations.md](docs/operations.md). The game's own output is in `host-state\unity.log`.
- **Update DriftwoodServer:** stop the server and repeat step 3 with the new zip. Then run `git -C C:\Driftwood\DriftwoodServer pull` and the `dotnet publish` line from step 4 again. Your settings, world and backups stay.
- **Survive reboots:** a Task Scheduler task, *At startup*, running the step 7 command.
- **After a crash:** DriftwoodServer.exe writes "This server stopped unexpectedly" to `status.json` and exits. It doesn't start the game again by itself. Run the step 7 command again.
- **More servers on the same machine:** repeat from step 1 in a second folder with its own ports, ten apart (22013, 22023, ...).

## Ports

| Port | Protocol | What uses it |
|---|---|---|
| `gamePort` (default 22003) | UDP | the game: players connect here |
| `gamePort + 1` | TCP | status and admin: the Driftwood app reads who is on here, and the owner's Console tab and World backups connect here |

Keep 22003 and its neighbors rather than 7777: many games default to 7777, and two servers on one port fail to start.

## Settings

The settings you can change, in `appsettings.json`. DriftwoodServer.exe rewrites the host's own config file from these on every start, so a hand edit there doesn't last. [protocol/config.md](protocol/config.md) lists every key the host reads.

| Setting | Default | What it does |
|---|---|---|
| `serverName` | empty | The name players see in the Driftwood app |
| `authToken` | empty | The admin password for the Console tab and World backups. Empty turns both off |
| `gamePort` | `22003` | The UDP port players connect to |
| `slots` | `8` | How many players fit. A full server turns the next player away. How to Fish's Steam page says 1 to 4 players |
| `worldName` | `Driftwood` | The world's file name in `Saves\`. A new name starts a new world |
| `autoSaveMinutes` | `5` | How often the game saves the world |
| `friendlyFire` | `true` | Players can hurt each other, as in the game's own default |
| `oneShotKills` | `false` | The game's own One Shot option |
| `pauseWorldWhenEmpty` | `false` | Stand the world still while nobody is on (see [Pause when empty](#%EF%B8%8F-pause-when-empty)) |
| `idleFrameRate` | `0` | How many frames a second the server runs while nobody is on. `5` uses about a quarter of the idle CPU ([figures](docs/operations.md#cpu-use)). `0` keeps it at full speed |
| `discordWebhookUrl` | empty | A Discord webhook for joins and leaves, boss kills, island moves and blocked players trying to join. A file named `discord-webhook.txt` in `C:\Driftwood\my-server\Driftwood\` does the same and wins when both are set |
| `pinnedBuild` | | The game build this server accepts (step 5) |

## Rent a server

[SurvivalServers.com](https://www.survivalservers.com/services/game_servers/how_to_fish/?utm_source=github&utm_medium=readme_install&utm_campaign=driftwoodserver) runs How to Fish servers with DriftwoodServer installed.

## Build from source

The supervisor builds with the .NET 10 SDK (step 4). The tests:

```powershell
dotnet test src/DriftwoodServer.Tests/DriftwoodServer.Tests.csproj -c Release
```

The host mod (`host-mod/DriftwoodHost`) compiles against the game's own assemblies, which are never committed. Point `-p:ManagedDir=` at your install's `How to Fish_Data\Managed`. `tools/ci/check-game-build.sh` compiles the host against one or more game builds and checks every game member it uses still exists on each; run it before trusting a build on a new game version. `scripts/package-server-overlay.sh` builds the release zip and refuses to package unless that check passes.

## Releases

Each [release](https://github.com/HumanGenome/DriftwoodServer/releases) carries `DriftwoodServer-<version>.zip`, the files step 3 copies into the game, and notes on what changed. Newer releases also carry `SHA256SUMS.txt`, the zip's SHA-256, `build-check.txt`, the game builds the server was checked against, and the source code of UnityDoorstop, the loader in the zip. The full history is in [CHANGELOG.md](CHANGELOG.md). The player app's releases are on the [Driftwood repo](https://github.com/HumanGenome/Driftwood/releases).

## Contributing

Bugs: [open an issue](https://github.com/HumanGenome/DriftwoodServer/issues) with the server version, the game build and the `reason` from `host-state\status.json` if it won't start. See [CONTRIBUTING.md](CONTRIBUTING.md) before a pull request. Security problems go through [private reporting](.github/SECURITY.md), never a public issue.

## Community note

Driftwood is a community project and is not affiliated with, endorsed by, or supported by Dazed Games. How to Fish is their game: [buy it on Steam](https://store.steampowered.com/app/4001890/).

## License

[MIT](LICENSE) © HumanGenome
