import { incompatibleServerVersion, parseServerMessage, serializeClientMessage, type ClientMessage, type ServerMessage } from "./protocol";

export type ConnectionState = "connecting" | "open" | "closed";

export interface ConnectionEvents {
  onMessage(message: ServerMessage): void;
  onStateChange(state: ConnectionState): void;
  /** A hello arrived from a server speaking another protocol version. */
  onIncompatibleServer?(serverVersion: number): void;
  /** Something went wrong in the simulation; if it cannot go on, the state is closed too. */
  onError?(error: string): void;
}

/** A link to a simulation: in this browser (localConnection.ts) or on a server (below). */
export interface Connection {
  connect(): void;
  send(message: ClientMessage): void;
  dispose(): void;
}

/**
 * WebSocket link to a multiplayer simulation server (server/src/Starbough.Server), with automatic reconnect. Only used
 * when the page is opened with ?server=ws://host:port/ws; otherwise the simulation runs in the browser.
 */
export class ServerConnection implements Connection {
  private socket: WebSocket | null = null;
  private retryDelayMs = 500;
  private disposed = false;

  constructor(
    private readonly url: string,
    private readonly events: ConnectionEvents,
  ) {}

  connect(): void {
    this.events.onStateChange("connecting");
    const socket = new WebSocket(this.url);
    this.socket = socket;

    socket.onopen = () => {
      this.retryDelayMs = 500;
      this.events.onStateChange("open");
    };
    socket.onmessage = (event) => {
      if (typeof event.data !== "string") return;
      // Check the version first: an older server's hello may still parse (newer fields are optional), but it lacks
      // what this client expects, so say "restart the server" rather than run on half the data.
      const version = incompatibleServerVersion(event.data);
      if (version !== null) {
        this.events.onIncompatibleServer?.(version);
        return;
      }
      const message = parseServerMessage(event.data);
      if (message) this.events.onMessage(message);
    };
    socket.onclose = () => {
      this.socket = null;
      this.events.onStateChange("closed");
      if (!this.disposed) {
        setTimeout(() => this.connect(), this.retryDelayMs);
        this.retryDelayMs = Math.min(this.retryDelayMs * 2, 8000);
      }
    };
  }

  send(message: ClientMessage): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(serializeClientMessage(message));
    }
  }

  dispose(): void {
    this.disposed = true;
    this.socket?.close();
  }
}
