# Lint Condition

A 3D stealth heist game in C#. You are a living dust bunny breaking into an antique dealer's house at night. Start in the front garden, which wraps right round the house, and get in through the letterbox, the open front window, a side window above the wheelie bin, or the cat flap in the back door. Then sneak from room to room. Climb the furniture, stick loot to your fluff, and get it down the floor vent before the robot vacuum finds you or morning comes.

**Static and stamina.** You climb by static cling: hold jump while pushing into anything vertical. Clinging uses up the **Static** bar, twice as fast if you're carrying enough to be slowed, and it doesn't refill by itself. Build it back up by sprinting along the ground. It charges faster on rugs, carpet and upholstery, and the bar crackles while it charges. When it's full you hear a zing. Sprinting uses the **Stamina** bar, which refills on its own a moment after you stop. Run it dry and you're winded, unable to sprint until it's back over a third. Carrying enough to be slowed, you get your breath back half as fast. A full stamina bar is roughly a full charge of static. Sprinting is loud, though, so charging up has a price: pick a quiet patch of carpet away from the vacuum.

You see the house through the dust bunny's own eyes (first person): look with the mouse, and the crosshair turns gold over loot you can grab.

Each night builds a new house: 6 rooms on night 1, up to 15 later. Rooms are joined by doorways and each is decorated and furnished like a real room (Parlour, Library, Music Room, Study, Conservatory, Billiard Room and more). A feature piece such as a fireplace, piano or bed sits on the main wall, other furniture lines the walls, and the middle holds a group like a dining table with chairs, a coffee table with seating, a desk or a billiard table. Nothing tall ever stands in front of a window or painting: tall pieces go elsewhere along the wall, and a room's fireplace or other feature piece takes the place of a painting rather than covering it. Nights last 7 minutes, and every night is harder than the last. Vacuums go from 2 on nights 1-2 up to 6 from night 9, one more every two nights. Feather-duster drones start at 1 on night 2 and climb the same way to 6 by night 11. Vacuums, the maid or guard, and the cat spot you 8% faster each night, up to 2.2 times as fast, and they move a little quicker too. Their top chase speed is capped below a sprinting bunny's, so you can always outrun them. The quota rises from 28% of the loot on night 1 to 72% by night 11. The heist screen shows the night's security before you pick. The amount of loot is a solo share per player: on your own it's 19 pieces on night 1, rising by 2 a night. Two players get twice that and each extra player adds another share, up to as many display spots as the level has. The quota is the same fraction of the haul however many of you there are. There's one cat on a solo night. In a party there's one cat per two players, rounded down: two or three players get one cat, four get two. A pair of cats start in different areas, one indoors and one out, with different coats.

There's also a **museum heist**: after choosing solo or co-op and the night, a second menu asks whether to rob the house or the museum. It plays at your current night's difficulty, but never easier than night 4. Winning adds the haul to your savings without moving you on a night, so it's a way to earn extra cash for upgrades. You break in from the plaza through the mail slot in the staff door, climb the stone urn to an open window, or go round the side courtyard and loading yard: a side window over a stack of packing crates, and a gap under the loading-bay shutter. Inside are marble-floored galleries joined by grand archways: the Entrance Hall, Egyptian Gallery, Sculpture Hall, Gem Room, Armoury, Natural History and more. Exhibits include plinths with artefacts, statues you can climb, suits of armour, a sarcophagus, gallery benches and a dinosaur skeleton you can walk up by its tail. Museum loot is worth more (golden scarabs, death masks, a little crown), and security is tighter: one extra vacuum and at least three feather dusters.

Between nights, spend your savings in the **workshop**. There are five upgrades: Static Charge (cling longer), Extra Fluff (carry more), Felt Feet (quieter steps), Tailwind (faster) and Spare Lint (an extra life). Each has three levels, and each level costs more than the last: 1x, 3x, then 6x the base price ($130-$240). Upgrades belong to one bunny. In split-screen, the workshop has a switch (or press Tab) to buy for player 1 or player 2 from your shared savings. Online, everyone buys their own on their own computer. Lives are shared: every level of Spare Lint that anyone owns adds one to the team.

Someone is also on night duty. In a house it's a **maid** with a feather duster; in the museum, a **security guard** with a baton and a torch. They sweep the whole building, always heading for the room they checked least recently, and stop in each one to dust or shine the torch around. You can hear their footsteps coming. They also tidy up: any loot they see lying out of place, tossed as a distraction, dropped or shaken loose, they pick up and carry back to where it was on display (the guard clips his torch to his belt to do it). Loot up on a high shelf or under furniture is out of their reach.

