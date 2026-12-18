import { describe, expect, it } from "vitest";
import { autopilotPanel, clock, pickStation } from "./autopilot";

const stations = [
  { frame: "low-station", name: "Low station" },
  { frame: "high-station", name: "High station" },
];

describe("autopilot panel", () => {
  it("formats times as minutes and seconds, with hours when there are any", () => {
    expect(clock(7)).toBe("0:07");
    expect(clock(270.2)).toBe("4:31");
    expect(clock(3909)).toBe("1:05:09");
    expect(clock(-3)).toBe("0:00");
  });

  it("docked, offers the other stations by number", () => {
    const text = autopilotPanel(stations, { frame: "ship", phase: "docked", station: "low-station" }, 100);
    expect(text).toContain("    Low station  ← docked");
    expect(text).toContain("[2] High station");
    expect(text).toContain("Press a number");
    expect(pickStation(stations, { frame: "ship", phase: "docked", station: "low-station" }, 2)).toBe("high-station");
    expect(pickStation(stations, { frame: "ship", phase: "docked", station: "low-station" }, 1)).toBeNull();
    expect(pickStation(stations, { frame: "ship", phase: "docked", station: "low-station" }, 3)).toBeNull();
  });

  it("under way, says what it is doing and when it docks, and takes no orders", () => {
    const state = { frame: "ship", phase: "coasting", station: "high-station", phaseEnds: 1900, arrival: 2160 };
    const text = autopilotPanel(stations, state, 100);
    expect(text).toContain("High station  ← bound for");
    expect(text).toContain("Coasting (flipped for the second burn): 30:00");
    expect(text).toContain("Docking in 34:20");
    expect(text).not.toContain("[1]");
    expect(pickStation(stations, state, 1)).toBeNull();
  });
});
