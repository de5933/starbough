import { describe, expect, it } from "vitest";
import { parseServerMessage, serializeClientMessage } from "./protocol";

describe("parseServerMessage", () => {
  it("parses hello", () => {
    expect(parseServerMessage('{"type":"hello","clientId":"abc","tickRate":60,"protocolVersion":1}')).toEqual({
      type: "hello",
      clientId: "abc",
      tickRate: 60,
      protocolVersion: 1,
    });
  });

  it("parses snapshot", () => {
    expect(parseServerMessage('{"type":"snapshot","tick":120,"time":2}')).toEqual({
      type: "snapshot",
      tick: 120,
      time: 2,
    });
  });

  it("rejects malformed JSON, unknown types and missing fields", () => {
    expect(parseServerMessage("not json")).toBeNull();
    expect(parseServerMessage('{"type":"mystery"}')).toBeNull();
    expect(parseServerMessage('{"type":"snapshot","tick":"x","time":2}')).toBeNull();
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
});