They also notice when something is missing from its spot. An empty space on display, whether you're carrying the piece, have stashed it or dropped it elsewhere, makes them stop and come for a close look round, and a message tells you they've noticed. Each gap makes them warier: they spot you a little faster and walk their rounds a little quicker. Every third gap (the third, sixth, ninth and so on) they raise the alarm again, and every vacuum comes to search that spot. The HUD shows how many gaps they've found, how many alarms they've raised and when the next one will go off. They notice gaps anywhere in the room they're in, and through display-case glass. From other rooms they only notice gaps ahead of them, and not as far away. They see much further than a vacuum and spot you just as easily up on a shelf, but they walk round furniture rather than under it, and they ignore you on the vent. Get within arm's reach and they wind up a swing. The maid's duster and the guard's baton both knock you flying, and the racket brings the vacuums. The maid or guard is the only one who can call the vacuums in: a feather duster's swat or the cat's meow won't, though a vacuum still hears your own footsteps and thuds.

**Getting hit.** Everything except the vacuums (the maid or guard, the feather dusters and the cat) plays by the same rule. If you're carrying anything, a hit knocks you flying and you drop the lot, all of it, scattered round you for the maid or guard to tidy away. You get a second and a half to scramble before another hit counts. Get hit again with empty paws and it costs a life, just like being hoovered up. So a full load is also your armour: once you've been knocked clean, play it safe until you've picked something up again.

**The trash can.** Every level has a dustbin out front, in the garden or on the museum plaza, well away from the door and the open window. Lose a life and you're emptied out with the rest of the dust: you come back beside the trash can, outside, and have to break in again. (You used to come back at the floor vent.)

