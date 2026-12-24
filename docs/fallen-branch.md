# Fallen Branch worlds

The four star systems of the Fallen Branch setting (the Nova Reach Network), as built in `content/systems/`. Each file is one world in the Tab menu, in `order` 1–4: **Nova Reach**, **Danu**, **Obatala**, **Enlil** (the `sample` world comes last).

Source: the setting bible, repo `de5933/fallen-branch`:

- `PlanetData.md` – the tabular source of truth for every star, planet and moon below (radii, semi-major axes, stellar Teff and radius).
- `Infrastructure.md` §2.1 (Safford architecture: the 111.8 m / 2.000 rpm / 0.5 g network standard, the arc-module and four-mass counterweight scheme, Rings A–D) and §3 (each Safford wing's siting).
- `Cosmology.md` §3.1–3.2 (Goibniu, its ring and Safford's dwarf moon), §4.4 (Safford Danu's host moon), §5.2–5.4 (Olokun, Aganju), §6.1–6.2 (Ereshkigal orbits the white dwarf; Safford Enlil).

## How it is modelled

- Every star, planet, gas giant and named moon is a frame with a spherical `body` (radius; luminosity and the bible's Teff as `temperature`, the light's colour, for stars). Light and eclipses come from these (`docs/architecture.md`, Light). Each pulls as a point mass, GM = the bible's mass × GM☉ (1.32712440018 × 10²⁰ m³/s²) or × GM⊕ (3.986004418 × 10¹⁴), or × G for masses in kg; Ereshkigal's comes from its surface gravity (9.29 m/s² × R²). The Safford hosts at Nova Reach, Danu and Obatala only occlude (km-sized; their pull would not matter).
- Each body is on a **circular orbit** (`"orbit": {}`, `docs/architecture.md`, Orbits) at its **semi-major axis** about its primary, clockwise seen from stellar north (+Z), starting at a **placeholder phase angle** in the orbital (XY) plane of the system frame. Moons orbit their planet's frame, Safford's hosts their planet (Enlil's, the white dwarf). **Eccentricities and inclinations are ignored** (all bodies lie in the XY plane).
- Binary systems (Danu, Enlil) put the barycentre at the origin, star A on +X and star B on −X. The stars orbit it together, each at d·m_other/M from it (so the bible's barycentric distances shift a little to suit the masses: Danu A 156.2 AU and B 499.8 AU, Enlil A 15.46 AU and B 14.10 AU), with gm = G·m_other³/M², which gives the two-body period (Danu ~16,400 years, Enlil ~141 years). The planets are children of the star they orbit.
- Ereshkigal is tidally locked (canon): its ground is a child frame, `ereshkigal-surface`, spinning once per orbit (~20.4 h), so the settlement keeps its place on the night side.
- Safford, in every system: a non-rotating, walkable frame `safford` standing on its host body, north (+Z) and a little sunward, its +Z down toward the host, carrying the anchor model (rafts, pier, bridge, gate chambers; at Enlil, the host's own model: below). Its children are the rotating habitats, spinning about +Z at ω = ±0.20944 rad/s (2.000 rpm): ω²r = 4.904 m/s² = 0.500 g at the 111.8 m inner wall, 0.52 g on deck 0's floor at 115.8 m. Branch wings: the `arc-module` and its counter-rotating `counterweights` 38.5 m further up the axis. Nova Reach: Ring A and its twin, Ring B and its twin, Ring C and its twin, alternating spin, along the spine. The host body is an occluding `body` only.
- Fast travel (`travelPoints`): Safford's deck (`Spawn` marker), open space 25 m north of the hub on the spin axis, facing the docking port, and a viewpoint near each notable body. A viewpoint is its own walkable open-space frame (`<body>-view`, child of the body), three body radii from the centre (the body spans ~39° of the view), starting on the sunlit side (the sunward direction turned 40° about +Z and raised 20° north) and orbiting the body on a circle inclined 20°, so it floats in free fall and comes round to the night side too; you arrive facing the body (`faceToward`). Ereshkigal's two viewpoints instead hang at its L1 and L2 points on the tidally locked surface frame (19,340 km sunward, 19,452 km anti-sunward), where everything cancels: the day side, or the night side with the planet eclipsing the white dwarf, for good.
- At Danu's ~155 AU from the origin, doubles still resolve ~3 mm in root coordinates; physics stays in frame coordinates.

### Star luminosities

Not in the bible; derived from PlanetData.md's radius and Teff with L = 4πR²σT⁴ (R☉ = 6.957 × 10⁸ m, σ = 5.670374 × 10⁻⁸ W m⁻² K⁻⁴, L☉ = 3.828 × 10²⁶ W):

| Star | Radius | Teff | Luminosity |
|---|---|---|---|
| Nova Reach (K4V) | 0.733 R☉ = 5.0995 × 10⁸ m | 4,460 K | 7.332 × 10²⁵ W = 0.1915 L☉ |
| Danu A (K2V) | 0.822 R☉ = 5.7187 × 10⁸ m | 4,830 K | 1.268 × 10²⁶ W = 0.3313 L☉ |
| Danu B (M4V) | 0.315 R☉ = 2.1915 × 10⁸ m | 3,170 K | 3.456 × 10²⁴ W = 0.00903 L☉ |
| Obatala (G8V) | 0.901 R☉ = 6.2683 × 10⁸ m | 5,240 K | 2.111 × 10²⁶ W = 0.5514 L☉ |
| Enlil A (DA4 white dwarf) | 0.009 R☉ = 6.2613 × 10⁶ m | 15,140 K | 1.468 × 10²⁴ W = 0.00383 L☉ |
| Enlil B (K5V) | 0.701 R☉ = 4.8769 × 10⁸ m | 4,390 K | 6.294 × 10²⁵ W = 0.1644 L☉ |

### Which star a planet orbits

- **Danu**: all planets orbit Danu A (Cosmology §4; Lugh's 504.7 K equilibrium temperature in PlanetData.md reproduces with Danu A's radius and Teff at 0.147 AU: 504 K).
- **Enlil**: Ereshkigal orbits **Enlil A**, the white dwarf (Cosmology §6.1: "Enlil A b"). Check: T = Teff √(R★/2a) (1 − 0.3)^¼ gives 517.4 K with Enlil A at 0.015 AU, matching PlanetData.md; Enlil B, ~29.6 AU away, would leave it near 30 K. Safford Enlil's rubble pile also orbits Enlil A (Infrastructure §3: ~0.05 AU, beyond Ereshkigal).

## The systems as built

Distances from the primary; phase = angle in the XY plane from +X (placeholder throughout).

### Nova Reach (`nova-reach.system.json`)

| Frame | Body | Radius | Where |
|---|---|---|---|
| `nova-reach` | K4V star | 0.733 R☉ | origin |
| `nova-reach-i` | rocky | 4,144.8 km | 0.289 AU, phase 200° |
| `nova-reach-ii` | rocky | 4,803.3 km | 0.606 AU, phase 290° |
| `goibniu` | gas giant | 73,424.5 km | 5.13 AU, phase 45° |
| `safford-host` | Goibniu's dwarf moon (Safford's host) | 15 km | 130,000 km from Goibniu, 60° from its sunward direction |

Station: `safford` (`models/safford-nova-reach-anchor.glb`, 123.75 m above the host) → `ring-a` / `ring-a2` (`safford-ring-a.glb`, at z 38.5 / 77), `ring-b` / `ring-b2` (`safford-ring-b.glb`, 0 / −38.5), `ring-c` / `ring-c2` (`safford-ring-c.glb`, −110.75 / −216.75); each pair counter-rotates. Ring D's skeleton is part of the anchor model.
Travel points: Safford Ring B deck; Ring A deck; Ring C concourse; Ring D's works; the gate; inside the spine by Ring B's hub; Goibniu; Nova Reach I; Nova Reach II.

Sky: Nova Reach Galaxy, a giant elliptical (E3), ancient and metal-poor (Cosmology §1.2, §3.2): no band, no dust, no nebulae, no blue giants. Three flattened (axis ratio 0.7–0.75) spheroids on one centre: the body (Nova Reach 0.9 core radii from its centre), a compact nucleus and a faint envelope, so a haze of stars fills the sky and gathers towards the centre. 36,000 resolved stars at 4,000–6,500 K, 60% clustered with the glow; colours saturated ×2, so they read pale gold to yellow (canon's "dim orange-red points" at the cool end, the brief's yellow haze overall).

### Danu (`danu.system.json`)

| Frame | Body | Radius | Where |
|---|---|---|---|
| `danu-star-a` | K2V star | 0.822 R☉ | 156.2 AU from the barycentre (+X; the bible's 148.78 AU shifted to the mass ratio) |
| `danu-star-b` | M4V star | 0.315 R☉ | 499.8 AU from the barycentre (−X); 656.06 AU from A |
| `danu-b` | rocky | 4,044.9 km | 0.051 AU from A, phase 300° |
| `lugh` | eyeball world | 6,213.3 km | 0.147 AU, phase 160° |
| `danu-d` | rocky | 4,709.7 km | 0.307 AU, phase 75° |
| `danu-belt-1`, `danu-belt-2` | representative belt bodies | 75.80, 71.52 km | 1.53 AU phase 230°, 2.13 AU phase 20° |
| `mannannan` | gas giant | 68,725.3 km | 6.04 AU, phase 120° |
| `danu-f` | ice giant | 22,303.7 km | 15.37 AU, phase 255° |
| `boann` | moon of Mannannán | 550 km | 350,000 km |
| `mannannan-ii`, `mannannan-iii` | moons | 370.5, 380.0 km | 420,000, 460,000 km |
| `safford-host` | Safford Danu's dedicated host moon | 31.5 km | 590,000 km |

Station: `safford` (`models/safford-danu-anchor.glb`) → `arc-module` (`models/safford-danu.glb`, 66.1 m / 33.9° arc) and `counterweights`.
Travel points: Safford Danu deck; inside the hub; the gate; Mannannán; Boann; Lugh; Danu d; Danu f.

Sky: Danu Galaxy, a barred spiral (SBb, Cosmology §1.2): a gold bar, two blue-white arms with star-forming knots, dust lanes. Danu is one disc radius from its centre and well above the disc, so the pinwheel is seen nearly face-on (28°) on one side of the sky, below the orbital plane, with almost nothing on the other.

### Obatala (`obatala.system.json`)

| Frame | Body | Radius | Where |
|---|---|---|---|
| `obatala` | G8V star | 0.901 R☉ | origin |
| `obatala-b` | rocky, molten | 4,088.0 km | 0.097 AU, phase 40° |
| `yemoja` | ocean world | 7,293.6 km | 0.452 AU, phase 250° |
| `obatala-d` | rocky | 4,724.7 km | 0.870 AU, phase 135° |
| `obatala-e` | rocky | 5,539.9 km | 1.14 AU, phase 320° |
| `obatala-f` | gas giant | 59,496.4 km | 8.07 AU, phase 190° |
| `olokun` | methane/ethane sea world | 6,200 km | 9.5 AU, phase 70° |
| `obatala-h`, `obatala-i` | icy dwarfs | 1,348.7, 1,212.1 km | 26.13 AU phase 10°, 32.67 AU phase 215° |
| `aganju` | Olokun's captured moon (Safford's host) | 12.5 km | 25,000 km from Olokun (its semi-major axis) |

Station: `safford` (`models/safford-obatala-anchor.glb`) → `arc-module` (`models/safford-obatala.glb`, 39.7 m / 20.3° arc) and `counterweights`.
Travel points: Safford Obatala deck; inside the hub; the gate; Olokun; Yemoja; Obatala f; Obatala e.

Sky: Obatala Galaxy, a late spiral (Sc): four open arms, O and B stars, pink HII regions, a small bulge. Obatala is 0.75 disc radii from its centre and 0.41 below the disc, so the arms sweep over half the sky in steep perspective.

### Enlil (`enlil.system.json`)

| Frame | Body | Radius | Where |
|---|---|---|---|
| `enlil-a` | white dwarf (DA4) | 0.009 R☉ | 15.46 AU from the barycentre (+X; the bible's 15.32 AU shifted to the mass ratio) |
| `enlil-b` | K5V star | 0.701 R☉ | 14.10 AU from the barycentre (−X); 29.56 AU from A |
| `ereshkigal` | phosphorus-rich rocky world | 4,142.5 km | 0.015 AU from A, phase 100° |
| `safford-host` | Safford's rubble-pile host (`models/enlil-host.glb`, mascon gravity) | 1.8 × 1.45 × 1.25 km (body sphere 1,136 m, inside the rock) | 0.05 AU from A, phase 120° (0.036 AU from Ereshkigal) |

Ereshkigal has a point mass (GM 1.594 × 10¹⁴ m³/s², 9.29 m/s² at the surface; on the pad 9.23, less the spin and the white dwarf's tide) and the settlement's site, `ereshkigal-site` (`models/ereshkigal-site.glb`), on the night side 33° from the antistellar point (Infrastructure §3: deep night side, intermediate zone; the planet hides Enlil A, 57° under the horizon). Cut-and-cover, nothing above ground but the landing pad (floodlight towers, beacons) and the radiator fields (canon ~104,000 m² in several spread-out fields; here 4 × 8 panels of 160 × 20 m = 102,400 m²). A ramp leads down to the habitation block's top level (canon: communal/civic), modelled as one 24 m hall under 3.1 m of cover.
Station: `safford` → `arc-module` (`models/safford-enlil.glb`, 22.0 m / 11.3° arc) and `counterweights`, anchored on the host: `safford` sits on the host model's `Hub` marker at the top of the habitat anchor's pier (canon: two anchor clusters joined by a bridge, wide pier rafts on a rubble pile), its +Z (the docking port) down the pier, high enough that the arc sweeps 35 m clear of the highest rock. The gate anchor is a raft with a gate chamber 320 m off, joined by a bridge.
Travel points: Safford Enlil deck; open space by the hub; the anchor raft on the host; the settlement's landing pad and civic hall; Ereshkigal's sunlit side; Ereshkigal's night side (where the settlement is; the planet eclipses the white dwarf there).

Sky: Enlil Galaxy, a lenticular (S0): smooth, old, no arms, dust or star formation. Enlil is far outside it (1.7 disc radii from the centre, 16° off the plane), so it is one tilted lens of dim gold light in an almost empty sky.

## Safford habitat models

Generated by `server/tools/Starbough.ContentTool` (`SaffordLayout`, `AnchorLayout`): see `content/README.md`. Deck k's floor is at 111.8 + 4.5(k + 1) − 0.5 m; the tube's half-width at radius r follows the circle of minor radius 4.5n/2 (n decks), no narrower than 3 m. Arc-modules: an odd number of ~3° segments centred on the spoke (Danu 13, Obatala 7, Enlil 5), a co-rotating ballast block on a truss opposite at the tube's centre radius; the counterweights model carries two matching blocks opposite each other. Lifts are hatches with ladders.

## Placeholders, not canon

Chosen to make the worlds work; the bible has no value (TBD) or only a range:

- **Every phase angle** (where each body is along its orbit) and so every body-to-body distance other than to its primary. Eccentricities and inclinations ignored.
- **Nova Reach**: Safford's dwarf moon's radius (15 km) and orbit (130,000 km from Goibniu, just outside the ring's 113,800 km outer edge; canon says only "close orbit, outside the ring system"). Sat-39 Nova Reach's own moon and Structure 4 are not modelled; Ring D is a skeleton.
- **Obatala**: Olokun at 9.5 AU (canon ~9–10 AU); Aganju's radius 12.5 km (canon ~10–15 km), placed at its 25,000 km semi-major axis (e = 0.3 ignored). Obatala f I and II (no data) are not modelled.
- **Ereshkigal's settlement**: the site's exact place, the terrain (cratered rolling ground, procedural), the layout (pad 170 m north of the entrance, four radiator fields, one ramp, a single hall standing in for the 140 m, five-level habitation block; the industrial complex and reactor building, with their tunnels, not modelled).
- **Enlil**: the rubble pile's size and shape (a lumpy, cratered 1.8 × 1.45 × 1.25 km ellipsoid, mean radius ~1.5 km), its density (2,000 kg/m³, so GM 1,487 m³/s² and surface gravity ~0.7 mm/s²: canon only says negligible), the anchors' layout (raft sizes, pier, a single gate chamber, bridge) and its phase 20° ahead of Ereshkigal (chosen so Ereshkigal never eclipses the white dwarf from the station; separation 0.036 AU, canon ~0.035 AU). Enlil c/d and the debris ring are not modelled.
- **Safford stations**: the anchors' layout (raft sizes, pier, bridge length, chamber housings), hub radius and length, ballast size and truss, window and lamp spacing, spawn and chairs. The host bodies have no collider: the rafts and bridge are the walkable ground. The counter-rotating frames are not walkable (looked at only). Floor area runs ~5% under canon's 40 m² per resident (the polygon hull). Ring C's six spokes and Ring D's 150° of skeleton are engine choices. Nova Reach's stack along the spine (ring spacing 38.5 m, Ring C's pair beyond Ring B's) is ours.
- **Travel points**: which bodies get one, and every viewpoint's distance (three radii), starting direction and orbit.
- **Nova Reach's sky**: the galactic centre's direction (30° above the orbital plane), Nova Reach's distance from it, the galaxy's pole, the nucleus's and envelope's sizes and brightnesses, and the colour saturation.
- **The disc galaxies' skies**: each system's vantage, the directions, tilts, arm counts and proportions. The vantages depart from the bible on purpose, so that no sky looks like the Milky Way's: Cosmology §4 gives Danu "a real band of light" and §5 gives Obatala "the most 'textbook Milky Way' sky", which need a system inside its disc; here all three are well off the plane. The galaxies' types and features are the bible's.
- **The planets' looks** (each body's `surface` and `ring`): the kinds of world and their features are Cosmology's: Goibniu hazy deep blue with a thin ring; Mannannán strongly banded with a bold one; Lugh an eyeball world of peridot rock, a wet substellar region, lights along the terminator and an ice cap on the dark side; Boann bright cracked ice with rusty stains; Yemoja under pale, unbroken cloud, without caps, 30 h day; Olokun featureless orange-tan haze, 22° tilt; Obatala b molten; Ereshkigal airless, saturated with craters, faintly yellow-green, with its quarries and mass-driver track. Ours: every exact colour and pattern (the maps are generated, so no crater or continent is canon), all other day lengths and tilts (Mannannán's 14° opens its ring to Safford's view), where Ereshkigal's workings lie on its map, and everything about the worlds the bible hardly describes: Nova Reach I and II, Danu's belt bodies, d and f, Mannannán II and III, Obatala d, e, f, h and i, Aganju and the Safford hosts.
- **Not modelled**: rings as anything but a picture (no particles, no shadow on the planet), and atmospheres as anything but a glow (no drag, no sky from the ground).
- **Luminosities** are derived (above), not stated in the bible.
