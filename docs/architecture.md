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

### Implementation (M1)

- `Frames/`: `ReferenceFrame` with a `FrameMotion` (a pure function of time; `UniformMotion` covers fixed, spinning and constantly accelerating frames). `FrameKinematics.Of(frame, t)` composes motion up the chain into inertial position, velocity, acceleration, orientation, Ω and Ω̇. `FrameTree.Convert` reparents a state between any two frames.
- `Gravity/`: `GravityField.For(tree, frame, t)` is built once per tick per frame; `Evaluate(r, v)` returns an `ApparentGravity` split into gravitational, centrifugal, Coriolis, Euler and translational terms. Real sources (`PointMass`, `MasconCluster`) are data on frames, with an optional influence radius.
- Tests check ω²r at several radii, 2ωv Coriolis, consistency with numerically differentiated inertial motion, frame composition (nested spins, gyroscopic Ω̇), and the dropped-object deflection against the closed form R(ωt − atan ωt) with t = √(R² − r₀²)/(ωr₀).

## Physics (BepuPhysics v2)

Confirmed in M1, using `BepuPhysics 2.5.0-beta.33` (the 2.5 line is the maintained one; the last stable, 2.4.0, is from 2022).

- One Bepu `Simulation` per walkable frame, in that frame's local coordinates (`Physics/FramePhysicsSpace`).
- Per-body gravity works: the pose-integrator callback evaluates the frame's `GravityField` at each body's own position and velocity every substep, so Coriolis is included. A free fall at 60 Hz with 4 substeps lands within 3% of the analytic deflection; a crate dropped on the deck lands antispinward as predicted.
- Bepu has no built-in character controller (its demo one is sample code). M1 uses a small custom one (`Characters/CharacterMotor` + `World/GameWorld`): a frictionless capsule with locked rotation, oriented to "up" each tick, velocity-driven walking, a ray cast for ground, ladder and zero-g modes, and RCS thrust (player-set strength, clamped server-side). Up follows −(static apparent gravity) at a bounded turn rate; when floating it follows the client's rolled camera up instead. The server reports what the interact key would do (`interaction`), so the on-screen prompt and the key always agree.
- Caveat: decks built from flat box segments have a slight crown in each segment, so spheres roll; boxes and capsules are fine.
- Bodies asleep on a deck would stay asleep when the deck's motion changes under them, so the world wakes a frame's bodies whenever its acceleration or spin (in its own axes) changes from the last tick.
- Time warp (`TimeWarp`, keys , and .) is world-wide: a tick at warp N runs N steps of the usual fixed size, so physics is exactly as at 1× (a test checks a warped run matches an unwarped one step for step). Ladder 1–100×; the server caps the warp actually run when the steps would overrun half a tick of wall-clock time, and snapshots carry both the warp in effect and the one asked for. Snapshot `tick` counts real ticks and `time` is world time; the client interpolates on the real clock (tick ÷ tick rate) so warped playback stays smooth.

### Ships and reparenting (M2)

- `Frames/ProfileMotion`: a flight plan of segments, each with constant linear and angular acceleration in the parent's axes (`MotionSegment.Burn`, `Coast`, and `Turn`, a rest-to-rest bang-bang rotation). Each segment is analytic, so a ship is still a pure function of time; a repeating plan must close (checked on load). Turns are about a fixed axis per segment, so they integrate exactly. In a frame on such a plan, gravity's translational (−a), centrifugal, Euler (−ω̇ × r) and Coriolis terms all come from the same `GravityField`. A test checks that, together, they keep a free body on its inertial straight line through a burn cut-off and a flip.
- The sample ship docks on the ring's axis at the hub port, in the non-rotating `station` frame. Its plan: 120 s docked, burn out at 0.5 g, flip, burn back through zero, flip, burn to a stop at the dock (220 s; farthest point ≈ 2.9 km). Cargo settles when the burn starts and slides under the flip's Euler force.
- Membership: each walkable frame's model can declare `-bounds` volumes. After each step the world asks `FrameMembership.Choose` where every entity belongs: a bounded frame nested inside its current one that contains it; else its current frame while that still contains it (overlapping bounds at a dock give hysteresis); else the deepest bounded frame that contains it; else the nearest unbounded ancestor (open space). `station` is walkable with no model: open space.
- Reparenting converts the body's full rigid state (position, velocity, orientation, angular velocity) exactly with `FrameTree.Convert`, then moves it to the new frame's physics space. A player takes a carried crate along; ladders and plumb points stay behind.
- Limitation: a body collides only with its own frame's geometry, so near a dock the two frames' colliders must line up (the ring's port and the ship's airlock tube are the same size, and the bounds overlap there). A body in open space passes through hulls until it enters their bounds.

