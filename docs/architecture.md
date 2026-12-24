# Starbough architecture

A 3D exploration engine for sci-fi settings (first setting: Fallen Branch). Players roam one hand-authored star system in first or third person: spinning stations, ships, surface settlements. The defining feature is believable non-standard gravity, computed per entity.

## Layout

| Path | What |
|---|---|
| `server/src/Starbough.Simulation` | Pure simulation: frames, gravity, orbits, physics glue. No transport or rendering. |
| `server/src/Starbough.Hosting` | The worlds a host runs, a player's session, and the messages. No transport. |
| `server/src/Starbough.Browser` | The host used by the site: WebAssembly, run by `client/src/sim` in a Web Worker. |
| `server/src/Starbough.Server` | Optional multiplayer host, ASP.NET Core. Fixed-tick loop, WebSocket endpoint `/ws`, `/health`. |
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
- Time warp (`TimeWarp`, keys , and .) is per world (the sender's): a tick at warp N runs N steps of the usual fixed size, so physics is exactly as at 1× (a test checks a warped run matches an unwarped one step for step). Ladder 1–100×; the server caps the warp actually run when the steps would overrun half a tick of wall-clock time, and snapshots carry both the warp in effect and the one asked for. Snapshot `tick` counts real ticks and `time` is world time; the client interpolates on the real clock (tick ÷ tick rate) so warped playback stays smooth.

### Ships and reparenting (M2)

- `Frames/ProfileMotion`: a flight plan of segments, each with constant linear and angular acceleration in the parent's axes (`MotionSegment.Burn`, `Coast`, and `Turn`, a rest-to-rest bang-bang rotation). Each segment is analytic, so a ship is still a pure function of time; a repeating plan must close (checked on load). Turns are about a fixed axis per segment, so they integrate exactly. In a frame on such a plan, gravity's translational (−a), centrifugal, Euler (−ω̇ × r) and Coriolis terms all come from the same `GravityField`. A test checks that, together, they keep a free body on its inertial straight line through a burn cut-off and a flip.
- The sample ship docks on the ring's axis at the hub port, in the non-rotating `station` frame. Its plan: 120 s docked, burn out at 0.5 g, flip, burn back through zero, flip, burn to a stop at the dock (220 s; farthest point ≈ 2.9 km). Cargo settles when the burn starts and slides under the flip's Euler force.
- Membership: each walkable frame's model can declare `-bounds` volumes. After each step the world asks `FrameMembership.Choose` where every entity belongs: a bounded frame nested inside its current one that contains it; else its current frame while that still contains it (overlapping bounds at a dock give hysteresis); else the deepest bounded frame that contains it; else the nearest unbounded ancestor (open space), else the unbounded frame whose origin is nearest (never some viewpoint an AU away). An entity in an unbounded frame stays there until a bounded frame claims it, however many open frames there are. `station` is walkable with no model: open space.
- Reparenting converts the body's full rigid state (position, velocity, orientation, angular velocity) exactly with `FrameTree.Convert`, then moves it to the new frame's physics space. A player takes a carried crate along; ladders and plumb points stay behind.
- Limitation: a body collides only with its own frame's geometry, so near a dock the two frames' colliders must line up (the ring's port and the ship's airlock tube are the same size, and the bounds overlap there). A body in open space passes through hulls until it enters their bounds.

## Orbits

The system frame's +Z is stellar north, the side from which the planets appear to orbit clockwise (their orbital angular momentum points along −Z). The client's axis gizmo shows the system's axes from the camera, so you can always find north.

Patched conics. Bodies and Lagrange-point stations are on rails (Keplerian elements, position is a pure function of time). Ships fly analytic conics around the dominant body, patch at SOI boundaries, and integrate numerically only while burning. Time warp is allowed only when nothing burns.

On rails (M3): a frame with `"orbit": {}` follows a `KeplerMotion` about its parent's origin, the ellipse through its `position` with its `velocity` at time 0 (left out: the circle, clockwise seen from the parent's +Z, at √(GM/r)). GM is the sum of the parent's gravity sources unless the orbit gives `gm`. Kepler's equation is solved by Newton's method each sample, so position, velocity and acceleration (−GM r/r³) are exact at any time and nothing drifts; bound orbits only. Its `orientation` and `angularVelocity` still spin it. A child frame with `"tidallyLocked": true` spins at its parent's mean motion (the parent must orbit without spinning), so its face to what the parent orbits stays put: Ereshkigal's ground (`ereshkigal-surface`) carries the settlement and the L1 and L2 viewpoints, where the star's pull, the planet's and the turning frame's centrifugal term cancel.

