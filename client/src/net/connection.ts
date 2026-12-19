import { incompatibleServerVersion, parseServerMessage, serializeClientMessage, type ClientMessage, type ServerMessage } from "./protocol";

export type ConnectionState = "connecting" | "open" | "closed";

export interface ConnectionEvents {
  onMessage(message: ServerMessage): void;
  onStateChange(state: ConnectionState): void;
  /** A hello arrived from a server speaking another protocol version. */
  onIncompatibleServer?(serverVersion: number): void;
}

/**
 * WebSocket link to the simulation server, with automatic reconnect.
 * Defaults to the page's own host (the Vite dev server proxies /ws to the .NET server).
 * Override with ?server=ws://host:port/ws to point at another server.
 */
export class ServerConnection {
  private socket: WebSocket | null = null;
  private retryDelayMs = 500;
  private disposed = false;

  constructor(
    private readonly url: string,
    private readonly events: ConnectionEvents,
  ) {}

  static defaultUrl(location: Location): string {
    const override = new URLSearchParams(location.search).get("server");
    if (override) return override;
    const scheme = location.protocol === "https:" ? "wss:" : "ws:";
    return `${scheme}//${location.host}/ws`;
  }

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
