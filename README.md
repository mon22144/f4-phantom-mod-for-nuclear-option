# Molly's F-4E Phantom II Mod for Nuclear Option [AI-Assisted]

Custom McDonnell Douglas **F-4E Phantom II** aircraft mod for **Nuclear Option 0.35+** (BepInEx 5 / Unity 6).

> **AI Assistance Disclosure:** This mod was developed with substantial generative and agentic AI assistance (code, systems assembly, and build automation), declared transparently in accordance with the NOMNOM Mod Submission Policy.

## Features
- **Full 3D F-4E Phantom II Airframe**: PBR normal, specular/metallic, baked 3D ambient occlusion, 12-zone structural break & internal damage detail, articulated control surfaces, Agile Eagle leading-edge slats, airbrakes, carrier tailhook, wing fold, drag chute, wheel brake thermal glow, J79 variable exhaust nozzles & heat haze, and custom liveries.
- **Interactive 3D Front Cockpit**: Analog flight/engine instruments, AN/APQ-120 radar display, AN/ALR-46 RWR, AN/ASG-22 gunsight, weapon & pylon selection annunciators, backlit consoles, rearview mirrors, cockpit battle damage, and an optional cockpit cassette player.
- **Rear-Cockpit WSO**: Voice callouts across 4 stress tiers (Calm, Tense, Panicked, Wounded), independent WSO ejection, and tactical WSO assistance (defensive countermeasures, Wild Weasel jamming, and LABS/auto-pickle).
- **Cold War Weapons & Systems**: Internal M61A1 20mm Vulcan or F-4G AN/APR-38 Wild Weasel chin jammer, AN/ASQ-153 Pave Spike targeting pod, SUU-23/A 20mm & GPU-5/A 30mm external gun pods, BLU-27/B unguided napalm bombs (with accurate high-drag CCIP & persistent ground fires), MER-6 bomb racks, fuel dump, and carrier catapult effects.
- **Multiplayer Compatible**: Deterministic Mirage prefab hashes, indexed Encyclopedia weapon mounts, and server/client sync guards. Both Host and Client must install the same version of this mod (and the same aircraft/weapon mod list).

## Project Structure
```text
├── src/
│   ├── Plugin.cs               # Main BepInEx plugin, cockpit & airframe assembly
│   ├── Aero/                   # Aerodynamic, thermal & auxiliary intake effects
│   ├── Airframe/               # J79 exhaust/intake detail, slats, catapult & damage
│   ├── Gear/                   # Landing gear articulation, bays, motion & wheel physics
│   └── Systems/                # Cockpit damage, Cold War systems & WSO voices/tactics
├── Assets/
│   ├── Audio/
│   │   ├── Engine/             # J79 turbine, thrust & afterburner loops
│   │   └── F4_WSO_Voices/      # WSO voice callouts (Calm, Tense, Panicked, Wounded)
│   ├── Models/
│   │   ├── Airframe/           # F-4E exterior, canopy, cockpit & control surface .obj meshes
│   │   └── Gear/               # Landing gear, wheel, door & clearance geometry
│   └── Textures/
│       ├── Cockpit/            # Panels, gauges, consoles, glare shield, RWR & damage atlases
│       ├── Effects/            # Fire, smoke & afterburner plume sprite sheets
│       ├── Exterior/           # PBR normal, specular/metallic, 3D AO, airbrake & damage maps
│       ├── Liveries/           # Built-in liveries & paintkit/UV templates
│       └── UI/                 # Aircraft icons & damage status silhouettes
├── F4PhantomMod.csproj
├── package_nomm_release.ps1    # Builds Release DLL, packages NOMM zip & NOMNOM manifest
├── CREDITS.txt
└── LICENSE.txt
```

## Installation (Players)

### Option 1: Nuclear Option Mod Manager (NOMM) *(Recommended)*
1. Install [**NOMM (Nuclear Option Mod Manager)**](https://github.com/Combat787/NuclearOptionModManager/releases/latest).
2. Search for **Molly's F-4E Phantom II** (`F4PhantomMod`) and click **Install**.

### Option 2: Manual Installation
1. Install **BepInEx 5** for Nuclear Option.
2. Download `F4PhantomMod.zip` from the [**Releases**](https://github.com/mon22144/f4-phantom-mod-for-nuclear-option/releases/latest) page.
3. Extract `F4PhantomMod.zip` directly into:
   ```text
   <Nuclear Option>\BepInEx\plugins\F4PhantomMod\
   ```
   So the plugin DLL is located at `BepInEx\plugins\F4PhantomMod\F4PhantomMod.dll`.
4. *(Optional)* To use the cockpit cassette player, place your own `.ogg`, `.wav`, `.mp3`, or `.flac` audio files into:
   ```text
   <Nuclear Option>\BepInEx\plugins\F4PhantomMod\F4Music\
   ```

## Building from Source
Requires the **.NET SDK** (`netstandard2.1` target) and a local installation of **Nuclear Option 0.35+** with **BepInEx 5**.

```powershell
dotnet build F4PhantomMod.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option"
```

The compiled plugin will be generated at:
```text
bin\Release\netstandard2.1\F4PhantomMod.dll
```

To package a NOMM-ready `F4PhantomMod.zip` and NOMNOM manifest JSON:
```powershell
powershell -ExecutionPolicy Bypass -File .\package_nomm_release.ps1
```

## Credits & License
- **Base 3D Exterior Model**: ["F-4 Phantom II - Fighter Jet - Free"](https://sketchfab.com/3d-models/f-4-phantom-ii-fighter-jet-free-f0b9ac8bdab149f3b75352a9f4f4e1c8) by [**bohmerang**](https://sketchfab.com/bohmerang) on Sketchfab, licensed under [Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0)](https://creativecommons.org/licenses/by-nc-sa/4.0/).
  - *Modifications*: Adapted for Nuclear Option with separated articulated control surfaces, slats, airbrakes, tailhook, landing gear & wheel wells, custom-built front cockpit, repaired/upgraded PBR textures (normal, specular/metallic, baked AO), and additional liveries.
- **Additional Credits**: Thanks to **NURD** for helping with the aerodynamic vapor effects, leading-edge slat animation, and landing gear animation.
- **Custom Cockpit & Mod Code**: Custom 3D cockpit and Nuclear Option mod implementation by **molly** (`mon22144`).

This project and its adapted 3D assets are distributed under **CC BY-NC-SA 4.0** (non-commercial use only). See [CREDITS.txt](CREDITS.txt) for full third-party attribution & change notes and [LICENSE.txt](LICENSE.txt) for the full license text (both are also embedded inside `F4PhantomMod.dll`).
