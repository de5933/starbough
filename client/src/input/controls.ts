const G = 9.80665;

/** RCS thrust (m/s²): + and − step through it geometrically. The server clamps it to the same maximum. */
export const THRUST_MIN = 0.1;
export const THRUST_MAX = 20;
export const THRUST_DEFAULT = 2 * G;
const THRUST_STEP = 1.25;

/** Camera distance behind the eye (m): 0 is first person. The wheel zooms geometrically between these. */
export const ZOOM_MIN = 1.5;
export const ZOOM_MAX = 40;
/** Distance to come back to when V switches out of first person, until the wheel sets another. */
const ZOOM_DEFAULT = 4;
/** Zoom factor per wheel notch (100 px of deltaY). */
const ZOOM_STEP = 1.25;

/** Thrust after `steps` presses of + (positive) or − (negative), clamped to [THRUST_MIN, THRUST_MAX]. */
export function stepThrust(thrust: number, steps: number): number {
  return Math.min(THRUST_MAX, Math.max(THRUST_MIN, thrust * THRUST_STEP ** steps));
}

/**
 * Camera distance after scrolling `notches` (positive zooms out, fractions allowed for trackpads).
 * Zooming in past ZOOM_MIN snaps to 0, first person; zooming out of first person starts at ZOOM_MIN.
 */
export function stepZoom(distance: number, notches: number): number {
  if (notches === 0) return distance;
  if (distance <= 0) return notches > 0 ? ZOOM_MIN : 0;
  const next = Math.min(ZOOM_MAX, distance * ZOOM_STEP ** notches);
  return next < ZOOM_MIN - 1e-9 ? 0 : next;
}

/**
 * Keyboard and mouse state. Movement keys are held axes; actions (jump, interact, drop) are latched
 * on key-down and consumed once, so a quick tap is never lost between input sends.
 *
 * WASD walk (or thrust when floating) · Shift / Ctrl RCS up / down · + / − RCS strength
 * · wheel zoom (all the way in is first person) · Q / E roll · Space jump · C crouch toggle · F interact
 * · G drop crate · V first / third person.
 */
export class Controls {
  private readonly held = new Set<string>();
  private pending = { jump: false, interact: false, drop: false };
  private yaw = 0;
  private pitch = 0;
  /** Current RCS strength in m/s². */
  thrust = THRUST_DEFAULT;
  /** Camera distance behind the eye in metres; 0 is first person. */
  zoom = 0;
  private lastZoom = ZOOM_DEFAULT;
  /** Crouch toggle (C). */
  crouch = false;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly sensitivity = 0.0022,
  ) {
    window.addEventListener("keydown", (e) => {
      // Keep the browser from acting on game keys (Ctrl+S, Ctrl+D, Space scrolling…). Some combinations,
      // such as Ctrl+W, the browser never hands to the page.
      if (e.ctrlKey || e.code === "Space" || e.code === "Tab") e.preventDefault();
      // + and − repeat while held. By key, not code, so they follow the keyboard layout (= and _ too,
      // so Shift is not needed for +).
      if (e.key === "+" || e.key === "=") this.thrust = stepThrust(this.thrust, 1);
      if (e.key === "-" || e.key === "_") this.thrust = stepThrust(this.thrust, -1);
      if (e.repeat) return;
      this.held.add(e.code);
      if (e.code === "Space") this.pending.jump = true;
      if (e.code === "KeyF") this.pending.interact = true;
      if (e.code === "KeyG") this.pending.drop = true;
      if (e.code === "KeyV") this.toggleView();
      if (e.code === "KeyC") this.crouch = !this.crouch;
    });
    window.addEventListener("keyup", (e) => this.held.delete(e.code));
    window.addEventListener("blur", () => this.held.clear());
    canvas.addEventListener("click", () => void canvas.requestPointerLock?.());
    canvas.addEventListener(
      "wheel",
      (e) => {
        e.preventDefault();
        // Pixels; a notch is about 100. Line mode (Firefox) reports about 3 lines a notch.
        const pixels = e.deltaMode === WheelEvent.DOM_DELTA_LINE ? e.deltaY * 33 : e.deltaY;
        this.setZoom(stepZoom(this.zoom, pixels / 100));
      },
      { passive: false },
    );
    document.addEventListener("mousemove", (e) => {
      if (document.pointerLockElement !== this.canvas) return;
      this.yaw += e.movementX * this.sensitivity;
      this.pitch += e.movementY * this.sensitivity;
    });
  }

  /** V: to first person, or back out to the last third-person distance. */
  private toggleView(): void {
    this.setZoom(this.zoom > 0 ? 0 : this.lastZoom);
  }

  private setZoom(distance: number): void {
    if (this.zoom > 0) this.lastZoom = this.zoom;
    this.zoom = distance;
  }

  get locked(): boolean {
    return document.pointerLockElement === this.canvas;
  }

  private key(...codes: string[]): number {
    return codes.some((c) => this.held.has(c)) ? 1 : 0;
  }

  /** Movement axes in [-1, 1]: forward (W/S), right (D/A), up (Shift/Ctrl RCS). */
  axes(): { forward: number; right: number; up: number } {
    return {
      forward: this.key("KeyW", "ArrowUp") - this.key("KeyS", "ArrowDown"),
      right: this.key("KeyD", "ArrowRight") - this.key("KeyA", "ArrowLeft"),
      up: this.key("ShiftLeft", "ShiftRight") - this.key("ControlLeft", "ControlRight"),
    };
  }

  /** Roll input: +1 clockwise (E), −1 counterclockwise (Q). */
  roll(): number {
    return this.key("KeyE") - this.key("KeyQ");
  }

  /** Mouse movement since the last call, in radians. */
  takeLook(): { yaw: number; pitch: number } {
    const look = { yaw: this.yaw, pitch: this.pitch };
    this.yaw = 0;
    this.pitch = 0;
    return look;
  }

  get hasPendingAction(): boolean {
    return this.pending.jump || this.pending.interact || this.pending.drop;
  }

  takeActions(): { jump: boolean; interact: boolean; drop: boolean } {
    const { jump, interact, drop } = this.pending;
    this.pending = { ...this.pending, jump: false, interact: false, drop: false };
    return { jump, interact, drop };
  }
}
