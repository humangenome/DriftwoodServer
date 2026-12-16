# Running a Driftwood server

The setup steps are in the [README](../README.md#set-it-up). This page covers what happens after that.

## What DriftwoodServer.exe does

You start DriftwoodServer.exe from a console, a scheduled task or a control panel. It starts and stops the game for you:

1. Checks the game's files against the build you pinned, and refuses to start if they changed.
2. Writes the server's settings from `appsettings.json` to `BepInEx\config\com.humangenome.driftwood.host.cfg`.
3. Starts How to Fish without a window.
4. Waits until the world has loaded, then prints `DRIFTWOOD_HOSTING`.
5. Zips the world into `Backups\` after every stop.

It exits with code 0 after a stop you asked for, and with code 4 when the server won't start or the game stopped unexpectedly, so a service manager can start it again.

## Stopping

Press `Ctrl+C`, or create a file named `stop.requested` in `host-state\`. Players see a `[Server]` line in chat, the world is saved, and the game closes. If the game doesn't close within 45 seconds (`gracefulStopSeconds`), DriftwoodServer.exe waits for the save files to stop changing and then ends it.

**Never end the game by its process name.** The server and your own copy of How to Fish are both called `How to Fish.exe`. Check the path first.

## When a server won't start

Open `host-state\status.json`. `phase` is `willNotHost`, and `reason` says why:

| `reason` mentions | What happened |
|---|---|
| "closed as it started (exit code 53)" | The game copy came straight from Steam, and it closes when anything but Steam starts it. See the known problem in [What you need](../README.md#what-you-need). |
| "the game's code has changed" | How to Fish was updated. Run `--verify-build` and pin the new values (step 5 of the README). |
| "the game build no longer contains ..." | The update changed something the server needs. Wait for a new DriftwoodServer release. |
| "queued an update", "not fully installed" or "last update of the game failed" | Steam was in the middle of changing the files when you copied them. Let Steam finish, then copy the game folder and the `steamapps` file again. |
| "host mod is missing" | `BepInEx\plugins\DriftwoodHost.dll` isn't in the game folder. Repeat step 3 of the README. |
| "did not finish loading" | The world took longer than `worldReadyTimeoutSeconds` (240). Read `host-state\unity.log`. |
| "could not bind UDP port" or "could not open its status port" | Another program uses that port, or Windows reserved it. `netsh int ipv4 show excludedportrange udp` lists the UDP ports Windows reserved (use `tcp` for the status port). |

`host-state\` also holds `host.log` (what DriftwoodServer.exe printed) and `unity.log` (the game's own log).

## Checking a copy without starting it

```powershell
C:\Driftwood\my-server\bin\DriftwoodServer.exe --verify-build C:\Driftwood\my-server\appsettings.json
```

Prints the hash of the game's code and Steam's build number, and whether they match what you pinned.

## Backups

There are two kinds, in two folders:

| Folder | Taken by | When |
|---|---|---|
| `Backups\` | DriftwoodServer.exe | After every stop, and when you run `--snapshot` |
| `Snapshots\` | The app's World backups window and the `snapshot` console command | When you ask, and before every restore or upload |

Both save the world first. `--snapshot` can only do that when `authToken` is set. Without it, the backup holds the last auto-save and says so.

Nothing in either folder is deleted for you. A backup the app takes is refused when it would leave less than 2 GB free on the drive.

To go back to a zip in `Backups\`, upload it with **Upload save** in the app's World backups window while the server runs. The server stops, and loads that world at the next start.

## CPU use

Measured with nobody on, on an Intel i3-7100, as a share of one core. Your numbers will differ.

| Settings in `appsettings.json` | Idle CPU |
|---|---|
| As in `appsettings.example.json` | 48% |
| `pauseWorldWhenEmpty: true` | 29% |
| `idleFrameRate: 5` | 13% |
| Both | 1% |

- **`idleFrameRate`** slows the server down to that many frames a second while nobody is on. It goes back to full speed when someone joins.
- **`pauseWorldWhenEmpty`** saves the world and stops it while nobody is on. Fish, birds and items stand still until someone joins.
- **`targetFrameRate`** caps the speed while people play. With no cap, one player used 65% of a core. With a cap of 30, 12%. Set it to 50 or more: How to Fish sends updates 50 times a second, and a lower cap can make movement choppy.

Without a cap, the first player adds about 15% of a core and the second about 11%.
