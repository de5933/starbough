// The simulation (server/src/Starbough.Browser, C# compiled to WebAssembly) as JavaScript sees it, and the loop that
// runs it. Free of the worker's globals, so it can be tested.

import type { ClientMessage } from "../net/protocol";

/** The [JSExport] methods of `Starbough.Browser.Simulation`. Messages are the wire protocol's JSON (net/protocol.ts). */
export interface SimulationExports {
  AddSystem(id: string, json: string): void;
  Start(world: string): string;
  MissingModels(world: string): string[];
  AddModel(path: string, glb: Uint8Array): void;
  Join(world: string): string | null | undefined;
  Receive(message: string): void;
  Tick(): string | null | undefined;
}

export const TICK_MS = 1000 / 60;

/** Most ticks run at once to catch up; if we fall further behind than this, that time is lost and the world runs slow. */
export const MAX_CATCH_UP = 5;

/** Says how many ticks are due each time it is asked, keeping to real time on average however uneven the asking is. */
export class TickTimer {
  private next: number;

  constructor(nowMs: number) {
    this.next = nowMs + TICK_MS;
  }

  due(nowMs: number): number {
    const behind = Math.floor((nowMs - this.next) / TICK_MS) + 1;
    if (behind <= 0) return 0;
    this.next += behind * TICK_MS;
    return Math.min(behind, MAX_CATCH_UP);
  }
}

/**
 * Answers client messages in order: joining a world first loads the models it needs, and later messages wait for it.
 * `onLoading` brackets each wait.
 */
export class MessageQueue {
  private last: Promise<void> = Promise.resolve();

  constructor(
    private readonly simulation: SimulationExports,
    private readonly loadModel: (path: string) => Promise<Uint8Array>,
    private readonly events: { onMessage(json: string): void; onLoading(loading: boolean): void; onError(error: unknown): void },
  ) {}

  push(message: ClientMessage): Promise<void> {
    this.last = this.last.then(() => this.handle(message)).catch((error: unknown) => this.events.onError(error));
    return this.last;
  }

  private async handle(message: ClientMessage): Promise<void> {
    if (message.type !== "joinWorld") {
      this.simulation.Receive(JSON.stringify(message));
      return;
    }
    const missing = this.simulation.MissingModels(message.world);
    if (missing.length > 0) {
      this.events.onLoading(true);
      try {
        const models = await Promise.all(missing.map(async (path) => [path, await this.loadModel(path)] as const));
        for (const [path, glb] of models) this.simulation.AddModel(path, glb);
      } finally {
        this.events.onLoading(false);
      }
    }
    const hello = this.simulation.Join(message.world);
    if (hello) this.events.onMessage(hello);
  }
}
