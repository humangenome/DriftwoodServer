# bench/: measuring tools, never shipped

Nothing in this folder is part of a Driftwood release. It's here so the CPU figures in [docs/operations.md](../docs/operations.md#cpu-use) can be measured again.

`DriftwoodBenchClient` joins a Driftwood server without a window, waits for its player to spawn and walks it around. It doesn't build, fight or fish, so real players use more CPU than it shows.

`corebench` measures how fast one CPU core is, to compare two machines.
