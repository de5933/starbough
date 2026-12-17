/**
 * Keyboard and mouse state. Movement keys are held axes; actions (jump, interact, drop) are latched
 * on key-down and consumed once, so a quick tap is never lost between input sends.
 */
export class Controls {
  private readonly held = new Set<string>();
  private pending = { jump: false, interact: false, drop: false, toggleView: false };
  private yaw = 0;
  private pitch = 0;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly sensitivity = 0.0022,
  ) {
    window.addEventListener("keydown", (e) => {
      if (e.repeat) return;
      this.held.add(e.code);
      if (e.code === "Space") this.pending.jump = true;
      if (e.code === "KeyE") this.pending.interact = true;
      if (e.code === "KeyG") this.pending.drop = true;
      if (e.code === "KeyV") this.pending.toggleView = true;
    });
    window.addEventListener("keyup", (e) => this.held.delete(e.code));
    window.addEventListener("blur", () => this.held.clear());
    canvas.addEventListener("click", () => void canvas.requestPointerLock?.());
    document.addEventListener("mousemove", (e) => {
      if (document.pointerLockElement !== this.canvas) return;
      this.yaw += e.movementX * this.sensitivity;
      this.pitch += e.movementY * this.sensitivity;
    });
  }

  get locked(): boolean {
    return document.pointerLockElement === this.canvas;
  }

  /** Movement axes in [-1, 1]: forward (W/S), right (D/A), up (Space/C). */
  axes(): { forward: number; right: number; up: number } {
    const k = (code: string) => (this.held.has(code) ? 1 : 0);
    return {
      forward: k("KeyW") + k("ArrowUp") - k("KeyS") - k("ArrowDown"),
      right: k("KeyD") + k("ArrowRight") - k("KeyA") - k("ArrowLeft"),
      up: k("Space") - k("KeyC") - k("ControlLeft"),
    };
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
