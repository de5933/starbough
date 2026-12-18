import { describe, expect, it } from "vitest";
import { THRUST_MAX, THRUST_MIN } from "../input/controls";
import { NOTICE_FADE, NOTICE_HOLD, noticeOpacity, rcsNotice, warpAtLimit, warpNotice } from "./notices";

describe("warpNotice", () => {
  it("names the warp, and says at the ends of the ladder", () => {
    expect(warpNotice(10, 10)).toBe("Time warp 10×");
    expect(warpNotice(1, 1)).toBe("Time warp 1×   (normal speed)");
    expect(warpNotice(100, 100)).toBe("Time warp 100×   (maximum)");
  });

  it("says when the server caps what was asked", () => {
    expect(warpNotice(20, 50)).toBe("Time warp 20×   (50× asked; capped by server load)");
  });
});

describe("warpAtLimit", () => {
  it("is true only for a step past either end of the ladder", () => {
    expect(warpAtLimit(100, 1)).toBe(true);
    expect(warpAtLimit(1, -1)).toBe(true);
    expect(warpAtLimit(100, -1)).toBe(false);
    expect(warpAtLimit(1, 1)).toBe(false);
    expect(warpAtLimit(10, 1)).toBe(false);
  });
});

describe("rcsNotice", () => {
  it("gives the strength in m/s² and gees", () => {
    expect(rcsNotice(19.6133)).toBe("RCS 19.6 m/s²  (2.00 g)");
    expect(rcsNotice(0.5)).toBe("RCS 0.50 m/s²  (0.05 g)");
  });

  it("says at either end of the range", () => {
    expect(rcsNotice(THRUST_MAX)).toMatch(/\(maximum\)$/);
    expect(rcsNotice(THRUST_MIN)).toMatch(/\(minimum\)$/);
  });
});

describe("noticeOpacity", () => {
  it("holds, then fades linearly to nothing", () => {
    expect(noticeOpacity(0)).toBe(1);
    expect(noticeOpacity(NOTICE_HOLD)).toBe(1);
    expect(noticeOpacity(NOTICE_HOLD + NOTICE_FADE / 2)).toBeCloseTo(0.5, 12);
    expect(noticeOpacity(NOTICE_HOLD + NOTICE_FADE)).toBeCloseTo(0, 12);
    expect(noticeOpacity(100)).toBe(0);
  });

  it("is hidden before anything was shown", () => {
    expect(noticeOpacity(-1)).toBe(0);
    expect(noticeOpacity(Infinity)).toBe(0);
    expect(noticeOpacity(NaN)).toBe(0);
  });
});
