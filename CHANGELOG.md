# Changelog

All notable changes to Modern Machinery are listed here.

## [1.7.2] - 2026-12-27
### Fixed
- **Machines leave reinforced and locked blocks alone.** The crane could lift a reinforced block straight off, and the excavator, bulldozer and loader got the material out of a reinforced block without breaking it.
- The same for blocks another mod protects: if a block doesn't break, the machine gets nothing from it.
- **Reeds, saplings, vines and some other plants no longer come out double.** The machine loaded their items and the game dropped the same items on the ground as well. Taking the snow off a snowy plant no longer gives the plant's items either.
- **A machine stops when its driver loses the connection.** It went on burning fuel and driving with the last keys held, nobody else could get in, and the driver could have trouble joining again. After you come back, climb in again and drive on.
- **A lowered blade or plough looks lowered** after climbing out and in again. It looked raised but went on working.
- **Food in the truck and in the loader's bucket keeps its age.** A fresh harvest no longer turns old, or old food fresh, by landing on another stack: food of nearly the same age is mixed and averaged, the rest gets a stack of its own. Food in the bed now also spoils with time, like in a chest.
- **Ctrl + right-click loads any stack,** coal and charcoal too, and also on the back of the truck and on the loader's bucket. (A plain right-click with coal still refuels.)
- **Dirt goes into the next truck** when the nearest one has no room for it, instead of onto the ground.
- **Nothing gets lost in a machine that is taken away.** If somebody picks up a truck while you have its bed or engine open, the screen closes and it takes no more items.
- With a lower `MinFuelTemperature` on a server, refuelling with firewood no longer puts you in the seat on your own screen only.
- The crane can set a block down again where version 1.7.1 had carried off a reinforced one.
- The tractor no longer clears the plants on soil that can't be ploughed.
- A typing mistake in `ModConfig/modernmachinery.json` no longer makes the mod overwrite the whole file with the defaults.

## [1.7.1] - 2026-12-14
### Fixed
- Ctrl + right-clicking the dump truck or front loader with planks or a bucket of dye throws them in again, like any other stack, instead of changing the wood or the paint. (Plain right-click still changes the wood or paint.)

## [1.7.0] - 2026-12-14
### Added
- **Two looks to choose from.** Open a machine's engine bay (right-click the hood) and press **Change look** to switch that machine between the **pixel-art** textures and new **realistic** ones (grimy worn paint, darker steel, deep tyre tread and heavier rust). Dye colours and wood work with both looks, and a machine keeps its look when you pick it up.

## [1.6.0] - 2026-12-14
### Added
- **Repaint your machines.** Right-click a machine with a bucket or jug of dye to paint it that colour; it uses 1 litre. All 11 dye colours work: yellow, orange, red, green, blue, woad blue, purple, pink, white, grey and black.
- **Choose the wood.** Right-click a machine with 2 planks to redo its seat and wooden parts in that wood (oak, acacia, aged, bald cypress, birch, ebony, kapok, larch, maple, pine, purpleheart, redwood or walnut).
- A machine keeps its paint and wood when you pick it up and put it down again, and looking at it (or at the item) shows them.

### Changed
- The wooden parts now use the game's own oak planks texture.

## [1.5.0] - 2026-12-14
### Changed
- **Proper paintwork.** All six machines now wear weathered construction-yellow paint instead of plain brown, with faded patches, a few chips and scratches, a rust run and grime low down. Frames and parts are dark gunmetal with scuffs and bolt heads, tyres and tracks have a chevron tread, seats are wooden planks, and the lamps glow.
- **A proper front on the front loader.** Its lift arms now pivot on a tower in front of the cab and slope down to the back of the bucket, with lift and tilt cylinders that line up, and the bucket has a real shape (floor, tall back, stepped sides, top lip, teeth). The whole arm-and-bucket assembly swings up when it scoops, instead of the bucket floating away from the arms.

## [1.4.0] - 2026-12-14
### Changed
- **The whole fleet now has the vintage look of the bulldozer.** The excavator, dump truck, front loader, mobile crane and tractor are rebuilt in the same style and colours: crawler tracks with grousers and road wheels, chunky tyres with hubs, louvred hoods with radiator grilles, roll-over frames with canopies and work lamps, wooden seats and levers, exhaust stacks with rain flaps, and patches of rust. Each machine's seat, engine click zone and exhaust smoke are fitted to its new model.
- **Clear view from the bulldozer's seat.** The bulldozer's windscreen pane is left out (its frame stays), because it sat right in front of the driver's eyes and blocked the view.

## [1.3.0] - 2026-12-14
### Changed
- **New bulldozer model.** The bulldozer now has a detailed vintage look: crawler tracks with road wheels, a louvred engine hood with a radiator grille, an open cab with a roll-over frame and canopy, a curved blade on push arms that lowers to the ground when you press Jump, and a ripper at the back. Its size, seat, engine click zone and exhaust are fitted to the new model.

## [1.2.3] - 2026-12-09
### Fixed
- **Holding Jump no longer flips the bulldozer blade or tractor plough up and down.** It now switches once per press. Digging, scooping and harvesting still repeat while you hold it.
- **Holding Jump on the crane no longer puts the block straight back.** The crane picks up or sets down once per press.
- **The loader's bucket stops moving when you climb out** in the middle of a scoop. It kept repeating the scoop animation.
- **"Refuelled" and "Loaded" messages are shown as normal notices** instead of red error messages.

## [1.2.2] - 2026-11-30
### Added
- **Modern Machinery creative tab.** All the machines and parts now have their own tab in the creative inventory (they're still in the General tab too).

## [1.2.1] - 2026-11-29
### Fixed
- **The tractor works from farmland.** Standing on farmland (or a slab or path) it reached one row too low, so it couldn't harvest the crops it was driving through or plough next to them. The same fix applies to every machine's digging and to climbing steps from farmland.
- **The loader's bucket is as wide on the right as on the left.** It missed a column of blocks on one side.
- **Machines no longer dig up piles and containers.** Blocks that hold things (items placed on the ground, baskets and the like) are left alone instead of being broken with their contents lost.
- **The crane won't drop a block onto a player, an animal or a machine,** and won't lift one part of a multi-block structure.
- **A crane destroyed with a block on its hook drops that block** as a normal item. A crane can't be picked up while it is holding a block.
- **No duplicate machines** when a machine is picked up by two clicks at the same moment.
- **Exhaust smoke comes out of the right machine** when several are running at once.
- The engine and bed screens and the server now agree on how far away you can use them (8 blocks).

 - 2026-11-29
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