**Jamming the vacuums.** A vacuum that runs over loot lying on the floor hoovers it up and chokes on it: it stalls in a puff of dust with the piece sticking out of the top, and can't see or catch anyone. The maid or guard drops what they're doing (unless they're chasing you or putting something back) and comes to fix it, kneeling beside it for a few seconds. Out pops the piece, the vacuum reboots, and they carry the piece back to its display spot. So a tossed antique can take a vacuum out of the game for a while, and lure the maid or guard across the house, but you lose the piece unless you grab it first. If nobody can get to it, a vacuum clears itself after a minute and a half.

There's also a **cat** (the museum keeps one too), and it doesn't care whether you're indoors or out. It starts the night napping somewhere in the house or garden and makes its rounds of the whole map, every room plus the front garden, both sides and the back. It always heads for the area it checked longest ago, and slips between the house and garden through the cat flap or under the loading-bay shutter. It walks under tables and sees well in the dark, especially anything that moves, so creeping helps. When it spots you it drops into a crouch and stalks, then charges and pounces. A hit sends you tumbling. Afterwards it sits down for a smug wash and ignores you for a few seconds. Climbing out of reach doesn't shake it off: it bounds up after you, chair to table to shelf, padding along the tops and pouncing from there, then hops back down when you do. Only somewhere with nothing within a cat's leap, or too narrow to land on, leaves it sat underneath yowling. Every meow, whether it's spotted you, is yowling up at you or has just pounced, calls the maid or guard from anywhere in the house to come and look. If the cat's out in the garden, they come to the nearest spot indoors. It never brings the vacuums, but the maid or guard turning up can, so a cat that's found you is worth getting away from fast.

**Crawling under furniture:** creep crouches you low enough to crawl under chairs, sofas, armchairs and museum benches. Standing, you don't fit. Under there the maid's duster, the guard's baton, the feather duster and the cat's paws all miss. The **robot vacuums** are another matter: they're low enough to drive under sofas, armchairs, benches and tables, and will hoover you up there just like anywhere else. Only chairs are too narrow between the legs for them, so a chair is the one truly safe hiding place. Ride a vacuum under a sofa and you're scraped off its back. The cat sits outside yowling instead, which still fetches the maid or guard. Let go of creep while you're under something and you stay crouched until you've crawled back out into the open. Crouching is also slow and quiet, as creeping always was.

## Run it

1. Install the [.NET SDK](https://dotnet.microsoft.com/download), version 8 or newer.
2. In this folder, run:

```
dotnet run -c Release
```

The first run downloads one package, Raylib-cs. It needs a graphics card with OpenGL 3.3.

## Online co-op (up to 4 players)

Choose **Online co-op** on the title screen. One player hosts and their PC runs the game; everyone else joins from their own PC and plays full screen with player 1's controls (or a gamepad).

- **Hosting:** pick a room name and a password of at least 8 characters, then open the room. The lobby shows your local network addresses and a join link like `lint://192.168.0.15:27015/Attic%20Heist`. "Copy the join link" puts it on the clipboard. The link never contains the password: tell your friends that another way. Start a house night or the museum when everyone's in. Windows may ask whether to let the game through the firewall the first time you host. Allow it on private networks.
- **A separate run:** online play has its own progress, kept apart from solo and split-screen. It starts on night 1 with no savings and no upgrades. Each room you host picks up from your online run's night, and the haul each player earns online goes to their online savings, to spend on their online upgrades. The online menu shows where your online run is and can start it over from night 1. Starting over from the title screen only resets the solo run.
- **Joining:** paste the join link (Ctrl+V) or type the host's address, then the room name and password.
- **Names:** both the host and join forms have a "Your name" box (up to 16 characters, remembered for next time). During a night, a friend's name shows in small text over their bunny while you're looking at them, if no wall is in the way and they're within 30 metres. Anyone without a name shows as "Player 2" and so on. The host's lobby lists everyone by name.
- **Over the internet:** when you open a room, the game asks your router to forward the port to your PC (UPnP), and the lobby shows your public address and puts it in the join link. Most home routers allow this. If yours doesn't, the lobby says so: forward TCP port 27015 (or whichever port you chose) to your PC in the router's settings by hand. On the same network, the home address in the lobby just works. To check hosting on your network, run `LintCondition.exe --nettest`: it opens a room, has the router forward the port, and tries joining through both addresses.
- **Security:** each connection does a fresh elliptic-curve key exchange (ECDH P-256), mixed with a key stretched from the room name and password (PBKDF2-SHA256, 150,000 rounds, salted by the host). Both sides prove they know the password before anything else is sent, and the password itself never crosses the network. Everything after that is encrypted and authenticated with AES-256-GCM, so a message that has been read, altered, replayed or reordered gets the connection dropped. Wrong guesses are slowed down, and after five in a minute that address is locked out for a minute. Someone who can pose as the host could still try to guess a weak password offline, so pick a strong one.
- **How it plays:** the host's game is the only one that simulates the night. Guests send their controls 60 times a second and get back what changed, about 40 KB/s each. Looking around is instant, but on a slow connection your bunny's movement lags by the round trip. Pausing doesn't stop the night. If a guest drops out, their bunny is out for the night and anything they were carrying falls where they stood. If the host leaves, the night ends for everyone. New players can join between nights. Each player banks the night's haul in their own savings and buys their own upgrades: guests can visit the workshop from the lobby or the results screen, and their bunny gets what they bought.

## Controls

| Action | Player 1 | Player 2 | Gamepad |
|---|---|---|---|
| Move | WASD | Arrow keys | Left stick |
| Look | Mouse | `,` and `.` | Right stick |
| Jump, hold to climb | Space | Right Shift | A |
| Grab, hold to leave | E or left click | Enter | X |
| Toss loot | Q or right click | Backspace | Y or RB |
| Sprint | Left Shift | Right Ctrl | LB or RT |
| Creep / crouch | Left Ctrl or C | `/` | B or LT |

Esc pauses, F11 toggles full screen. In co-op, one gamepad goes to player 2; two gamepads give one to each player.

## Code map

| File | What it does |
|---|---|
| `src/Level.cs` | Random house layouts (garden, entry points, rooms, doorways), collision, line of sight, pathfinding |
| `src/World.cs` | Player movement, vacuum and duster AI, loot, rules, loot list, upgrades |
| `src/Meshes.cs` | Builds every model from code |
| `src/Renderer.cs` | Shader, shadows, characters |
| `src/Audio.cs` | Synthesised sound effects and music |
| `src/Game.cs` | Menus, input, camera, HUD, saving, online screens |
| `src/Net.cs` | Online play: the encrypted link, the host and guest sessions, and world snapshots |
| `src/SelfTest.cs` | `dotnet run -- --selftest` checks that all loot can be reached |

Easy things to tweak: `NightLength` and `Quota` in the `World` class, vacuum speeds in `Vacuum.Update`, and the `Catalogue` list to add loot.
