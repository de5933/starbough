import { describe, expect, it, vi } from "vitest";
import { MAX_CATCH_UP, MessageQueue, TICK_MS, TickTimer, type SimulationExports } from "./simulation";

describe("TickTimer", () => {
  it("keeps to 60 ticks a second however unevenly it is asked", () => {
    const timer = new TickTimer(1000);
    let ticks = 0;
    for (let t = 1000; t <= 2000.001; t += t % 3 < 1 ? 4 : 11) ticks += timer.due(t);
    expect(ticks).toBeGreaterThanOrEqual(59);
    expect(ticks).toBeLessThanOrEqual(60);
  });

  it("drops time it is too far behind to make up", () => {
    const timer = new TickTimer(0);
    expect(timer.due(60_000)).toBe(MAX_CATCH_UP);
    expect(timer.due(60_001)).toBe(0);
    expect(timer.due(60_000 + 1.5 * TICK_MS)).toBe(1);
  });
});

function fake() {
  const log: string[] = [];
  const loaded = new Set<string>();
  const simulation: SimulationExports = {
    AddSystem: () => {},
    Start: (world) => world,
    MissingModels: (world) => (loaded.has(`${world}.glb`) ? [] : [`${world}.glb`]),
    AddModel: (path) => void (loaded.add(path), log.push(`add ${path}`)),
    Join: (world) => (log.push(`join ${world}`), world === "nowhere" ? null : `hello ${world}`),
    Receive: (json) => void log.push(json),
    Tick: () => null,
  };
  return { log, simulation };
}

describe("MessageQueue", () => {
  it("loads a world's models before joining it, once, and holds later messages until then", async () => {
    const { log, simulation } = fake();
    const load = vi.fn(async () => new Uint8Array());
    const events = { onMessage: vi.fn(), onLoading: vi.fn(), onError: vi.fn() };
    const queue = new MessageQueue(simulation, load, events);
    void queue.push({ type: "joinWorld", world: "a" });
    void queue.push({ type: "travel", point: "p" });
    await queue.push({ type: "joinWorld", world: "a" });
    expect(log).toEqual(["add a.glb", "join a", '{"type":"travel","point":"p"}', "join a"]);
    expect(load).toHaveBeenCalledTimes(1);
    expect(events.onLoading.mock.calls).toEqual([[true], [false]]);
    expect(events.onMessage.mock.calls).toEqual([["hello a"], ["hello a"]]);
  });

  it("reports a model that will not load, stays in the current world and carries on", async () => {
    const { log, simulation } = fake();
    const events = { onMessage: vi.fn(), onLoading: vi.fn(), onError: vi.fn() };
    const queue = new MessageQueue(simulation, () => Promise.reject(new Error("offline")), events);
    await queue.push({ type: "joinWorld", world: "a" });
    await queue.push({ type: "travel", point: "p" });
    expect(events.onError).toHaveBeenCalledOnce();
    expect(events.onLoading).toHaveBeenLastCalledWith(false);
    expect(log).toEqual(['{"type":"travel","point":"p"}']);
  });
});