## Orbits

The system frame's +Z is stellar north, the side from which the planets appear to orbit clockwise (their orbital angular momentum points along −Z). The client's axis gizmo shows the system's axes from the camera, so you can always find north.

Patched conics. Bodies and Lagrange-point stations are on rails (Keplerian elements, position is a pure function of time). Ships fly analytic conics around the dominant body, patch at SOI boundaries, and integrate numerically only while burning. Time warp is allowed only when nothing burns.

## Light

Stars and planets are spherical `body` data on frames (`{ "radius": m, "luminosity": W }`, centred on the frame's origin): luminosity makes it a light source, radius alone an occluder. The sample's sun sits at the system origin (radius 6.957e8 m, 3.828e26 W) and the `station` frame 1 AU out along root +X, in the orbital plane. Bodies have no gravity yet: the sun gets a point mass when orbits arrive (M3). At 1 AU doubles resolve ~3e-5 m, which every frame and physics test tolerates; local physics stays in frame coordinates.

The client (`world/sunlight.ts`) computes the light at the camera from the hello's bodies and the interpolated frame poses: the direction to the brightest star in the player's frame axes, and intensity (1 = the Sun at 1 AU, inverse square) times the visible fraction of its disc. Eclipses: each nearer sphere covers a disc of angular radius asin(R/d); the hidden part is the circle-circle overlap on the sky (small-angle; full, annular, partial). Several occluders multiply (exact unless their discs overlap each other). An eye inside an occluder's radius (standing on a planet) sees it as a horizon. The sun disc is drawn at its true angular size on the sky (0.53° from 1 AU) and dims with its visible fraction, flare included; the directional light and shadows follow the same values. No reflections.

## Rendering

Floating origin centred on the local player, logarithmic depth, and a scaled background scene for distant bodies. Skybox beyond the system.

## Networking

Server is authoritative. Messages are JSON with a `type` discriminator (see `Networking/Messages.cs` and `client/src/net/protocol.ts`). Positions go over the wire relative to the entity's frame.

Protocol v3 (M2): `hello` carries your player id, the frame tree (with models) and your body size; `snapshot` (30 Hz) carries every frame's pose relative to its parent, and every entity, with players' up, mode and felt gravity terms (including thrust and Euler); the client sends `input` (axes, one-shot actions, look direction) at 30 Hz, naming the frame its view vectors are in, since the client learns of a reparent a round trip late and the server turns them. The client renders 70 ms behind the newest snapshot, interpolating entities and frame poses, in the player's frame: each frame's node is placed relative to it, the player's own frame is static, and the stars take the root's orientation. On a reparent, the camera is carried into the new frame's axes. No client prediction yet.

Protocol v6: the hello's frames carry their `body` (radius, optional luminosity) when they have one.

## Milestones

- **M0** Scaffold. Server ↔ client over WebSocket, CI.
- **M1** One ring, one player: spin gravity, Coriolis tests. Done.
- **M2** A ship: thrust gravity, sliding crates, reparenting. Done.
- **M3** System scale: orbiting frames, floating origin.
- **M4** Surfaces: base globe and one settlement.
- **M5** Multiple local players.
- **M6** Orbital flight: patched conics, SOI, burns, warp, planner.
- **M7** Asteroids: mascon gravity.

## Open questions

- WebSocket vs SignalR (M0 uses raw WebSocket).
- Collision naming convention (in use: see `content/README.md`; confirm before real Blender content).
- System file format (JSON vs YAML) and schema.
- Orbit units and time scale; time-warp policy for multiplayer.
- Mascon authoring: hand-placed in Blender vs generated from mesh.
