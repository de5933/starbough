import { describe, expect, it } from "vitest";
import { incompatibleServerVersion, parseServerMessage, serializeClientMessage } from "./protocol";

const hello = {
  type: "hello",
  clientId: "abc",
  tickRate: 60,
  protocolVersion: 20,
  playerId: "player-abc",
  world: "sample",
  worlds: [
    { id: "nova-reach", name: "Nova Reach" },
    { id: "sample", name: "Sample" },
  ],
  travelPoints: [{ id: "ring-deck", name: "Ring deck", frame: "ring" }],
  system: {
    name: "Sample",
    frames: [
      { id: "system", parent: null, angularVelocity: [0, 0, 0], model: null },
      { id: "sun", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 6.957e8, luminosity: 3.828e26, temperature: 5772, name: "Sun" } },
      { id: "moon", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 1.7e6 } },
      { id: "ship", parent: "system", angularVelocity: [0, 0, 0], model: "models/ship.glb", autopilot: [{ frame: "a", name: "Station A" }, { frame: "b", name: "Station B" }] },
      { id: "ring", parent: "system", angularVelocity: [0, 0, 0.31321], model: "models/ring.glb" },
    ],
  },
  player: { frame: "ring", height: 1.8, radius: 0.3, eyeOffset: 0.75, facing: [-1, 0, 0] },
};

const player = {
  id: "player-abc",
  kind: "player",
  frame: "ring",
  position: [0, 99.1, 0],
  velocity: [0, 0, 0],
  orientation: [0, 0, 0, 1],
  up: [0, -1, 0],
  mode: "walking",
  grounded: true,
  interaction: "Climb ladder",
  crouching: false,
  height: 1.8,
  eyeOffset: 0.75,
  gravity: {
    total: [0, 9.72, 0],
    centrifugal: [0, 9.72, 0],
    coriolis: [0, 0, 0],
    gravitational: [0, 0, 0],
    translational: [0, 0, 0],
    euler: [0, 0, 0],
  },
  teleport: { seq: 2, facing: [0, 0, -1] },
  facing: [1, 0, 0],
  look: [0.8, 0.6, 0],
};

