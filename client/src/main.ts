import { Engine } from "@babylonjs/core/Engines/engine";
import { Controls } from "./input/controls";
import { add, conjugate, length, rotate, scale, type Vec3 } from "./math/vec";
import { ServerConnection, type ConnectionState } from "./net/connection";
import { PROTOCOL_VERSION, type EntityState, type HelloMessage, type ServerMessage } from "./net/protocol";
import { AxisGizmo } from "./scene/axes";
import { VelocityMarkers } from "./scene/velocity";
import { WorldView } from "./scene/world";
import { ORIGIN, relativePose, rootPoses, rotationBetween, type Pose } from "./world/frames";
import { SnapshotBuffer, type WorldSample } from "./world/interpolation";
import { AU, sunlight, type Sunlight } from "./world/sunlight";
import { applyLook, cameraRotation, freeLook, headingOf, reorientView, rolledUp, transportView } from "./world/look";

const canvas = document.getElementById("view") as HTMLCanvasElement;
const hud = document.getElementById("hud") as HTMLDivElement;
const prompt = document.getElementById("prompt") as HTMLDivElement;
const axes = new AxisGizmo(document.getElementById("axes") as HTMLCanvasElement);
const velocityMarkers = new VelocityMarkers(document.getElementById("velocity") as HTMLCanvasElement);

// Logarithmic depth is needed at system scale (M3); enable on materials then.
const engine = new Engine(canvas, true);
const world = new WorldView(engine);
const controls = new Controls(canvas);
const snapshots = new SnapshotBuffer();

let state: ConnectionState = "connecting";
let hello: HelloMessage | null = null;
let rttMs = Number.NaN;
let problem = "";
/** The frame whose axes `view`, `cameraUp` and `lastUp` are in: the player's frame as last rendered. */
let viewFrame: string | null = null;
let view: Vec3 = [0, 0, -1];
let lastUp: Vec3 | null = null;
/** Camera up. Equals gravity's up (plus any roll) when walking; free when floating. */
let cameraUp: Vec3 = [0, 1, 0];
/** Roll away from gravity's up while walking or climbing (radians); springs back when Q/E are released. */
let walkRoll = 0;
let lastFrame = performance.now() / 1000;
const ROLL_RATE = 1.2; // rad/s
/** Sunlight at the camera, as last rendered. */
let light: Sunlight | null = null;

const now = () => performance.now() / 1000;

const connection = new ServerConnection(ServerConnection.defaultUrl(window.location), {
  onStateChange(next) {
    state = next;
  },
  onIncompatibleServer(version) {
    problem =
      `The server speaks protocol v${version}, this client needs v${PROTOCOL_VERSION}.\n` +
      "An older server is probably still running on port 5080: stop it, then start\n" +
      "this branch's server (cd server && dotnet run --project src/Starbough.Server).";
  },
  onMessage(message: ServerMessage) {
    switch (message.type) {
      case "hello":
        problem = "";
        hello = message;
        view = message.player.facing;
        lastUp = null;
        viewFrame = message.player.frame;
        snapshots.tickRate = message.tickRate;
        loadFrameModels(message);
        break;
      case "snapshot":
        snapshots.push(message, now());
        break;
      case "pong":
        rttMs = performance.now() - message.clientTime;
        break;
    }
  },
});
connection.connect();
setInterval(() => connection.send({ type: "ping", clientTime: performance.now() }), 1000);

function loadFrameModels(h: HelloMessage): void {
  for (const frame of h.system.frames) {
    if (!frame.model) continue;
    const model = frame.model;
    world.loadModel(frame.id, `/${model}`).catch((error: unknown) => console.warn(`Could not load ${model}`, error));
  }
}

/** Spin of the player's frame relative to inertial space (coaxial chains in M1, so spins add). */
function frameSpin(h: HelloMessage, frameId: string): Vec3 {
  let spin: Vec3 = [0, 0, 0];
  for (let f = h.system.frames.find((x) => x.id === frameId); f; f = h.system.frames.find((x) => x.id === f!.parent)) {
    spin = add(spin, f.angularVelocity);
  }
  return spin;
}

