# Starbough

Space environment simulator with support for centrifugal and accelerational gravity.

A 3D exploration engine: an authoritative C#/.NET simulation server and a TypeScript + Babylon.js client, talking over WebSocket. See [docs/architecture.md](docs/architecture.md).

## Quick start

Requires the .NET 10 SDK and Node.js 22+.

```sh
# terminal 1
cd server
dotnet run --project src/Starbough.Server

# terminal 2
cd client
npm install
npm run dev
```

Open http://localhost:5173. You spawn on the deck of a spinning ring (100 m radius, 1 g at the deck). Click to capture the mouse.

| Key | Action |
|---|---|
| WASD, mouse | Walk and look |
| Space / C | Jump (or thrust up / down when floating) |
| E | Grab or let go of the spoke ladder; W/S climbs |
| G | Drop a crate. A red disc marks the point straight "down"; the crate lands antispinward of it (Coriolis). |
| V | First / third person |

The HUD shows your distance from the spin axis, felt gravity (centrifugal vs ω²r) and the Coriolis term (vs 2ωv).

## Layout

- `server/` – .NET solution (`Starbough.Simulation`, `Starbough.Server`, tests)
- `client/` – Vite + Babylon.js client
- `content/` – system definitions and `.glb` models (`server/tools/Starbough.ContentTool` generates the placeholder ring)
- `docs/` – design docs
