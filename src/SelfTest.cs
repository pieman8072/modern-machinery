using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ModernMachinery
{
    /// <summary>
    /// Checks the mod against the live game on a real server. Enabled by "SelfTestOnStart" in
    /// ModConfig/modernmachinery.json (CI writes it). Writes ModData/modernmachinery/selftest.txt with one
    /// PASS/FAIL line per check, ending with a DONE line. CI fails the build on any FAIL or a missing DONE.
    /// Driving itself runs on the driver's client, so it can't be tested here; everything the server does is.
    /// </summary>
    public class SelfTest
    {
        private const string M = ModernMachineryModSystem.ModId;
        private readonly ICoreServerAPI sapi;
        private readonly ILogger log;
        private readonly List<string> lines = new List<string>();
        private int passed, failed;
        private bool finished;

        public SelfTest(ICoreServerAPI sapi, ILogger log)
        {
            this.sapi = sapi;
            this.log = log;
        }

        public void Schedule()
        {
            sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                Guard("registry checks", RunRegistryTests);
                StartWorldTests();
                sapi.Event.RegisterCallback(_ =>
                {
                    if (!finished)
                    {
                        Fail("world tests", "did not finish within 120 s");
                        Finish();
                    }
                }, 120000);
            });
        }

        // ---------------- registries ----------------

        private void RunRegistryTests()
        {
            IWorldAccessor world = sapi.World;
            foreach (string code in new[] { "excavator", "dumptruck" })
            {
                EntityProperties type = world.GetEntityType(new AssetLocation(M, code));
                Check($"entity type {code} registered", type != null, "GetEntityType returned null");
                if (type == null) continue;
                Entity e = world.ClassRegistry.CreateEntity(type);
                Check($"entity {code} uses EntityMachine", e is EntityMachine, e?.GetType().FullName ?? "null");
                Check($"entity {code} has the creature carrier (seat) behaviour",
                    type.Server?.BehaviorsAsJsonObj?.Any(b => b["code"].AsString() == "creaturecarrier") == true, "missing");

                Item item = world.GetItem(new AssetLocation(M, code));
                Check($"item {code} registered as ItemMachine", item is ItemMachine, item?.GetType().FullName ?? "null");
                if (item is ItemMachine im)
                {
                    Check($"item {code} places entity {code}", world.GetEntityType(im.EntityCode) == type, im.EntityCode.ToString());
                    Check($"item {code} in the creative inventory", item.CreativeInventoryTabs?.Length > 0, "no tabs");
                }
                Check($"shape for {code} exists",
                    sapi.Assets.Exists(new AssetLocation(M, $"shapes/entity/{code}.json")), "asset missing");
            }
            foreach (string part in new[] { "engine", "hydraulicram", "track", "wheel" })
            {
                Item item = world.GetItem(new AssetLocation(M, part));
                Check($"part {part} registered", item != null && item.Id != 0, "missing");
            }

            // Fuel: coal-grade fuels count, wood doesn't.
            CheckFuel("game:charcoal", true);
            CheckFuel("game:coke", true);
            CheckFuel("game:firewood", false);
            // Coal is the "ore-*coal" / "ore-lignite" / "ore-anthracite" items in vanilla.
            CheckFuel("game:ore-bituminouscoal", true);
            CheckFuel("game:ore-anthracite", true);
            Item lignite = world.GetItem(new AssetLocation("game:ore-lignite"));
            if (lignite != null) Add($"INFO lignite (brown coal) fuel value: {EntityMachine.FuelValue(new ItemStack(lignite))}, burns at {lignite.CombustibleProps?.BurnTemperature}");

            // What the bucket digs.
            CheckDiggable("game:soil-medium-none", true);
            CheckDiggable("game:gravel-granite", true);
            CheckDiggable("game:sand-granite", true);
            CheckDiggable("game:rock-granite", false);
            Check("air is not diggable", !EntityMachine.IsDiggable(world.GetBlock(0)), "");

            CheckRecipes();
            CheckLang();
        }

        private void CheckFuel(string code, bool expected)
        {
            Item it = sapi.World.GetItem(new AssetLocation(code));
            if (it == null) { Fail($"{code} exists (fuel check)", "item missing"); return; }
            float v = EntityMachine.FuelValue(new ItemStack(it));
            Check($"{code} {(expected ? "is" : "is not")} a fuel", (v > 0) == expected, $"fuel value {v}");
        }

        private void CheckDiggable(string code, bool expected)
        {
            Block b = sapi.World.GetBlock(new AssetLocation(code));
            if (b == null || b.Id == 0) { Fail($"{code} exists (dig check)", "block missing"); return; }
            Check($"{code} {(expected ? "is" : "is not")} diggable", EntityMachine.IsDiggable(b) == expected, b.BlockMaterial.ToString());
        }

        private void CheckLang()
        {
            foreach (string k in new[] { "item-excavator", "item-dumptruck", "item-creature-excavator", "handbook-excavator-text",
                         "handbook-dumptruck-text", "nofuel", "help-refuel" })
            {
                string full = M + ":" + k;
                Check($"lang '{k}' translated", Lang.Get(full) != full, "missing");
            }
            string fuel = Lang.Get(M + ":info-fuel", 12, 1800);
            Check("fuel info text", fuel == "Fuel: 12 / 1800 s", $"got '{fuel}'");
        }

        private void CheckRecipes()
        {
            IEnumerable recipes = Member(sapi.World, "GridRecipes") as IEnumerable;
            if (recipes == null)
            {
                foreach (string name in new[] { "RecipeRegistry", "Recipes" })
                {
                    object reg = Member(sapi.World, name) ?? Member(sapi, name);
                    if (Member(reg, "GridRecipes") is IEnumerable r) { recipes = r; break; }
                }
            }
            if (recipes == null) { Fail("crafting recipes loaded", "grid recipe list not found"); return; }
            var outputs = new List<string>();
            int total = 0;
            foreach (object r in recipes)
            {
                total++;
                ItemStack s = FindOutputStack(r);
                string name = Member(r, "Name")?.ToString() ?? "";
                if (s?.Collectible?.Code?.Domain == M || name.StartsWith(M + ":")) outputs.Add(s?.Collectible?.Code?.Path ?? "(unresolved)");
            }
            string[] want = { "engine", "hydraulicram", "track", "wheel", "excavator", "dumptruck" };
            var missing = want.Where(wn => !outputs.Contains(wn)).ToList();
            Check("all 6 crafting recipes loaded with resolved outputs", missing.Count == 0,
                $"missing {string.Join(", ", missing)}; ours: [{string.Join(", ", outputs)}] of {total}");
        }

        private static ItemStack FindOutputStack(object recipe)
        {
            foreach (string outName in new[] { "Output", "Outputs" })
            {
                object output = Member(recipe, outName);
                if (output is IEnumerable list && !(output is string))
                {
                    foreach (object o in list) { output = o; break; }
                }
                foreach (string stackName in new[] { "ResolvedItemstack", "ResolvedItemStack", "Resolved" })
                {
                    if (Member(output, stackName) is ItemStack s) return s;
                }
            }
            return null;
        }

        private static object Member(object obj, string name)
        {
            if (obj == null) return null;
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            for (Type t = obj.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo p = t.GetProperty(name, F);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
                FieldInfo f = t.GetField(name, F);
                if (f != null) return f.GetValue(obj);
            }
            foreach (Type i in obj.GetType().GetInterfaces())
            {
                PropertyInfo p = i.GetProperty(name);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
            }
            return null;
        }

        // ---------------- in the world ----------------

        private void StartWorldTests()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            if (sapi.World.BlockAccessor.GetChunkAtBlockPos(spawn) != null)
            {
                Guard("world setup", SetUpWorld);
                return;
            }
            int cs = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(spawn.X / cs, spawn.Z / cs, new ChunkLoadOptions
            {
                OnLoaded = () => sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (!finished) Guard("world setup", SetUpWorld);
                }, "modernmachinery-selftest")
            });
        }

        private BlockPos floor;
        private EntityMachine excavator, truck, oldTruck;
        private Block soil;

        private void SetUpWorld()
        {
            IWorldAccessor world = sapi.World;
            IBlockAccessor ba = world.BlockAccessor;
            floor = world.DefaultSpawnPosition.AsBlockPos;
            floor.Y = Math.Min(ba.MapSizeY - 20, world.SeaLevel + 60);
            Block granite = world.GetBlock(new AssetLocation("game:rock-granite"));
            soil = world.GetBlock(new AssetLocation("game:soil-medium-none"));
            if (granite == null || soil == null) { Fail("world setup", "granite or soil missing"); Finish(); return; }

            // a 16x16 stone pad with clear air above it
            for (int dx = -8; dx <= 8; dx++)
                for (int dz = -8; dz <= 8; dz++)
                {
                    ba.SetBlock(granite.Id, floor.AddCopy(dx, 0, dz));
                    for (int dy = 1; dy <= 5; dy++) ba.SetBlock(0, floor.AddCopy(dx, dy, dz));
                }
            // six soil blocks two and three blocks in front of the excavator (it faces +z at yaw 0)
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = 2; dz <= 3; dz++)
                    ba.SetBlock(soil.Id, floor.AddCopy(dx, 1, dz));
            // and one under the ground right in front, for digging down
            ba.SetBlock(soil.Id, floor.AddCopy(0, 0, 2));

            excavator = Spawn("excavator", floor.X + 0.5, floor.Y + 1, floor.Z + 0.5);
            truck = Spawn("dumptruck", floor.X + 5.5, floor.Y + 1, floor.Z + 0.5);
            // a truck as saved by 1.0.x, with its load as a plain list of stacks (more than 8 blocks from the excavator)
            var oldTree = new TreeAttribute();
            oldTree.SetInt("count", 2);
            oldTree.SetItemstack("s0", new ItemStack(soil, 20));
            oldTree.SetItemstack("s1", new ItemStack(world.GetItem(new AssetLocation("game:charcoal")), 3));
            oldTruck = Spawn("dumptruck", floor.X - 6.5, floor.Y + 1, floor.Z - 6.5, oldTree);
            Check("excavator spawned", excavator != null, "CreateEntity/SpawnEntity failed");
            Check("dump truck spawned", truck != null, "CreateEntity/SpawnEntity failed");
            if (excavator == null || truck == null || oldTruck == null) { Finish(); return; }

            // let them initialise and settle for a moment
            sapi.Event.RegisterCallback(_ =>
            {
                Guard("world tests", RunWorldTests);
                Finish();
            }, 1500);
        }

        private EntityMachine Spawn(string code, double x, double y, double z, TreeAttribute oldCargo = null)
        {
            EntityProperties type = sapi.World.GetEntityType(new AssetLocation(M, code));
            if (type == null) return null;
            Entity e = sapi.World.ClassRegistry.CreateEntity(type);
            if (!(e is EntityMachine m)) return null;
            m.Pos.SetPos(x, y, z);
            m.Pos.Yaw = 0;
            m.PositionBeforeFalling.Set(x, y, z);
            if (oldCargo != null) m.WatchedAttributes["mmCargo"] = oldCargo;
            sapi.World.SpawnEntity(m);
            return m;
        }

        private void RunWorldTests()
        {
            IWorldAccessor world = sapi.World;
            IBlockAccessor ba = world.BlockAccessor;

            Check("excavator alive and loaded", excavator.Alive && world.GetEntityById(excavator.EntityId) == excavator, excavator.State.ToString());
            Check("excavator settings from JSON", excavator.CanDig && excavator.CargoSlots == 0 && excavator.TurnInPlace && excavator.FuelCapacity == 1800,
                $"canDig={excavator.CanDig} cargo={excavator.CargoSlots} turnInPlace={excavator.TurnInPlace} cap={excavator.FuelCapacity}");
            Check("truck settings from JSON", !truck.CanDig && truck.CargoSlots == 24 && !truck.TurnInPlace,
                $"canDig={truck.CanDig} cargo={truck.CargoSlots} turnInPlace={truck.TurnInPlace}");
            var seats = excavator.GetBehavior<EntityBehaviorSeatable>()?.Seats;
            Check("excavator has one controllable driver seat on DriverAP",
                seats != null && seats.Length == 1 && seats[0].CanControl && seats[0].Config?.APName == "DriverAP",
                seats == null ? "no seats" : string.Join(", ", seats.Select(s => s.Config?.APName + ":" + s.CanControl)));
            Check("a new machine has no fuel", !excavator.HasFuel, $"fuel {excavator.Fuel}");
            Check("a machine sinks (density above water)", excavator.MaterialDensity > 1000, excavator.MaterialDensity.ToString());
            Vec3d f = excavator.Forward;
            Check("yaw 0 faces +z", Math.Abs(f.Z - 1) < 1e-6 && Math.Abs(f.X) < 1e-6, f.ToString());

            // Refuel with charcoal from a slot.
            Item charcoal = world.GetItem(new AssetLocation("game:charcoal"));
            var slot = new DummySlot(new ItemStack(charcoal, 10));
            int used = excavator.Refuel(slot, null);
            Check("refuelling with charcoal fills the tank", excavator.HasFuel && used > 0 && slot.StackSize == 10 - used,
                $"used {used}, left {slot.StackSize}, fuel {excavator.Fuel}");
            var wood = new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:firewood")), 4));
            Check("firewood is refused", excavator.Refuel(wood, null) == 0 && wood.StackSize == 4, $"left {wood.StackSize}");

            // Dig the six soil blocks in front.
            List<BlockPos> targets = excavator.DigTargets(0, 1);
            int soilInReach = targets.Count(p => ba.GetBlock(p).Id == soil.Id);
            Check("the bucket reaches the 6 soil blocks in front", soilInReach == 6,
                $"{soilInReach} soil in {targets.Count} targets: {string.Join(" ", targets.Select(p => (p.X - floor.X) + "," + (p.Y - floor.Y) + "," + (p.Z - floor.Z)))}");
            float fuelBefore = excavator.Fuel;
            int dug = excavator.Dig(null, false);
            int soilLeft = 0;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = 2; dz <= 3; dz++)
                    if (ba.GetBlock(floor.AddCopy(dx, 1, dz)).Id == soil.Id) soilLeft++;
            Check("one scoop digs all 6 soil blocks", dug == 6 && soilLeft == 0, $"dug {dug}, {soilLeft} left");
            Check("digging uses fuel", excavator.Fuel < fuelBefore, $"{fuelBefore} -> {excavator.Fuel}");
            int inTruck = truck.Cargo.Sum(s => s.StackSize);
            Check("dug soil goes into the nearby dump truck", inTruck >= 6 && truck.Cargo.All(s => s.Collectible.Code.Path.StartsWith("soil")),
                $"{inTruck} items: {string.Join(", ", truck.Cargo.Select(s => s.StackSize + "x" + s.Collectible.Code))}");
            // Ctrl (Sprint) + Jump only levels: it never digs below the ground.
            int level = excavator.Dig(null, true);
            Check("Ctrl + Jump on flat ground digs nothing (no holes)", level == 0 && ba.GetBlock(floor.AddCopy(0, 0, 2)).Id == soil.Id,
                $"dug {level}, block below now {ba.GetBlock(floor.AddCopy(0, 0, 2)).Code}");

            // Pressing Jump again goes down a layer: it takes the soil below ground level, never the stone pad.
            int down = excavator.Dig(null, false);
            Check("the next scoop digs below ground level", down == 1 && ba.GetBlock(floor.AddCopy(0, 0, 2)).Id == 0,
                $"dug {down}, block now {ba.GetBlock(floor.AddCopy(0, 0, 2)).Code}");
            Check("digging down leaves the stone", ba.GetBlock(floor.AddCopy(1, 0, 2)).Code.Path == "rock-granite", ba.GetBlock(floor.AddCopy(1, 0, 2)).Code.ToString());
            Check("the scoop reaches 3 layers below ground", excavator.DigLayers(false).Count == 4 && excavator.DigLayers(true).Count == 1,
                $"{excavator.DigLayers(false).Count} / {excavator.DigLayers(true).Count} layers");
            Check("nothing left to dig gives 0", excavator.Dig(null, false) == 0, "dug something on bare stone");

            // Cargo survives being saved and loaded.
            int before = truck.Cargo.Sum(s => s.StackSize);
            truck.SaveCargo();
            truck.LoadCargo();
            Check("truck load survives save and load", truck.Cargo.Sum(s => s.StackSize) == before && before > 0, $"{before} -> {truck.Cargo.Sum(s => s.StackSize)}");

            // Stacks merge; the bed fills up and refuses more.
            Block gravel = world.GetBlock(new AssetLocation("game:gravel-granite"));
            var big = new ItemStack(gravel, 64 * 30);
            int moved = truck.AddToCargo(big);
            Check("the bed takes at most 24 stacks", truck.Cargo.Count == 24 && big.StackSize > 0,
                $"{truck.Cargo.Count} stacks, {moved} moved, {big.StackSize} left over");

            // Tipping the bed empties it behind the truck.
            int dumped = truck.Dump();
            Check("tipping dumps everything", dumped > 0 && truck.Cargo.Count == 0, $"dumped {dumped}, {truck.Cargo.Count} stacks left");
            Vec3d behind = truck.Local(-truck.DumpDistance, 0, 0);
            Entity[] items = world.GetEntitiesAround(behind, 3, 3, e => e is EntityItem);
            Check("dumped items lie behind the truck", items != null && items.Length > 0, $"{items?.Length ?? 0} item entities near {behind}");

            // No fuel, no work.
            excavator.SetFuel(0, forceSync: true);
            Check("an empty tank reads as no fuel", !excavator.HasFuel, $"fuel {excavator.Fuel}");
            string info = excavator.MachineInfoText();
            Check("looking at a machine shows its fuel", info.Contains("Fuel: 0 / 1800 s"), $"got '{info}'");
            Check("looking at a truck shows its load", truck.MachineInfoText().Contains("Load: 0 / 24 stacks"), truck.MachineInfoText());

            // Inventories: engine bay on both, bed only on the truck.
            Check("engine bay has one fuel slot on both machines",
                excavator.EngineInv?.Count == 1 && truck.EngineInv?.Count == 1 && excavator.EngineInv[0] is ItemSlotMachineFuel,
                $"excavator {excavator.EngineInv?.Count}, truck {truck.EngineInv?.Count}");
            Check("only the truck has a bed inventory (24 slots)", excavator.CargoInv == null && truck.CargoInv?.Count == 24,
                $"excavator {(excavator.CargoInv == null ? "none" : excavator.CargoInv.Count.ToString())}, truck {truck.CargoInv?.Count}");
            Check("inventory ids are unique per machine",
                excavator.EngineInv.InventoryID != truck.EngineInv.InventoryID && truck.EngineInv.InventoryID != truck.CargoInv.InventoryID,
                $"{excavator.EngineInv.InventoryID} {truck.EngineInv.InventoryID} {truck.CargoInv.InventoryID}");
            ItemSlotMachineFuel fuelSlot = (ItemSlotMachineFuel)excavator.EngineInv[0];
            Check("the fuel slot takes charcoal", fuelSlot.CanHold(new DummySlot(new ItemStack(charcoal, 1))), "refused");
            Check("the fuel slot refuses firewood", !fuelSlot.CanHold(new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:firewood")), 1))), "accepted");
            Check("the fuel slot refuses soil", !fuelSlot.CanHold(new DummySlot(new ItemStack(soil, 1))), "accepted");
            fuelSlot.Itemstack = new ItemStack(charcoal, 64);
            fuelSlot.MarkDirty();
            int fed = excavator.FeedFromFuelSlot();
            Check("fuel in the engine bay is fed into the tank", fed > 0 && excavator.HasFuel && fuelSlot.StackSize == 64 - fed,
                $"fed {fed}, tank {excavator.Fuel}, slot {fuelSlot.StackSize}");
            Check("the tank is not overfilled from the slot", excavator.Fuel <= excavator.FuelCapacity && excavator.FeedFromFuelSlot() == 0,
                $"tank {excavator.Fuel} / {excavator.FuelCapacity}");
            Check("the engine bay contents are saved", excavator.WatchedAttributes[EntityMachine.EngineInvKey] != null, "no mmEngineInv attribute");

            Check("selection boxes for the engine and the bed are configured",
                SelBoxes("excavator").SequenceEqual(new[] { EntityMachine.EngineAP })
                && SelBoxes("dumptruck").SequenceEqual(new[] { EntityMachine.EngineAP, EntityMachine.CargoAP }),
                $"excavator [{string.Join(",", SelBoxes("excavator"))}], truck [{string.Join(",", SelBoxes("dumptruck"))}]");

            // A truck saved by 1.0.x (load as a plain list) gets its load moved into the bed inventory.
            EntityMachine old = oldTruck;
            int migrated = old.Cargo.Sum(st => st.StackSize);
            Check("a 1.0.x truck load is moved into the bed", migrated == 23 && !old.WatchedAttributes.HasAttribute("mmCargo"),
                $"{migrated} items, old attribute {(old.WatchedAttributes.HasAttribute("mmCargo") ? "still there" : "gone")}");

            // Clean up.
            old.Die(EnumDespawnReason.Removed);
            excavator.Die(EnumDespawnReason.Removed);
            truck.Die(EnumDespawnReason.Removed);
        }

        private string[] SelBoxes(string code)
        {
            EntityProperties type = sapi.World.GetEntityType(new AssetLocation(M, code));
            JsonObject cfg = type?.Server?.BehaviorsAsJsonObj?.FirstOrDefault(b => b["code"].AsString() == "selectionboxes");
            return cfg?["selectionBoxes"].AsArray<string>(new string[0]) ?? new string[0];
        }

        // ---------------- reporting ----------------

        private void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Fail(what, "exception: " + e); }
        }

        private void Check(string name, bool ok, string detail)
        {
            if (ok) Pass(name); else Fail(name, detail);
        }

        private void Pass(string name)
        {
            passed++;
            Add("PASS " + name);
        }

        private void Fail(string name, string detail)
        {
            failed++;
            Add($"FAIL {name}: {detail}");
        }

        private void Add(string line)
        {
            lines.Add(line);
            log.Notification("[selftest] " + line);
        }

        private void Finish()
        {
            if (finished) return;
            finished = true;
            Add($"DONE {passed} passed, {failed} failed (game {GameVersion.OverallVersion})");
            try
            {
                string dir = Path.Combine(GamePaths.DataPath, "ModData", M);
                Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "selftest.txt"), lines);
            }
            catch (Exception e)
            {
                log.Error("[selftest] could not write selftest.txt: {0}", e);
            }
        }
    }
}