function sendInput(): void {
  if (!hello) return;
  const axes = controls.axes();
  const actions = controls.takeActions();
  connection.send({
    type: "input",
    ...axes,
    jump: actions.jump,
    interact: actions.interact,
    drop: actions.drop,
    throw: actions.throw,
    view,
    viewUp: cameraUp,
    thrust: controls.thrust,
    crouch: controls.crouch,
    brake: controls.brake,
    frame: viewFrame ?? hello.player.frame,
  });
}
setInterval(sendInput, 1000 / 30);

engine.runRenderLoop(() => {
  if (controls.hasPendingAction) sendInput();
  for (const step of controls.takeWarpSteps()) connection.send({ type: "timeWarp", step });

  const sample = snapshots.sample(now());
  const entities = sample.entities;
  const self = hello ? entities.find((e) => e.id === hello!.playerId) : undefined;

  const t = now();
  const dt = Math.min(0.1, t - lastFrame);
  lastFrame = t;

  if (hello && self?.up) {
    const poses = rootPoses(hello.system.frames, sample.frames);
    const here = poses.get(self.frame) ?? ORIGIN;

    // Reparented (boarded the ship, fell out into space): carry the camera across into the new frame's
    // axes, so the view does not jump. Inputs say which frame they are in, so the server copes with the lag.
    if (viewFrame && viewFrame !== self.frame) {
      const turn = rotationBetween(poses.get(viewFrame) ?? ORIGIN, here);
      view = rotate(turn, view);
      cameraUp = rotate(turn, cameraUp);
      if (lastUp) lastUp = rotate(turn, lastUp);
    }
    viewFrame = self.frame;

    const up = self.up;
    const look = controls.takeLook();
    const roll = controls.roll() * ROLL_RATE * dt;
    if (self.mode === "floating" && lastUp) {
      // Zero g: the camera is free in all three axes, and the server takes our up as the body's.
      [view, cameraUp] = freeLook(view, cameraUp, look.yaw, look.pitch, roll);
      walkRoll = 0;
    } else {
      view = lastUp ? applyLook(transportView(view, lastUp, up), up, look.yaw, look.pitch) : reorientView(view, up);
      walkRoll = roll !== 0 ? Math.max(-1.2, Math.min(1.2, walkRoll + roll)) : walkRoll * Math.exp(-4 * dt);
      cameraUp = rolledUp(view, up, walkRoll);
    }
    lastUp = up;

    const eye = add(self.position, scale(up, self.eyeOffset ?? hello.player.eyeOffset));
    // Zoomed out: behind the eye and a little above it, so you look over your own shoulder.
    const zoom = controls.zoom;
    const thirdPerson = zoom > 0;
    const camera = thirdPerson ? add(add(eye, scale(view, -zoom)), scale(cameraUp, 0.15 * zoom)) : eye;
    const rotation = cameraRotation(view, cameraUp);
    world.setCamera(camera, rotation);
    axes.draw(here.orientation, rotation, self.frame, self.gravity?.total ?? null);
    velocityMarkers.draw(self.velocity, rotation, world.camera.fov);
    const relative = new Map<string, Pose>();
    for (const [id, pose] of poses) relative.set(id, relativePose(pose, here));
    world.setFramePoses(relative);
    world.setStars(conjugate(here.orientation));
    light = sunlight(hello.system.frames, poses, self.frame, camera);
    world.effects.setSun(light?.direction ?? null, light?.intensity ?? 0, light?.angularRadius, light?.visibleFraction);
    world.setSun(light?.direction ?? null, light?.intensity ?? 0);
    world.sync(entities, hello.playerId, thirdPerson, headingOf(view, up), hello.player.height, hello.player.radius);
  } else {
    velocityMarkers.draw(null, [0, 0, 0, 1], world.camera.fov);
  }

  hud.textContent = hudText(self, sample);
  // The prompt shows exactly when the interact key does something (the server decides: in reach and facing).
  // Holding a crate (the only time F drops one), the left button throws it.
  const hint = !self?.interaction ? "" : self.interaction === "Drop crate" ? "[F] Drop crate   [LMB] Throw" : `[F] ${self.interaction}`;
  prompt.textContent = hint;
  prompt.style.display = hint ? "block" : "none";
  world.effects.setEnabled(controls.effects);
  world.scene.render();
});

