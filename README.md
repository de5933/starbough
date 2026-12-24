# Starbough

Space environment simulator with support for centrifugal and accelerational gravity.

A 3D exploration engine: a C#/.NET simulation and a TypeScript + Babylon.js client. It runs entirely in the browser, single player, with the simulation compiled to WebAssembly in a Web Worker, so any static host will do. See [docs/architecture.md](docs/architecture.md).

## Quick start

Requires the .NET 10 SDK and Node.js 22+.

```sh
cd client
npm install
npm run sim   # builds the simulation to WebAssembly; again after changing anything in server/src
npm run dev
```

Open http://localhost:5173. You spawn on the deck of a spinning ring (100 m radius, 1 g at the deck). Click to capture the mouse.

A ship docks at the hub's north port on the spin axis. To board, climb the spoke ladder to the hub, walk to the hub's north wall (the +Z end) and climb the ladder up it to the square port on the axis. The ship's airlock is shut: look up into the port and press F to open its outer door, drift in, close it behind you (F, looking back at it), wait for the airlock to cycle (4 s), then open the hatch into the hold. Each airlock lets only one of its doors open at a time. Ereshkigal's settlement has one too, in the corridor from the ramp to the hall. The ship runs a 220 s loop, starting when the page loads: 120 s docked, then it burns away at 0.5 g (down is aft, so you can walk its decks), flips end over end (loose cargo slides), burns back and docks again. If you're still in the hub or the airlock when it leaves, you float out into open space; RCS thrust gets you home.

| Key | Action |
|---|---|
| WASD, mouse | Walk and look (WASD thrusts when floating) |
| Shift | Sprint (hold): 7 m/s instead of 4 |
| Space | Jump; held, RCS thrusters up (on a ladder, climb up) |
| C | Crouch (toggle): lower eye, slower walk; you stand up again only where there is headroom |
| Ctrl | RCS thrusters down |
| X | RCS brake (hold): the thrusters work against your motion relative to the frame you're in until you're at rest. They push at the RCS strength, so stopping takes time (speed ÷ strength) |
| + / − | RCS strength, held to repeat (0.1 to 20 m/s², starting at 2 g; above about 9.7 lifts you off the deck) |
| Mouse wheel | Zoom the camera out behind you (up to 40 m); all the way in is first person |
| Q / E | Roll counterclockwise / clockwise (free in zero g; springs back when walking) |
| F | Interact. A prompt such as "[F] Climb ladder" appears exactly when F does something: in reach and facing the object. Climb or let go of the ladder (W/S or Space/Ctrl climbs); look at a crate within about 3 m to pick it up, press F again to drop it; look at a chair to sit in it (you turn to face its way and can look around; F or Space gets up); look at a door within 2.5 m to open or close it. The ship's flight deck has the pilot's seat. |
| Left mouse | Throw the crate you're holding, along your view. The throw has a fixed impulse (60 N·s), so a 20 kg cargo crate leaves at 3 m/s and a light one at up to 10 m/s. Momentum is conserved: floating, you drift back the other way. |
| G | Drop a crate. On the ring it lands antispinward of the point straight "down" (Coriolis). |
| V | First person, or back out to the last zoom |
| P | Graphical effects on / off: bloom, chromatic aberration, vignette, film grain and the suns' lens flares |
| ; | Labels on planets, moons and stars on / off (white text below each, or across one that fills the view) |
| O | Orbit lines on / off (faint blue circles about each body's parent) |
| Tab | World and fast travel menu: pick another star system to load (you start at its spawn), or teleport to one of the current system's fast travel points; **Controls** at the bottom lists the keys. Click an entry, or use ↑ / ↓ (or 1–9) and Enter; Tab or Esc closes it. The mouse is released while it's open and recaptured when you pick something |
| 1–9 | In a self-flying ship's pilot's seat (the Orbital Sandbox world): fly to that station. The panel at the bottom left lists the stations and says what the autopilot is doing and when it docks |
| , / . | Time warp slower / faster: 1×, 2×, 5×, 10×, 20×, 50×, 100×. It is world-wide (any player changes it for everyone); the server runs more fixed-size physics steps per tick and caps the warp if it can't keep up |

Ctrl+W and similar browser shortcuts normally go to the browser, not the page. Two safeguards:

- **Enter** switches to fullscreen. In Chrome and Edge the page then captures Ctrl+W, Ctrl+T, Ctrl+N, Ctrl+Q and Ctrl+Tab (Keyboard Lock), so they can't close or leave the tab. Firefox and Safari don't support this; there it's plain fullscreen.
- Everywhere, once you've clicked into the page, closing the tab asks "Leave site?" first.

The gizmo in the top right shows a set of axes as you are facing them, in Blender's colours (X red, Y green, Z blue); labelled discs are the positive ends, faint rings the negative ends. Click it (press Esc first to release the mouse) to switch between the star system's axes, where +Z is stellar north (the side from which the planets appear to orbit clockwise), and the local frame's: the ring's (Z along its spin axis) or the ship's (Y fore). The caption says which. The yellow arrow is your felt acceleration (the way things fall), labelled in gees, such as `1.0g` on the deck; weightless, the label sits in the centre.

In game, the Tab menu's **Controls** page lists these keys. There is no on-screen readout: a line in the middle of the screen appears only while connecting, or when the mouse isn't captured, and a brief message near the top shows the time warp when it changes (whoever changed it, and when the server caps it) and the RCS strength when you step it.

## GitHub Pages

`.github/workflows/pages.yml` builds and deploys the site on every push to `main`. Once, in the repository's Settings > Pages, set the source to "GitHub Actions". To build it yourself: `npm run sim && npm run build` in `client/`, then serve `client/dist` from any path on any static host.

## Multiplayer server (optional)

The WebSocket server still works, but nothing needs it. Run `cd server && dotnet run --project src/Starbough.Server`, and open the client with `?server=ws://localhost:5080/ws`. A page served over https can only reach a `wss://` server.

## Layout

- `server/` – .NET solution (`Starbough.Simulation`, `Starbough.Hosting`, `Starbough.Browser`, `Starbough.Server`, tests)
- `client/` – Vite + Babylon.js client
- `content/` – system definitions and `.glb` models (`server/tools/Starbough.ContentTool` generates the placeholder ring and ship)
- `docs/` – design docs
