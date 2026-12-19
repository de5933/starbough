const G = 9.80665;

/** RCS thrust (m/s²): + and − step through it geometrically. The server clamps it to the same maximum. */
export const THRUST_MIN = 0.1;
export const THRUST_MAX = 20;
export const THRUST_DEFAULT = 2 * G;
const THRUST_STEP = 1.25;

/** Camera distance behind the eye (m): 0 is first person. The wheel zooms geometrically between these. */
export const ZOOM_MIN = 1.5;
/** Far enough to see a whole station (the sample ring is 200 m across) or watch a ship fly; the far plane is 10 km. */
export const ZOOM_MAX = 10000;
/** Distance to come back to when V switches out of first person, until the wheel sets another. */
const ZOOM_DEFAULT = 4;
/** Zoom factor per wheel notch (100 px of deltaY). */
const ZOOM_STEP = 1.25;

/** Thrust after `steps` presses of + (positive) or − (negative), clamped to [THRUST_MIN, THRUST_MAX]. */
export function stepThrust(thrust: number, steps: number): number {
  return Math.min(THRUST_MAX, Math.max(THRUST_MIN, thrust * THRUST_STEP ** steps));
}

/** Keys whose Ctrl/Alt shortcuts close or switch tabs and windows; captured while fullscreen. */
const LOCKED_KEYS = ["KeyW", "KeyT", "KeyN", "KeyQ", "Tab"];

/** Keyboard Lock API (Chromium only; not in TypeScript's DOM types yet). */
interface KeyboardLock {
  lock(codes?: string[]): Promise<void>;
  unlock(): void;
}

/**
 * Enter: page fullscreen on or off. While fullscreen, Chromium browsers let the page lock
 * LOCKED_KEYS, so Ctrl+W thrusts down instead of closing the tab. Elsewhere it is plain fullscreen.
 */
