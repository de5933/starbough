import { Engine } from "@babylonjs/core/Engines/engine";
import { Profiler, profiling } from "./debug/profile";
import { Controls } from "./input/controls";
import { add, conjugate, rotate, scale, type Vec3 } from "./math/vec";
import { ServerConnection, type Connection, type ConnectionEvents, type ConnectionState } from "./net/connection";
import { LocalConnection } from "./net/localConnection";
import { PROTOCOL_VERSION, type EntityState, type HelloMessage, type ServerMessage } from "./net/protocol";
import { AxisGizmo } from "./scene/axes";
import { SkyLabels, type LabelTarget } from "./scene/labels";
import { VelocityMarkers } from "./scene/velocity";
import { WorldView } from "./scene/world";
import { autopilotPanel, pickStation } from "./ui/autopilot";
import { Notice, rcsNotice, warpAtLimit, warpNotice } from "./ui/notices";
import { loadSession, saveSession, SESSION_SAVE_INTERVAL, type Session } from "./ui/session";
import { WorldMenu } from "./ui/worldMenu";
import { bodiesUnderfoot, bodyImpostors } from "./world/bodies";
import { ORIGIN, relativePose, rootPoses, rotationBetween, type Pose } from "./world/frames";
import { SnapshotBuffer } from "./world/interpolation";
import { orbitPaths } from "./world/orbits";
import { starlight, type Starlight } from "./world/sunlight";
import { applyLook, cameraRotation, freeLook, headingOf, reorientView, rolledUp, transportView } from "./world/look";

const canvas = document.getElementById("view") as HTMLCanvasElement;
const status = document.getElementById("status") as HTMLDivElement;
const notice = new Notice(document.getElementById("notice") as HTMLDivElement);
const prompt = document.getElementById("prompt") as HTMLDivElement;
const autopilot = document.getElementById("autopilot") as HTMLDivElement;
const axes = new AxisGizmo(document.getElementById("axes") as HTMLCanvasElement);
const velocityMarkers = new VelocityMarkers(document.getElementById("velocity") as HTMLCanvasElement);
const skyLabels = new SkyLabels(document.getElementById("labels") as HTMLCanvasElement);

// Logarithmic depth is needed at system scale (M3); enable on materials then.
const engine = new Engine(canvas, true);
const world = new WorldView(engine);
const controls = new Controls(canvas);
const snapshots = new SnapshotBuffer();
const profiler = profiling ? new Profiler(world.scene, engine) : null;
/** Profile mode only: `?world=<id>&travel=<point>` go there on connecting (for scripted runs). */
const startAt = profiling ? new URLSearchParams(window.location.search) : null;
let startedAt = false;
// After Controls, though it takes its keys in the capture phase anyway, so Enter there never reaches fullscreen.
const menu = new WorldMenu(document.getElementById("menu") as HTMLDivElement, canvas, {
  send: (message) => connection.send(message),
  onOpenChange: (open) => controls.setPaused(open),
});

// In a self-flying ship's pilot's seat, the number keys set its course (see ui/autopilot.ts).
window.addEventListener("keydown", (e) => {
  const digit = /^Digit([1-9])$/.exec(e.code);
  if (!digit || menu.isOpen || !hello) return;
  const self = snapshots.latest?.entities.find((entity) => entity.id === hello!.playerId);
  const ship = self?.piloting;
  const stations = ship ? hello.system.frames.find((f) => f.id === ship)?.autopilot : undefined;
  if (!ship || !stations) return;
  const station = pickStation(stations, snapshots.latest?.autopilots.find((a) => a.frame === ship), Number(digit[1]));
  if (station) connection.send({ type: "setCourse", station });
});

// The toggles as last saved (see ui/session.ts).
const savedSession = loadSession();
if (savedSession) {
  const t = savedSession.toggles;
  controls.labels = t.labels;
  controls.orbits = t.orbits;
  controls.flashlight = t.flashlight;
  controls.effects = t.effects;
  controls.zoom = Math.max(0, t.zoom);
  controls.thrust = t.thrust;
  axes.global = t.systemAxes;
}

