# Starbough architecture

A 3D exploration engine for sci-fi settings (first setting: Fallen Branch). Players roam one hand-authored star system in first or third person: spinning stations, ships, surface settlements. The defining feature is believable non-standard gravity, computed per entity.

## Layout

| Path | What |
|---|---|
| `server/src/Starbough.Simulation` | Pure simulation: frames, gravity, orbits, physics glue. No transport or rendering. |
| `server/src/Starbough.Server` | ASP.NET Core host. Fixed-tick loop, WebSocket endpoint `/ws`, `/health`. |
| `server/tests/*` | xUnit. Simulation math is tested against analytic results. |
| `client/` | TypeScript + Babylon.js + Vite. Thin client: render, input, (later) prediction. |
| `content/` | System definitions and `.glb` models, shared by server and client. |

## Reference-frame hierarchy

Space is a tree of frames (system → planet → site, station → ring, ship → interior). Every entity stores position, velocity and orientation **relative to its parent frame, in doubles**. Frames carry their own kinematics (orbit, angular velocity, linear acceleration). Entities reparent when they cross boundaries, converting state exactly. Each walkable frame gets its own physics space in local coordinates.

## Gravity

Per entity, per tick, summed over the frame chain:

- Rotating frame: centrifugal `-ω × (ω × r)` plus Coriolis `-2 ω × v`.
- Accelerating frame: `-a`.
- Massive bodies: `GM / r²`; irregular bodies as a sum over mascons.

"Down" is the direction of the total. Gravity regions are data on frames, not code.

## Orbits

Patched conics. Bodies and Lagrange-point stations are on rails (Keplerian elements, position is a pure function of time). Ships fly analytic conics around the dominant body, patch at SOI boundaries, and integrate numerically only while burning. Time warp is allowed only when nothing burns.

## Rendering

Floating origin centred on the local player, logarithmic depth, and a scaled background scene for distant bodies. Skybox beyond the system.

## Networking

Server is authoritative. Messages are JSON with a `type` discriminator (see `Networking/Messages.cs` and `client/src/net/protocol.ts`). Positions go over the wire relative to the entity's frame.

## Milestones

- **M0** Scaffold (this). Server ↔ client over WebSocket, CI.
- **M1** One ring, one player: spin gravity, Coriolis tests.
- **M2** A ship: thrust gravity, sliding crates, reparenting.
- **M3** System scale: orbiting frames, floating origin.
- **M4** Surfaces: base globe and one settlement.
- **M5** Multiple local players.
- **M6** Orbital flight: patched conics, SOI, burns, warp, planner.
- **M7** Asteroids: mascon gravity.

## Open questions

- BepuPhysics v2 vs alternatives (confirm in M1, esp. character controller).
- WebSocket vs SignalR (M0 uses raw WebSocket).
- Collision naming convention (proposal in `content/README.md`).
- System file format (JSON vs YAML) and schema.
- Orbit units and time scale; time-warp policy for multiplayer.
- Mascon authoring: hand-placed in Blender vs generated from mesh.
