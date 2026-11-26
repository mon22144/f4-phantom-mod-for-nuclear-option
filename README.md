# F-4E Phantom II Mod for Nuclear Option

> **Status:** Work in Progress (v1.3.0)  
> Adds the iconic **McDonnell Douglas F-4E Phantom II** to *Nuclear Option* with a custom 3D exterior & cockpit, twin J79 afterburning turbojets, backseat WSO crew systems, advanced cockpit/airframe damage, and a working 1970s cockpit cassette player.

---

## Features

### Airframe, Flight & Propulsion
- **Twin GE J79-GE-17A Turbojets** with custom afterburner/turbine audio, Mach 2.2 top speed, negative-G fuel starvation, and realistic J79 compressor stalls when slamming throttles.
- **Animated Airframe & Aero Effects:** articulated landing gear, automatic leading-edge wing slats, wing & intake condensation vapor, airbrakes, tailhook, drag chute, and glowing thermal main wheel brakes.
- **Ground & Carrier Deck Animations:** folding outer wing panels, opening front/rear canopies, hinged nose radome exposing the AN/APQ-120 radar dish, and crew boarding ladder.
- **Armament:** internal **20mm M61A1 Vulcan** nose cannon (640 rounds, 6,000 RPM), **SUU-23/A** external gun pod, recessed fuselage Sparrow bays, and 9 external hardpoints (AAMs, bombs, rockets, ARAD, nukes, and optional AGM-12 Bullpup support).
- **Liveries & Kill Marks:** multiple built-in skins (SEA Camo, Grey, Thunderbirds, WTD 61, Spectre, SJ) plus custom livery support and live sortie nose kill-mark stencils.

### Custom 3D Cockpit
- **Functional Rearview Mirrors** with configurable refresh rate.
- **TC-72 Cockpit Cassette Walkman:** mounted 1970s/80s stereo deck with spinning reels, VU meter, 1:1 album art, helmet-headset filter, WSO auto-ducking, and custom `.mp3` / `.wav` / `.flac` / `.ogg` music support.
- **Keepsake Mirror Charm:** hanging stainless dog tag and brass Polaroid locket with customizable text and custom photo support.

### Backseat WSO Crew & Tactical Systems
- **Dynamic Voiced WSO:** mood-reactive intercom callouts (*Calm / Tense / Panicked / Wounded*) with live stress meter, 1970s ICS radio filter, subtitles, and custom voice-pack support.
- **Smart Defensive Officer:** WSO automatically deploys timed IR flare bursts and radar jammer pulses against closing threats.
- **AN/ASQ-91 / LABS Auto-Pickle Computer:** drag-compensated CCRP / toss-bombing steering cue and automatic ordnance release on locked ground targets.
- **Independent WSO Ejection:** your WSO can blow the rear canopy and eject independently if fatally crippled (or on command), leaving you flying solo without WSO systems.

### Advanced Damage System
- Toggleable **Advanced Damage Mode** featuring cracked glass, shattered gauges/mirrors, dangling cockpit wires, blood/visor effects, ear ringing, muffled audio, and progressive avionics failures.

---

## Installation

1. Install **BepInEx 5** for *Nuclear Option*.
2. Download `F4PhantomMod.dll` from this repository (or Releases).
3. Place it into:
   ```text
   <Nuclear Option>/BepInEx/plugins/F4PhantomMod/F4PhantomMod.dll
   ```
4. Launch the game. Settings can be tweaked live in-game with **BepInEx ConfigurationManager** or by editing `BepInEx/config/com.user.f4phantom.cfg`.

### Optional Mod Compatibility
- **Blueprinter** *(soft dependency)*
- **AGM-12 Bullpup MCLOS** *(soft dependency)*
- **Analog 35mm SLR Camera** *(soft interop — hides WSO HUD while viewfinder is raised)*

---

## Controls (Default Keybinds)

All keybinds are customizable in the BepInEx config.

### Ground & Airframe
| Key | Action |
|---|---|
| `U` | Toggle wing fold (ground / carrier deck) |
| `O` | Open / close canopies (auto-deploys ladder on ground) |
| `I` | Toggle crew boarding ladder |
| `N` | Swing open / close nose radome (AN/APQ-120 radar) |

### Backseat WSO
| Key | Action |
|---|---|
| `\` | Cycle WSO Smart Defense (`AUTO FLR+ECM` → `FLARES` → `ECM` → `OFF`) |
| `F5` | Arm / disarm WSO LABS Auto-Pickle (`Shift+F5` cycles drop qty: 1x / 2x / 4x / ALL) |
| `F6` | Order WSO to eject independently |
| `F7` / `F8` | Hot-reload custom WSO voices / play test callout |

### Cockpit Cassette Player
| Key | Action |
|---|---|
| `P` | Play / Pause (`Shift+P` Next track, `Ctrl+P` Reload music folder) |
| `[` / `]` | Previous / Next track |

### Showcase / Testing
| Key | Action |
|---|---|
| `F9` | Cycle Advanced Damage showcase (`Shift+F9` resets clean) |
| `F10` | Cycle nose kill-mark stencils (`Shift+F10` returns to live count) |
| `K` | Force J79 compressor stall test |

---

## Custom Music, Voices & Charm Photo

- **Cassette Music:** Drop `.mp3`, `.wav`, `.flac`, or `.ogg` files (and optional `cover.png`/`<TrackName>.png`) into:
  `BepInEx/plugins/F4PhantomMod/F4Music/`
- **Custom WSO Voices:** Drop audio clips into `Calm/`, `Tense/`, `Panicked/`, and `Wounded/` folders inside:
  `BepInEx/plugins/F4PhantomMod/F4_WSO_Voices/`
- **Custom Polaroid Photo:** Drop `charm_photo.png` or `charm_photo.jpg` into `BepInEx/plugins/F4PhantomMod/` (or select a file in ConfigurationManager).

---

## Credits
- **Mod Author:** mon22144 *(built with AI assistance)*
- **Gear Animation, Wing Slats & Wing Vapor:** *(credit your contributor here)*
- **Nuclear Option** by Shockfront Studios