Every body in the Fallen Branch systems pulls as a point mass (GM from the bible's masses) and orbits its parent on a circle: planets their star, moons and Safford hosts their planet, the viewpoints their body. A binary's stars orbit the barycentre (the system origin, which has no gravity) at d·m_other/M, each with gm = G·m_other³/M², which gives both the two-body period. The hierarchy is an approximation: a frame orbits only its parent's GM, while the gravity field sums every source, so what is felt in free fall is the tides and the neighbours' pulls (under 10 mm/s² at every viewpoint and station frame, by test). Frames on an orbit are in free fall: the translational term cancels the pull of what they orbit. Data are circular and in-plane (e = i = 0); the code takes any bound state vector. Frame poses go out in every snapshot, so the client follows with no protocol change, and its orbit lines (the circle about the parent through the body) stay exact for this data.

## Light

Stars and planets are spherical `body` data on frames (`{ "radius": m, "luminosity": W, "temperature": K }`, centred on the frame's origin): luminosity makes it a light source, radius alone an occluder; a light source's effective temperature sets its colour (default 5,772 K, the Sun's). The sample's sun sits at the system origin (radius 6.957e8 m, 3.828e26 W, and a point mass) and the `station` frame orbits it 1 AU out, starting on root +X in the orbital plane. At 1 AU doubles resolve ~3e-5 m, which every frame and physics test tolerates; local physics stays in frame coordinates.

The client (`world/sunlight.ts`) computes the light at the camera from the hello's bodies and the interpolated frame poses, for each star (brightest first): the direction to it in the player's frame axes, and intensity (1 = the Sun at 1 AU, inverse square) times the visible fraction of its disc. Every other body, a second star included, can eclipse it. Eclipses: each nearer sphere covers a disc of angular radius asin(R/d); the hidden part is the circle-circle overlap on the sky (small-angle; full, annular, partial). Several occluders multiply (exact unless their discs overlap each other). An eye inside an occluder's radius (standing on a planet) sees it as a horizon. Each star gets a disc on the sky at its true angular size (0.53° for the Sun from 1 AU; never under about two pixels, so a distant companion shows as a bright point) and a lens flare, both dimming with its visible fraction; the flare's strength is logarithmic in the star's brightness (`flareStrength`), so a companion hundreds of AU away still flares, faintly. Each of the three brightest stars is a directional light in its blackbody colour (`world/blackbody.ts`), and the two brightest cast cascaded shadow maps, so a binary gives every object two shadows, each lit by the other sun. The eye adapts to the total: the total irradiance is compressed (square root, capped) and each star keeps its true share (`sunLightIntensities`); a star under 1% of the 1 AU light is switched off. In the Fallen Branch binaries the companions are far (Danu B 656 AU from A, Enlil B 30 AU), so their light is a bright star's, not a second sun's; the sample world's companion, 0.62 AU from the station, shows two shadows. No reflections.

Sky (protocol v18): a system file's optional `sky` describes its host galaxy, which the hello carries as `system.sky` (the server fills in the defaults). The client (`world/sky.ts`) draws the galaxy's unresolved glow as the sum of its `galaxy` components, each a `spheroid` or a `disc`. A spheroid is an ellipsoidal Plummer sphere seen from inside or outside, whose column along a line of sight is a closed form, coloured vertex by vertex on an icosphere behind the stars; and its resolved stars, a point cloud of black bodies, a `clustered` fraction drawn where the glow is (by rejection) and the rest evenly, each with the glow behind it added in so faint stars never show as dark specks. `saturation` scales every colour's saturation, since black bodies at stellar temperatures are pale. A disc (protocol v19, `world/galaxyDisc.ts`) is painted once as a 1536² map of its plane (exponential disc, bar, logarithmic spiral arms, dust lanes, star-forming knots, from a fixed seed) and drawn as a flat square standing where that plane is, so perspective foreshortens it; its stars are drawn from the map in proportion to each texel's light and solid angle. It is for galaxies seen from off their plane: edge-on it would vanish, and the loader rejects that. The sky turns with the root frame, like the plain star field a system without one gets.

Planets and moons (protocol v20): a `body` may carry a `surface` (a type, three colours, a seed and strengths; `SurfaceEntry`) and a `ring`, looks only, which the server validates, fills in and passes on. The client paints each surface once on the GPU, from the direction on the unit sphere so there is no seam, as 2048 × 1024 maps of colour, relief and its own light (`scene/planetTextures.ts`), the first time the body is more than 0.003 rad in radius; smaller, it is a plain ball in the surface's mean colour (as it is for the seconds the maps' shaders take to compile on first sight; each type's each map is a small shader of its own, since one for all took a real driver most of a minute). The painted globe is a separate mesh from the plain one: swapping materials on one mesh while asking whether the other is ready makes it flicker. `world/planetSurface.ts` turns it: once a `day`, or `locked` with its local +X to its parent frame's origin. This turning is for the eye only: ground to walk on is a frame of its own. Air is a glowing shell round the limb, lit where the sun reaches; a ring is a flat annulus whose shader works out what the planet hides and shades (`scene/planetShells.ts`), since impostors write no depth. The light on a world seen from space is evened out (`bodyExposure`), or those near a star would be white discs and the outer giants black. Below 2% of its radius in altitude a body is plain again, in its own `colour`, to match the site's ground.

## Rendering

Floating origin centred on the local player, logarithmic depth, and a scaled background scene for distant bodies. Skybox beyond the system.

## Networking

By default there is no network: the page starts a Web Worker (`client/src/sim/worker.ts`) that runs the simulation as WebAssembly, and `LocalConnection` exchanges with it the same messages the WebSocket server would send. Below, "the server" is whichever host is running. In the browser:

- The worker keeps 60 ticks a second against the real clock; if it falls more than 5 ticks behind, that time is dropped and the world runs slow.
- System files are bundled into the worker. A world's models are fetched, and the world built, when it is first joined (`HostedWorld`); until then only its clock runs. All of it starts afresh with the page; only the player's place and toggles are saved (a cookie).
- The build is trimmed and interpreted (Mono's jiterpreter), not compiled ahead of time: Mono's AOT compiler crashes on Bepu's SIMD code. A tick takes 1 to 4 ms on a desktop, so the highest time warps are capped (to about 5 or 10×, by world) well below what the native server manages.

The simulation is authoritative. Messages are JSON with a `type` discriminator (see `Starbough.Hosting/Messages.cs` and `client/src/net/protocol.ts`). Positions go over the wire relative to the entity's frame.

Protocol v3 (M2): `hello` carries your player id, the frame tree (with models) and your body size; `snapshot` (30 Hz) carries every frame's pose relative to its parent, and every entity, with players' up, mode and felt gravity terms (including thrust and Euler); the client sends `input` (axes, one-shot actions, look direction) at 30 Hz, naming the frame its view vectors are in, since the client learns of a reparent a round trip late and the server turns them. The client renders 70 ms behind the newest snapshot, interpolating entities and frame poses, in the player's frame: each frame's node is placed relative to it, the player's own frame is static, and the stars take the root's orientation. On a reparent, the camera is carried into the new frame's axes. No client prediction yet.

Protocol v6: the hello's frames carry their `body` (radius, optional luminosity) when they have one. v9 adds the optional `temperature` (K), v12 the optional `name` the client labels the body with (white text with a black outline under its disc on the sky, or across a disc that fills much of the view; ; toggles them). The client also draws each body's orbit line (O toggles them): the circle about its parent, in the parent's XY plane, through the body (exact for circular, in-plane orbits).

Worlds: the host runs every `content/systems/*.system.json` at once, each a `GameWorld` (id = the file name stem) with its own clock and time warp, in menu order (the system's `order`, then id). New connections join `Simulation:DefaultWorld` (default `nova-reach`; else the first world, with a warning); in the browser, the saved world. A world with players steps physics, the worlds sharing the tick's warp budget; a world nobody is in only advances its clock (`GameWorld.Idle`): frames on rails move on, bodies wait. Snapshots go only to the clients in that world. Fast travel points (`travelPoints` in the system file: a marker to stand on, or a position, in a walkable frame, with an optional `facing`, or `faceToward`, a frame whose origin to face at the moment of arrival) are validated on load (markers when the world loads its models); `GameWorld.Teleport` lets go of any crate or ladder and puts the player at the point, at rest in its frame, up against the local gravity (in open space, the frame's +Z levelled against the facing).

Protocol v8: `hello` adds `world`, `worlds` ({id, name}, menu order) and `travelPoints` ({id, name, frame}); the client sends `joinWorld` (leave this world for another's spawn, or respawn in this one; answered by a fresh `hello`, which the client treats as a full reset) and `travel` (a travel point id). Unknown ids are ignored. A teleported player's entity carries `teleport` ({seq, facing}) from then on; when `seq` changes the client snaps its view to `facing` instead of carrying it across the frame change, and its inputs echo the last `seq` applied (`input.teleport`) so the server ignores views from before the teleport.

Seats (protocol v10): `Seat*` markers in a frame's model (content/README.md). Interact while looking at a free seat within reach (crate first, then seat, then ladder) sits the player down: mode `seated`, the crouched capsule held on the cushion each step, at rest in the seat's frame with gravity off (so a pilot stays put through a burn and a flip), up along the seat's up. Sitting bumps the player's `teleport` seq with the seat's facing, so the client turns to face the seat's way; the view is free after that. Interact or jump gets up: crouched, 0.6 m in front of the seat on the floor below it, standing up straight on the next step if there is headroom. A seated player who is reparented (or teleports) leaves the seat.

Protocol v13: `input` adds `sprint` (held, Shift): walking at `SprintSpeed` (7 m/s) instead of 4, unless crouched. Space is jump and, held, the RCS up axis (Ctrl down); on a ladder it climbs, so only interact lets go of a ladder now.

Avatars (protocol v11): players' entities carry `facing` (the body's heading: the look levelled against up, kept when looking straight up or down; seated, the seat's forward) and `look` (the view). The client gives each player a copy of `models/avatar.glb` (rigged, with named clips; content/README.md) on its node, feet at the bottom of the body. `scene/avatarAnimation.ts` picks the clip from the player's state (seated: Sit; climbing: Climb at the speed along the ladder; floating: Float; on the ground: Walk or CrouchWalk at the speed along the floor, Idle or Crouch standing still) and cross-fades clip weights over 0.2 s; after the animations each frame the head turns toward `look` (clamped). The local player's avatar uses the local view, ahead of the server's echo.

## Milestones

- **M0** Scaffold. Server ↔ client over WebSocket, CI.
- **M1** One ring, one player: spin gravity, Coriolis tests. Done.
- **M2** A ship: thrust gravity, sliding crates, reparenting. Done.
- **M3** System scale: orbiting frames, floating origin. Orbits on rails (`KeplerMotion`, `orbit`, `tidallyLocked`) and point-mass gravity for every Fallen Branch body; the client renders round the local player (floating origin). Not yet: elliptical and inclined data.
- **M4** Surfaces: base globe and one settlement. Started: Ereshkigal's outpost. The planet is a point mass and still a sphere from afar; the site frame sits on its night side, on the tidally locked surface frame, its model an 11.6 km patch of terrain (a triangle-mesh collider, curved with the planet, past the horizon from the ground) and the buried settlement's surface works and entrance. Invisible walls close the patch. Not yet: walking anywhere else on the globe (terrain streamed round each player), surface detail seen from orbit.
- **M5** Multiple local players.
- **M6** Orbital flight: patched conics, SOI, burns, warp, planner.
- **M7** Asteroids: mascon gravity. Started: Safford Enlil's rubble-pile host (`enlil-host.glb`) is a triangle-mesh collider (`-colmesh`) with 606 mascons sampled from the same shape, and the station anchored on it. Against a 12,000-mascon reference its surface gravity is within 3° on average (21° and ×1.6 at worst, near a mascon).

## Open questions

- WebSocket vs SignalR (M0 uses raw WebSocket).
- Collision naming convention (in use: see `content/README.md`; confirm before real Blender content).
- System file format (JSON vs YAML) and schema.
- Orbit units and time scale; time-warp policy for multiplayer.
- Mascon authoring: hand-placed in Blender vs generated from mesh. (The content tool now generates them from its own procedural shape; a Blender rock would need a mesh-to-mascons step.)
