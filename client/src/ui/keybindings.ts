// The controls, as the Tab menu's Controls page lists them. Keep in step with input/controls.ts and ui/menu.ts.

/** Keys and what they do, in the order the Controls page shows them. */
export const KEYBINDINGS: readonly (readonly [keys: string, action: string])[] = [
  ["Click", "capture the mouse (Esc releases it)"],
  ["W A S D", "walk (thrust when floating)"],
  ["Mouse", "look"],
  ["Space", "jump"],
  ["C", "crouch (toggle)"],
  ["Q / E", "roll"],
  ["Shift / Ctrl", "RCS up / down"],
  ["X", "RCS brake (hold)"],
  ["+ / −", "RCS strength"],
  ["F", "interact (see the prompt): climb a ladder, pick up or drop a crate, sit down or stand up"],
  ["Left mouse", "throw the crate you hold"],
  ["G", "drop a small crate"],
  ["Wheel", "zoom (all the way in: first person)"],
  ["V", "first / third person"],
  [", / .", "time warp slower / faster (1× to 100×, for everyone)"],
  ["P", "graphical effects on / off"],
  [";", "labels on planets, moons and stars on / off"],
  ["O", "orbit lines on / off"],
  ["Enter", "fullscreen (Chrome / Edge: also stops Ctrl+W closing the tab)"],
  ["Tab", "this menu: worlds, fast travel, controls"],
];
