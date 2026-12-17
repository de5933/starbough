import { conjugate, quatMul, rotate, type Quat, type Vec3 } from "../math/vec";

/** Blender's axis colours: X red, Y green, Z blue. */
const AXES = [
  { label: "X", axis: [1, 0, 0] as Vec3, color: "#ff3352" },
  { label: "Y", axis: [0, 1, 0] as Vec3, color: "#8bdc00" },
  { label: "Z", axis: [0, 0, 1] as Vec3, color: "#2890ff" },
];

/**
 * The star system's axes (+X, +Y, +Z of the root frame) in camera space: x right, y up, z toward the
 * viewer. `frameToRoot` is the player's frame's orientation in the root; `camera` is the camera's
 * rotation in the player's frame. Camera space to root is frameToRoot · camera, so root to camera
 * space is its conjugate.
 */
export function systemAxesInView(frameToRoot: Quat, camera: Quat): [Vec3, Vec3, Vec3] {
  const toCamera = conjugate(quatMul(frameToRoot, camera));
  return [rotate(toCamera, AXES[0]!.axis), rotate(toCamera, AXES[1]!.axis), rotate(toCamera, AXES[2]!.axis)];
}

/**
 * An orientation gizmo in the style of Blender's: the system's axes as seen from the camera, drawn on
 * a small canvas. Positive ends are labelled discs, negative ends faint rings; nearer ends draw on top.
 * +Z is stellar north.
 */
export class AxisGizmo {
  private readonly context: CanvasRenderingContext2D;

  constructor(
    canvas: HTMLCanvasElement,
    private readonly size = 96,
  ) {
    const ratio = window.devicePixelRatio || 1;
    canvas.width = size * ratio;
    canvas.height = size * ratio;
    canvas.style.width = `${size}px`;
    canvas.style.height = `${size}px`;
    this.context = canvas.getContext("2d")!;
    this.context.scale(ratio, ratio);
  }

  draw(frameToRoot: Quat, camera: Quat): void {
    const g = this.context;
    const half = this.size / 2;
    const dot = 9;
    const reach = half - dot - 2;
    g.clearRect(0, 0, this.size, this.size);
    g.fillStyle = "rgba(0, 0, 0, 0.35)";
    g.beginPath();
    g.arc(half, half, half - 1, 0, 2 * Math.PI);
    g.fill();

    const inView = systemAxesInView(frameToRoot, camera);
    const ends = AXES.flatMap((a, i) => {
      const v = inView[i]!;
      return [
        { ...a, v, positive: true },
        { ...a, v: [-v[0], -v[1], -v[2]] as Vec3, positive: false },
      ];
    }).sort((a, b) => a.v[2] - b.v[2]); // farthest first

    g.font = "bold 11px ui-monospace, monospace";
    g.textAlign = "center";
    g.textBaseline = "middle";
    for (const end of ends) {
      const x = half + end.v[0] * reach;
      const y = half - end.v[1] * reach;
      if (end.positive) {
        g.strokeStyle = end.color;
        g.lineWidth = 2;
        g.beginPath();
        g.moveTo(half, half);
        g.lineTo(x, y);
        g.stroke();
        g.fillStyle = end.color;
        g.beginPath();
        g.arc(x, y, dot, 0, 2 * Math.PI);
        g.fill();
        g.fillStyle = "#000";
        g.fillText(end.label, x, y + 0.5);
      } else {
        g.globalAlpha = 0.5;
        g.fillStyle = "rgba(0, 0, 0, 0.6)";
        g.strokeStyle = end.color;
        g.lineWidth = 1.5;
        g.beginPath();
        g.arc(x, y, dot - 2, 0, 2 * Math.PI);
        g.fill();
        g.stroke();
        g.globalAlpha = 1;
      }
    }
  }
}
