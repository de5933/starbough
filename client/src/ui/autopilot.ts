// The autopilot panel: in a self-flying ship's pilot's seat, the stations it serves (number keys pick one) and what it
// is doing. The server plans and flies the transfer (Starbough.Simulation AutopilotMotion).

import type { AutopilotState, StationInfo } from "../net/protocol";

/** "1:05:09", "4:30" or "0:07": minutes and seconds, with hours when there are any. */
export function clock(seconds: number): string {
  const s = Math.max(0, Math.ceil(seconds));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const ss = String(s % 60).padStart(2, "0");
  return h > 0 ? `${h}:${String(m).padStart(2, "0")}:${ss}` : `${m}:${ss}`;
}

const PHASES: Record<string, string> = {
  undocking: "Undocking",
  waiting: "Holding for the transfer window",
  turning: "Turning to burn attitude",
  burning: "Burning",
  coasting: "Coasting (flipped for the second burn)",
  approaching: "Closing on the station",
  docking: "Docking",
};

/**
 * The panel's text: the stations, numbered, marking where the ship is docked or bound, and its state; `time` is
 * world time (s). Docked, the number keys set a course; under way, they are spent until it docks.
 */
export function autopilotPanel(stations: readonly StationInfo[], state: AutopilotState | undefined, time: number): string {
  const name = (frame: string) => stations.find((s) => s.frame === frame)?.name ?? frame;
  const docked = !state || state.phase === "docked";
  const lines = ["AUTOPILOT  (Hohmann transfer)"];
  stations.forEach((s, i) => {
    const mark = state?.station === s.frame ? (docked ? "  ← docked" : "  ← bound for") : "";
    lines.push(`${docked && state?.station !== s.frame ? `[${i + 1}]` : "   "} ${s.name}${mark}`);
  });
  if (!state) return lines.join("\n");
  if (docked) {
    lines.push("", `Docked at ${name(state.station)}. Press a number to set a course.`);
  } else {
    const phase = PHASES[state.phase] ?? state.phase;
    lines.push("", state.phaseEnds !== undefined ? `${phase}: ${clock(state.phaseEnds - time)}` : phase);
    if (state.arrival !== undefined) lines.push(`Docking in ${clock(state.arrival - time)}   (time warp: , and .)`);
  }
  return lines.join("\n");
}

/**
 * Which station a number key picks (`digit` 1–9), if the ship is docked and the station is another: its frame id.
 * Otherwise null.
 */
export function pickStation(stations: readonly StationInfo[], state: AutopilotState | undefined, digit: number): string | null {
  const station = stations[digit - 1];
  if (!station || (state && state.phase !== "docked") || state?.station === station.frame) return null;
  return station.frame;
}
