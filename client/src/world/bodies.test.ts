import { describe, expect, it } from "vitest";
import { rotate } from "../math/vec";
import type { FrameInfo, SurfaceInfo } from "../net/protocol";
import { blackbodyColour, SOLAR_TEMPERATURE } from "./blackbody";
import { bodiesUnderfoot, BODY_DISTANCE, bodyColour, bodyImpostors, GAS_GIANT_RADIUS, impostorRadius, MODEL_RANGE } from "./bodies";
import { ORIGIN, type Pose } from "./frames";
import { AU } from "./sunlight";

const frame = (id: string, radius: number, luminosity?: number): FrameInfo => ({
  id,
  parent: "system",
  angularVelocity: [0, 0, 0],
  model: null,
  body: luminosity === undefined ? { radius } : { radius, luminosity },
});
const at = (position: [number, number, number]): Pose => ({ position, orientation: [0, 0, 0, 1] });

describe("impostorRadius", () => {
  it("subtends the body's true angular radius from the render distance", () => {
    const r = impostorRadius(6.4e6, 3.84e8, 1000);
    expect(Math.asin(r / 1000)).toBeCloseTo(Math.asin(6.4e6 / 3.84e8), 12);
  });

  it("never exceeds the render distance", () => {
    expect(impostorRadius(10, 5, 1000)).toBe(1000);
  });
});

const surface: SurfaceInfo = {
  type: "rocky", colours: [[0.4, 0.3, 0.2], [0.2, 0.1, 0], [1, 1, 1]], seed: 1, detail: 0.5, craters: 0, caps: 0, scar: 0, lights: 0,
  locked: true, tilt: 0,
};

describe("a body with a surface", () => {
  it("turns a locked moon's +X to its parent", () => {
    const moon: FrameInfo = { ...frame("moon", 1e6), parent: "planet", body: { radius: 1e6, surface } };
    const poses = new Map<string, Pose>([["planet", at([AU, 0, 0])], ["moon", at([AU, 4e8, 0])]]);
    const list = bodyImpostors([frame("planet", 6.4e6), moon], poses, at([AU - 1e9, 0, 0]), [0, 0, 0]);
    const facing = rotate(list.find((b) => b.id === "moon")!.orientation, [1, 0, 0]);
    expect(facing[1]).toBeCloseTo(-1, 9);
  });

  it("is its surface's overall colour from afar, unless it has a colour of its own", () => {
    bodyColour({ radius: 1e6, surface }).forEach((c, i) => expect(c).toBeCloseTo([0.3, 0.2, 0.1][i], 9));
    expect(bodyColour({ radius: 1e6, surface, colour: [0.1, 0.2, 0.3] })).toEqual([0.1, 0.2, 0.3]);
  });
});