describe("parseServerMessage", () => {
  it("parses hello with frames and player info", () => {
    const parsed = parseServerMessage(JSON.stringify(hello));
    expect(parsed).toEqual(hello);
  });

  it("parses snapshots with players and crates", () => {
    const crate = {
      id: "crate-0",
      kind: "crate",
      frame: "ring",
      position: [0.3, 99.9, 0],
      velocity: [0, 0, 0],
      orientation: [0, 0, 0, 1],
      size: [0.2, 0.2, 0.2],
      plumb: [0, 100, 0],
      plumbNormal: [0, -1, 0],
    };
    const frames = [
      { id: "system", position: [0, 0, 0], orientation: [0, 0, 0, 1] },
      { id: "ship", position: [0, 0, 12.6], orientation: [0.7071, 0, 0, 0.7071] },
    ];
    const seated = { ...player, id: "player-2", mode: "seated", crouching: true, interaction: "Stand up", piloting: "ship" };
    const doors = [{ id: "Airlock.Ship.Outer", frame: "ship", open: 0.25 }];
    const autopilots = [
      { frame: "ship", phase: "coasting", station: "high-station", phaseEnds: 1800, arrival: 2100 },
      { frame: "tug", phase: "docked", station: "low-station" },
    ];
    const snapshot = { type: "snapshot", tick: 120, time: 20, warp: 10, warpRequested: 20, frames, entities: [player, seated, crate], doors, autopilots };
    expect(parseServerMessage(JSON.stringify(snapshot))).toEqual(snapshot);
  });

  it("rejects bodies without a positive radius, with a negative luminosity or a non-positive temperature", () => {
    const withBody = (body: unknown) => ({
      ...hello,
      system: { name: "Sample", frames: [{ id: "system", parent: null, angularVelocity: [0, 0, 0], model: null, body }] },
    });
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 0 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, luminosity: -1 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ luminosity: 1 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, luminosity: 1, temperature: 0 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1 })))).not.toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, colour: [0.36, 0.34, 0.33] })))).not.toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, colour: [0.5, 0.5] })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, colour: [0.5, 1.5, 0.5] })))).toBeNull();
    const c = [0.4, 0.5, 0.6];
    const surface = { type: "banded", colours: [c, c, c], seed: 3, detail: 0.5, craters: 0, caps: 0, scar: 0, lights: 0, day: 36000, locked: false, tilt: 3, atmosphere: { colour: c, density: 0.4 } };
    const ring = { inner: 1.2, outer: 2, colour: c, opacity: 0.5 };
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, surface, ring })))).toEqual(withBody({ radius: 1, surface, ring }));
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, surface: { ...surface, type: "cheese" } })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, surface: { ...surface, colours: [c, c] } })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, surface: { ...surface, craters: 2 } })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, ring: { ...ring, inner: 0.5 } })))).toBeNull();
  });

  it("parses a system's sky, and rejects a malformed one", () => {
    const spheroid = { type: "spheroid", centre: [-0.4, 0.5, 0.6], pole: [0, 0, 1], axisRatio: 0.7, brightness: 0.1, temperature: 4600 };
    const sky = { stars: 20000, starTemperature: [3900, 6000], clustered: 0.8, saturation: 2, galaxy: [spheroid] };
    const withSky = (s: unknown) => ({ ...hello, system: { ...hello.system, sky: s } });
    expect(parseServerMessage(JSON.stringify(withSky(sky)))).toEqual(withSky(sky));
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, galaxy: [] })))).toEqual(withSky({ ...sky, galaxy: [] }));
    const disc = { type: "disc", centre: [0, 0.5, -1], pole: [0, 0, 1], axis: [1, 0, 0], scaleLength: 0.3, brightness: 0.4, temperature: 4800, arms: 2, pitch: -15, armTemperature: 9000, bar: 0.3, dust: 0.7, knots: 300, hii: 0.2 };
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, galaxy: [spheroid, disc] })))).toEqual(withSky({ ...sky, galaxy: [spheroid, disc] }));
    for (const bad of [{ pitch: 0 }, { arms: 1.5 }, { dust: 2 }, { scaleLength: 0 }, { axis: [1, 0] }]) {
      expect(parseServerMessage(JSON.stringify(withSky({ ...sky, galaxy: [{ ...disc, ...bad }] })))).toBeNull();
    }
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, stars: 1.5 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, clustered: 2 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, saturation: -1 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, starTemperature: [6000, 3900] })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, galaxy: [{ ...spheroid, type: "cube" }] })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, galaxy: [{ ...spheroid, axisRatio: 0 }] })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withSky({ ...sky, galaxy: [{ ...spheroid, pole: [0, 0, 0] }] })))).toBeNull();
  });

  it("rejects a hello without the world list or travel points (older servers)", () => {
    const { world: _w, ...noWorld } = hello;
    const { worlds: _ws, ...noWorlds } = hello;
    const { travelPoints: _tp, ...noPoints } = hello;
    expect(parseServerMessage(JSON.stringify(noWorld))).toBeNull();
    expect(parseServerMessage(JSON.stringify(noWorlds))).toBeNull();
    expect(parseServerMessage(JSON.stringify(noPoints))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...hello, worlds: [{ id: "x" }] }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...hello, travelPoints: [{ id: "x", name: "X" }] }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...hello, worlds: [], travelPoints: [] }))).not.toBeNull();
  });

  it("rejects snapshots without frame poses (older servers)", () => {
    expect(parseServerMessage(JSON.stringify({ type: "snapshot", tick: 1, time: 2, warp: 1, warpRequested: 1, entities: [] }))).toBeNull();
    const badFrame = { type: "snapshot", tick: 1, time: 2, warp: 1, warpRequested: 1, frames: [{ id: "ship", position: [0, 0] }], entities: [] };
    expect(parseServerMessage(JSON.stringify(badFrame))).toBeNull();
  });

  it("rejects snapshots without doors (older servers) or with malformed ones", () => {
    const base = { type: "snapshot", tick: 1, time: 2, warp: 1, warpRequested: 1, frames: [], entities: [], autopilots: [] };
    expect(parseServerMessage(JSON.stringify(base))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...base, doors: [{ id: "d", frame: "ship" }] }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...base, doors: [] }))).not.toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...base, doors: [], autopilots: undefined }))).toBeNull();
  });

  it("rejects snapshots without the time warp (older servers)", () => {
    expect(parseServerMessage(JSON.stringify({ type: "snapshot", tick: 1, time: 2, frames: [], entities: [] }))).toBeNull();
  });

  it("rejects malformed JSON, unknown types and missing fields", () => {
    expect(parseServerMessage("not json")).toBeNull();
    expect(parseServerMessage('{"type":"mystery"}')).toBeNull();
    expect(parseServerMessage('{"type":"snapshot","tick":"x","time":2,"warp":1,"warpRequested":1,"frames":[],"entities":[]}')).toBeNull();
    expect(parseServerMessage('{"type":"snapshot","tick":1,"time":2,"warp":1,"warpRequested":1,"frames":[],"entities":[{"id":"x"}]}')).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...hello, player: { frame: "ring" } }))).toBeNull();
    expect(parseServerMessage("null")).toBeNull();
  });
});

describe("serializeClientMessage", () => {
  it("round-trips ping as camelCase JSON", () => {
    expect(JSON.parse(serializeClientMessage({ type: "ping", clientTime: 1.5 }))).toEqual({
      type: "ping",
      clientTime: 1.5,
    });
  });

  it("serializes input", () => {
    const input = {
      type: "input" as const,
      forward: 1,
      right: -0.5,
      up: 0,
      jump: true,
      interact: false,
      drop: false,
      view: [0, 0, -1] as const,
      viewUp: [0, 1, 0] as const,
      thrust: 2,
      crouch: false,
      brake: true,
      sprint: true,
      throw: false,
      frame: "ship",
      teleport: 3,
    };
    expect(JSON.parse(serializeClientMessage(input))).toEqual(input);
  });
});

describe("serializeClientMessage timeWarp", () => {
  it("serializes a time warp step", () => {
    expect(JSON.parse(serializeClientMessage({ type: "timeWarp", step: -1 }))).toEqual({ type: "timeWarp", step: -1 });
  });
});

describe("serializeClientMessage worlds and travel", () => {
  it("serializes joinWorld and travel", () => {
    expect(JSON.parse(serializeClientMessage({ type: "joinWorld", world: "danu" }))).toEqual({ type: "joinWorld", world: "danu" });
    expect(JSON.parse(serializeClientMessage({ type: "travel", point: "ring-deck" }))).toEqual({ type: "travel", point: "ring-deck" });
  });
});

describe("incompatibleServerVersion", () => {
  it("spots a hello from an older server", () => {
    expect(incompatibleServerVersion('{"type":"hello","clientId":"a","tickRate":60,"protocolVersion":2}')).toBe(2);
    expect(incompatibleServerVersion(JSON.stringify({ ...hello, protocolVersion: 7 }))).toBe(7);
    expect(incompatibleServerVersion(JSON.stringify(hello))).toBeNull();
    expect(incompatibleServerVersion('{"type":"snapshot"}')).toBeNull();
  });
});
