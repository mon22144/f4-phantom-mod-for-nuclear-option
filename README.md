# F-4E Phantom II Mod for Nuclear Option

Custom McDonnell Douglas **F-4E Phantom II** aircraft mod for **Nuclear Option** (BepInEx 5).

## Features
- Full 3D F-4E Phantom II airframe with PBR normal, specular/metallic, baked 3D ambient occlusion, articulated control surfaces, leading-edge slats, speedbrakes, tailhook, wing fold, and custom J79 exhaust & intake details.
- Custom-built interactive 3D front cockpit with analog gauges, AN/APQ-120 radar display, AN/ALR-46 RWR, AN/ASG-22 gunsight, backlit side consoles, rearview mirrors, cockpit battle damage, and rear-cockpit WSO voice & tactical callout system.
- Cold War external systems including the AN/ASQ-153 Pave Spike targeting pod, fuel dump, catapult effects, custom liveries, and an optional cockpit cassette player.

## Installation (Players)
1. Install **BepInEx 5** for Nuclear Option.
2. Download `F4PhantomMod.dll` from the **Releases** page.
3. Place `F4PhantomMod.dll` into:
   ```text
   <Nuclear Option>\BepInEx\plugins\F4PhantomMod\F4PhantomMod.dll
   ```
4. *(Optional)* To use the cockpit cassette player, place your own `.ogg`, `.wav`, `.mp3`, or `.flac` audio files into:
   ```text
   <Nuclear Option>\BepInEx\plugins\F4PhantomMod\F4Music\
   ```
   *(Personal music files are not included in this repository.)*

## Building from Source
Requires the **.NET SDK** (`netstandard2.1` target) and a local installation of **Nuclear Option** with **BepInEx 5**.

```powershell
dotnet build F4PhantomMod.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option"
```

The compiled plugin will be generated at:
```text
bin\Release\netstandard2.1\F4PhantomMod.dll
```

## Credits & License
- **Base 3D Exterior Model**: ["F-4 Phantom II - Fighter Jet - Free"](https://sketchfab.com/3d-models/f-4-phantom-ii-fighter-jet-free-f0b9ac8bdab149f3b75352a9f4f4e1c8) by [**bohmerang**](https://sketchfab.com/bohmerang) on Sketchfab, licensed under [Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0)](https://creativecommons.org/licenses/by-nc-sa/4.0/).
  - *Modifications*: Adapted for Nuclear Option with separated articulated control surfaces, slats, airbrakes, tailhook, landing gear & wheel wells, custom-built front cockpit, repaired/upgraded PBR textures (normal, specular/metallic, baked AO), and additional liveries.
- **Additional Credits**: Thanks to **NURD** for helping with the aerodynamic vapor effects, leading-edge slat animation, and landing gear animation.
- **Custom Cockpit & Mod Code**: Custom 3D cockpit and Nuclear Option mod implementation by **molly** (`mon22144`).

This project and its adapted 3D assets are distributed under **CC BY-NC-SA 4.0** (non-commercial use only). See [CREDITS.txt](CREDITS.txt) for full third-party attribution & change notes and [LICENSE.txt](LICENSE.txt) for the full license text (both are also embedded inside `F4PhantomMod.dll`).
