import { describe, expect, it } from "vitest";
import { initialSelection, itemMessage, menuItems, menuKey, moveSelection } from "./menu";

const worlds = [
  { id: "nova-reach", name: "Nova Reach" },
  { id: "danu", name: "Danu" },
  { id: "sample", name: "Sample" },
];
const points = [
  { id: "deck", name: "Ring deck", frame: "ring" },
  { id: "high-orbit", name: "High orbit", frame: "view" },
];

describe("menuItems", () => {
  it("lists worlds in the server's order, marks the current one, then the travel points", () => {
    const items = menuItems(worlds, "danu", points);
    expect(items.map((i) => i.id)).toEqual(["nova-reach", "danu", "sample", "deck", "high-orbit", "controls"]);
    expect(items.filter((i) => i.kind === "world" && i.current).map((i) => i.id)).toEqual(["danu"]);
    expect(items.slice(3, 5).every((i) => i.kind === "travel")).toBe(true);
    expect(items[5]).toEqual({ kind: "controls", id: "controls", label: "Controls" }); // always last
    expect(items[3].label).toBe("Ring deck");
  });
});

describe("initialSelection", () => {
  it("starts on the first travel point", () => {
    expect(initialSelection(menuItems(worlds, "danu", points))).toBe(3);
  });

  it("falls back to the current world, then the top", () => {
    expect(initialSelection(menuItems(worlds, "danu", []))).toBe(1); // not Controls
    expect(initialSelection(menuItems(worlds, "elsewhere", []))).toBe(0);
    expect(initialSelection([])).toBe(0);
  });
});

describe("moveSelection", () => {
  it("moves and wraps round both ends", () => {
    expect(moveSelection(0, 1, 5)).toBe(1);
    expect(moveSelection(4, 1, 5)).toBe(0);
    expect(moveSelection(0, -1, 5)).toBe(4);
    expect(moveSelection(2, -7, 5)).toBe(0);
    expect(moveSelection(3, 1, 0)).toBe(0);
  });
});

describe("itemMessage", () => {
  it("joins a world or travels to a point", () => {
    const [world, , , point] = menuItems(worlds, "danu", points);
    expect(itemMessage(world)).toEqual({ type: "joinWorld", world: "nova-reach" });
    expect(itemMessage(point)).toEqual({ type: "travel", point: "deck" });
  });

  it("asks nothing of the server for Controls", () => {
    expect(itemMessage(menuItems(worlds, "danu", points).at(-1)!)).toBeNull();
  });
});

describe("menuKey", () => {
  it("opens only on Tab while closed", () => {
    expect(menuKey("Tab", false, 0, 3)).toEqual({ type: "open" });
    expect(menuKey("Enter", false, 0, 3)).toEqual({ type: "none" }); // Enter stays fullscreen
    expect(menuKey("KeyW", false, 0, 3)).toEqual({ type: "none" });
  });

  it("closes on Tab or Esc while open", () => {
    expect(menuKey("Tab", true, 0, 3)).toEqual({ type: "close" });
    expect(menuKey("Escape", true, 0, 3)).toEqual({ type: "close" });
  });

  it("moves with the arrows and W/S, chooses with Enter or Space", () => {
    expect(menuKey("ArrowDown", true, 0, 3)).toEqual({ type: "move", delta: 1 });
    expect(menuKey("KeyW", true, 0, 3)).toEqual({ type: "move", delta: -1 });
    expect(menuKey("Enter", true, 2, 3)).toEqual({ type: "choose", index: 2 });
    expect(menuKey("Space", true, 1, 3)).toEqual({ type: "choose", index: 1 });
    expect(menuKey("Enter", true, 0, 0)).toEqual({ type: "none" });
  });

  it("chooses a row by number, ignoring numbers past the end", () => {
    expect(menuKey("Digit1", true, 2, 3)).toEqual({ type: "choose", index: 0 });
    expect(menuKey("Numpad3", true, 0, 3)).toEqual({ type: "choose", index: 2 });
    expect(menuKey("Digit4", true, 0, 3)).toEqual({ type: "none" });
    expect(menuKey("KeyQ", true, 0, 3)).toEqual({ type: "none" });
  });

  it("on the Controls page, goes back to the list with Esc, Backspace, Enter or Space, and closes with Tab", () => {
    for (const code of ["Escape", "Backspace", "Enter", "Space"]) expect(menuKey(code, true, 0, 3, "controls")).toEqual({ type: "back" });
    expect(menuKey("Tab", true, 0, 3, "controls")).toEqual({ type: "close" });
    expect(menuKey("ArrowDown", true, 0, 3, "controls")).toEqual({ type: "none" });
    expect(menuKey("Digit1", true, 0, 3, "controls")).toEqual({ type: "none" });
  });
});
