import { defineConfig } from "vitest/config";

const serverUrl = process.env.STARBOUGH_SERVER ?? "http://localhost:5080";

export default defineConfig({
  // Serve the shared content folder (models, system files) as static assets,
  // so the client loads exactly the files the server reads.
  publicDir: "../content",
  build: {
    // Babylon.js is large; code-splitting can come later.
    chunkSizeWarningLimit: 4096,
  },
  server: {
    port: 5173,
    proxy: {
      "/ws": { target: serverUrl, ws: true },
      "/health": { target: serverUrl },
    },
  },
  test: {
    environment: "node",
  },
});