window.addEventListener("resize", () => engine.resize());

function hudText(self: EntityState | undefined, sample: WorldSample): string {
  const fmt = (v: number, digits = 2) => v.toFixed(digits).padStart(6);
  const lines = [
    `server  ${state}   rtt ${Number.isNaN(rttMs) ? "-" : rttMs.toFixed(1) + " ms"}   fps ${engine.getFps().toFixed(0)}`,
  ];
  if (problem) return [...lines, "", "⚠ " + problem].join("\n");
  if (state !== "open") return [...lines, "", `Waiting for the server at ${ServerConnection.defaultUrl(window.location)} …`].join("\n");
  if (!hello) return [...lines, "", "Connected; waiting for the server's hello …"].join("\n");
  if (!self?.gravity) return [...lines, "", "Waiting for your player to spawn …"].join("\n");

  const info = hello.system.frames.find((f) => f.id === self.frame);
  const spin = length(frameSpin(hello, self.frame));
  const offset = sample.frames.find((f) => f.id === self.frame)?.position;
  const range = offset ? length(offset) : 0;
  const where =
    spin > 0
      ? `ω ${spin.toFixed(4)} rad/s (${((spin * 60) / (2 * Math.PI)).toFixed(2)} rpm)`
      : range > 0.5 && info?.parent
        ? `${range < 1000 ? range.toFixed(1) + " m" : range < 1e9 ? (range / 1000).toFixed(2) + " km" : (range / AU).toFixed(4) + " AU"} from ${info.parent}`
        : info?.model
          ? ""
          : "open space";
  const g = self.gravity;
  const total = length(g.total);
  const axisDistance = Math.hypot(self.position[0], self.position[1]);
  lines.push(
    `frame   ${self.frame}   ${where}`,
    `mode    ${self.mode}${self.grounded ? " (grounded)" : ""}${self.crouching ? " crouching" : ""}   ${controls.zoom > 0 ? `3rd person, ${controls.zoom.toFixed(1)} m` : "1st person"}`,
  );
  if (spin > 0) lines.push(`r       ${fmt(axisDistance, 1)} m from spin axis`);
  lines.push(
    `g       ${fmt(total)} m/s²  = ${(total / 9.80665).toFixed(3)} g`,
    `  thrust      ${fmt(length(g.translational))}`,
    `  centrifugal ${fmt(length(g.centrifugal))}${spin > 0 ? `   ω²r ${fmt(spin * spin * axisDistance)}` : ""}`,
    `  coriolis    ${fmt(length(g.coriolis))}${spin > 0 ? `   2ωv ${fmt(2 * spin * length(self.velocity))}` : ""}`,
    `  euler       ${fmt(length(g.euler))}`,
    `speed   ${fmt(length(self.velocity))} m/s`,
    `RCS     ${fmt(controls.thrust)} m/s²  = ${(controls.thrust / 9.80665).toFixed(2)} g  (+ / − to change)${controls.brake ? "   BRAKING" : ""}`,
    `crates  ${sample.entities.filter((e) => e.kind === "crate").length}`,
    sunText(light),
    warpText(snapshots.latest),
  );
  return lines.join("\n");
}

/** Sunlight here: 1 is the full Sun at 1 AU; how much of the disc is hidden when something eclipses it. */
function sunText(sun: Sunlight | null): string {
  if (!sun) return "sun     none";
  const hidden = 1 - sun.visibleFraction;
  const eclipse = hidden >= 1 ? "   total eclipse" : hidden > 0.001 ? `   eclipsed ${(hidden * 100).toFixed(0)}%` : "";
  return `sun     ${sun.intensity.toFixed(3)}×${eclipse}`;
}

/** World-wide time warp, and the one asked for when the server caps it to keep up. */
function warpText(latest: { warp: number; warpRequested: number } | undefined): string {
  const warp = latest?.warp ?? 1;
  const capped = latest && latest.warpRequested > warp ? `  (${latest.warpRequested}× asked; capped by server load)` : "";
  return `warp    ${warp}×${capped}   (, / . to change)`;
}
