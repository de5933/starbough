/** RCS thrust settings (m/s²): the wheel steps through them geometrically, like Space Engine's speed. */
export const THRUST_MIN = 0.1;
export const THRUST_MAX = 20;
const THRUST_STEP = 1.25;

/**
 * Keyboard and mouse state. Movement keys are held axes; actions (jump, interact, drop) are latched
 * on key-down and consumed once, so a quick tap is never lost between input sends.
 *
 * WASD walk (or thrust when floating) · Shift / Ctrl RCS up / down · wheel RCS strength
 * · Q / E roll · Space jump · C crouch toggle · F interact · G drop crate · V first / third person.
 */
export class Controls {
  private readonly held = new Set<string>();
  private pending = { jump: false, interact: false, drop: false, toggleView: false };
  private yaw = 0;
  private pitch = 0;
  /** Current RCS strength in m/s². */
  thrust = 2;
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
      if (e.repeat) return;
      this.held.add(e.code);
      if (e.code === "Space") this.pending.jump = true;
      if (e.code === "KeyF") this.pending.interact = true;
      if (e.code === "KeyG") this.pending.drop = true;
      if (e.code === "KeyV") this.pending.toggleView = true;
      if (e.code === "KeyC") this.crouch = !this.crouch;
    });
    window.addEventListener("keyup", (e) => this.held.delete(e.code));
    window.addEventListener("blur", () => this.held.clear());
    canvas.addEventListener("click", () => void canvas.requestPointerLock?.());
    canvas.addEventListener(
      "wheel",
      (e) => {
        e.preventDefault();
        if (e.deltaY === 0) return;
        const factor = e.deltaY < 0 ? THRUST_STEP : 1 / THRUST_STEP;
        this.thrust = Math.min(THRUST_MAX, Math.max(THRUST_MIN, this.thrust * factor));
      },
      { passive: false },
    );
    document.addEventListener("mousemove", (e) => {
      if (document.pointerLockElement !== this.canvas) return;
      this.yaw += e.movementX * this.sensitivity;
      this.pitch += e.movementY * this.sensitivity;
    });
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

  takeToggleView(): boolean {
    const toggle = this.pending.toggleView;
    this.pending.toggleView = false;
    return toggle;
  }
}
