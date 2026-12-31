# Features and fixes

The shared work list. **Claim an item here before you write any code for it**, so two people never
build the same thing.

## How to claim

1. `git pull`, then pick an item whose status is **Open** and whose "Needs" items are **Done**.
2. In its row, set **Owner** to your name and **Status** to **Claimed**. Edit only your own row.
3. Commit and push that one change right away. A claim nobody can see does not count.
4. Build it on your own branch. Stay inside the item's **Area**; if you need a file in someone
   else's area, ask them first.
5. When its "Done when" is true, set the status to **Done**. If you stop, set it back to **Open**
   and clear the owner.

New idea or bug? Add a row with the next free number and leave it **Open**.

| Status | Meaning |
| --- | --- |
| Open | Free to take |
| Claimed | Someone is on it: do not start it |
| Done | Works and was checked against "Done when" |
| Blocked | Owner is stuck; the row says why |

## 1. Move to Godot

The game moves from Three.js (`src/`) to Godot 4.8 with C# (`godot/`). The web version stays as the
reference and is not changed until G-13. Code in `godot/core/` must not use Godot, so it can be
tested on its own.

| ID | Item | Owner | Status | Needs | Area | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| G-01 | Project setup: Godot project, core code, tests, reference data exported from the web version | Copilot | Done | - | `godot/`, `godot-tests/` | The project opens, runs an empty scene, and the tests run |
| G-02 | Worlds: noise, Classic Canyon, seeded worlds, roads and cities, prop placement | Copilot | Done | G-01 | `godot/core/World/`, `godot/core/Props/` | Heights, water and props match the web version's reference data |
| G-03 | Flight: physics, runway handling, collision, damage, AI pilots | Copilot | Claimed | G-01 | `godot/core/Flight/`, `godot/core/Ai/` | Same controls give the same flight path as the web version |
| G-04 | Racing: courses, course generator, progress, splits, ghosts, records | Copilot | Claimed | G-02, G-03 | `godot/core/Race/` | The same seed gives the same course as the web version |
| G-05 | Combat: gun, missiles, flares, pickups, dogfight rules (online only, no computer enemies) | Copilot | Claimed | G-03 | `godot/core/Combat/` | The web version's combat rules pass as tests |
| G-06 | Drawing the world: terrain streaming, water, trees, buildings, bridges | Copilot | Claimed | G-02 | `godot/src/World/` | You can fly over both worlds with no holes or long stalls |
| G-07 | Jets: five models, wraps, moving parts, flames, trails, explosions | Copilot | Claimed | G-03 | `godot/src/Jets/` | All five jets look right and every moving part works |
| G-08 | Cameras, settings, keyboard, mouse, controller and HOTAS | Copilot | Claimed | G-03 | `godot/src/Input/`, `godot/src/Camera/` | Every action can be used and rebound; settings survive a restart |
| G-09 | HUD, cockpit panel, radar, gate arrow | Copilot | Claimed | G-08 | `godot/src/Hud/` | Shows everything the web HUD shows |
| G-10 | Menus, hangar, free flight, race, flight school and practice screens | Copilot | Claimed | G-04, G-07, G-08 | `godot/src/Menu/` | Every single-player mode can be started, finished and left |
| G-11 | Sound: engine, wind, warnings, effects | Copilot | Done | G-08 | `godot/src/Audio/` | Every sound in the web version has its equivalent |
| G-12 | Multiplayer: lobbies, race, free flight, dogfight | Copilot | Claimed | G-05, G-10 | `godot/src/Net/`, `server/` | Two copies of the game finish a race and a dogfight together |
| G-13 | Windows build, then retire the web version | - | Open | G-01 to G-12 | whole repo | A friend without Godot can play; the web code goes only once we both agree |
| G-14 | Real aircraft: every jet flies with the published figures of a real one (mass, thrust, top speed, climb, G limit), and new jets join the hangar | Copilot | Done | G-03, G-07 | `godot/core/Flight/`, `godot/src/Jets/` | Tests show each jet reaching its real top speed, climb rate and G limit within a few percent |

## 2. Visuals

From the "six prompts" reel. Built in Godot only.

