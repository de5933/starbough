// Wire protocol. Keep in sync with server/src/Starbough.Server/Networking/Messages.cs.

export const PROTOCOL_VERSION = 1;

export interface HelloMessage {
  type: "hello";
  clientId: string;
  tickRate: number;
  protocolVersion: number;
}

export interface SnapshotMessage {
  type: "snapshot";
  tick: number;
  time: number;
}

export interface PongMessage {
  type: "pong";
  clientTime: number;
  serverTime: number;
}

export type ServerMessage = HelloMessage | SnapshotMessage | PongMessage;

export interface PingMessage {
  type: "ping";
  clientTime: number;
}

export type ClientMessage = PingMessage;

const isObject = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null;
const isNumber = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);

/** Parses and validates a server message. Returns null for anything malformed or unknown. */
export function parseServerMessage(raw: string): ServerMessage | null {
  let data: unknown;
  try {
    data = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isObject(data)) return null;

  switch (data.type) {
    case "hello":
      return typeof data.clientId === "string" && isNumber(data.tickRate) && isNumber(data.protocolVersion)
        ? { type: "hello", clientId: data.clientId, tickRate: data.tickRate, protocolVersion: data.protocolVersion }
        : null;
    case "snapshot":
      return isNumber(data.tick) && isNumber(data.time)
        ? { type: "snapshot", tick: data.tick, time: data.time }
        : null;
    case "pong":
      return isNumber(data.clientTime) && isNumber(data.serverTime)
        ? { type: "pong", clientTime: data.clientTime, serverTime: data.serverTime }
        : null;
    default:
      return null;
  }
}

export function serializeClientMessage(message: ClientMessage): string {
  return JSON.stringify(message);
}
