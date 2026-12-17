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

Open http://localhost:5173. The HUD shows connection state, server tick and round-trip time.

## Layout

- `server/` – .NET solution (`Starbough.Simulation`, `Starbough.Server`, tests)
- `client/` – Vite + Babylon.js client
- `content/` – system definitions and `.glb` models
- `docs/` – design docs