| ID | Item | Owner | Status | Needs | Area | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| V-01 | Erosion noise: mountains with ridges and gullies | Copilot | Claimed | G-06 | `godot/core/World/` | Mountains look eroded, collision matches what is drawn, and the Classic Canyon course is unchanged |
| V-02 | PBR materials: rock, snow and worn metal | Copilot | Done | G-06, G-07 | `godot/src/World/`, `godot/src/Jets/` | Rock, snow and jet metal each react to light differently |
| V-03 | Wave shader: a moving sea | Copilot | Done | G-06 | `godot/src/World/` | The sea has waves, foam and sun glitter; rivers stay calm |
| V-04 | Atmospheric scattering: sunset and haze | Copilot | Done | G-06 | `godot/src/World/` | Sky and distant haze change together from noon to sunset |
| V-05 | Volumetric clouds you can fly through | Copilot | Done | V-04 | `godot/src/World/` | Clouds have depth and you can enter and leave them |
| V-06 | Motion blur and colour grading | Copilot | Done | G-06 | `godot/src/Effects/` | The world blurs with speed, your jet and the HUD stay sharp, and it can be turned off |
| V-07 | First-person cockpit: detailed 3D cockpit, live instruments, gloved hands on the stick and throttle that move with the controls and reach for the gear and light switches | Copilot | Claimed | G-07, G-08 | `godot/src/Cockpit/` | Hands follow every input, instruments show live values, and the view stays smooth on the target PC |
| V-08 | Reflections: mountains and shores mirrored in calm water, worked out from the height map instead of drawing the world twice | Copilot | Claimed | G-06 | `godot/shaders/` | Rivers and lakes show the mountains around them and the frame time barely changes |
| V-09 | Textures and normal maps on trees, buildings and jets | Copilot | Done | G-06, G-07 | `godot/assets/`, `godot/shaders/` | Leaves, bark, walls and jet skin show real detail up close |
| V-10 | Soft shadows and ambient occlusion: trees, buildings and bridges darken the ground they stand on | Copilot | Done | G-06 | `godot/src/World/`, `godot/shaders/` | Nothing looks like it floats, at noon or at sunset |
| V-11 | Particles: spray over water and dust over land when flying low | Copilot | Done | G-07 | `godot/src/Effects/` | Both appear only when low and fast, and match the ground below |
| V-12 | Volumetric light: visible sunbeams past mountains and clouds | Copilot | Done | V-04, V-05 | `godot/shaders/` | Beams show when facing a low sun and can be turned off |
| V-13 | Real forests: taller trees of different ages standing close together, with a dark forest floor | Copilot | Done | G-06 | `godot/core/Props/`, `godot/src/World/` | From low flight a forest looks closed and tall, and the frame time stays close to today's |
| V-14 | Megacity: a huge city with very tall towers of different shapes, and small buildings between and around them | Copilot | Done | G-06 | `godot/core/World/Settlements/`, `godot/src/World/` | The skyline stands out from far away, no two streets look the same, and jets hit what they see |
| V-15 | Ocean wave spectrum: real swell of many wave lengths that the wind builds up, instead of repeating ripples | Copilot | Done | V-03 | `godot/shaders/`, `godot/src/World/` | A storm sea and a calm sea look clearly different, and no pattern repeats in sight |
| V-16 | Ray-marched vapor: a cloud over the wings in hard turns and a cone near the speed of sound | Copilot | Done | G-07 | `godot/src/Jets/`, `godot/shaders/` | The vapor has volume from every side, follows G and speed, and costs almost nothing when it is not there |
| V-17 | Particle simulation: fireball, debris and smoke in a crash, sparks when scraping, smoke from a damaged jet | Copilot | Done | G-07 | `godot/src/Effects/` | Crashes, scrapes and damage can each be told apart by what you see |
| V-18 | Anamorphic lens: a wide streak and soft reflections when looking toward the sun or bright lamps | Copilot | Done | V-06 | `godot/shaders/` | It shows only for very bright light, hides behind mountains, and can be turned off |
| V-19 | Better menus, hangar and on-screen instruments | Copilot | Done | G-09, G-10 | `godot/src/Menu/`, `godot/src/Hud/` | Every screen shares one clear style and is easy to use with mouse, keyboard and controller |
| V-20 | 3D models of all jets rebuilt after their real counterparts | Copilot | Done | G-14 | `godot/src/Jets/` | Each jet is recognizable from its outline alone and has no holes or odd shading up close |
| V-21 | More realistic world: ground, coasts, sky and light | Copilot | Done | G-06 | `godot/src/World/`, `godot/shaders/` | Side by side pictures of the same places look clearly better |
| V-22 | Living effects: sonic boom with its cone, a wake on the water when low, wind over the wings in hard pulls, and more | Copilot | Done | G-14, V-16 | `godot/src/Effects/`, `godot/src/Jets/` | Each effect appears at the speed, height or G where it would in real life |
| V-23 | Rain and thunderstorms: streaks in the air, drops on the canopy, wet runway, lightning and thunder | Copilot | Done | V-05, G-11 | `godot/src/Effects/`, `godot/shaders/` | Rain can be chosen before a flight, shows in both views, and costs nothing when it is off |
| V-24 | An air base beside the runway (hangars, tower, parked jets, radar, windsock) and airliners with contrails high above | Copilot | Done | V-20, V-21 | `godot/src/World/` | The start of a flight looks like a real base, jets hit what they see, and the frame time stays close to today's |
| V-25 | Looking around in the cockpit: a gentler pull back to the front, and in the air the helmet shows the outside through the cockpit, in a round, slightly blurry picture | Copilot | Done | V-09 | `godot/src/Camera/`, `godot/shaders/` | In the air you see the outside in every direction; on the ground the cockpit stays solid |

