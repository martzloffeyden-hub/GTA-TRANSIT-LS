<p align="center"><img src="docs/media/banner.png" alt="Transit LS - Drive or ride LS Transit and Dashound buses between the 49 shelters the game places" width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-TRANSIT-LS/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-loaded%20in%20game-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-239%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-not%20yet-5A6478?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-TRANSIT-LS/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#controls">Controls</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">City life mods in Los Santos Atelier</a>
</p>

---

**Transit LS** · Get into a bus, start a shift on one of four city lines or the Dashound coach, and stop beside real bus shelters, open the doors, let riders off and on and leave on time to earn an hourly wage. Or walk to a shelter, wait, and a real bus with an AI driver comes to pick you up.

<table>
<tr><td width="50%"><img src="docs/media/network.svg" alt="network"></td></tr>
</table>

<p align="center"><sub>Rendered from the shipped code and data (no game assets).</sub></p>

## Highlights

- Network read from the game's own map files: 49 shelters plus the LS Transit depot yard, nothing invented
- Driver mode: shelter on the right, door level with it, parallel to the curb, in the served direction
- Timetable with US on-time window (1 min early to 5 min late), recovery time at the terminus, missed-stop detection
- Ride comfort from smoothed acceleration, speed limits by street type, door faults, accidents; pay per game hour with a clean-shift bonus
- Rider mode: wait at a shelter, a real bus spawns out of sight and drives to you, fare charged when seated, ring for your stop
- Dashound intercity coach line from the depot to Paleto Bay, with its own fare and headway

## Status

> [!NOTE]
> **Loaded in game, lightly played.** scripts\TransitLS.log has 11 lines: 3 INIT entries, one driven shift on line 1 (5 stops served, all on time, 1 rider boarded, pay 159 dollars, ended by the player) and 6 shelter geometry diagnostics; no errors. Career file shows 1 shift and 4.9 km. No rider-mode (RIDE) entries. The log carries clock times only, no dates; project files are dated 2026-11-22/23. Bug reports from longer sessions are very welcome.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookV | current build for GTA V Legacy | [link](http://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |

**2. [Download Transit LS](https://github.com/martzloffeyden-hub/GTA-TRANSIT-LS/releases/latest)** (`GTA-TRANSIT-LS-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/TransitLS.dll
scripts/TransitLS.ini
```

**3. Play.** Load story mode and press L (configurable) to driver: open/close the doors. On foot at a shelter: wait for the bus. Rider: board, then ring for the next stop.

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## Controls

| Keys | Action |
|---|---|
| L (configurable) | Driver: open/close the doors. On foot at a shelter: wait for the bus. Rider: board, then ring for the next stop. |
| Ctrl+Alt+L (configurable) | In a bus: start a shift on a line, press again to change line before the first stop, press twice to end the shift. While waiting: change line or stop waiting. Otherwise: show career summary. |

## How it works

TransitRules.cs holds the game-free rules (stop geometry, timetable, punctuality, demand, fares, pay, comfort, career file) and is compiled both into the DLL and into the console tests. TransitScript.cs dispatches each tick to the driver state machine (Duty.cs), the rider flow (Ride.cs) or an idle prompt. The network comes from tools/extract_stops.py, which reads ymap entities (prop_busstop_02/04/05, prop_bus_stop_sign) and bus car generators from the game archives through PyMateria; tools/plan_lines.py orders each line with Held-Karp, and tools/gen_network.py writes src/NetworkData.cs from data/network.json. On the ground, the road node next to a shelter gives the street direction and the served way keeps the shelter on the bus's right; before road nodes stream in, the shelter's own heading is used. Rider-mode buses are created on a road node 200-420 m back along the line and sent with TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| publishes | `TransitLS.OnDuty` | bool | True while the player is on a driving shift, false otherwise (also on shutdown). |

**Player safety.** No hazards: the mod never damages the player. Faults (late, speeding, rough driving, door faults) only lower the score and the pay; nothing is blocked. Riders are spawned as peds and released at the end of the shift or ride.

## Configuration

Everything lives in `scripts/TransitLS.ini` (created by the zip, commented in English, never overwritten by the installer).

| Key | Default | Meaning |
|---|---|---|
| `[General]` `Enabled` | `true` | Master switch for the mod. |
| `[General]` `RequireCorrectSide` | `true` | true: the shelter must be on the bus's right and the bus going the served way; false: being stopped near the shelter is enough. |
| `[General]` `Hud` | `true` | Show the information panel on the right of the screen. |
| `[Keys]` `Action` | `L` | Single key (no modifiers) for doors, waiting/boarding and the stop bell. |
| `[Keys]` `Menu` | `Control+Alt+L` | Key combination to start or end a shift, change line, or stop waiting. |
| `[Pay]` `HourlyWage` | `27.50` | Driver wage in dollars per game hour on duty (clamped 0 to 1000). |
| `[Fares]` `Urban` | `1.75` | City bus fare; charged rounded to whole dollars. |
| `[Fares]` `Coach` | `18.50` | Dashound coach fare; charged rounded to whole dollars. |
| `[Passengers]` `MaxWaitingPerStop` | `5` | Most riders created at a stop (capped at 8). |
| `[Passengers]` `MaxOnBoard` | `12` | Most riders created on board (capped at 15). |
| `[Map]` `StopBlipsOnFoot` | `true` | Show shelter icons within 350 m when on foot. |
| `[Map]` `DepotBlip` | `true` | Show the LS Transit depot icon. |
| `[Vehicles]` `Models` | `bus,coach,airbus,rentalbus,tourbus` | Vehicle models that can run a line. |

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | not yet: GTA.Blip.Create, GTA.Ped.Create, GTA.Ped.CreateRandom, GTA.Vehicle.Create (compile probe against ScriptHookVDotNet Enhanced 3.9.0) |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 239 automated checks in `tests/TransitTests.cs` - Network integrity (49 shelters, depot, valid lines), geometry and shelter sides, stop-fit cases, timetable and punctuality, road limits, demand and headways, fares and pay, ride comfort events, career file round trip and corruption fallback. Rules only: in-game behaviour is not covered.

## Limitations

- In-game behaviour is backed by one driven shift in the log; rider mode has no logged field test
- Several of the 49 shelters sit within a few metres of each other, and 15 are on no line (lines 1-4 cover 34 shelters)
- Shelter side before road nodes stream in comes from the shelter heading and can be wrong on unusual roads
- Rider-mode buses use the AI road network and can get stuck in traffic
- Does not compile against SHVDN Enhanced because of four static Create methods

## Roadmap

- Field-test rider mode and record its results
- Add more lines using the shelters that are on no line
- Port Blip, Ped and Vehicle creation to a form that also compiles on SHVDN Enhanced

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- The project owner asked for a transit mod built on the shelters the game itself places on the map, so every stop has a real prop
- The rules follow US transit practice chosen for the project: doors and shelters on the right, on-time window of 1 min early to 5 min late, 55 mph bus limit, LA Metro style fares
- Consequences instead of blocks: the player can drive however they like and only the score and pay change
- Passenger and ped caps (8 waiting, 15 on board) set with the owner's mid-range laptop in mind (Iris Xe)
- Speed limits reuse the HumanTrafficAI classification so the limit the owner sees on screen matches

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

Transit LS is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
