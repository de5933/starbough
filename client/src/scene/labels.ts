import { conjugate, rotate, type Quat, type Vec3 } from "../math/vec";
import { projectDirection } from "./velocity";

/** A thing to label on the sky: its name, the direction to it (unit, the player's frame) and its angular radius (rad). */
export interface LabelTarget {
  name: string;
  direction: Vec3;
  angularRadius: number;
}

export interface PlacedLabel {
  text: string;
  /** Where the text's top centre goes, in CSS pixels from the screen's top left. */
  x: number;
  y: number;
}

/** Gap between a body's disc and its label (px). */
export const LABEL_GAP = 4;
/** A disc larger than this on screen (radius, px) is labelled at its centre: below it would be off screen. */
export const LABEL_CENTRE_ABOVE = 120;

/**
 * Where each label goes: just below its body's disc (as large as it looks on screen), or in the middle of a disc that
 * fills much of the view; none for bodies behind the camera. `camera` and `fovY` as for projectDirection.
 */
export function placeLabels(targets: readonly LabelTarget[], camera: Quat, fovY: number, width: number, height: number): PlacedLabel[] {
  const pixelsPerTan = height / 2 / Math.tan(fovY / 2);
  return targets.flatMap((t) => {
    const at = projectDirection(t.direction, camera, fovY, width, height);
    if (!at) return [];
    const radius = Math.tan(Math.min(t.angularRadius, 1.5)) * pixelsPerTan;
    return [{ text: t.name, x: at[0], y: radius > LABEL_CENTRE_ABOVE ? at[1] : at[1] + radius + LABEL_GAP }];
  });
}

/** How close to the camera's plane a clipped line may come, as a fraction of the segment's length from the eye. */
const NEAR_FRACTION = 1e-3;

/**
 * Screen polylines (CSS px) for a 3D polyline of points relative to the eye (player's frame axes): the parts in front
 * of the camera, cut where the line passes behind it. `camera` and `fovY` as for projectDirection.
 */
export function projectPath(points: readonly Vec3[], camera: Quat, fovY: number, width: number, height: number): [number, number][][] {
  const toCamera = conjugate(camera);
  const t = Math.tan(fovY / 2);
  const aspect = width / height;
  const screen = ([x, y, z]: Vec3): [number, number] => [
    ((x / -z / (t * aspect) + 1) / 2) * width,
    ((1 - y / -z / t) / 2) * height,
  ];
  const out: [number, number][][] = [];
  let run: [number, number][] = [];
  const end = () => {
    if (run.length > 1) out.push(run);
    run = [];
  };
  const local = points.map((p) => rotate(toCamera, p));
  for (let i = 0; i + 1 < local.length; i++) {
    const a = local[i];
    const b = local[i + 1];
    // The camera looks down −Z: keep z ≤ −near, with near a small fraction of the segment's size so the cut point
    // stays at a finite (if far off screen) place.
    const near = NEAR_FRACTION * Math.max(Math.hypot(...a), Math.hypot(...b));
    const aIn = a[2] <= -near;
    const bIn = b[2] <= -near;
    if (!aIn && !bIn) {
      end();
      continue;
    }
    const cut = (p: Vec3, q: Vec3): Vec3 => {
      const s = (-near - p[2]) / (q[2] - p[2]);
      return [p[0] + (q[0] - p[0]) * s, p[1] + (q[1] - p[1]) * s, -near];
    };
    const from = aIn ? a : cut(a, b);
    const to = bIn ? b : cut(a, b);
    if (!aIn || run.length === 0) {
      end();
      run.push(screen(from));
    }
    run.push(screen(to));
    if (!bIn) end();
  }
  end();
  return out;
}

const ORBIT_COLOUR = "rgba(140, 180, 255, 0.45)";

/**
 * The sky overlay, on a full-window canvas: orbit lines (faint blue), and over them the labels (white text with a
 * black outline).
 */
export class SkyLabels {
  private readonly context: CanvasRenderingContext2D;
  private width = 0;
  private height = 0;

  constructor(private readonly canvas: HTMLCanvasElement) {
    this.context = canvas.getContext("2d")!;
  }

  private fit(): void {
    const ratio = window.devicePixelRatio || 1;
    const w = window.innerWidth;
    const h = window.innerHeight;
    if (w === this.width && h === this.height && this.canvas.width === Math.round(w * ratio)) return;
    this.width = w;
    this.height = h;
    this.canvas.width = Math.round(w * ratio);
    this.canvas.height = Math.round(h * ratio);
    this.context.setTransform(ratio, 0, 0, ratio, 0, 0);
  }

  /**
   * Draws `orbits` (polylines relative to the eye, as orbitPaths gives them) and `targets` as seen by a camera with
   * rotation `camera` (player's frame) and vertical field of view `fovY`; none of either to clear.
   */
  draw(targets: readonly LabelTarget[], orbits: readonly (readonly Vec3[])[], camera: Quat, fovY: number): void {
    this.fit();
    const c = this.context;
    c.clearRect(0, 0, this.width, this.height);
    if (orbits.length > 0) {
      c.lineWidth = 1;
      c.strokeStyle = ORBIT_COLOUR;
      c.beginPath();
      for (const orbit of orbits) {
        for (const line of projectPath(orbit, camera, fovY, this.width, this.height)) {
          c.moveTo(line[0][0], line[0][1]);
          for (let i = 1; i < line.length; i++) c.lineTo(line[i][0], line[i][1]);
        }
      }
      c.stroke();
    }
    if (targets.length === 0) return;
    c.font = "13px system-ui, sans-serif";
    c.textAlign = "center";
    c.textBaseline = "top";
    c.lineJoin = "round";
    c.lineWidth = 3;
    c.strokeStyle = "#000";
    c.fillStyle = "#fff";
    for (const label of placeLabels(targets, camera, fovY, this.width, this.height)) {
      c.strokeText(label.text, label.x, label.y);
      c.fillText(label.text, label.x, label.y);
    }
  }
}
