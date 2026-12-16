# Security Policy

## Reporting a vulnerability

Report privately through GitHub's private vulnerability reporting:

**https://github.com/HumanGenome/DriftwoodServer/security/advisories/new**

There is no security email address for this project. Please don't open a public issue for a vulnerability.

## In scope

- Getting past the admin password on a route that needs it: `/api/v1/console`, anything under `/api/v1/snapshots`, and `/api/v1/status` or `/api/v1/save` from another computer. The full list is in [the API page](https://github.com/HumanGenome/DriftwoodServer/blob/master/protocol/http-api.md#routes).
- Loading another player's character through `POST /api/v1/identity` when the server checks Steam tickets.
- A world zip that writes outside the server's save folder.
- Reading or writing files outside the server's folder through a setting such as `saveRoot`, `stateRoot` or `worldName`.
- A setting that makes DriftwoodServer.exe run another command.
- Anything that lets one server read or write another server's world.

## Out of scope

- `/api/v1/health`, `/api/v1/players` and `/api/v1/manifest` answering without a password. They're public on purpose, so the Driftwood app can show whether a server is online. They never contain a Steam ID.
- What someone with the admin password does to their own server.
- Cheating, item duplication and other exploits in How to Fish itself. Report those to the game's developer.
- Vulnerabilities in the game or in BepInEx. Report those to their own projects.
