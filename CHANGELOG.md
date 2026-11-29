# Changelog

All notable changes to Modern Machinery are listed here.

## [1.2.0] - 2026-11-29
### Added
- **Bulldozer.** A tracked dozer. Press Jump to lower the blade, then drive forwards to scrape soil, gravel, sand, snow and plants out of the way and flatten hills. Hold Sprint while pushing to cut one layer below the ground.
- **Front loader.** A wheeled loader with a 6-stack bucket. Jump scoops up dropped items and loose blocks in front of it; Sprint + Jump empties the bucket into a nearby dump truck, or onto the ground. Right-click the bucket to see what's in it.
- **Mobile crane.** Look at a block and press Jump to lift it onto the hook, then look somewhere else and press Jump to set it down, up to 14 blocks away. Blocks are moved exactly as they were. It won't lift liquids, bedrock or blocks that hold things, like chests and doors.
- **Tractor.** Press Jump to lower the plough, then drive to till a 3-wide strip of soil into farmland behind you. Sprint + Jump harvests ripe crops in front of the tractor.
- All four have an engine bay (right-click the engine), climb in like the others, and are crafted from the same engine, rams, tracks and wheels.

 - 2026-11-28
### Added
- **Engine bay.** Right-click the hood of the dump truck, or the engine house at the back of the excavator, to open the engine. Put coal, charcoal or coke in its fuel slot and it is fed into the tank as the tank empties; the screen shows how full the tank is. (Room for engine upgrades later.)
- **Opening the bed.** Right-click the back of the dump truck to open its bed and take things out or put them in by hand.
### Fixed
- **No more jumping back after climbing out.** When you got out after driving, the machine showed up where you had got in and then slid over to where you really left it.
- **Inventory icons are the right way up.** The machine and part icons were drawn upside down.
### Changed
- Trucks from 1.0.x keep their load: it is moved into the new bed inventory the first time they load.

## [1.0.1] - 2026-11-28
### Fixed
- **The excavator keeps digging.** Before, Jump only dug at ground level, so on flat ground the first scoop cleared it and later presses did nothing. Now every press digs one layer deeper once the surface is clear, down to 3 blocks below the ground.
### Changed
- **Digging down no longer needs a key held.** Sprint (Ctrl) + Jump now means "only level the ground": it clears hills without digging holes. (Sneak is the game's climb-out key, so it can't be used for digging.)

## [1.0.0] - 2026-11-28
### Added
- **Excavator.** A tracked digger you drive yourself. Press Jump to scoop up to 6 blocks of soil, gravel, sand, clay, snow or plants in front of it; hold Sprint as well to dig below ground level.
- **Dump truck.** A fast tipper truck with a 24-stack bed. It fills itself when parked next to a working excavator, takes stacks by hand (Ctrl + right-click), and tips its load out behind it when you press Jump.
- **Fuel.** Machines run on coal, charcoal or coke: right-click a machine with fuel to fill the tank. Looking at a machine shows its fuel and load.
- **Crafting.** Diesel engines, hydraulic rams, crawler tracks and heavy wheels, made from steel and iron, then put together into the machines. The handbook explains the controls.
- **Server settings** for fuel use, which fuels count, digging stone and running without fuel.
