import { defineConfig } from "vitest/config";
import { simulation } from "./simulationPlugin.ts";

export default defineConfig({
  // Relative URLs, so the built site works under any path (GitHub Pages serves it at /starbough/).
  base: "./",
  // Serve the shared content folder (models, system files) as static assets,
  // so the client loads exactly the files the simulation reads.
  publicDir: "../content",
  plugins: [simulation("../server/artifacts/browser/wwwroot")],
  worker: { format: "es" },
  build: {
    // Babylon.js is large; code-splitting can come later.
    chunkSizeWarningLimit: 4096,
  },
  server: {
    port: 5173,
    // The simulation's worker reads content/systems.
    fs: { allow: [".", "../content"] },
  },
  test: {
    environment: "node",
  },
});
