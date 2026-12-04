# F-4E Phantom II Mod for Nuclear Option

Custom McDonnell Douglas **F-4E Phantom II** aircraft mod for **Nuclear Option** (BepInEx 5).

## Features
- Full 3D F-4E Phantom II airframe with PBR normal, specular/metallic, baked 3D ambient occlusion, articulated control surfaces, leading-edge slats, speedbrakes, tailhook, wing fold, and custom J79 exhaust & intake details.
- Detailed interactive 3D front cockpit with analog gauges, AN/APQ-120 radar display, AN/ALR-46 RWR, AN/ASG-22 gunsight, backlit side consoles, rearview mirrors, cockpit battle damage, and rear-cockpit WSO voice & tactical callout system.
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