describe("bodyImpostors", () => {
  const frames = [frame("sun", 6.957e8, 3.828e26), frame("planet", 6.4e6), frame("giant", 7e7)];
  const poses = new Map<string, Pose>([
    ["sun", at([0, 0, 0])],
    ["planet", at([AU, 0, 0])],
    ["giant", at([AU, 5 * AU, 0])],
  ]);

  it("points at each body from the camera, at its true angular size, sorted far to near", () => {
    const here = at([AU - 1e8, 0, 0]); // 100 000 km sunward of the planet
    const list = bodyImpostors(frames, poses, here, [0, 0, 0], ["sun"]);
    expect(list.map((b) => b.id)).toEqual(["giant", "planet"]);
    const planet = list[1];
    expect(planet.direction[0]).toBeCloseTo(1, 12);
    expect(planet.distance).toBeCloseTo(1e8, 3);
    expect(planet.angularRadius).toBeCloseTo(Math.asin(6.4e6 / 1e8), 12);
    expect(planet.position).toEqual([BODY_DISTANCE * planet.direction[0], BODY_DISTANCE * planet.direction[1], BODY_DISTANCE * planet.direction[2]]);
    expect(planet.radius).toBeCloseTo((BODY_DISTANCE * 6.4e6) / 1e8, 9);
  });

  it("works in the player's frame axes and from the camera's position in it", () => {
    // The player's frame is turned 90° about Z (its +X is the root's +Y) and the camera stands 1e8 m along its −Y,
    // which is the root's +X.
    const s = Math.SQRT1_2;
    const here: Pose = { position: [AU, 0, 0], orientation: [0, 0, s, s] };
    const list = bodyImpostors([frame("planet", 6.4e6)], new Map([["planet", at([AU, 0, 0])]]), here, [0, -1e8, 0]);
    // In root axes the camera is 1e8 m along +X from the planet, so the planet lies along root −X: the frame's +Y.
    expect(list).toHaveLength(1);
    expect(list[0].direction[1]).toBeCloseTo(1, 9);
    expect(list[0].distance).toBeCloseTo(1e8, 3);
  });

  it("leaves a body with a model of its own to the model when it is near, and draws it as an impostor when far", () => {
    const rock: FrameInfo = { ...frame("rock", 1500), model: "models/rock.glb" };
    const near = bodyImpostors([rock], new Map([["rock", at([0, 0, 0])]]), at([0, 0, MODEL_RANGE - 1]), [0, 0, 0]);
    expect(near).toEqual([]);
    const far = bodyImpostors([rock], new Map([["rock", at([0, 0, 0])]]), at([0, 0, MODEL_RANGE + 1]), [0, 0, 0]);
    expect(far.map((b) => b.id)).toEqual(["rock"]);
  });

  it("skips the excluded stars, bodies the camera is inside, and bodies wholly behind a star", () => {
    const behind = new Map<string, Pose>([
      ["sun", at([0, 0, 0])],
      ["planet", at([-AU, 0, 0])], // straight behind the sun as seen from +AU
      ["giant", at([AU, 0, 0])],
    ]);
    const fromGiant = bodyImpostors(frames, behind, ORIGIN, [AU, 0, 0]);
    expect(fromGiant.map((b) => b.id)).toEqual(["sun"]);
    expect(bodyImpostors(frames, behind, ORIGIN, [AU * 2, 0, 0], ["sun"]).map((b) => b.id)).toEqual(["giant"]);
  });
});

describe("bodyColour", () => {
  it("picks a colour by kind: star (by its temperature), gas giant (blue), rocky", () => {
    expect(bodyColour({ radius: 7e8, luminosity: 3.8e26, temperature: 3170 })).toEqual(blackbodyColour(3170));
    expect(bodyColour({ radius: 7e8, luminosity: 3.8e26 })).toEqual(blackbodyColour(SOLAR_TEMPERATURE));
    const giant = bodyColour({ radius: GAS_GIANT_RADIUS * 2 });
    expect(giant[2]).toBeGreaterThan(giant[0]);
    expect(bodyColour({ radius: 1.7e6 })).not.toEqual(giant);
  });
});

describe("bodyColour with a colour of its own", () => {
  it("uses a rocky body's own colour, never a star's", () => {
    expect(bodyColour({ radius: 4e6, colour: [0.36, 0.34, 0.33] })).toEqual([0.36, 0.34, 0.33]);
    expect(bodyColour({ radius: 7e8, luminosity: 3.8e26, colour: [0, 0, 0] })).toEqual(blackbodyColour(SOLAR_TEMPERATURE));
  });
});

describe("bodiesUnderfoot", () => {
  const f = (id: string, parent: string | null, radius?: number): FrameInfo => ({
    id,
    parent,
    angularVelocity: [0, 0, 0],
    model: null,
    ...(radius ? { body: { radius } } : {}),
  });
  const frames = [f("system", null, 7e8), f("planet", "system", 4e6), f("surface", "planet"), f("site", "surface"), f("ship", "system")];

  it("is the bodies on the frame and its ancestors", () => {
    expect([...bodiesUnderfoot(frames, "site")]).toEqual(["planet", "system"]);
    expect([...bodiesUnderfoot(frames, "ship")]).toEqual(["system"]);
    expect([...bodiesUnderfoot(frames, "unknown")]).toEqual([]);
  });
});
