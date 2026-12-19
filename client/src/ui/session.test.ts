import { describe, expect, it } from "vitest";
import { cookieValue, decodeSession, encodeSession, type Session } from "./session";

const session: Session = {
  version: 1,
  saved: 1_800_000_000_000,
  place: {
    world: "sample",
    frame: "ring",
    position: [1.5, 99.1, -3],
    orientation: [0, 0, 0.7071, 0.7071],
    facing: [0, 0, -1],
    view: [0, 0.6, -0.8],
    viewUp: [0, 0.8, 0.6],
  },
  toggles: { labels: false, orbits: true, flashlight: true, effects: false, systemAxes: false, zoom: 3.5, thrust: 9.8 },
};

describe("session cookie", () => {
  it("round-trips a session through the cookie's value, which needs no escaping in a cookie", () => {
    const value = encodeSession(session);
    expect(value).not.toMatch(/[;,\s"]/);
    expect(decodeSession(value)).toEqual(session);
  });

  it("keeps the toggles when the place is missing or malformed", () => {
    const { place: _, ...withoutPlace } = session;
    expect(decodeSession(encodeSession(withoutPlace))).toEqual(withoutPlace);
    const bad = { ...session, place: { ...session.place!, position: [1, 2] } };
    expect(decodeSession(encodeSession(bad as unknown as Session))).toEqual(withoutPlace);
  });

  it("rejects missing, garbled, other-version and incomplete sessions", () => {
    expect(decodeSession(null)).toBeNull();
    expect(decodeSession("%7Bnot json")).toBeNull();
    expect(decodeSession(encodeSession({ ...session, version: 2 } as unknown as Session))).toBeNull();
    const { labels: _, ...toggles } = session.toggles;
    expect(decodeSession(encodeSession({ ...session, toggles } as unknown as Session))).toBeNull();
  });

  it("finds a cookie among others", () => {
    expect(cookieValue("a=1; starbough-session=abc%7B; b=2", "starbough-session")).toBe("abc%7B");
    expect(cookieValue("a=1", "starbough-session")).toBeNull();
    expect(cookieValue("", "starbough-session")).toBeNull();
  });
});
