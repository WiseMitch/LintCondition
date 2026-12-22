# Lint Condition

A 3D stealth heist game in C#. You are a living dust bunny loose in an antique shop after closing. Climb the furniture, stick loot to your fluff, and get it down the floor vent before the robot vacuum finds you or the shop opens.

## Run it

1. Install the [.NET SDK](https://dotnet.microsoft.com/download), version 8 or newer.
2. In this folder, run:

```
dotnet run -c Release
```

The first run downloads one package, Raylib-cs. It needs a graphics card with OpenGL 3.3.

## Controls

| Action | Player 1 | Player 2 | Gamepad |
|---|---|---|---|
| Move | WASD | Arrow keys | Left stick |
| Look | Mouse | `,` and `.` | Right stick |
| Jump, hold to climb | Space | Right Shift | A |
| Grab, hold to leave | E or left click | Enter | X |
| Toss loot | Q or right click | Backspace | Y or RB |
| Sprint | Left Shift | Right Ctrl | LB or RT |
| Creep | Left Ctrl or C | `/` | B or LT |

Esc pauses, F11 toggles full screen. In co-op, one gamepad goes to player 2; two gamepads give one to each player.

## Code map

| File | What it does |
|---|---|
| `src/Level.cs` | Random shop layouts, collision, line of sight, pathfinding |
| `src/World.cs` | Player movement, vacuum and duster AI, loot, rules, loot list, upgrades |
| `src/Meshes.cs` | Builds every model from code |
| `src/Renderer.cs` | Shader, shadows, characters |
| `src/Audio.cs` | Synthesised sound effects and music |
| `src/Game.cs` | Menus, input, camera, HUD, saving |
| `src/SelfTest.cs` | `dotnet run -- --selftest` checks that all loot can be reached |

Easy things to tweak: `NightLength` and `Quota` in the `World` class, vacuum speeds in `Vacuum.Update`, and the `Catalogue` list to add loot.
