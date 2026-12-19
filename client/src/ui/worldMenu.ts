import type { ClientMessage, HelloMessage } from "../net/protocol";
import { KEYBINDINGS } from "./keybindings";
import { initialSelection, itemMessage, menuItems, menuKey, moveSelection, type MenuItem } from "./menu";

export interface WorldMenuEvents {
  /** Sends a choice (joinWorld or travel) to the server. */
  send(message: ClientMessage): void;
  /** The menu opened or closed: the game should ignore its keys and mouse buttons while it is open. */
  onOpenChange(open: boolean): void;
}

/**
 * The Tab menu: the worlds (the current one marked), the current world's fast travel points, and Controls, a page
 * listing the keybindings. It releases
 * the mouse while open, so items can be clicked, and captures it again when one is chosen. Keys it uses are
 * taken in the capture phase and stopped there, so the game's own key handling (Enter's fullscreen too) never
 * sees them.
 */
export class WorldMenu {
  private items: MenuItem[] = [];
  private selected = 0;
  private open = false;
  private page: "list" | "controls" = "list";
  private systemName = "";

  constructor(
    private readonly element: HTMLElement,
    private readonly canvas: HTMLCanvasElement,
    private readonly events: WorldMenuEvents,
  ) {
    window.addEventListener("keydown", (e) => this.onKey(e), { capture: true });
  }

  get isOpen(): boolean {
    return this.open;
  }

  /** Lists the worlds and travel points a hello announces. */
  setWorld(hello: HelloMessage): void {
    this.items = menuItems(hello.worlds, hello.world, hello.travelPoints);
    this.systemName = hello.system.name;
    this.selected = Math.min(this.selected, Math.max(0, this.items.length - 1));
    if (this.open) this.render();
  }

  private onKey(e: KeyboardEvent): void {
    const command = menuKey(e.code, this.open, this.selected, this.items.length, this.page);
    if (command.type === "none") return; // the game's Controls ignore keys while paused
    e.preventDefault();
    e.stopImmediatePropagation();
    if (e.repeat && command.type !== "move") return;
    switch (command.type) {
      case "open":
        this.show();
        break;
      case "close":
        this.hide(e.code === "Tab"); // Esc means "let go of the mouse"; Tab means "back to the game"
        break;
      case "back":
        this.page = "list";
        this.render();
        break;
      case "move":
        this.selected = moveSelection(this.selected, command.delta, this.items.length);
        this.render();
        break;
      case "choose":
        this.choose(command.index);
        break;
    }
  }

  private show(): void {
    this.open = true;
    this.page = "list";
    this.selected = initialSelection(this.items);
    if (document.pointerLockElement) document.exitPointerLock();
    this.render();
    this.element.style.display = "block";
    this.events.onOpenChange(true);
  }

  private hide(recapture: boolean): void {
    this.open = false;
    this.element.style.display = "none";
    this.events.onOpenChange(false);
    if (recapture) this.capturePointer();
  }

  private choose(index: number): void {
    const item = this.items[index];
    if (!item) return;
    const message = itemMessage(item);
    if (!message) {
      // Controls: show the keybindings in place of the list, the menu staying open.
      this.selected = index;
      this.page = "controls";
      this.render();
      return;
    }
    this.events.send(message);
    this.hide(true);
  }

  /** Must run inside a user gesture (a key press or a click), or the browser refuses. */
  private capturePointer(): void {
    try {
      const request = this.canvas.requestPointerLock?.() as unknown as Promise<void> | undefined;
      request?.catch?.(() => undefined);
    } catch {
      // Refused (no gesture, or just released with Esc): a click on the view captures it later.
    }
  }

  private render(): void {
    if (this.page === "controls") this.renderControls();
    else this.renderList();
  }

  private heading(text: string): void {
    const h = document.createElement("div");
    h.className = "menu-heading";
    h.textContent = text;
    this.element.append(h);
  }

  private footer(text: string): void {
    const help = document.createElement("div");
    help.className = "menu-help";
    help.textContent = text;
    this.element.append(help);
  }

  private renderList(): void {
    const element = this.element;
    element.replaceChildren();
    const headings: Record<MenuItem["kind"], string> = { world: "Worlds", travel: `Fast travel: ${this.systemName}`, controls: "Help" };
    let section: MenuItem["kind"] | null = null;
    this.items.forEach((item, index) => {
      if (item.kind !== section) {
        if (item.kind === "controls" && section !== "travel") this.heading("No fast travel points here");
        section = item.kind;
        this.heading(headings[item.kind]);
      }
      const row = document.createElement("div");
      row.className = "menu-item" + (index === this.selected ? " selected" : "");
      const key = index < 9 ? `${index + 1}` : " ";
      const mark = item.kind === "world" && item.current ? "  (here)" : "";
      row.textContent = `${key}  ${item.label}${mark}`;
      row.addEventListener("mouseenter", () => {
        this.selected = index;
        for (const [i, r] of [...element.querySelectorAll(".menu-item")].entries()) r.classList.toggle("selected", i === index);
      });
      row.addEventListener("click", () => this.choose(index));
      element.append(row);
    });
    this.footer("↑ ↓ select   Enter / click go   1–9 go to row   Tab / Esc close");
  }

  /** The keybindings, keys in a column of their own. A click goes back to the list. */
  private renderControls(): void {
    const element = this.element;
    element.replaceChildren();
    this.heading("Controls");
    const grid = document.createElement("div");
    grid.className = "menu-bindings";
    for (const [keys, action] of KEYBINDINGS) {
      const key = document.createElement("span");
      key.className = "menu-key";
      key.textContent = keys;
      const what = document.createElement("span");
      what.className = "menu-action";
      what.textContent = action;
      grid.append(key, what);
    }
    element.append(grid);
    const back = document.createElement("div");
    back.className = "menu-item selected";
    back.textContent = "←  Back";
    back.addEventListener("click", () => {
      this.page = "list";
      this.render();
    });
    element.append(back);
    this.footer("Esc / Enter / click back   Tab close");
  }
}
