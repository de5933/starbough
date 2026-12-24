import type { FromWorker, ToWorker } from "../sim/messages";
import type { Connection, ConnectionEvents } from "./connection";
import { incompatibleServerVersion, parseServerMessage, type ClientMessage } from "./protocol";

/**
 * The simulation running in this browser, in a Web Worker (sim/worker.ts), in place of a server: single player, and
 * nothing to host but static files. It speaks the same protocol.
 */
export class LocalConnection implements Connection {
  private worker: Worker | null = null;

  /** @param world The world to start in; if there is no such world, the first in menu order. */
  constructor(
    private readonly world: string,
    private readonly events: ConnectionEvents,
  ) {}

  connect(): void {
    this.events.onStateChange("connecting");
    const worker = new Worker(new URL("../sim/worker.ts", import.meta.url), { type: "module" });
    this.worker = worker;
    worker.onmessage = (event: MessageEvent<FromWorker>) => this.receive(event.data);
    worker.onerror = (event) => {
      this.events.onStateChange("closed");
      this.events.onError?.(event.message || "its worker could not be loaded");
    };
    this.post({ type: "start", base: new URL(import.meta.env.BASE_URL, document.baseURI).href, world: this.world });
  }

  send(message: ClientMessage): void {
    this.post({ type: "message", message });
  }

  dispose(): void {
    this.worker?.terminate();
    this.worker = null;
  }

  private post(message: ToWorker): void {
    this.worker?.postMessage(message);
  }

  private receive(data: FromWorker): void {
    switch (data.type) {
      case "loading":
        this.events.onStateChange(data.loading ? "connecting" : "open");
        break;
      case "error":
        if (data.fatal) this.events.onStateChange("closed");
        this.events.onError?.(data.error);
        break;
      case "message": {
        // A stale build of the simulation (npm run sim) next to a newer client.
        const version = incompatibleServerVersion(data.json);
        if (version !== null) {
          this.events.onIncompatibleServer?.(version);
          return;
        }
        const message = parseServerMessage(data.json);
        if (message) this.events.onMessage(message);
        break;
      }
    }
  }
}
