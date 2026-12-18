// The Tab menu's logic: what it lists, how keys move through it, and what choosing an item sends.
// Pure functions; WorldMenu (worldMenu.ts) draws it and wires up the DOM.

import type { ClientMessage, TravelPointInfo, WorldInfo } from "../net/protocol";

export type MenuItem =
  | { kind: "world"; id: string; label: string; current: boolean }
  | { kind: "travel"; id: string; label: string }
  | { kind: "controls"; id: "controls"; label: string };

/**
 * The menu's rows: every world in the server's (menu) order, then the current world's fast travel points, then
 * Controls (the list of keybindings).
 */
export function menuItems(worlds: readonly WorldInfo[], currentWorld: string, travelPoints: readonly TravelPointInfo[]): MenuItem[] {
  return [
    ...worlds.map((w): MenuItem => ({ kind: "world", id: w.id, label: w.name, current: w.id === currentWorld })),
    ...travelPoints.map((p): MenuItem => ({ kind: "travel", id: p.id, label: p.name })),
    { kind: "controls", id: "controls", label: "Controls" },
  ];
}

/** Where the selection starts when the menu opens: the first travel point, else the current world, else the top. */
export function initialSelection(items: readonly MenuItem[]): number {
  const travel = items.findIndex((i) => i.kind === "travel");
  if (travel >= 0) return travel;
  return Math.max(0, items.findIndex((i) => i.kind === "world" && i.current));
}

/** The selection after moving `delta` rows, wrapping round the ends. */
export function moveSelection(selected: number, delta: number, count: number): number {
  if (count <= 0) return 0;
  return (((selected + delta) % count) + count) % count;
}

/**
 * What choosing an item asks of the server: join that world (its spawn), or travel to that point. Null for Controls,
 * which only opens the keybindings page.
 */
export function itemMessage(item: MenuItem): ClientMessage | null {
  switch (item.kind) {
    case "world":
      return { type: "joinWorld", world: item.id };
    case "travel":
      return { type: "travel", point: item.id };
    case "controls":
      return null;
  }
}

export type MenuCommand =
  | { type: "open" }
  | { type: "close" }
  | { type: "back" }
  | { type: "move"; delta: number }
  | { type: "choose"; index: number }
  | { type: "none" };

/**
 * What a key (by `KeyboardEvent.code`) does to the menu. Closed, only Tab does anything (opens it). Open: Tab or
 * Esc close it, ↑/↓ (or W/S) move the selection, Enter or Space choose it, and 1–9 choose that row directly. On the
 * Controls page (`page` "controls"), Tab closes the menu, and Esc, Backspace, Enter or Space go back to the list.
 */
export function menuKey(code: string, open: boolean, selected: number, count: number, page: "list" | "controls" = "list"): MenuCommand {
  if (!open) return code === "Tab" ? { type: "open" } : { type: "none" };
  if (page === "controls") {
    if (code === "Tab") return { type: "close" };
    return ["Escape", "Backspace", "Enter", "NumpadEnter", "Space"].includes(code) ? { type: "back" } : { type: "none" };
  }
  switch (code) {
    case "Tab":
    case "Escape":
      return { type: "close" };
    case "ArrowUp":
    case "KeyW":
      return { type: "move", delta: -1 };
    case "ArrowDown":
    case "KeyS":
      return { type: "move", delta: 1 };
    case "Enter":
    case "NumpadEnter":
    case "Space":
      return count > 0 ? { type: "choose", index: selected } : { type: "none" };
  }
  const digit = /^(?:Digit|Numpad)([1-9])$/.exec(code);
  if (digit) {
    const index = Number(digit[1]) - 1;
    return index < count ? { type: "choose", index } : { type: "none" };
  }
  return { type: "none" };
}
