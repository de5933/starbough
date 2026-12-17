import { describe, expect, it } from "vitest";
import { incompatibleServerVersion, parseServerMessage, serializeClientMessage } from "./protocol";

const hello = {
  type: "hello",
  clientId: "abc",
  tickRate: 60,
  protocolVersion: 7,
  playerId: "player-abc",
  system: {
    name: "Sample",
    frames: [
      { id: "system", parent: null, angularVelocity: [0, 0, 0], model: null },
      { id: "sun", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 6.957e8, luminosity: 3.828e26 } },
      { id: "moon", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 1.7e6 } },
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
    const snapshot = { type: "snapshot", tick: 120, time: 20, warp: 10, warpRequested: 20, frames, entities: [player, crate] };
    expect(parseServerMessage(JSON.stringify(snapshot))).toEqual(snapshot);
  });

  it("rejects bodies without a positive radius or with a negative luminosity", () => {
    const withBody = (body: unknown) => ({
      ...hello,
      system: { name: "Sample", frames: [{ id: "system", parent: null, angularVelocity: [0, 0, 0], model: null, body }] },
    });
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 0 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1, luminosity: -1 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ luminosity: 1 })))).toBeNull();
    expect(parseServerMessage(JSON.stringify(withBody({ radius: 1 })))).not.toBeNull();
  });

  it("rejects snapshots without frame poses (older servers)", () => {
    expect(parseServerMessage(JSON.stringify({ type: "snapshot", tick: 1, time: 2, warp: 1, warpRequested: 1, entities: [] }))).toBeNull();
    const badFrame = { type: "snapshot", tick: 1, time: 2, warp: 1, warpRequested: 1, frames: [{ id: "ship", position: [0, 0] }], entities: [] };
    expect(parseServerMessage(JSON.stringify(badFrame))).toBeNull();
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
      throw: false,
      frame: "ship",
    };
    expect(JSON.parse(serializeClientMessage(input))).toEqual(input);
  });
});

describe("serializeClientMessage timeWarp", () => {
  it("serializes a time warp step", () => {
    expect(JSON.parse(serializeClientMessage({ type: "timeWarp", step: -1 }))).toEqual({ type: "timeWarp", step: -1 });
  });
});

describe("incompatibleServerVersion", () => {
  it("spots a hello from an older server", () => {
    expect(incompatibleServerVersion('{"type":"hello","clientId":"a","tickRate":60,"protocolVersion":2}')).toBe(2);
    expect(incompatibleServerVersion(JSON.stringify(hello))).toBeNull();
    expect(incompatibleServerVersion('{"type":"snapshot"}')).toBeNull();
  });
});
