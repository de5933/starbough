import { cpSync, createReadStream, existsSync, statSync } from "node:fs";
import { extname, join, normalize, resolve, sep } from "node:path";
import type { Plugin } from "vite";

const TYPES: Record<string, string> = { ".js": "text/javascript", ".wasm": "application/wasm", ".json": "application/json" };

/**
 * Serves the simulation's WebAssembly build (`npm run sim`) at `sim/`: from its folder in dev, copied into the output on
 * build. It must not go through Vite's own pipeline, which would rewrite the .NET runtime's imports.
 */
export function simulation(folder: string): Plugin {
  const root = resolve(folder);
  const entry = join(root, "_framework", "dotnet.js");
  let outDir = "";
  let building = false;
  return {
    name: "starbough-simulation",
    configResolved(config) {
      outDir = resolve(config.root, config.build.outDir);
      building = config.command === "build";
    },
    buildStart() {
      if (existsSync(entry)) return;
      const message = `The simulation is not built (no ${entry}): run "npm run sim" first`;
      if (building) this.error(message);
      else this.warn(message);
    },
    configureServer(server) {
      server.middlewares.use("/sim", (request, response, next) => {
        const path = normalize(join(root, decodeURIComponent((request.url ?? "").split("?")[0])));
        if (!path.startsWith(root + sep) || !existsSync(path) || !statSync(path).isFile()) {
          next();
          return;
        }
        response.setHeader("Content-Type", TYPES[extname(path)] ?? "application/octet-stream");
        response.setHeader("Cache-Control", "no-cache");
        createReadStream(path).pipe(response);
      });
    },
    writeBundle() {
      cpSync(root, join(outDir, "sim"), { recursive: true });
    },
  };
}