async function toggleFullscreen(): Promise<void> {
  const keyboard = (navigator as Navigator & { keyboard?: Partial<KeyboardLock> }).keyboard;
  if (document.fullscreenElement) {
    keyboard?.unlock?.();
    await document.exitFullscreen();
    return;
  }
  try {
    await document.documentElement.requestFullscreen();
    await keyboard?.lock?.(LOCKED_KEYS);
  } catch (error) {
    console.warn("Fullscreen or keyboard lock refused", error);
  }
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
 * Time-warp step for a key (by `e.key`, so it follows the keyboard layout): `,` (or `<`) slows the world
 * down a rung, `.` (or `>`) speeds it up; anything else is 0. The server owns the ladder and clamps it.
 */
export function warpStepForKey(key: string): -1 | 0 | 1 {
  if (key === "," || key === "<") return -1;
  if (key === "." || key === ">") return 1;
  return 0;
}

/**
 * Keyboard and mouse state. Movement keys are held axes; actions (jump, interact, drop) are latched
 * on key-down and consumed once, so a quick tap is never lost between input sends.
 *
 * WASD walk (or thrust when floating) · Shift sprint · Space jump, and RCS up while held (climbs a ladder)
 * · Ctrl RCS down · X RCS brake · + / − RCS strength
 * · wheel zoom (all the way in is first person) · Q / E roll · C crouch toggle · F interact
 * · left mouse throw what you hold · G drop crate · V first / third person · P graphical effects on / off · , / . time warp slower / faster · Enter fullscreen.
 * (Tab, the world and fast travel menu, is WorldMenu's: it pauses these controls while open.)
 */
export class Controls {
  private readonly held = new Set<string>();
  private pending = { jump: false, interact: false, drop: false, throw: false };
  /** Time-warp presses not yet sent: one entry (−1 or +1) per press of , or . */
  private warpSteps: number[] = [];
  private yaw = 0;
  private pitch = 0;
  /** Current RCS strength in m/s². */
  thrust = THRUST_DEFAULT;
  /** Labels on planets, moons and stars (; toggles them). */
  labels = true;
  /** Orbit lines for planets, moons and companion stars (O toggles them). */
  orbits = true;
  /** Presses of + or − so far (repeats included), changed or not: a press at a limit still deserves a notice. */
  thrustPresses = 0;
  /** Camera distance behind the eye in metres; 0 is first person. */
  zoom = 0;
  private lastZoom = ZOOM_DEFAULT;
  /** Crouch toggle (C). */
  crouch = false;
  /** The flashlight (H toggles it). */
  flashlight = false;
  /** Graphical effects (bloom, chromatic aberration, vignette, film grain, lens flare) on or off (P). */
  effects = true;
  private paused = false;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly sensitivity = 0.0022,
  ) {
    window.addEventListener("keydown", (e) => {
      // Keep the browser from acting on game keys (Ctrl+S, Ctrl+D, Space scrolling…). Some combinations,
      // such as Ctrl+W, the browser only hands to the page while it holds a keyboard lock (fullscreen, Enter).
      if (e.ctrlKey || e.code === "Space" || e.code === "Tab") e.preventDefault();
      if (this.paused) return; // the Tab menu is open: it handles its own keys
      // + and − repeat while held. By key, not code, so they follow the keyboard layout (= and _ too,
      // so Shift is not needed for +).
      if (e.code === "Semicolon" && !e.repeat) this.labels = !this.labels;
      if (e.code === "KeyO" && !e.repeat) this.orbits = !this.orbits;
      if (e.code === "KeyH" && !e.repeat) this.flashlight = !this.flashlight;
      if (e.key === "+" || e.key === "=") {
        this.thrust = stepThrust(this.thrust, 1);
        this.thrustPresses++;
      }
      if (e.key === "-" || e.key === "_") {
        this.thrust = stepThrust(this.thrust, -1);
        this.thrustPresses++;
      }
      if (e.repeat) return;
      // , and . step the world-wide time warp once per press (no repeat: a held key would race to the top).
      const warp = warpStepForKey(e.key);
      if (warp !== 0) this.warpSteps.push(warp);
      this.held.add(e.code);
      if (e.code === "Space") this.pending.jump = true;
      if (e.code === "KeyF") this.pending.interact = true;
      if (e.code === "KeyG") this.pending.drop = true;
      if (e.code === "KeyV") this.toggleView();
      if (e.code === "KeyC") this.crouch = !this.crouch;
      if (e.code === "KeyP") this.effects = !this.effects;
      if (e.code === "Enter") void toggleFullscreen();
    });
    // Ctrl+W closes the tab before the page sees it. Two defences: in fullscreen, Chromium's Keyboard Lock
    // hands those shortcuts to the page (see toggleFullscreen); everywhere, closing asks "Leave site?"
    // once the page has been clicked (browsers only show it after a user gesture).
    window.addEventListener("beforeunload", (e) => e.preventDefault());
    window.addEventListener("keyup", (e) => this.held.delete(e.code));
    window.addEventListener("blur", () => this.held.clear());
    canvas.addEventListener("click", () => {
      if (!this.paused) void canvas.requestPointerLock?.();
    });
    // Left button throws what you hold, but only once the mouse is captured: the click that captures it doesn't.
    document.addEventListener("mousedown", (e) => {
      if (e.button === 0 && !this.paused && document.pointerLockElement === this.canvas) this.pending.throw = true;
    });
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

  /**
   * While paused (the Tab menu is open) game keys and the throw button do nothing, and keys held when it
   * opened are let go, so the player stops walking or thrusting.
   */
  setPaused(on: boolean): void {
    this.paused = on;
    if (!on) return;
    this.held.clear();
    this.pending = { jump: false, interact: false, drop: false, throw: false };
    this.yaw = 0;
    this.pitch = 0;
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

  /** Movement axes in [-1, 1]: forward (W/S), right (D/A), up (Space/Ctrl RCS). */
  axes(): { forward: number; right: number; up: number } {
    return {
      forward: this.key("KeyW", "ArrowUp") - this.key("KeyS", "ArrowDown"),
      right: this.key("KeyD", "ArrowRight") - this.key("KeyA", "ArrowLeft"),
      up: this.key("Space") - this.key("ControlLeft", "ControlRight"),
    };
  }

  /** Shift held: walk at sprint speed. */
  get sprint(): boolean {
    return this.held.has("ShiftLeft") || this.held.has("ShiftRight");
  }

  /** X held: the RCS thrusts against the player's motion until they are at rest in their frame. */
  get brake(): boolean {
    return this.held.has("KeyX");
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
    return this.pending.jump || this.pending.interact || this.pending.drop || this.pending.throw;
  }

  /** Time-warp presses since the last call, in order (−1 slower, +1 faster). */
  takeWarpSteps(): number[] {
    const steps = this.warpSteps;
    this.warpSteps = [];
    return steps;
  }

  takeActions(): { jump: boolean; interact: boolean; drop: boolean; throw: boolean } {
    const actions = this.pending;
    this.pending = { jump: false, interact: false, drop: false, throw: false };
    return actions;
  }
}
