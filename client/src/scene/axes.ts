import { conjugate, length, quatMul, rotate, scale, type Quat, type Vec3 } from "../math/vec";

const G = 9.80665;

/** Blender's axis colours: X red, Y green, Z blue. */
const AXES = [
  { label: "X", axis: [1, 0, 0] as Vec3, color: "#ff3352" },
  { label: "Y", axis: [0, 1, 0] as Vec3, color: "#8bdc00" },
  { label: "Z", axis: [0, 0, 1] as Vec3, color: "#2890ff" },
];
const ACCELERATION_COLOR = "#ffd23f";

const axesThrough = (toCamera: Quat): [Vec3, Vec3, Vec3] => [
  rotate(toCamera, AXES[0]!.axis),
  rotate(toCamera, AXES[1]!.axis),
  rotate(toCamera, AXES[2]!.axis),
];

/**
 * The star system's axes (+X, +Y, +Z of the root frame) in camera space: x right, y up, z toward the
 * viewer. `frameToRoot` is the player's frame's orientation in the root; `camera` is the camera's
 * rotation in the player's frame. Camera space to root is frameToRoot · camera, so root to camera
 * space is its conjugate.
 */
export function systemAxesInView(frameToRoot: Quat, camera: Quat): [Vec3, Vec3, Vec3] {
  return axesThrough(conjugate(quatMul(frameToRoot, camera)));
}

/** The player's own frame's axes (the ring, the ship, open space) in camera space. */
export function localAxesInView(camera: Quat): [Vec3, Vec3, Vec3] {
  return axesThrough(conjugate(camera));
}

/** A vector given in the player's frame, in camera space. */
export function inView(camera: Quat, v: Vec3): Vec3 {
  return rotate(conjugate(camera), v);
}

/** An acceleration in gees for a label: "1.2g", or two decimals below 1 g ("0.12g"). */
/** Below this (m/s²) the gizmo calls it weightless: no arrow, "0.00g" at its centre. */
export const WEIGHTLESS = 1e-5;
/** Below this (m/s², 0.005 g) a reading in g would round to 0.00g, so it is given in mm/s² (an asteroid's pull). */
export const MILLI_SCALE = 0.005 * G;

export function formatGees(acceleration: number): string {
  if (acceleration >= WEIGHTLESS && acceleration < MILLI_SCALE) {
    const mm = acceleration * 1000;
    return `${mm >= 10 ? mm.toFixed(0) : mm.toPrecision(2)} mm/s²`;
  }
  const gees = acceleration / G;
  return `${gees.toFixed(gees >= 0.995 ? 1 : 2)}g`;
}

interface End {
  v: Vec3;
  draw(): void;
}

/**
 * An orientation gizmo in the style of Blender's, drawn on a small canvas: a set of axes as seen from
 * the camera, positive ends as labelled discs and negative ends as faint rings, nearer ends on top.
 * Clicking it toggles between the star system's axes (+Z is stellar north) and the local frame's
 * (the ring's, the ship's). A yellow arrow shows the felt acceleration, labelled in gees.
 */
export class AxisGizmo {
  /** True for the star system's axes, false for the player's frame's. */
  global = true;
  private readonly context: CanvasRenderingContext2D;
  private readonly height: number;

  constructor(
    canvas: HTMLCanvasElement,
    private readonly size = 112,
  ) {
    const ratio = window.devicePixelRatio || 1;
    this.height = size + 16; // room for the caption
    canvas.width = size * ratio;
    canvas.height = this.height * ratio;
    canvas.style.width = `${size}px`;
    canvas.style.height = `${this.height}px`;
    this.context = canvas.getContext("2d")!;
    this.context.scale(ratio, ratio);
    canvas.addEventListener("click", () => (this.global = !this.global));
  }

  /**
   * `frameToRoot`: the player's frame's orientation in the system; `camera`: the camera's rotation in
   * that frame; `acceleration`: the felt acceleration in that frame's axes, or null if unknown.
   */
  draw(frameToRoot: Quat, camera: Quat, frameName: string, acceleration: Vec3 | null): void {
    const g = this.context;
    const half = this.size / 2;
    const dot = 9;
    const reach = half - dot - 4;
    g.clearRect(0, 0, this.size, this.height);
    g.fillStyle = "rgba(0, 0, 0, 0.35)";
    g.beginPath();
    g.arc(half, half, half - 1, 0, 2 * Math.PI);
    g.fill();

    const at = (v: Vec3): [number, number] => [half + v[0] * reach, half - v[1] * reach];
    const axes = this.global ? systemAxesInView(frameToRoot, camera) : localAxesInView(camera);
    const ends: End[] = AXES.flatMap((a, i) => {
      const v = axes[i]!;
      const back: Vec3 = scale(v, -1);
      return [
        {
          v,
          draw: () => {
            const [x, y] = at(v);
            line(g, half, half, x, y, a.color, 2);
            g.fillStyle = a.color;
            g.beginPath();
            g.arc(x, y, dot, 0, 2 * Math.PI);
            g.fill();
            label(g, a.label, x, y, "#000");
          },
        },
        {
          v: back,
          draw: () => {
            const [x, y] = at(back);
            g.globalAlpha = 0.5;
            g.fillStyle = "rgba(0, 0, 0, 0.6)";
            g.strokeStyle = a.color;
            g.lineWidth = 1.5;
            g.beginPath();
            g.arc(x, y, dot - 2, 0, 2 * Math.PI);
            g.fill();
            g.stroke();
            g.globalAlpha = 1;
          },
        },
      ];
    });

    for (const end of ends.sort((a, b) => a.v[2] - b.v[2])) end.draw(); // farthest first

    // The acceleration always goes on top of the axes, whichever way it points.
    if (acceleration) {
      const magnitude = length(acceleration);
      const text = formatGees(magnitude);
      if (magnitude < WEIGHTLESS) {
        pill(g, text, half, half); // weightless: a label at the centre
      } else {
        const [x, y] = at(scale(inView(camera, acceleration), 1 / magnitude));
        line(g, half, half, x, y, ACCELERATION_COLOR, 2.5);
        pill(g, text, x, y);
      }
    }

    label(g, this.global ? "system" : frameName, half, this.size + 8, "#cde", "11px ui-monospace, monospace");
  }
}

function line(g: CanvasRenderingContext2D, x0: number, y0: number, x1: number, y1: number, color: string, width: number): void {
  g.strokeStyle = color;
  g.lineWidth = width;
  g.beginPath();
  g.moveTo(x0, y0);
  g.lineTo(x1, y1);
  g.stroke();
}

function label(g: CanvasRenderingContext2D, text: string, x: number, y: number, color: string, font = "bold 11px ui-monospace, monospace"): void {
  g.font = font;
  g.textAlign = "center";
  g.textBaseline = "middle";
  g.fillStyle = color;
  g.fillText(text, x, y + 0.5);
}

/** A yellow rounded label, for the acceleration's tip. */
function pill(g: CanvasRenderingContext2D, text: string, x: number, y: number): void {
  g.font = "bold 10px ui-monospace, monospace";
  const w = g.measureText(text).width + 8;
  const h = 15;
  x = Math.min(g.canvas.clientWidth - w / 2 - 1, Math.max(w / 2 + 1, x)); // keep it on the canvas
  y = Math.min(g.canvas.clientWidth - h / 2 - 1, Math.max(h / 2 + 1, y));
  g.fillStyle = ACCELERATION_COLOR;
  g.beginPath();
  g.roundRect(x - w / 2, y - h / 2, w, h, h / 2);
  g.fill();
  label(g, text, x, y, "#000", g.font);
}