/** The session to save now: the toggles, and where the player is once in a world. */
function currentSession(): Session {
  const session: Session = {
    version: 1,
    saved: Date.now(),
    toggles: {
      labels: controls.labels,
      orbits: controls.orbits,
      flashlight: controls.flashlight,
      effects: controls.effects,
      systemAxes: axes.global,
      zoom: controls.zoom,
      thrust: controls.thrust,
    },
  };
  // Not yet put back where it was saved: keep that place rather than the spawn the server starts us at.
  if (resumeAt) {
    session.place = resumeAt;
    return session;
  }
  const self = hello ? snapshots.latest?.entities.find((e) => e.id === hello!.playerId) : undefined;
  if (hello && self && viewFrame === self.frame) {
    session.place = {
      world: hello.world,
      frame: self.frame,
      position: self.position,
      orientation: self.orientation,
      facing: self.facing ?? view,
      view,
      viewUp: cameraUp,
    };
  }
  return session;
}
setInterval(() => saveSession(currentSession()), SESSION_SAVE_INTERVAL);

let state: ConnectionState = "connecting";
let hello: HelloMessage | null = null;
let problem = "";
/** The frame whose axes `view`, `cameraUp` and `lastUp` are in: the player's frame as last rendered. */
let viewFrame: string | null = null;
let view: Vec3 = [0, 0, -1];
let lastUp: Vec3 | null = null;
/** Camera up. Equals gravity's up (plus any roll) when walking; free when floating. */
let cameraUp: Vec3 = [0, 1, 0];
/** Roll away from gravity's up while walking or climbing (radians); springs back when Q/E are released. */
let walkRoll = 0;
/** The player's teleport counter as last seen (`teleport.seq`); a new value means fast travel, not a reparent. */
let lastTeleport: number | undefined;
let lastFrame = performance.now() / 1000;
const ROLL_RATE = 1.2; // rad/s
/** The time warp (and what was asked) as last noticed, "warp/asked"; undefined until the world's first snapshot. */
let noticedWarp: string | undefined;
/** RCS strength presses as last noticed. */
let noticedThrustPresses = 0;
/** Each star's light at the camera, brightest first, as last rendered. */
let lights: Starlight[] = [];

const now = () => performance.now() / 1000;

/** `?server=ws://host:port/ws`: play on that multiplayer server instead of in this browser. */
const serverUrl = new URLSearchParams(window.location.search).get("server");
/** Where a new player starts. */
const DEFAULT_WORLD = "nova-reach";

const events: ConnectionEvents = {
  onStateChange(next) {
    state = next;
  },
  onIncompatibleServer(version) {
    problem = !serverUrl
      ? `The simulation speaks protocol v${version}, this client needs v${PROTOCOL_VERSION}.\nRebuild it: cd client && npm run sim`
      : `The server speaks protocol v${version}, this client needs v${PROTOCOL_VERSION}.\n` +
      "An older server is probably still running on port 5080: stop it, then start\n" +
      "this branch's server (cd server && dotnet run --project src/Starbough.Server).";
  },
  onError(error) {
    problem = `The simulation failed: ${error}`;
  },
  onMessage(message: ServerMessage) {
    switch (message.type) {
      case "hello":
        // Every hello is a fresh start: on connecting, and on each world change (or respawn) from the Tab menu.
        problem = "";
        hello = message;
        world.reset();
        world.setSky(message.system.sky);
        snapshots.clear();
        view = message.player.facing;
        cameraUp = [0, 1, 0];
        lastUp = null;
        walkRoll = 0;
        lastTeleport = undefined;
        lights = [];
        noticedWarp = undefined; // a new world's warp is not news
        viewFrame = message.player.frame;
        snapshots.tickRate = message.tickRate;
        menu.setWorld(message);
        loadFrameModels(message);
        goToStart(message);
        resume(message);
        break;
      case "snapshot":
        snapshots.push(message, now());
        break;
      case "pong":
        break; // the pings keep the connection warm; nothing shows the round trip now
    }
  },
};
const connection: Connection = serverUrl
  ? new ServerConnection(serverUrl, events)
  : new LocalConnection((profiling ? startAt?.get("world") : savedSession?.place?.world) ?? DEFAULT_WORLD, events);
