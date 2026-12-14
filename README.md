# Space Animals Trainer: a Star Fox PC recomp trainer

A small single-player trainer for **Star Fox** (Nintendo Switch 2) running as the
[SpaceAnimalsRecomp](https://github.com/SerenityG4K/SpaceAnimalsRecomp) PC build, written in C# (WinForms).
It reads and writes the memory of the running game. It never modifies game files.

This repository contains only the trainer's source code. It includes **no game code, assets,
keys, firmware or save data**, and it does not provide or help you obtain any of them.

## Requirements

| Item | Required |
| --- | --- |
| Operating system | Windows 10 or 11, 64-bit |
| .NET Framework | 4.x (already part of Windows) |
| Game build | [SpaceAnimalsRecomp](https://github.com/SerenityG4K/SpaceAnimalsRecomp) for Windows (tested with v1.2.0), running as `recomp_main.exe` |
| Game version | Star Fox (Nintendo Switch 2), update 2.0.0 |

Not supported: the Linux build, emulators, consoles, and other game versions.
Newer recomp releases may work, but a change in memory locations can break cheats.

## Prerequisites

1. Your own legally obtained copy of Star Fox for Nintendo Switch 2.
2. SpaceAnimalsRecomp, obtained and set up separately. It is not part of this repository
   and no support for setting it up is given here.
3. The game starts and plays correctly without the trainer.

## Download

Get `space_animals_trainer.exe` from the
[Releases page](https://github.com/sneseric/space_animals_trainer/releases/latest).
No installer is needed. To build it yourself instead, follow the steps below.

## Build from source

`build.bat` uses the C# compiler that ships with Windows, so no Visual Studio or .NET SDK is needed.

1. Get the source, either way:
   - **Code > Download ZIP** on this page, then extract it, or
   - `git clone https://github.com/sneseric/space_animals_trainer.git`
2. Open Command Prompt in the source folder.
3. Run `build.bat`.
4. When it prints `Built ...`, run `bin\space_animals_trainer.exe`.

To rebuild after changing `space_animals_trainer.cs`, close the trainer and run `build.bat` again.

You can also open `space_animals_trainer.sln` in JetBrains Rider or Visual Studio and build it there.
This needs the .NET Framework 4.8 developer (targeting) pack. The output also goes to `bin\`.

## Usage

1. Start the game.
2. Run `space_animals_trainer.exe`. It shows "Game detected" when it finds the game.
3. Enter a level, then tick the cheats you want. Untick to turn one off.

Ticked boxes are saved to `space_animals_trainer.ini` next to the program.
If a second monitor is present, the window opens there.

| Option | Effect |
| --- | --- |
| Infinite health | Health is refilled right after a hit |
| Hyper laser | Keeps the laser at its top level |
| Infinite lives | Holds lives at 99 |
| Infinite bombs | Holds bombs at 9 |
| Infinite G-Diffuser | The boost/brake gauge does not run out |
| Freeze Fichina Bomb Timer | Stops the countdown once it is running |
| Teammates take no damage | Keeps your wingmen's health full |
| Wings never break | Keeps wing health full |
| One-hit Copperhead missiles | Missiles fall to one hit |
| One-hit Star Wolf | Rival fighters fall to one hit |
| One-hit Andross | Final boss parts fall to one hit |
| Slow motion | Runs the whole game at 50% speed |

You can also click the health number or the hit counter, type a value and press Enter.

## Troubleshooting

- **"Waiting for the game..."**: the game process `recomp_main.exe` is not running.
- **"Cannot open the game process."**: run the trainer with the same user rights as the game.
- **Slow motion shows "searching..."**: the first search after a game launch takes a few seconds.

## Disclaimer

Unofficial fan-made tool for offline single-player use. Not affiliated with, endorsed by or
sponsored by Nintendo or by the authors of SpaceAnimalsRecomp. All trademarks and game names
belong to their respective owners (Star Fox is © Nintendo) and are used only to describe compatibility. Use at your own risk.

## License

[MIT](LICENSE). It covers this trainer's code only, not the game or SpaceAnimalsRecomp.
