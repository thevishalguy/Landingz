# Landingz

Landingz is a 3D flight simulator for Windows, built around emergency landings and gate-to-gate airline flights.

## Play

Download [`dist/Landingz.exe`](https://github.com/thevishalguy/Landingz/raw/main/dist/Landingz.exe) and run it. There is nothing to install. It needs 64-bit Windows 10 or 11.

The exe is not signed, so Windows may show a warning the first time. Progress is saved in `save_data.json` next to the exe.

## Features

- **Five aircraft:** Boeing 747-400, 777-200LR and 787-9, Airbus A350-900 and A380-800, with moving flaps, slats, airbrakes, ailerons, elevators, rudder and landing gear.
- **Campaign:** 5 training flights and 25 emergencies, such as engine fire, dead stick, stuck gear, wind shear and volcanic ash.
- **World routes:** more than 60 airports, trips with several stops, fuel planning, timetables and time compression up to x480.
- **Gate to gate:** boarding, pushback, engine start, manual taxi, take-off, landing and parking.
- **Cockpit alarms:** separate Boeing and Airbus sounds, spoken ground proximity warnings, and warning and caution lights.
- **Radio and cabin:** air traffic control calls and passengers who react to how you fly.
- **Help when you want it:** landing assist, auto-pilot and on-screen hints.

## Controls

| Key | Action |
| --- | --- |
| S or Down / W or Up | Nose up / nose down |
| A D or Left Right | Roll |
| Q E | Rudder, and nose wheel on the ground |
| , . | Rudder trim |
| Shift / Ctrl | Throttle up / down |
| F | Flaps 0, 15, 30 |
| G | Landing gear |
| B | Airbrakes |
| Space (hold) | Wheel brakes |
| R (hold) | Reverse thrust, on the ground |
| 1 | Pull the fire handle |
| 2 | Auxiliary hydraulic pump |
| 3 | Restart engines in the air |
| 4 | Gravity gear drop |
| 5 6 7 8 | Start or stop engines 1 to 4 |
| 9 | Silence an alarm |
| L / P | Landing assist / auto-pilot |
| N / X | Fly the route / time compression, on world routes |
| T | Answer air traffic control |
| Enter | Call the tug at the gate |
| C / Right mouse | Change camera / look around |
| M | Route map |
| V / K / H | Sound / on-screen keys / help |
| Esc / F11 | Pause / full screen |

### First flight from the gate

1. Wait for boarding to finish, then press **Enter** to push back.
2. Once the jet bridge is clear, start the engines with **5** to **8**. Each takes about 26 seconds.
3. Follow the green lights with **Q** and **E**, using a little throttle.
4. Set flaps 15 with **F**, line up and hold **Shift** for full throttle.
5. After landing, taxi to the gate and stop the engines to finish the flight.


## Build

You need the .NET SDK 8 or newer, and either Visual Studio with C++ or MinGW-w64. Then run:

```bat
build_win64.bat
```

The result is `dist\Landingz.exe`. The first build downloads [Raylib-cs](https://github.com/raylib-cs/raylib-cs) from NuGet.

### Tests

The game has built-in tests that run without a window. The exit code is the number of failures.

```bat
dist\Landingz.exe --selftest
```

Add a name to run one suite: `alarms`, `assist`, `auto`, `engines`, `finals`, `ground`, `manual`, `missions`, `nav`, `routes`, `sound`, `surprise` or `trips`.

## Project layout

| Folder | Contents |
| --- | --- |
| `src/c`, `src/cpp` | Flight physics, built as `FlightCore.dll` |
| `src/csharp` | The game: graphics, sound, displays, airports, missions and tests |
| `src/csharp/models` | Aircraft models in the game's own format |
| `tools` | Python scripts that convert 3D models; the source models are not included |
| `dist` | The ready-to-run game |

## License

The code is under the [Boost Software License 1.0](LICENSE). The aircraft models are converted from third-party 3D models and remain subject to their creators' terms. Aircraft and airline names and logos belong to their owners, and this project is not affiliated with them.

Landingz is a game. Do not use it for real flight training or navigation.
