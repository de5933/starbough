import type { Engine } from "@babylonjs/core/Engines/engine";
import { SceneInstrumentation } from "@babylonjs/core/Instrumentation/sceneInstrumentation";
import type { RenderTargetTexture } from "@babylonjs/core/Materials/Textures/renderTargetTexture";
import type { Scene } from "@babylonjs/core/scene";

/** One window's averages (ms per frame unless named otherwise). */
export interface ProfileReport {
  frames: number;
  fps: number;
  /** Wall time between frames. */
  frameInterval: number;
  /** The longest gap between two frames in the window (ms): hitches. */
  worstInterval: number;
  /** Frames that took longer than 25 ms (a hitch at 60 Hz and up). */
  longFrames: number;
  /** Shader programs compiled so far (a rising count while moving means recompiles). */
  compiledEffects: number;
  /** Our per-frame update before scene.render (poses, impostors, labels, lights). */
  update: number;
  /** scene.render: everything Babylon does on the CPU for a frame, render targets included. */
  render: number;
  activeMeshesEvaluation: number;
  /** All render targets (shadow maps, post-process inputs). */
  renderTargets: number;
  /** Waiting in gl.finish() after scene.render: the GPU work the CPU did not overlap, roughly the GPU's frame time. */
  gpuWait: number;
  drawCalls: number;
  activeMeshes: number;
  totalMeshes: number;
  totalVertices: number;
  activeIndices: number;
  lightsEnabled: number;
  lightsTotal: number;
  /** CPU time per render target per frame, with how many meshes each one draws, slowest first. */
  targets: { name: string; ms: number; renders: number; meshes: number }[];
}

declare global {
  interface Window {
    /** Set in profile mode (`?profile`): the last window's report, and every one so far. */
    starboughProfile?: { last: ProfileReport | null; history: ProfileReport[] };
    /** Profile mode: the Babylon scene, for poking at from the console or an automated run. */
    starboughScene?: Scene;
  }
}

/** Whether the page was opened with `?profile`. */
export const profiling = new URLSearchParams(window.location.search).has("profile");

/**
 * Profile mode: Babylon's instrumentation plus our own update timing, averaged over each `windowMs`, shown in a
 * corner overlay and kept on `window.starboughProfile` (for automated runs). Costs a little itself; only with `?profile`.
 */
export class Profiler {
  private readonly scene: SceneInstrumentation;
  private readonly gl: WebGL2RenderingContext | WebGLRenderingContext | null;
  private readonly overlay: HTMLPreElement;
  private readonly targetTimes = new Map<RenderTargetTexture, { start: number; ms: number; renders: number }>();
  private windowStart = performance.now();
  private frames = 0;
  private updateMs = 0;
  private renderMs = 0;
  private evalMs = 0;
  private targetsMs = 0;
  private gpuWaitMs = 0;
  private drawCalls = 0;
  private activeMeshes = 0;
  private activeIndices = 0;
  private updateStart = 0;
  private lastFrameEnd = 0;
  private worstInterval = 0;
  private longFrames = 0;

  constructor(
    private readonly babylonScene: Scene,
    babylonEngine: Engine,
    private readonly windowMs = 2000,
  ) {
    this.scene = new SceneInstrumentation(babylonScene);
    this.scene.captureRenderTime = true;
    this.scene.captureActiveMeshesEvaluationTime = true;
    this.scene.captureRenderTargetsRenderTime = true;
    const canvas = babylonEngine.getRenderingCanvas();
    this.gl = canvas?.getContext("webgl2") ?? canvas?.getContext("webgl") ?? null; // the engine's own context
    this.overlay = document.createElement("pre");
    Object.assign(this.overlay.style, {
      position: "fixed", top: "4px", left: "4px", margin: "0", padding: "6px 8px", zIndex: "10",
      font: "12px/1.35 monospace", color: "#cfe", background: "rgba(0,0,0,0.6)", pointerEvents: "none",
    });
    document.body.appendChild(this.overlay);
    window.starboughProfile = { last: null, history: [] };
    window.starboughScene = babylonScene;
  }

  /** Call before the frame's update. */
  beginUpdate(): void {
    this.watchTargets();
    this.updateStart = performance.now();
  }

  /** Call after the update, just before scene.render. */
  endUpdate(): void {
    this.updateMs += performance.now() - this.updateStart;
  }

