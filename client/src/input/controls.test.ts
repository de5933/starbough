import { describe, expect, it } from "vitest";
import { stepThrust, stepZoom, THRUST_DEFAULT, THRUST_MAX, THRUST_MIN, warpStepForKey, ZOOM_MAX, ZOOM_MIN } from "./controls";

describe("stepThrust", () => {
  it("defaults to 2 g", () => {
    expect(THRUST_DEFAULT).toBeCloseTo(19.6133, 4);
  });

  it("steps geometrically and undoes itself", () => {
    expect(stepThrust(4, 1)).toBeCloseTo(5);
    expect(stepThrust(stepThrust(4, -1), 1)).toBeCloseTo(4);
  });

  it("clamps to the range the server accepts", () => {
    expect(stepThrust(THRUST_DEFAULT, 1)).toBe(THRUST_MAX);
    expect(stepThrust(THRUST_MIN, -1)).toBe(THRUST_MIN);
  });
});

describe("stepZoom", () => {
  it("leaves first person at the nearest third-person distance", () => {
    expect(stepZoom(0, 1)).toBe(ZOOM_MIN);
    expect(stepZoom(0, 0.1)).toBe(ZOOM_MIN);
  });

  it("stays in first person when zooming further in", () => {
    expect(stepZoom(0, -1)).toBe(0);
  });

  it("zooms geometrically out to a limit", () => {
    expect(stepZoom(4, 1)).toBeCloseTo(5);
    expect(stepZoom(4, -1)).toBeCloseTo(3.2);
    expect(stepZoom(ZOOM_MAX, 1)).toBe(ZOOM_MAX);
  });

  it("snaps to first person when zoomed in past the nearest distance", () => {
    expect(stepZoom(ZOOM_MIN, -1)).toBe(0);
    expect(stepZoom(ZOOM_MIN * 1.1, -1)).toBe(0);
    expect(stepZoom(ZOOM_MIN, -0.0001)).toBe(0);
  });

  it("does nothing without a scroll", () => {
    expect(stepZoom(3, 0)).toBe(3);
  });
});

describe("warpStepForKey", () => {
  it("slows down on , and speeds up on . (and their shifted < >)", () => {
    expect(warpStepForKey(",")).toBe(-1);
    expect(warpStepForKey("<")).toBe(-1);
    expect(warpStepForKey(".")).toBe(1);
    expect(warpStepForKey(">")).toBe(1);
  });

  it("ignores other keys", () => {
    expect(warpStepForKey("+")).toBe(0);
    expect(warpStepForKey("x")).toBe(0);
  });
});
