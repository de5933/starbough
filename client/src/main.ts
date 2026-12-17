import { ArcRotateCamera } from "@babylonjs/core/Cameras/arcRotateCamera";
import { Engine } from "@babylonjs/core/Engines/engine";
import { HemisphericLight } from "@babylonjs/core/Lights/hemisphericLight";
import { Color4 } from "@babylonjs/core/Maths/math.color";
import { Vector3 } from "@babylonjs/core/Maths/math.vector";
import { CreateGround } from "@babylonjs/core/Meshes/Builders/groundBuilder";
import { ImportMeshAsync } from "@babylonjs/core/Loading/sceneLoader";
import { Scene } from "@babylonjs/core/scene";
import "@babylonjs/loaders/glTF";
import { ServerConnection, type ConnectionState } from "./net/connection";
import type { ServerMessage } from "./net/protocol";

const canvas = document.getElementById("view") as HTMLCanvasElement;
const hud = document.getElementById("hud") as HTMLDivElement;

// Logarithmic depth is needed at system scale (M3); enable on materials then.
const engine = new Engine(canvas, true);
const scene = new Scene(engine);
scene.clearColor = new Color4(0.01, 0.01, 0.03, 1);

const camera = new ArcRotateCamera("camera", -Math.PI / 2, Math.PI / 3, 12, Vector3.Zero(), scene);
camera.attachControl(canvas, true);
new HemisphericLight("light", new Vector3(0.3, 1, 0.2), scene);
CreateGround("ground", { width: 20, height: 20 }, scene);

// Load the sample deck from the shared content folder. Nodes suffixed "-colonly" are collision-only.
ImportMeshAsync("/models/test-deck.glb", scene)
  .then(({ meshes }) => {
    for (const mesh of meshes) {
      if (mesh.name.endsWith("-colonly")) mesh.isVisible = false;
    }
  })
  .catch((error: unknown) => console.warn("Could not load test deck", error));

let state: ConnectionState = "connecting";
let clientId = "";
let tick = 0;
let serverTime = 0;
let rttMs = Number.NaN;

const connection = new ServerConnection(ServerConnection.defaultUrl(window.location), {
  onStateChange(next) {
    state = next;
  },
  onMessage(message: ServerMessage) {
    switch (message.type) {
      case "hello":
        clientId = message.clientId;
        break;
      case "snapshot":
        tick = message.tick;
        serverTime = message.time;
        break;
      case "pong":
        rttMs = performance.now() - message.clientTime;
        break;
    }
  },
});
connection.connect();
setInterval(() => connection.send({ type: "ping", clientTime: performance.now() }), 1000);

engine.runRenderLoop(() => {
  hud.textContent =
    `server  ${state}\n` +
    `client  ${clientId.slice(0, 8) || "-"}\n` +
    `tick    ${tick}\n` +
    `time    ${serverTime.toFixed(2)} s\n` +
    `rtt     ${Number.isNaN(rttMs) ? "-" : rttMs.toFixed(1) + " ms"}\n` +
    `fps     ${engine.getFps().toFixed(0)}`;
  scene.render();
});

window.addEventListener("resize", () => engine.resize());
