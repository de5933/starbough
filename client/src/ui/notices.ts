// Brief messages in the upper middle of the screen when a setting changes (time warp, RCS strength), fading out.

import { THRUST_MAX, THRUST_MIN } from "../input/controls";

/** The server's time-warp ladder (Starbough.Simulation TimeWarp.Ladder): its ends are the limits. */
export const WARP_LADDER = [1, 2, 5, 10, 20, 50, 100] as const;

const G = 9.80665;

/** "Time warp 10×", saying when it is normal speed or the most there is, and when the server caps what was asked. */
export function warpNotice(warp: number, requested: number): string {
  const note =
    requested > warp
      ? `   (${requested}× asked; capped by server load)`
      : warp <= WARP_LADDER[0]
        ? "   (normal speed)"
        : warp >= WARP_LADDER[WARP_LADDER.length - 1]
          ? "   (maximum)"
          : "";
  return `Time warp ${warp}×${note}`;
}

/** "RCS 19.6 m/s²  (2.00 g)", saying when it is at either end of its range. */
export function rcsNotice(thrust: number): string {
  const limit = thrust >= THRUST_MAX - 1e-9 ? "   (maximum)" : thrust <= THRUST_MIN + 1e-9 ? "   (minimum)" : "";
  const value = thrust < 1 ? thrust.toFixed(2) : thrust.toFixed(1);
  return `RCS ${value} m/s²  (${(thrust / G).toFixed(2)} g)${limit}`;
}

/** Whether a warp step (−1 slower, +1 faster) from the requested warp would go past the end of the ladder. */
export function warpAtLimit(requested: number, step: number): boolean {
  return step > 0 ? requested >= WARP_LADDER[WARP_LADDER.length - 1] : step < 0 && requested <= WARP_LADDER[0];
}

/** Seconds a notice stays fully visible, then takes to fade out. */
export const NOTICE_HOLD = 1.2;
export const NOTICE_FADE = 0.6;

/** Opacity of a notice `age` seconds after it was shown: 1 while held, then fading linearly to 0. */
export function noticeOpacity(age: number, hold = NOTICE_HOLD, fade = NOTICE_FADE): number {
  if (!(age >= 0)) return 0;
  if (age <= hold) return 1;
  return fade > 0 ? Math.max(0, 1 - (age - hold) / fade) : 0;
}

/** The notice element: `show` puts up a message (replacing any other), `update` fades it each frame. */
export class Notice {
  private shownAt = -Infinity;

  constructor(private readonly element: HTMLElement) {}

  show(text: string, now: number): void {
    this.element.textContent = text;
    this.shownAt = now;
    this.update(now);
  }

  update(now: number): void {
    const opacity = noticeOpacity(now - this.shownAt);
    this.element.style.opacity = String(opacity);
    this.element.style.display = opacity > 0 ? "block" : "none";
  }
}
