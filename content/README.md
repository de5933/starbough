# Content

Data the engine loads. The server reads collision geometry from these files; the client (via Vite's `publicDir`) renders the same files.

- `systems/` – system definition files (bodies, orbits, stations, ships, sites, and which `.glb` each uses).
- `models/` – Blender exports as glTF binary (`.glb`).

## Collision naming (proposed, to confirm)

| Node name suffix | Meaning |
|---|---|
| *(none)* | Visual only |
| `-col` | Visual mesh that is also a static collider |
| `-colonly` | Invisible collision shell (usually a few boxes per room) |

`models/test-deck.glb` is a generated placeholder (a deck slab and a crate, each with a collision twin) until real Blender assets exist.
