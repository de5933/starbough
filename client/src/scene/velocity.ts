import { conjugate, length, rotate, scale, type Quat, type Vec3 } from "../math/vec";

/** Below this speed (m/s) the velocity markers are hidden: the direction is just noise. */
export const MIN_MARKER_SPEED = 0.05;

/**
 * Where a direction (in the player's frame) lands on screen, in CSS pixels from the top left, or null
 * when it points behind the camera. `camera` is the camera's rotation in that frame (it looks down local
 * −Z, local +Y up); `fovY` is the vertical field of view in radians (Babylon's default, vertical-fixed).
 */
export function projectDirection(
  direction: Vec3,
  camera: Quat,
  fovY: number,
  width: number,
  height: number,
): [number, number] | null {
  const [x, y, z] = rotate(conjugate(camera), direction);
  if (z >= -1e-6 * Math.hypot(x, y, z)) return null; // behind, or edge-on to, the camera
  const t = Math.tan(fovY / 2);
  const ndcX = x / -z / (t * (width / height));
  const ndcY = y / -z / t;
  return [((ndcX + 1) / 2) * width, ((1 - ndcY) / 2) * height];
}

const COLOR = "#7dff9a";

/**
 * Flight-sim velocity markers on a full-window overlay canvas: prograde (a circle with three ticks,
 * labelled with the speed) and retrograde (a circle with an X), wherever each is in front of the camera.
 */
export class VelocityMarkers {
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

  /** `velocity` in the player's frame, or null to hide the markers; `camera` and `fovY` as for projectDirection. */
  draw(velocity: Vec3 | null, camera: Quat, fovY: number): void {
    this.fit();
    const g = this.context;
    g.clearRect(0, 0, this.width, this.height);
    if (!velocity) return;
    const speed = length(velocity);
    if (speed < MIN_MARKER_SPEED) return;
    const direction = scale(velocity, 1 / speed);

    g.strokeStyle = COLOR;
    g.fillStyle = COLOR;
    g.lineWidth = 1.5;
    g.shadowColor = "#000";
    g.shadowBlur = 3;

    const r = 8;
    const pro = projectDirection(direction, camera, fovY, this.width, this.height);
    if (pro) {
      const [x, y] = pro;
      g.beginPath();
      g.arc(x, y, r, 0, 2 * Math.PI);
      g.moveTo(x - r, y); // left wing
      g.lineTo(x - 2 * r, y);
      g.moveTo(x + r, y); // right wing
      g.lineTo(x + 2 * r, y);
      g.moveTo(x, y - r); // fin
      g.lineTo(x, y - 1.75 * r);
      g.stroke();
      g.font = "12px ui-monospace, monospace";
      g.textAlign = "left";
      g.textBaseline = "middle";
      g.fillText(`${speed.toFixed(speed < 10 ? 2 : 1)} m/s`, x + 2 * r + 4, y);
    }

    const retro = projectDirection(scale(direction, -1), camera, fovY, this.width, this.height);
    if (retro) {
      const [x, y] = retro;
      const d = r * Math.SQRT1_2;
      g.beginPath();
      g.arc(x, y, r, 0, 2 * Math.PI);
      g.moveTo(x - d, y - d);
      g.lineTo(x + d, y + d);
      g.moveTo(x + d, y - d);
      g.lineTo(x - d, y + d);
      g.stroke();
    }
    g.shadowBlur = 0;
  }
}