  /** Call after scene.render. Waits for the GPU to finish the frame (profile mode only), to time it. */
  endFrame(): void {
    const waitStart = performance.now();
    this.gl?.finish();
    this.gpuWaitMs += performance.now() - waitStart;
    this.frames++;
    const end = performance.now();
    if (this.lastFrameEnd > 0) {
      const interval = end - this.lastFrameEnd;
      this.worstInterval = Math.max(this.worstInterval, interval);
      if (interval > 25) this.longFrames++;
    }
    this.lastFrameEnd = end;
    this.renderMs += this.scene.renderTimeCounter.current;
    this.evalMs += this.scene.activeMeshesEvaluationTimeCounter.current;
    this.targetsMs += this.scene.renderTargetsRenderTimeCounter.current;
    this.drawCalls += this.scene.drawCallsCounter.current;
    this.activeMeshes += this.babylonScene.getActiveMeshes().length;
    this.activeIndices += this.babylonScene.getActiveIndices();

    const now = performance.now();
    const elapsed = now - this.windowStart;
    if (elapsed < this.windowMs || this.frames === 0) return;
    const n = this.frames;
    const report: ProfileReport = {
      frames: n,
      fps: (n * 1000) / elapsed,
      frameInterval: elapsed / n,
      worstInterval: this.worstInterval,
      longFrames: this.longFrames,
      compiledEffects: Object.keys((this.babylonScene.getEngine() as unknown as { _compiledEffects?: object })._compiledEffects ?? {}).length,
      update: this.updateMs / n,
      render: this.renderMs / n,
      activeMeshesEvaluation: this.evalMs / n,
      renderTargets: this.targetsMs / n,
      gpuWait: this.gpuWaitMs / n,
      drawCalls: this.drawCalls / n,
      activeMeshes: this.activeMeshes / n,
      totalMeshes: this.babylonScene.meshes.length,
      totalVertices: this.babylonScene.getTotalVertices(),
      activeIndices: this.activeIndices / n,
      lightsEnabled: this.babylonScene.lights.filter((l) => l.isEnabled()).length,
      lightsTotal: this.babylonScene.lights.length,
      targets: [...this.targetTimes]
        .map(([rt, t]) => ({ name: rt.name, ms: t.ms / n, renders: t.renders / n, meshes: rt.renderList?.length ?? 0 }))
        .filter((t) => t.renders > 0)
        .sort((a, b) => b.ms - a.ms),
    };
    window.starboughProfile!.last = report;
    window.starboughProfile!.history.push(report);
    this.overlay.textContent = format(report);

    this.windowStart = now;
    this.frames = 0;
    this.updateMs = this.renderMs = this.evalMs = this.targetsMs = this.gpuWaitMs = 0;
    this.drawCalls = this.activeMeshes = this.activeIndices = 0;
    this.worstInterval = this.longFrames = 0;
    for (const t of this.targetTimes.values()) t.ms = t.renders = 0;
  }

  /** Times every render target (each sun's cascades, each cube shadow map) as it appears. */
  private watchTargets(): void {
    for (const rt of this.babylonScene.customRenderTargets.concat(this.shadowMaps())) {
      if (this.targetTimes.has(rt)) continue;
      const t = { start: 0, ms: 0, renders: 0 };
      this.targetTimes.set(rt, t);
      rt.onBeforeRenderObservable.add(() => (t.start = performance.now()));
      rt.onAfterRenderObservable.add(() => {
        t.ms += performance.now() - t.start;
        t.renders++;
      });
    }
    for (const rt of this.targetTimes.keys()) if (!rt.getScene()) this.targetTimes.delete(rt); // disposed (world reset)
  }

  private shadowMaps(): RenderTargetTexture[] {
    const out: RenderTargetTexture[] = [];
    for (const light of this.babylonScene.lights) {
      // Keyed by camera: a sun's cascaded map is the main camera's, a frame light's cube map has none.
      for (const generator of light.getShadowGenerators()?.values() ?? []) {
        const map = generator.getShadowMap();
        if (map) out.push(map);
      }
    }
    return out;
  }
}

function format(r: ProfileReport): string {
  const f = (v: number) => v.toFixed(2).padStart(6);
  const lines = [
    `fps ${r.fps.toFixed(1)}   frame ${f(r.frameInterval)} ms   worst ${f(r.worstInterval)} ms   >25 ms: ${r.longFrames}   gpu wait ${f(r.gpuWait)} ms`,
    `update ${f(r.update)}   render ${f(r.render)}   targets ${f(r.renderTargets)}   eval ${f(r.activeMeshesEvaluation)}`,
    `shaders ${r.compiledEffects}   draws ${r.drawCalls.toFixed(0)}   meshes ${r.activeMeshes.toFixed(0)}/${r.totalMeshes}   tris ${(r.activeIndices / 3 / 1e3).toFixed(0)}k   lights ${r.lightsEnabled}/${r.lightsTotal}`,
    ...r.targets.slice(0, 8).map((t) => `  ${t.name.slice(0, 32).padEnd(32)} ${f(t.ms)} ms  x${t.renders.toFixed(1)}  ${t.meshes} casters`),
  ];
  return lines.join("\n");
}
