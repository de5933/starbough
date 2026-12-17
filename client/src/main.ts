import { Engine } from "@babylonjs/core/Engines/engine";
import { Controls } from "./input/controls";
import { add, length, scale, type Vec3 } from "./math/vec";
import { ServerConnection, type ConnectionState } from "./net/connection";
import { PROTOCOL_VERSION, type EntityState, type HelloMessage, type ServerMessage } from "./net/protocol";
import { WorldView } from "./scene/world";
import { SnapshotBuffer } from "./world/interpolation";
import { applyLook, cameraRotation, freeLook, headingOf, reorientView, rolledUp, transportView } from "./world/look";

const canvas = document.getElementById("view") as HTMLCanvasElement;
const hud = document.getElementById("hud") as HTMLDivElement;
const prompt = document.getElementById("prompt") as HTMLDivElement;

// Logarithmic depth is needed at system scale (M3); enable on materials then.
const engine = new Engine(canvas, true);
const world = new WorldView(engine);
const controls = new Controls(canvas);
const snapshots = new SnapshotBuffer();

let state: ConnectionState = "connecting";
let hello: HelloMessage | null = null;
let rttMs = Number.NaN;
let problem = "";
let modelLoaded = "";
let thirdPerson = false;
let view: Vec3 = [0, 0, -1];
let lastUp: Vec3 | null = null;
/** Camera up. Equals gravity's up (plus any roll) when walking; free when floating. */
let cameraUp: Vec3 = [0, 1, 0];
/** Roll away from gravity's up while walking or climbing (radians); springs back when Q/E are released. */
let walkRoll = 0;
let lastFrame = performance.now() / 1000;
const ROLL_RATE = 1.2; // rad/s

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
        loadFrameModel(message);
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

function loadFrameModel(h: HelloMessage): void {
  const model = h.system.frames.find((f) => f.id === h.player.frame)?.model;
  if (!model || model === modelLoaded) return;
  modelLoaded = model;
  world.loadModel(`/${model}`).catch((error: unknown) => console.warn(`Could not load ${model}`, error));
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
    view,
    viewUp: cameraUp,
    thrust: controls.thrust,
    crouch: controls.crouch,
  });
}
setInterval(sendInput, 1000 / 30);

engine.runRenderLoop(() => {
  if (controls.hasPendingAction) sendInput();
  if (controls.takeToggleView()) thirdPerson = !thirdPerson;

  const entities = snapshots.sample(now());
  const self = hello ? entities.find((e) => e.id === hello!.playerId) : undefined;

  const t = now();
  const dt = Math.min(0.1, t - lastFrame);
  lastFrame = t;

  if (hello && self?.up) {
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
    const camera = thirdPerson ? add(add(eye, scale(view, -4)), scale(cameraUp, 0.6)) : eye;
    world.setCamera(camera, cameraRotation(view, cameraUp));
    world.setFrameSpin(frameSpin(hello, self.frame), snapshots.latest?.time ?? 0);
    world.sync(entities, hello.playerId, thirdPerson, headingOf(view, up), hello.player.height, hello.player.radius);
  }

  hud.textContent = hudText(self, entities);
  // The prompt shows exactly when the interact key does something (the server decides: in reach and facing).
  const hint = self?.interaction ? `[F] ${self.interaction}` : "";
  prompt.textContent = hint;
  prompt.style.display = hint ? "block" : "none";
  world.scene.render();
});

window.addEventListener("resize", () => engine.resize());

function hudText(self: EntityState | undefined, entities: EntityState[]): string {
  const fmt = (v: number, digits = 2) => v.toFixed(digits).padStart(6);
  const lines = [
    `server  ${state}   rtt ${Number.isNaN(rttMs) ? "-" : rttMs.toFixed(1) + " ms"}   fps ${engine.getFps().toFixed(0)}`,
  ];
  if (problem) return [...lines, "", "⚠ " + problem].join("\n");
  if (state !== "open") return [...lines, "", `Waiting for the server at ${ServerConnection.defaultUrl(window.location)} …`].join("\n");
  if (!hello) return [...lines, "", "Connected; waiting for the server's hello …"].join("\n");
  if (!self?.gravity) return [...lines, "", "Waiting for your player to spawn …"].join("\n");

  const spin = length(frameSpin(hello, self.frame));
  const axisDistance = Math.hypot(self.position[0], self.position[1]);
  const g = self.gravity;
  const total = length(g.total);
  lines.push(
    `frame   ${self.frame}   ω ${spin.toFixed(4)} rad/s (${((spin * 60) / (2 * Math.PI)).toFixed(2)} rpm)`,
    `mode    ${self.mode}${self.grounded ? " (grounded)" : ""}${self.crouching ? " crouching" : ""}   ${thirdPerson ? "3rd" : "1st"} person`,
    `r       ${fmt(axisDistance, 1)} m from spin axis`,
    `g       ${fmt(total)} m/s²  = ${(total / 9.80665).toFixed(3)} g`,
    `  centrifugal ${fmt(length(g.centrifugal))}   ω²r ${fmt(spin * spin * axisDistance)}`,
    `  coriolis    ${fmt(length(g.coriolis))}   2ωv ${fmt(2 * spin * length(self.velocity))}`,
    `speed   ${fmt(length(self.velocity))} m/s`,
    `RCS     ${fmt(controls.thrust)} m/s²  (wheel to change)`,
    `crates  ${entities.filter((e) => e.kind === "crate").length}`,
  );
  return lines.join("\n");
}