connection.connect();
setInterval(() => connection.send({ type: "ping", clientTime: performance.now() }), 1000);

/** Profile mode: joins `?world=` and travels to `?travel=` once, on the first hellos. */
function goToStart(h: HelloMessage): void {
  if (!startAt || startedAt) return;
  const wanted = startAt.get("world");
  if (wanted && h.world !== wanted) {
    connection.send({ type: "joinWorld", world: wanted });
    return;
  }
  startedAt = true;
  const point = startAt.get("travel");
  if (point) connection.send({ type: "travel", point });
}

/** Where to put the player back on connecting (the saved session's place), until done or given up on. */
let resumeAt = profiling ? undefined : savedSession?.place;

/**
 * On the first hello: back to the saved place. In another world, join that one first (its hello comes back here);
 * a world the server no longer has, or a refusal, leaves the player at the spawn.
 */
function resume(h: HelloMessage): void {
  const place = resumeAt;
  if (!place) return;
  if (h.world !== place.world) {
    if (h.worlds.some((w) => w.id === place.world) && !joiningSaved) {
      joiningSaved = true;
      connection.send({ type: "joinWorld", world: place.world });
      return;
    }
    resumeAt = undefined;
    return;
  }
  resumeAt = undefined;
  connection.send({ type: "resume", frame: place.frame, position: place.position, orientation: place.orientation, facing: place.facing });
}
let joiningSaved = false;

function loadFrameModels(h: HelloMessage): void {
  for (const frame of h.system.frames) {
    if (!frame.model) continue;
    const model = frame.model;
    world.loadModel(frame.id, `${import.meta.env.BASE_URL}${model}`).catch((error: unknown) => console.warn(`Could not load ${model}`, error));
  }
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
    sprint: controls.sprint,
    frame: viewFrame ?? hello.player.frame,
    teleport: lastTeleport ?? 0,
  });
}
setInterval(sendInput, 1000 / 30);

engine.runRenderLoop(() => {
  profiler?.beginUpdate();
  if (controls.hasPendingAction) sendInput();
  const warpSteps = controls.takeWarpSteps();
  for (const step of warpSteps) connection.send({ type: "timeWarp", step });
  // A press past either end of the ladder changes nothing, so no change will come to notice: say so at once.
  const latest = snapshots.latest;
  if (latest && warpSteps.some((step) => warpAtLimit(latest.warpRequested, step))) notice.show(warpNotice(latest.warp, latest.warpRequested), now());

  const sample = snapshots.sample(now());
  const entities = sample.entities;
  const self = hello ? entities.find((e) => e.id === hello!.playerId) : undefined;

  const t = now();
  const dt = Math.min(0.1, t - lastFrame);
  lastFrame = t;

  if (hello && self?.up) {
    const poses = rootPoses(hello.system.frames, sample.frames);
    const here = poses.get(self.frame) ?? ORIGIN;

    if (self.teleport && self.teleport.seq !== lastTeleport) {
      // Fast travel (the server put us somewhere else) or sitting down (it turned us to face the seat's way): start
      // the view afresh, facing its way (in the frame's axes, up from the entity), rather than carrying it across as
      // for a reparent below.
      lastTeleport = self.teleport.seq;
      view = self.teleport.facing;
      lastUp = null;
      walkRoll = 0;
      viewFrame = self.frame;
      controls.crouch = false; // the server stands us up on arrival (and when we get up from a seat)
    }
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
    world.setFillUp(up);
    axes.draw(here.orientation, rotation, self.frame, self.gravity?.total ?? null);
    velocityMarkers.draw(self.velocity, rotation, world.camera.fov);
    const relative = new Map<string, Pose>();
    for (const [id, pose] of poses) relative.set(id, relativePose(pose, here));
    world.setFramePoses(relative);
    world.setStars(conjugate(here.orientation));
    lights = starlight(hello.system.frames, poses, self.frame, camera);
    const impostors = bodyImpostors(hello.system.frames, poses, here, camera, lights.map((l) => l.frame), undefined, sample.time);
    world.setBodies(impostors, bodiesUnderfoot(hello.system.frames, self.frame));
    skyLabels.draw(
      controls.labels ? labelTargets(hello, impostors, lights) : [],
      controls.orbits ? orbitPaths(hello.system.frames, poses, here, camera) : [],
      rotation,
      world.camera.fov,
    );
    world.effects.setSuns(lights);
    world.setSuns(lights);
    world.sync(entities, hello.playerId, thirdPerson, headingOf(view, up), view, hello.player.height);
    world.setDoors(sample.doors);
    const stations = self.piloting ? hello.system.frames.find((f) => f.id === self.piloting)?.autopilot : undefined;
    autopilot.style.display = stations ? "block" : "none";
    if (stations) autopilot.textContent = autopilotPanel(stations, sample.autopilots.find((a) => a.frame === self.piloting), sample.time);
  } else {
    autopilot.style.display = "none";
    velocityMarkers.draw(null, [0, 0, 0, 1], world.camera.fov);
    skyLabels.draw([], [], [0, 0, 0, 1], world.camera.fov);
  }

  updateNotices();
  const text = statusText(self);
  if (status.textContent !== text) status.textContent = text;
  status.style.display = text ? "block" : "none";
  // The prompt shows exactly when the interact key does something (the server decides: in reach and facing).
  // Holding a crate (the only time F drops one), the left button throws it; seated, Space gets up too.
  const hint = !self?.interaction
    ? ""
    : self.interaction === "Drop crate"
      ? "[F] Drop crate   [LMB] Throw"
      : self.mode === "seated"
        ? `[F] / [Space] ${self.interaction}`
        : `[F] ${self.interaction}`;
  prompt.textContent = hint;
  prompt.style.display = hint ? "block" : "none";
  world.effects.setEnabled(controls.effects);
  world.setFlashlight(controls.flashlight);
  profiler?.endUpdate();
  world.scene.render();
  profiler?.endFrame();
});

