# Modern Machinery

Drivable heavy machines for the late game: an **excavator** that digs, a **dump truck** that hauls, a **bulldozer** that levels, a **front loader** that scoops, a **mobile crane** that moves blocks and a **tractor** that ploughs and harvests. They all burn coal, charcoal or coke.

## The machines

**Excavator.** Climb in and drive it like a tank: W and S go forwards and backwards, A and D spin it on the spot. Press **Jump** to dig: each scoop takes up to 6 blocks of soil, gravel, sand, clay, snow or plants from the two blocks in front. It clears anything sticking up above the ground first, then digs one layer deeper with every press, down to 3 blocks below the ground. Hold **Sprint (Ctrl)** while pressing Jump to only level the ground without digging holes. Stone is left alone (a server can allow it in the config).

**Dump truck.** Faster, steers like a truck, and has a bed that holds 24 stacks. Park it within 8 blocks of a working excavator and the dirt goes straight into the bed; what doesn't fit goes into the next truck in range. Right-click the **back of the truck** to open the bed and move things in or out by hand, or hold **Ctrl** and right-click the truck with any stack (coal too) to throw it in quickly. Food in the bed ages like food in a chest. Stop and press **Jump** to tip the bed: the whole load is dumped behind the truck.

**Bulldozer.** Tracked, turns on the spot. Press **Jump** to lower or raise the blade. With the blade down, drive forwards to scrape soil, gravel, sand, snow and plants out of the way at ground level and one block up, which flattens hills. Hold **Sprint (Ctrl)** while pushing to cut one layer below the ground. The dirt goes into a dump truck within 8 blocks, or is dropped in front of the blade.

**Front loader.** Wheeled, with a 6-stack bucket. **Jump** scoops up dropped items and up to 6 loose blocks in front of the bucket. **Sprint + Jump** empties the bucket into a dump truck within 6 blocks, or onto the ground. Right-click the bucket to see what's in it.

**Mobile crane.** Look at a block and press **Jump** to lift it onto the hook. Look where you want it and press **Jump** again to set it down, up to 14 blocks away. The block keeps its exact type and facing. The crane won't lift liquids, bedrock or blocks that hold things (chests, barrels, doors and the like).

**Tractor.** Press **Jump** to lower or raise the plough. With it down, driving tills a strip 3 blocks wide behind you into farmland, just like a hoe, clearing tall grass on top. **Sprint + Jump** harvests the ripe crops in front of the tractor.

All machines climb one-block steps, sink in deep water (don't), and never dig inside land claims you can't build in.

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
| **Bulldozer** | engine, 2 hydraulic rams, 2 crawler tracks, steel plates |
| **Front loader** | engine, 2 hydraulic rams, 2 heavy wheels, steel plates |
| **Mobile crane** | engine, a hydraulic ram, 3 heavy wheels, an iron chain, a steel ingot, a steel plate |
| **Tractor** | engine, 2 heavy wheels, an iron plate |

Each machine's handbook page explains its controls too.

Right-click the ground with the machine item to set it down. **Sneak + right-click** an empty, parked machine with an empty hand to pick it up again; its fuel stays in it.

## Server settings

`ModConfig/modernmachinery.json` (created on the first start):

| Setting | Default | |
|---|---|---|
| `FuelPerBurnSecond` | 4 | Seconds of running per second of fuel burn time |
| `MinFuelTemperature` | 1000 | Fuels must burn at least this hot (°C); players get the new value when they join |
| `AllowDiggingStone` | false | Let the excavator dig stone |
| `RequireFuel` | true | Turn off to run machines without fuel |

## Installing

Drop the zip, still zipped, into the `Mods` folder on the server and on every client. Needs Vintage Story 1.22 or newer.
