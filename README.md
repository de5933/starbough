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
| WASD, mouse | Walk and look (WASD thrusts when floating) |
| Space | Jump |
| C | Crouch (toggle): lower eye, slower walk; you stand up again only where there is headroom |
| Shift / Ctrl | RCS thrusters up / down |
| Mouse wheel | RCS strength (0.1 to 20 m/s²; above about 9.7 lifts you off the deck) |
| Q / E | Roll counterclockwise / clockwise (free in zero g; springs back when walking) |
| F | Interact. A prompt such as "[F] Climb ladder" appears exactly when F does something: in reach and facing the object. Climb or let go of the ladder (W/S climbs); look at a crate within about 3 m to pick it up, press F again to drop it. |
| G | Drop a crate. A red disc marks the point straight "down"; the crate lands antispinward of it (Coriolis). |
| V | First / third person |

Ctrl+W and similar browser shortcuts can't be captured by the page; avoid them while holding Ctrl.

The HUD shows your distance from the spin axis, felt gravity (centrifugal vs ω²r) and the Coriolis term (vs 2ωv).

## Layout

- `server/` – .NET solution (`Starbough.Simulation`, `Starbough.Server`, tests)
- `client/` – Vite + Babylon.js client
- `content/` – system definitions and `.glb` models (`server/tools/Starbough.ContentTool` generates the placeholder ring)
- `docs/` – design docs