window.addEventListener("resize", () => engine.resize());

/** Labels for the planets and moons drawn on the sky, and for every star not wholly eclipsed. */
function labelTargets(h: HelloMessage, impostors: ReturnType<typeof bodyImpostors>, stars: readonly Starlight[]): LabelTarget[] {
  const nameOf = (id: string) => h.system.frames.find((f) => f.id === id)?.body?.name ?? id;
  return [
    ...impostors.map((b) => ({ name: b.body.name ?? b.id, direction: b.direction, angularRadius: b.angularRadius })),
    ...stars.filter((s) => s.visibleFraction > 0).map((s) => ({ name: nameOf(s.frame), direction: s.direction, angularRadius: s.angularRadius })),
  ];
}

/**
 * Puts up a notice when the time warp changes (anyone may change it, and the server may cap it) or the RCS strength
 * is stepped, and fades the notice out.
 */
function updateNotices(): void {
  const t = now();
  const latest = snapshots.latest;
  if (latest) {
    const warp = `${latest.warp}/${latest.warpRequested}`;
    if (noticedWarp !== undefined && warp !== noticedWarp) notice.show(warpNotice(latest.warp, latest.warpRequested), t);
    noticedWarp = warp;
  }
  if (controls.thrustPresses !== noticedThrustPresses) {
    noticedThrustPresses = controls.thrustPresses;
    notice.show(rcsNotice(controls.thrust), t);
  }
  notice.update(t);
}

/**
 * What the player needs telling, in the middle of the screen, or "" in play: the connection, a server on the wrong
 * protocol, and how to start playing when the mouse is not captured (the Tab menu lists the controls).
 */
function statusText(self: EntityState | undefined): string {
  if (problem) return "⚠ " + problem;
  if (state !== "open") return serverUrl ? `Waiting for the server at ${serverUrl} …` : "Loading …";
  if (!hello) return "Connected; waiting for the server's hello …";
  if (!self?.gravity) return "Waiting for your player to spawn …";
  if (!controls.locked && !menu.isOpen) return "Click to play   ·   Tab: worlds, fast travel and controls";
  return "";
}
