# Contributing to DriftwoodServer

This repo holds DriftwoodServer.exe and DriftwoodHost, the BepInEx mod that runs How to Fish as a dedicated server.

## Reporting a bug

[Open an issue](https://github.com/HumanGenome/DriftwoodServer/issues). Bugs in the player app go to the [Driftwood repo](https://github.com/HumanGenome/Driftwood/issues).

## Before you open a pull request

- `dotnet test src/DriftwoodServer.Tests/DriftwoodServer.Tests.csproj -c Release` passes.
- `dotnet build src/DriftwoodServer/DriftwoodServer.csproj -c Release` has no warnings. Warnings are errors there.
- If you changed the mod, `tools/ci/check-game-build.sh "<How to Fish>/How to Fish_Data/Managed"` passes against your own copy of the game.

## What we look for

- **Checks fail when they can't decide.** If a check can't read what it needs, it refuses. It never passes.
- **Swallowed exceptions are counted.** They go through `SwallowCounter`, so a repeating error shows up.
- **Patches go through the patch plan.** Add the target with a reason and whether the server can run without it. Don't call `Harmony.Patch` directly.
- **An unknown player count is `-1`, never `0`.** Zero means the world is running and nobody is on.
- **No game files, real IP addresses or personal details** anywhere in the repo.

## Security problems

Report them privately, never in a public issue. See [SECURITY.md](.github/SECURITY.md).
