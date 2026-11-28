# Modern Machinery

Drivable heavy machines for the late game: a tracked **excavator** that digs and a **dump truck** that hauls. Both burn coal, charcoal or coke.

## The machines

**Excavator.** Climb in and drive it like a tank: W and S go forwards and backwards, A and D spin it on the spot. Press **Jump** to dig: each scoop takes up to 6 blocks of soil, gravel, sand, clay, snow or plants from the two blocks in front. It clears anything sticking up above the ground first, then digs one layer deeper with every press, down to 3 blocks below the ground. Hold **Sprint (Ctrl)** while pressing Jump to only level the ground without digging holes. Stone is left alone (a server can allow it in the config).

**Dump truck.** Faster, steers like a truck, and has a bed that holds 24 stacks. Park it within 8 blocks of a working excavator and the dirt goes straight into the bed. Right-click the **back of the truck** to open the bed and move things in or out by hand, or hold **Ctrl** and right-click the truck with a stack to throw it in quickly. Stop and press **Jump** to tip the bed: the whole load is dumped behind the truck.

Both machines climb one-block steps, sink in deep water (don't), and never dig inside land claims you can't build in.

## Fuel

Right-click the **engine** (the hood of the dump truck, or the engine house at the back of the excavator) to open the engine bay. Coal, charcoal or coke in its fuel slot is fed into the tank as the tank empties, and the screen shows how full the tank is. You can also right-click a machine with **coal, charcoal or coke** in your hand to pour it straight in (wood and peat don't burn hot enough). Looking at a machine shows how much fuel it has. Machines burn fuel slowly while idling with a driver, faster while driving, and a little for every scoop. With an empty tank they won't move or work.

## Getting one

Everything is made from steel and iron in the crafting grid:

| Part | Made from |
|---|---|
| Diesel engine | steel plates, steel ingots, rusty gears, an iron chain |
| Hydraulic ram (x2) | 2 steel ingots, 1 leather |
| Crawler track | iron chains, iron plates, a rusty gear |
| Heavy wheel (x2) | leather, an iron plate |
| **Excavator** | engine, 2 hydraulic rams, 2 crawler tracks, steel plates |
| **Dump truck** | engine, a hydraulic ram, 3 heavy wheels, steel plates |

The handbook pages of the excavator and the dump truck explain the controls too.

Right-click the ground with the machine item to set it down. **Sneak + right-click** an empty, parked machine with an empty hand to pick it up again; its fuel stays in it.

## Server settings

`ModConfig/modernmachinery.json` (created on the first start):

| Setting | Default | |
|---|---|---|
| `FuelPerBurnSecond` | 4 | Seconds of running per second of fuel burn time |
| `MinFuelTemperature` | 1000 | Fuels must burn at least this hot (°C) |
| `AllowDiggingStone` | false | Let the excavator dig stone |
| `RequireFuel` | true | Turn off to run machines without fuel |

## Installing

Drop the zip, still zipped, into the `Mods` folder on the server and on every client. Needs Vintage Story 1.22 or newer.
