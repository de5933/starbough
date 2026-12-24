// What the page and the simulation's worker (worker.ts) say to each other.

import type { ClientMessage } from "../net/protocol";

export type ToWorker =
  /** `base`: the site's root URL, where the content and `sim/` are. `world`: where to start (unknown: the first world). */
  | { type: "start"; base: string; world: string }
  | { type: "message"; message: ClientMessage };

export type FromWorker =
  /** A server message, as the wire protocol's JSON. */
  | { type: "message"; json: string }
  | { type: "loading"; loading: boolean }
  /** `fatal`: the simulation could not start. */
  | { type: "error"; error: string; fatal: boolean };
