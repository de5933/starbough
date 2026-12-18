# Starbough

3D exploration engine for sci-fi settings with per-entity non-standard gravity (spin, thrust, planetary, mascons). Full design: `docs/architecture.md`.

## Commands

- Server: `cd server && dotnet run --project src/Starbough.Server` (http://localhost:5080, WebSocket at `/ws`)
- Server tests: `cd server && dotnet test`
- Client: `cd client && npm install && npm run dev` (http://localhost:5173, proxies `/ws` to the server)
- Client checks: `npm run typecheck`, `npm test`, `npm run build`
- Regenerate the placeholder models: `cd server && dotnet run --project tools/Starbough.ContentTool -- ring ../content/models/ring.glb` (and `-- ship ../content/models/ship.glb`; Fallen Branch's Safford habitats: `-- safford-ring ../content/models/safford-ring.glb`, `-- safford-arc danu ../content/models/safford-danu.glb`, likewise `obatala`, `enlil`; the player avatar: `-- avatar ../content/models/avatar.glb`)

## Rules

- .NET 10 (LTS), C#. Authoritative state in **doubles**, stored relative to the parent frame. Single precision only inside a local physics space.
- `Starbough.Simulation` stays free of rendering and transport. Prefer small, pure functions.
- Physics and frame math need unit tests against analytic results.
- Gravity regions are data on frames, never hard-coded. Asteroid behaviour must fall out of the mascon model, not be special-cased.
- Wire protocol changes must update both `server/src/Starbough.Server/Networking/Messages.cs` and `client/src/net/protocol.ts`.
- Content lives in `content/`; server and client load the same `.glb` files. Node suffixes: `-col` / `-colonly` colliders, `-ladder` climbable volumes, `-bounds` the volume a frame owns; empty nodes are markers (e.g. `Spawn`, `Crate.*`, `Seat.*`). See `content/README.md`.
- Coordinates are right-handed on both sides (the client sets `scene.useRightHandedSystem`). Rotating frames spin about their local +Z. The system (root) frame's +Z is stellar north: seen from +Z, the planets orbit clockwise.
- All tooling must be free. Ask before adding paid dependencies.
- Units: metres, seconds, kilograms.
