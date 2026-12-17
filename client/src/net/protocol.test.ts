import { describe, expect, it } from "vitest";
import { incompatibleServerVersion, parseServerMessage, serializeClientMessage } from "./protocol";

const hello = {
  type: "hello",
  clientId: "abc",
  tickRate: 60,
  protocolVersion: 2,
  playerId: "player-abc",
  system: {
    name: "Sample",
    frames: [
      { id: "system", parent: null, angularVelocity: [0, 0, 0], model: null },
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
  gravity: { total: [0, 9.72, 0], centrifugal: [0, 9.72, 0], coriolis: [0, 0, 0], gravitational: [0, 0, 0] },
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
    };
    const parsed = parseServerMessage(JSON.stringify({ type: "snapshot", tick: 120, time: 2, entities: [player, crate] }));
    expect(parsed).toEqual({ type: "snapshot", tick: 120, time: 2, entities: [player, crate] });
  });

  it("rejects malformed JSON, unknown types and missing fields", () => {
    expect(parseServerMessage("not json")).toBeNull();
    expect(parseServerMessage('{"type":"mystery"}')).toBeNull();
    expect(parseServerMessage('{"type":"snapshot","tick":"x","time":2,"entities":[]}')).toBeNull();
    expect(parseServerMessage('{"type":"snapshot","tick":1,"time":2,"entities":[{"id":"x"}]}')).toBeNull();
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
    };
    expect(JSON.parse(serializeClientMessage(input))).toEqual(input);
  });
});

describe("incompatibleServerVersion", () => {
  it("spots a hello from an older server", () => {
    expect(incompatibleServerVersion('{"type":"hello","clientId":"a","tickRate":60,"protocolVersion":1}')).toBe(1);
    expect(incompatibleServerVersion(JSON.stringify(hello))).toBeNull();
    expect(incompatibleServerVersion('{"type":"snapshot"}')).toBeNull();
  });
});