V-15 to V-18 come from the "11 keywords" reel; its other keywords were already built (V-01 to V-14), and screen-space
reflections are left out because rivers and lakes already mirror the land (V-08) at a lower cost.

V-08 to V-12 come from the "12 words" reel. Not used from it: path tracing (far too slow on the target PC) and a photo
sky (ours changes with the time of day). The other words are covered by V-01 to V-06.

## 3. Performance

Target PC: Intel UHD Graphics, i5-1035G1, 1920x1080. If the game is smooth there, it is smooth almost anywhere.

| ID | Item | Owner | Status | Needs | Area | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| P-01 | View culling: do not draw what the camera cannot see (off screen, or hidden behind mountains) | Copilot | Done | G-06 | `godot/src/World/` | Draw counts drop when looking away, with nothing popping in when you turn fast |
| P-02 | Frame-time test: the same flight every time, results saved to a file | Copilot | Done | G-06 | `godot/src/Tools/` | One command prints average and worst frame times |
| P-04 | Draw the scenery once per frame: it is drawn a second time only for the sun's shadow map | Copilot | Done | G-06 | `godot/shaders/` | Frame time on the target PC drops and the picture looks the same |
| P-03 | Low, Medium and High quality levels, measured on the target PC | Copilot | Claimed | P-01, P-02, V-01 to V-06 | `godot/src/` | Each level's frame rate is written down here from a P-02 run |
| P-05 | Smoother flight: fewer slow frames and more frames per second at Medium | Copilot | Claimed | P-02 | `godot/` | `--bench` on the target PC is clearly faster than on Dec 30, written down here |

## 4. Fixes

| ID | Problem | Owner | Status | Needs | Area | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| F-01 | Hosting a multiplayer game needs Node.js and a terminal | Copilot | Claimed | G-12 | `godot/src/Net/` | You can host from inside the game |
| F-02 | River banks look like a zigzag up close | Copilot | Done | G-06 | `godot/src/World/`, `godot/shaders/` | Banks are smooth curves from low flight |
| F-03 | The new sea (V-15) takes about 6 ms more per frame than the old one on the target PC | Copilot | Claimed | V-15 | `godot/shaders/water.gdshader` | The sea flight of `--bench` is within 2 ms of the valley flight |
| F-04 | The game crashed once inside the Intel graphics driver during a test run (Dec 30, 11:27 PM) | Copilot | Claimed | - | `godot/` | The cause is known and avoided, or many repeated runs pass without a crash |
| F-05 | Following the takeoff hints ends in a crash | Copilot | Done | G-14, V-19 | `godot/core/Flight/`, `godot/src/` | A test takes off with every jet by doing only what the hints say, with full key presses, and none crashes |
| F-06 | Cockpit look: dark edges show too close to the front, the view returns too slowly, and it can turn all the way behind | Copilot | Claimed | V-25 | `godot/src/Input/`, `godot/src/Game.cs` | Ahead and slightly beside it the picture is plain; from the side the view is back in about 3 s; it stops at the shoulder |

## 5. Game features

Details for each are in [GAME_BACKLOG.md](GAME_BACKLOG.md). Build these after the move to Godot.

| ID | Item | Owner | Status | Needs |
| --- | --- | --- | --- | --- |
| B-02 | Daily challenge | - | Open | G-10 |
| B-13 | Exploration missions | - | Open | G-10, B-34 |
| B-17 | Weather trials | - | Open | G-10 |
| B-34 | New landmarks | - | Open | G-06 |
| B-36 | Dynamic weather | - | Open | G-10 |
| B-59 | Selectable units | - | Open | G-09 |
