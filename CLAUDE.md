# Starbough

3D exploration engine for sci-fi settings with per-entity non-standard gravity (spin, thrust, planetary, mascons). Full design: `docs/architecture.md`.

## Commands

- Simulation for the browser (WebAssembly; rerun after changing `server/src`): `cd client && npm run sim`
- Client: `cd client && npm install && npm run dev` (http://localhost:5173; needs `npm run sim` first)
- Optional multiplayer server: `cd server && dotnet run --project src/Starbough.Server` (http://localhost:5080, WebSocket at `/ws`; open the client with `?server=ws://localhost:5080/ws`)
- Server tests: `cd server && dotnet test`
- Client checks: `npm run typecheck`, `npm test`, `npm run build` (needs `npm run sim` first)
- Regenerate the placeholder models: `cd server && dotnet run --project tools/Starbough.ContentTool -- ring ../content/models/ring.glb` (and `-- ship ../content/models/ship.glb`; Fallen Branch's Safford habitats: `-- safford-ring b ../content/models/safford-ring-b.glb` (likewise `a`, `c`), `-- safford-arc danu ../content/models/safford-danu.glb` and `-- safford-counterweights danu ../content/models/safford-danu-counterweights.glb` (likewise `obatala`, `enlil`), the anchors and gate works `-- safford-anchor nova-reach ../content/models/safford-nova-reach-anchor.glb` (likewise `danu`, `obatala`); the player avatar: `-- avatar ../content/models/avatar.glb`; Safford Enlil's rubble-pile host: `-- asteroid enlil ../content/models/enlil-host.glb <scratch>/enlil-host.gravity.json`, then copy that snippet's `station` (the `safford` frame's position and orientation), `bodyRadius` and `gravity` (the mascons) into `content/systems/enlil.system.json`; Ereshkigal's settlement site: `-- surface ereshkigal ../content/models/ereshkigal-site.glb <scratch>/ereshkigal-site.json`, whose `position` and `orientation` are the `ereshkigal-site` frame's)

## Rules

- .NET 10 (LTS), C#. Authoritative state in **doubles**, stored relative to the parent frame. Single precision only inside a local physics space.
- The game runs entirely in the browser (GitHub Pages): `Starbough.Simulation`, `Starbough.Hosting` and `Starbough.Browser` must work in trimmed, single-threaded WebAssembly (no file system, threads or reflection-based JSON).
- `Starbough.Simulation` stays free of rendering and transport. Prefer small, pure functions.
- Physics and frame math need unit tests against analytic results.
- Gravity regions are data on frames, never hard-coded. Asteroid behaviour must fall out of the mascon model, not be special-cased.
- Wire protocol changes must update both `server/src/Starbough.Hosting/Messages.cs` and `client/src/net/protocol.ts`.
- Content lives in `content/`; server and client load the same `.glb` files. Node suffixes: `-col` / `-colonly` box colliders, `-colmesh` triangle-mesh colliders, `-ladder` climbable volumes, `-door` sliding doors (`Airlock.<name>.*` doors interlock), `-bounds` the volume a frame owns; empty nodes are markers (e.g. `Spawn`, `Crate.*`, `Seat.*`, `Lamp.*`); materials named `*Glow` glow; `*Outside` materials are windows' opaque outer faces. See `content/README.md`.
- Coordinates are right-handed on both sides (the client sets `scene.useRightHandedSystem`). Rotating frames spin about their local +Z. The system (root) frame's +Z is stellar north: seen from +Z, the planets orbit clockwise.
- All tooling must be free. Ask before adding paid dependencies.
- Units: metres, seconds, kilograms.
