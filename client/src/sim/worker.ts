// The Web Worker that runs the simulation: it loads the WebAssembly build and the content, ticks the worlds in real
// time and passes messages between them and the page (net/localConnection.ts).

import type { FromWorker, ToWorker } from "./messages";
import { MessageQueue, TickTimer, TICK_MS, type SimulationExports } from "./simulation";

/** Every world's system file, as text, by path. */
const systems = import.meta.glob<string>("../../../content/systems/*.system.json", { query: "?raw", import: "default", eager: true });

/** The part of the .NET runtime's `dotnet.js` used here. */
interface DotnetModule {
  dotnet: {
    create(): Promise<{
      getConfig(): { mainAssemblyName: string };
      getAssemblyExports(assembly: string): Promise<{ Starbough: { Browser: { Simulation: SimulationExports } } }>;
    }>;
  };
}

const post = (message: FromWorker) => self.postMessage(message);
const text = (error: unknown) => (error instanceof Error ? error.message : String(error));

let queue: Promise<MessageQueue> | null = null;

// Not `self.onmessage =`: the .NET runtime takes a worker with that set for one of its own threads, and never starts.
self.addEventListener("message", (event: MessageEvent<ToWorker>) => {
  const data = event.data;
  if (data.type === "start") {
    queue = start(data.base, data.world);
    queue.catch((error: unknown) => post({ type: "error", error: text(error), fatal: true }));
  } else {
    queue?.then((q) => q.push(data.message)).catch(() => {}); // a failed start has been reported already
  }
});

async function start(base: string, world: string): Promise<MessageQueue> {
  const url = new URL("sim/_framework/dotnet.js", base).href;
  const { dotnet } = (await import(/* @vite-ignore */ url)) as DotnetModule;
  const runtime = await dotnet.create();
  const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  const simulation = exports.Starbough.Browser.Simulation;

  for (const [path, json] of Object.entries(systems)) {
    simulation.AddSystem(path.slice(path.lastIndexOf("/") + 1, -".system.json".length), json);
  }
  const first = simulation.Start(world);

  const messages = new MessageQueue(simulation, (path) => loadModel(base, path), {
    onMessage: (json) => post({ type: "message", json }),
    onLoading: (loading) => post({ type: "loading", loading }),
    onError: (error) => {
      console.error(error);
      post({ type: "error", error: text(error), fatal: false });
    },
  });
  await messages.push({ type: "joinWorld", world: first });

  const timer = new TickTimer(performance.now());
  const loop = setInterval(() => {
    try {
      for (let n = timer.due(performance.now()); n > 0; n--) {
        const snapshot = simulation.Tick();
        if (snapshot) post({ type: "message", json: snapshot });
      }
    } catch (error) {
      clearInterval(loop);
      console.error(error);
      post({ type: "error", error: text(error), fatal: true });
    }
  }, TICK_MS / 4);
  return messages;
}

async function loadModel(base: string, path: string): Promise<Uint8Array> {
  const response = await fetch(new URL(path, base));
  if (!response.ok) throw new Error(`Could not load ${path} (${response.status})`);
  return new Uint8Array(await response.arrayBuffer());
}
