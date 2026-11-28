# Changelog

All notable changes to Modern Machinery are listed here.

## [1.0.1] - 2026-11-28
### Fixed
- **The excavator keeps digging.** Before, Jump only dug at ground level, so on flat ground the first scoop cleared it and later presses did nothing. Now every press digs one layer deeper once the surface is clear, down to 3 blocks below the ground.
- **Inventory icons are the right way up.** The machine and part icons were drawn upside down.
### Changed
- **Digging down no longer needs a key held.** Sprint (Ctrl) + Jump now means "only level the ground": it clears hills without digging holes. (Sneak is the game's climb-out key, so it can't be used for digging.)

## [1.0.0] - 2026-11-28
### Added
- **Excavator.** A tracked digger you drive yourself. Press Jump to scoop up to 6 blocks of soil, gravel, sand, clay, snow or plants in front of it; hold Sprint as well to dig below ground level.
- **Dump truck.** A fast tipper truck with a 24-stack bed. It fills itself when parked next to a working excavator, takes stacks by hand (Ctrl + right-click), and tips its load out behind it when you press Jump.
- **Fuel.** Machines run on coal, charcoal or coke: right-click a machine with fuel to fill the tank. Looking at a machine shows its fuel and load.
- **Crafting.** Diesel engines, hydraulic rams, crawler tracks and heavy wheels, made from steel and iron, then put together into the machines. The handbook explains the controls.
- **Server settings** for fuel use, which fuels count, digging stone and running without fuel.
