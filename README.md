# Expedition 33: Clair Obscur - Coop

For those who come after, with your friends!

![](./docs/header_s.jpg)

## How it works

- During battles each player will control their own character, including having to parry and chose actions.
- During exploration, player 1 will have control by default, but any player can take over by pressing START (useful for leveling and choosing equipment for your own characters)

### Playing with friends remotely

The optional [Remote Play companion](RemotePlay/README.md) lets one Windows host run the mod while up to two friends join in their browsers. The host shares the game window and each guest gets a separate Xbox controller slot. Only the host needs the game and the mod.

You can still use [RemotePlayWhatever](https://github.com/m4dEngi/RemotePlayWhatever) for Steam Remote Play Together.

## Installation

Download the latest release and unzip it in the game folder under `..\Expedition 33\Sandfall\Content\Paks\~mods`. 
If the `~mods` folder does not exist, create it.

## Issues

The mod is still in the very early stages, if you experience any issues, please file an issue with an exact description and your save game attached.

### Known Issues

- Press & hold actions in menus (Learn Skill, Upgrade Attributes, Level Weapon) can currently only be controlled by player 1
  - Can also be slightly mitigated by moving the mouse after the held action failed

## For Developers

### Building

- Clone this repository `git clone https://github.com/Kouzukii/expedition33-coop.git --recurse-submodules`
- Download [retoc](https://github.com/trumank/retoc) into the project root folder.
- Extract the game's assets into the `./Export` folder 
  ```
  .\retoc.exe to-legacy "GAMEPATH\Expedition 33\Sandfall\Content\Paks" ".\Export"
  ```
- Start Unreal Engine 5.4 and open `./Sandfall/Sandfall.uproject`
- Package the project with the Shipping configuration under the `./Sandfall` directory (Such that `./Sandfall/Windows/Sandfall/Sandfall.exe` is created)
- Build the mod using `dotnet run --project Expedition33Coop.csproj` (.NET SDK 10 is required)