# Quest
Quest (aka VaxVox) is a time-travel experiment in gaming. It asks "what would happen if we mashed voxel, procedurally generated 100% manipulatable engines and AAA open world adventure games... with 1980s text only adventure games"?

## Play

Open `index.html` in a modern browser, or serve this directory as static files. No server, account, installation, or internet connection is needed after obtaining the files. The same browser game works on a phone and can be embedded in an iframe by a host that permits it.

Type `help` for commands. Explore with `look north` and `go north` (or just `north`). Use `hit tree with axe` or `mine east` to collect adjacent blocks, `mine down` to dig, and `place wood up` to change the world. Check `inventory` for recipes. Craft a beacon and use it at the altar three steps east of the starting point. You can continue exploring afterwards.

## Your saves

Type `save game` or select **Save game** to download a JSON file; use **Load game** to restore it. Progress is not saved automatically. You can transfer the file between browsers and devices, share it, or edit it with a text editor. For example, add `"gold": 1000000` to `inventory` and load the file; `inventory` will show it. Gold has no use yet. Save files are validated before replacing the current game.

## Scope

This is an early single-player prototype, not a complete open-world RPG. The world is generated from a seed, with coordinates limited to ±10,000 and up to 10,000 changed blocks per save. It has a short story objective, basic crafting and no combat, NPCs, cloud synchronization, native Android application, or OAuth login. Hosting it as static files does not provide private accounts or server-side sandboxes; keep your save files private if needed.

## Development

Run `npm test` with Node.js to run the engine tests. The game itself has no runtime dependencies.
