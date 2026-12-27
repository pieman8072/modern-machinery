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
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ModernMachinery
{
    /// <summary>
    /// Checks the mod against the live game on a real server. Enabled by "SelfTestOnStart" in
    /// ModConfig/modernmachinery.json (CI writes it). Writes ModData/modernmachinery/selftest.txt with one
    /// PASS/FAIL line per check, ending with a DONE line. CI fails the build on any FAIL or a missing DONE.
    /// Driving itself runs on the driver's client, so it can't be tested here; everything the server does is.
    /// </summary>
    public partial class SelfTest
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
            foreach (string code in new[] { "excavator", "dumptruck", "bulldozer", "loader", "crane", "tractor" })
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
            // Everything is in the mod's own creative tab, and the tab has a name.
            var allItems = world.Items.Where(i => i?.Code?.Domain == M).ToList();
            var notInTab = allItems.Where(i => i.CreativeInventoryTabs == null || !i.CreativeInventoryTabs.Contains(M)).Select(i => i.Code.Path).ToList();
            Check($"all {allItems.Count} items are in the Modern Machinery creative tab", allItems.Count == 10 && notInTab.Count == 0,
                $"{allItems.Count} items, not in the tab: {string.Join(", ", notInTab)}");
            Check("the creative tab name is translated", Lang.Get("game:tabname-" + M) == "Modern Machinery", $"got '{Lang.Get("game:tabname-" + M)}'");
            Check("vanilla tab names use the same lang key pattern", Lang.Get("game:tabname-general") != "game:tabname-general"
                && Lang.Get("game:tabname-general") != "tabname-general", $"got '{Lang.Get("game:tabname-general")}'");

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
                         "handbook-dumptruck-text", "nofuel", "help-refuel", "help-repaint", "help-rewood", "paint-woad", "wood-baldcypress", "look-real", "dlg-changelook" })
            {
                string full = M + ":" + k;
                Check($"lang '{k}' translated", Lang.Get(full) != full, "missing");
            }
            string fuel = Lang.Get(M + ":info-fuel", 12, 1800);
            Check("fuel info text", fuel == "Fuel: 12 / 1800 s", $"got '{fuel}'");
        }

        /// <summary>Repainting with dye in a bucket, changing the wood with planks, and keeping both on the item (1.6.0).</summary>
        private void CheckLooks(IWorldAccessor world, EntityMachine m)
        {
            Check("a new machine is yellow with oak", m.PaintColor == "yellow" && m.WoodType == "oak", $"{m.PaintColor}/{m.WoodType}");
            var props = world.GetEntityType(m.Code)?.Client;
            Check("every paint colour and wood is a client texture",
                props?.Textures == null /* freed on a dedicated server */ ||
                (EntityMachine.PaintColors.All(c => props.Textures.ContainsKey("paint-" + c)) &&
                 EntityMachine.WoodTypes.All(w => props.Textures.ContainsKey("wood-" + w))),
                string.Join(",", props?.Textures?.Keys ?? new string[0]));
            foreach (string c in EntityMachine.PaintColors)
                Check($"dye-{c} exists", world.GetItem(new AssetLocation("game:dye-" + c)) != null, "no such item");
            foreach (string w in EntityMachine.WoodTypes)
                Check($"plank-{w} exists", world.GetItem(new AssetLocation("game:plank-" + w)) != null, "no such item");

            var bucket = world.GetBlock(new AssetLocation("game:woodbucket")) as BlockLiquidContainerBase;
            Item red = world.GetItem(new AssetLocation("game:dye-red"));
            Check("the wooden bucket is a liquid container", bucket != null, "not found");
            if (bucket == null || red == null) return;
            var stack = new ItemStack(bucket);
            bucket.SetContent(stack, new ItemStack(red, 300));   // 3 litres
            var slot = new DummySlot(stack);
            Check("dye in a bucket is recognised", EntityMachine.DyeIn(stack, out float litres) == "red" && Math.Abs(litres - 3f) < 0.01f,
                $"litres {litres}");
            bool painted = m.Repaint(null, slot, null);
            Check("repainting with red dye makes the machine red", painted && m.PaintColor == "red", m.PaintColor);
            int left = bucket.GetContent(slot.Itemstack)?.StackSize ?? 0;
            Check("repainting uses 1 litre of dye", left == 200, $"{left} dye items left");
            Check("repainting the same colour again does nothing", !m.Repaint(null, slot, null) &&
                (bucket.GetContent(slot.Itemstack)?.StackSize ?? 0) == 200, "dye used");
            bucket.SetContent(slot.Itemstack, new ItemStack(world.GetItem(new AssetLocation("game:dye-blue")), 50));
            Check("half a litre isn't enough", !m.Repaint(null, slot, null) && m.PaintColor == "red", m.PaintColor);

            Item birch = world.GetItem(new AssetLocation("game:plank-birch"));
            if (birch != null)
            {
                var planks = new DummySlot(new ItemStack(birch, 5));
                Check("planks are recognised", EntityMachine.PlankWood(planks.Itemstack) == "birch", EntityMachine.PlankWood(planks.Itemstack) ?? "null");
                Check("planks change the wood", m.ChangeWood(planks, null) && m.WoodType == "birch" && planks.StackSize == 3,
                    $"{m.WoodType}, {planks.StackSize} planks left");
                var one = new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:plank-pine")), 1));
                Check("one plank isn't enough", !m.ChangeWood(one, null) && m.WoodType == "birch" && one.StackSize == 1, m.WoodType);
            }
            Check("a new machine has the pixel-art look", m.Style == "pixel", m.Style);
            m.CycleStyle();
            Check("Change look switches to realistic", m.Style == "real", m.Style);
            Check("looking at it shows the paint, wood and look", m.MachineInfoText().Contains("Paint: red, wood: birch, look: realistic"), m.MachineInfoText());
            if (props?.Textures != null)
            {
                Check("every realistic texture is a client texture",
                    new[] { "steel", "rubber", "rust" }.Concat(EntityMachine.PaintColors.Select(c => "paint-" + c))
                        .All(t => props.Textures.ContainsKey("real-" + t)), "missing");
            }

            var item = new ItemStack(world.GetItem(m.Code));
            m.SaveLooksTo(item);
            Check("a picked-up machine keeps its looks", item.Attributes.GetString(EntityMachine.PaintKey) == "red" &&
                item.Attributes.GetString(EntityMachine.WoodKey) == "birch" && item.Attributes.GetString(EntityMachine.StyleKey) == "real",
                item.Attributes.ToJsonToken());
            Entity fresh = world.ClassRegistry.CreateEntity(world.GetEntityType(m.Code));
            EntityMachine.LoadLooksFrom(item, fresh);
            Check("placing it again restores the looks", fresh.WatchedAttributes.GetString(EntityMachine.PaintKey) == "red" &&
                fresh.WatchedAttributes.GetString(EntityMachine.WoodKey) == "birch" &&
                fresh.WatchedAttributes.GetString(EntityMachine.StyleKey) == "real", "lost");
            m.CycleStyle();
            Check("Change look cycles back to pixel art", m.Style == "pixel", m.Style);
            var plain = new ItemStack(world.GetItem(m.Code));
            m.WatchedAttributes.SetString(EntityMachine.PaintKey, EntityMachine.DefaultPaint);
            m.WatchedAttributes.SetString(EntityMachine.WoodKey, EntityMachine.DefaultWood);
            m.SaveLooksTo(plain);
            Check("plain machines still stack (no looks attributes)", !plain.Attributes.HasAttribute(EntityMachine.PaintKey) &&
                !plain.Attributes.HasAttribute(EntityMachine.WoodKey), plain.Attributes.ToJsonToken());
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
            string[] want = { "engine", "hydraulicram", "track", "wheel", "excavator", "dumptruck", "bulldozer", "loader", "crane", "tractor" };
            var missing = want.Where(wn => !outputs.Contains(wn)).ToList();
            Check("all 10 crafting recipes loaded with resolved outputs", missing.Count == 0,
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
        private EntityMachine excavator, truck, oldTruck, dozer, loader, crane, tractor;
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
            for (int dx = -12; dx <= 12; dx++)
                for (int dz = -12; dz <= 12; dz++)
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
            dozer = Spawn("bulldozer", floor.X - 7.5, floor.Y + 1, floor.Z + 6.5);
            loader = Spawn("loader", floor.X + 6.5, floor.Y + 1, floor.Z - 6.5);
            crane = Spawn("crane", floor.X - 7.5, floor.Y + 1, floor.Z - 0.5);
            tractor = Spawn("tractor", floor.X + 9.5, floor.Y + 1, floor.Z + 6.5);
            Check("bulldozer, loader, crane and tractor spawned", dozer != null && loader != null && crane != null && tractor != null, "one failed to spawn");
            if (excavator == null || truck == null || oldTruck == null || dozer == null || loader == null || crane == null || tractor == null) { Finish(); return; }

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
            // Clients read the server's limit from the world config.
            Check("clients are told the lowest fuel temperature",
                world.Config.GetInt(ModernMachineryModSystem.MinFuelKey) == ModernMachineryModSystem.Config.MinFuelTemperature,
                $"world config {world.Config.GetInt(ModernMachineryModSystem.MinFuelKey, -1)}");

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

            CheckLooks(world, excavator);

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

            Guard("bulldozer tests", () => BulldozerTests(world, ba));
            Guard("loader tests", () => LoaderTests(world, ba));
            Guard("crane tests", () => CraneTests(world, ba));
            Guard("tractor tests", () => TractorTests(world, ba));
            Guard("reinforced soil tests", () => ReinforcedSoilTests(world, ba));
            Guard("truck tests", () => TruckTests(world));
            Guard("driver tests", () => DriverTests(world));
            Guard("drop tests", () => DropTests(world, ba));

            // Clean up.
            foreach (var m in new[] { dozer, loader, crane, tractor }) if (m.Alive) m.Die(EnumDespawnReason.Removed);
            old.Die(EnumDespawnReason.Removed);
            excavator.Die(EnumDespawnReason.Removed);
            truck.Die(EnumDespawnReason.Removed);
        }

        private void BulldozerTests(IWorldAccessor world, IBlockAccessor ba)
        {
            Check("bulldozer: work is the blade, tracks turn in place", dozer.Work == "blade" && dozer.TurnInPlace && !dozer.ToolDown,
                $"work {dozer.Work}, turnInPlace {dozer.TurnInPlace}, toolDown {dozer.ToolDown}");
            dozer.SetToolDown(true);
            Check("bulldozer: Jump lowers the blade", dozer.ToolDown, "still raised");
            List<BlockPos> level = dozer.BladeTargets(false).Where(p => p.Y == floor.Y + 1).ToList();
            foreach (BlockPos p in level) ba.SetBlock(soil.Id, p);
            int cut = dozer.Scrape(null, false);
            int left = level.Count(p => ba.GetBlock(p).Id == soil.Id);
            int want = Math.Min(level.Count, dozer.MaxBlocksPerCut);
            Check("bulldozer: the blade scrapes soil in front of it", cut == want && left == level.Count - want && level.Count >= 3,
                $"{level.Count} soil in reach, cut {cut}, {left} left");
            List<BlockPos> below = dozer.BladeTargets(true);
            Check("bulldozer: Sprint cuts one layer below the ground", below.Count > 0 && below.All(p => p.Y == floor.Y), string.Join(" ", below.Select(p => p.Y - floor.Y)));
            ba.SetBlock(soil.Id, below[0]);
            int cutDown = dozer.Scrape(null, true);
            Check("bulldozer: cutting down takes soil, leaves stone", cutDown == 1 && ba.GetBlock(below[0]).Id == 0
                && below.Skip(1).All(p => ba.GetBlock(p).Code.Path == "rock-granite"), $"cut {cutDown}");
            if (!dozer.AnimManager.IsAnimationActive("tooldown")) Add("INFO bulldozer: no blade animation on this server, not tested");
            else
            {
                dozer.AnimManager.StopAllAnimations();   // what the game does when somebody climbs in
                dozer.OnGameTick(0.05f);
                Check("bulldozer: a lowered blade still looks lowered after climbing in", dozer.AnimManager.IsAnimationActive("tooldown"), "looks raised");
            }
            dozer.SetToolDown(false);
            dozer.OnGameTick(0.05f);
            Check("bulldozer: Jump again raises the blade", !dozer.ToolDown && !dozer.AnimManager.IsAnimationActive("tooldown"), "still lowered");

            // Holding Jump switches the blade once, not on and off every half second.
            dozer.SetFuel(500, forceSync: true);
            var held = new EntityControls { Jump = true };
            dozer.ResetActionCooldown();
            dozer.ProcessControls(null, held, 0.05f);
            bool afterPress = dozer.ToolDown;
            dozer.ResetActionCooldown();
            dozer.ProcessControls(null, held, 0.05f);    // still held
            bool afterHold = dozer.ToolDown;
            dozer.ResetActionCooldown();
            dozer.ProcessControls(null, new EntityControls(), 0.05f);   // released
            dozer.ResetActionCooldown();
            dozer.ProcessControls(null, held, 0.05f);    // pressed again
            Check("bulldozer: holding Jump lowers the blade once; the next press raises it", afterPress && afterHold && !dozer.ToolDown,
                $"press {afterPress}, held {afterHold}, second press {dozer.ToolDown}");
            Check("bulldozer: look-at shows the blade", dozer.MachineInfoText().Contains("Blade: raised"), dozer.MachineInfoText());
        }

        private void LoaderTests(IWorldAccessor world, IBlockAccessor ba)
        {
            Check("loader: a 6-stack bucket, not a truck", loader.Work == "loader" && loader.CargoInv?.Count == 6 && !loader.AcceptsLoads,
                $"work {loader.Work}, bucket {loader.CargoInv?.Count}, acceptsLoads {loader.AcceptsLoads}");
            Check("only the dump truck takes loads", truck.AcceptsLoads && !excavator.AcceptsLoads && !dozer.AcceptsLoads, "");
            var columns = loader.AreaTargets(2, 2, 0.9, 0).Select(p => p.X).Distinct().OrderBy(x => x).ToList();
            Check("loader: the bucket covers the same width left and right", columns.Count == 3 && columns[2] - columns[0] == 2,
                string.Join(",", columns.Select(x => x - floor.X)));
            Entity dropped = world.SpawnItemEntity(new ItemStack(soil, 10), loader.BucketPoint);
            List<BlockPos> front = loader.AreaTargets(loader.DigReachMin, loader.DigReachMax, 0.9, 0);
            foreach (BlockPos p in front.Take(2)) ba.SetBlock(soil.Id, p);
            int got = loader.LoaderScoop(null);
            int inBucket = loader.Cargo.Sum(st => st.StackSize);
            Check("loader: scoops dropped items and loose blocks", got >= 3 && inBucket >= 12 && !dropped.Alive
                && front.Take(2).All(p => ba.GetBlock(p).Id == 0), $"scooped {got}, {inBucket} in the bucket, item entity alive {dropped.Alive}");
            int truckBefore = truck.Cargo.Sum(st => st.StackSize);
            int moved = loader.LoaderUnload(null);
            Check("loader: Sprint + Jump empties the bucket into the nearby truck", moved == inBucket && loader.CargoEmpty
                && truck.Cargo.Sum(st => st.StackSize) == truckBefore + inBucket, $"moved {moved}, truck {truckBefore} -> {truck.Cargo.Sum(st => st.StackSize)}");
            Check("loader: look-at shows the bucket", loader.MachineInfoText().Contains("Bucket: 0 / 6 stacks"), loader.MachineInfoText());
        }

        private void CraneTests(IWorldAccessor world, IBlockAccessor ba)
        {
            Block granite = world.GetBlock(new AssetLocation("game:rock-granite"));
            BlockPos from = floor.AddCopy(-10, 1, -1);
            BlockPos to = floor.AddCopy(-11, 1, 3);
            ba.SetBlock(granite.Id, from);
            ba.SetBlock(0, to);
            Check("crane: starts with an empty hook", crane.Work == "crane" && crane.HookBlock == null, crane.HookBlock?.Code?.ToString() ?? "");
            Check("crane: lifts a block", crane.CranePick(from, null) && ba.GetBlock(from).Id == 0 && crane.HookBlock?.Id == granite.Id,
                $"block there {ba.GetBlock(from).Code}, hook {crane.HookBlock?.Code}");
            Check("crane: can't lift a second block", !crane.CranePick(floor.AddCopy(-10, 0, -1), null), "lifted");
            Check("crane: look-at shows the hooked block", crane.MachineInfoText().Contains("On the hook: "), crane.MachineInfoText());
            Check("crane: won't set a block down inside another", !crane.CranePlace(floor.AddCopy(-10, 0, 0), null), "placed into stone");
            Check("crane: sets the block down", crane.CranePlace(to, null) && ba.GetBlock(to).Id == granite.Id && crane.HookBlock == null,
                $"block there {ba.GetBlock(to).Code}, hook {crane.HookBlock?.Code}");
            Check("crane: reach is limited", !crane.CranePick(floor.AddCopy(-7, 1, 30), null), "lifted a far block");
            BlockPos from2 = floor.AddCopy(-10, 1, -2);
            ba.SetBlock(granite.Id, from2);
            crane.CranePick(from2, null);
            var underTruck = new BlockPos((int)Math.Floor(oldTruck.Pos.X), oldTruck.GroundY, (int)Math.Floor(oldTruck.Pos.Z), oldTruck.Pos.Dimension);
            Check("crane: won't set a block down inside a machine or creature", crane.HookBlock != null && !crane.CranePlace(underTruck, null)
                && ba.GetBlock(underTruck).Id == 0, $"hook {crane.HookBlock?.Code}, block there {ba.GetBlock(underTruck).Code}");
            BlockPos parked = floor.AddCopy(-11, 1, 1);
            ba.SetBlock(0, parked);
            crane.CranePlace(parked, null);   // empty the hook again for the next checks
            Block chest = world.GetBlock(new AssetLocation("game:chest-east"));
            if (chest != null)
            {
                BlockPos cp = floor.AddCopy(-11, 1, -3);
                ba.SetBlock(chest.Id, cp);
                ba.SpawnBlockEntity(chest.EntityClass, cp);
                Check("crane: won't lift a chest (it holds things)", crane.HookBlock == null && !crane.CranePick(cp, null) && ba.GetBlock(cp).Id == chest.Id, "lifted");
                ba.SetBlock(0, cp);
            }
            // Reinforced blocks: no machine may take them, or get anything from them.
            var reinforcement = sapi.ModLoader.GetModSystem<ModSystemBlockReinforcement>();
            Block bricks = world.Blocks.FirstOrDefault(b => b?.Code != null && b.Id != 0 && b.EntityClass == null && b.HasBehavior<BlockBehaviorReinforcable>()
                && b.BlockMaterial == EnumBlockMaterial.Stone && b.SideSolid[BlockFacing.UP.Index]);
            BlockPos rp = floor.AddCopy(-11, 1, -3);
            ba.SetBlock(bricks.Id, rp);
            Reinforce(ba, rp);
            bool strong = reinforcement.IsReinforced(rp);
            Check("reinforcement: test block is reinforced", strong && crane.IsReinforced(rp), $"{bricks.Code}: {strong}");
            Check("crane: won't lift a reinforced block", crane.HookBlock == null && !crane.CranePick(rp, null) && ba.GetBlock(rp).Id == bricks.Id, "lifted");
            reinforcement.ClearReinforcement(rp);
            Check("crane: lifts it once the reinforcement is gone", crane.CranePick(rp, null) && ba.GetBlock(rp).Id == 0, "didn't lift " + bricks.Code);
            // 1.7.1 carried reinforced blocks off and left their record behind in the empty spot.
            Reinforce(ba, rp);
            Check("crane: sets a block down where a reinforced one was carried off before", crane.CranePlace(rp, null) && ba.GetBlock(rp).Id == bricks.Id,
                "refused");
            Check("reinforcement: the new block isn't reinforced by the old record", !reinforcement.IsReinforced(rp), "it is");
            ba.SetBlock(0, rp);

            Block mantle = world.GetBlock(new AssetLocation("game:mantle"));
            if (mantle != null) Check("crane: won't lift bedrock", !EntityMachine.CanLift(world, floor, mantle), "can");
            // Destroyed with a block on the hook: the block is dropped, not lost.
            crane.CranePick(parked, null);
            Check("crane: hook loaded before the destruction test", crane.HookBlock?.Id == granite.Id, crane.HookBlock?.Code?.ToString() ?? "empty");
            Vec3d at = crane.Pos.XYZ;
            crane.Die(EnumDespawnReason.Death);
            Entity[] drops = world.GetEntitiesAround(at.AddCopy(0, 1, 0), 3, 3, e => e is EntityItem ei && ei.Itemstack?.Block?.Id == granite.Id);
            Check("crane: a destroyed crane drops the block on its hook", drops != null && drops.Length > 0, $"{drops?.Length ?? 0} granite item(s)");
        }

        /// <summary>Nobody is online here to swing the hammer, so write the record the game keeps in the chunk (same index as toLocalIndex).</summary>
        private static void Reinforce(IBlockAccessor ba, BlockPos p)
        {
            const int cs = GlobalConstants.ChunkSize;
            var records = new Dictionary<int, BlockReinforcement> { [((p.Y % cs) << 16) | ((p.Z % cs) << 8) | (p.X % cs)] = new BlockReinforcement { Strength = 50, PlayerUID = "selftest", LastPlayername = "selftest" } };
            ba.GetChunkAtBlockPos(p).SetModdata("reinforcements", SerializerUtil.Serialize(records));
        }

        private void ReinforcedSoilTests(IWorldAccessor world, IBlockAccessor ba)
        {
            BlockPos p = excavator.DigTargets(0)[0];
            ba.SetBlock(soil.Id, p);
            Reinforce(ba, p);
            excavator.SetFuel(500, forceSync: true);
            int before = truck.Cargo.Sum(s => s.StackSize);
            int dug = excavator.Dig(null, true);
            Check("excavator: gets nothing from reinforced soil and leaves it standing", dug == 0 && ba.GetBlock(p).Id == soil.Id
                && truck.Cargo.Sum(s => s.StackSize) == before, $"dug {dug}, block now {ba.GetBlock(p).Code}");
            sapi.ModLoader.GetModSystem<ModSystemBlockReinforcement>().ClearReinforcement(p);
            Check("excavator: digs it once the reinforcement is gone", excavator.Dig(null, true) == 1 && ba.GetBlock(p).Id == 0
                && truck.Cargo.Sum(s => s.StackSize) == before + 1, $"truck {before} -> {truck.Cargo.Sum(s => s.StackSize)}");
        }

        /// <summary>Two trucks, food of different ages, loading by hand and a truck that is taken away.</summary>
        private void TruckTests(IWorldAccessor world)
        {
            EntityMachine second = Spawn("dumptruck", floor.X - 5.5, floor.Y + 1, floor.Z + 0.5);
            Block gravel = world.GetBlock(new AssetLocation("game:gravel-granite"));

            // The nearest truck has 24 stacks, one of them not full, but no place for soil.
            EmptyBed();
            truck.AddToCargo(new ItemStack(gravel, gravel.MaxStackSize * 24 - 5));
            ClearItems(world, floor, 12);
            excavator.Deliver(new List<ItemStack> { new ItemStack(soil, 10), new ItemStack(gravel, 8) }, excavator.Local(3, 1, 0));
            int spilt = ItemsNear(world, floor, 12).Sum(ei => ei.Itemstack.StackSize);
            string beds = $"first truck {Text(Total(truck.Cargo))}, second {Text(Total(second.Cargo))}, {spilt} on the ground";
            Check("truck: what doesn't fit in the nearest truck goes into the next one", spilt == 0 && truck.Cargo.Sum(s => s.StackSize) == gravel.MaxStackSize * 24
                && second.Cargo.Sum(s => s.StackSize) == 13 && second.Cargo.Count == 2, beds);

            // Food.
            Item veg = world.Items.FirstOrDefault(i => i?.Code != null && i.Code.Path.StartsWith("vegetable-") && i.MaxStackSize >= 32
                && i.TransitionableProps?.Any(t => t.Type == EnumTransitionType.Perish) == true);
            if (veg == null) Fail("truck: a vegetable to test with", "none found");
            else
            {
                float old = Math.Max(10, veg.TransitionableProps.First(t => t.Type == EnumTransitionType.Perish).FreshHours.avg * 0.2f);
                EmptyBed();
                truck.AddToCargo(Aged(veg, 10, old));
                truck.AddToCargo(Aged(veg, 6, 0));
                Check("truck: fresh food isn't mixed into much older food", truck.Cargo.Count == 2 && truck.Cargo.Sum(s => s.StackSize) == 16
                    && Math.Abs(Age(world, truck, 0) - old) < 0.5 && Age(world, truck, 1) < 0.5, $"{truck.Cargo.Count} stacks, ages {Ages(world, truck)}");
                EmptyBed();
                truck.AddToCargo(Aged(veg, 10, 3));
                truck.AddToCargo(Aged(veg, 10, 1));
                Check("truck: food of nearly the same age is mixed and gets the average age", truck.Cargo.Count == 1 && truck.Cargo[0].StackSize == 20
                    && Math.Abs(Age(world, truck, 0) - 2) < 0.2, $"{truck.Cargo.Count} stacks, ages {Ages(world, truck)}");
                EmptyBed();
                truck.CargoInv[0].Itemstack = new ItemStack(veg, 5);   // a harvest in a bed saved by 1.7.1: no age
                truck.SaveCargo();
                truck.AgeCargo();
                truck.LoadCargo();   // as after closing and opening the world
                Check("truck: a harvest ages in the bed, and that is saved", truck.Cargo.Count == 1 && truck.Cargo[0].StackSize == 5
                    && truck.Cargo[0].Attributes.HasAttribute("transitionstate"), "no age");
                truck.CargoInv[0].Itemstack = Aged(veg, 8, 1000000);
                truck.AgeCargo();
                Check("truck: food that has gone off turns to rot in the bed", truck.Cargo.All(s => s.Collectible != veg), Text(Total(truck.Cargo)));
            }

            // Ctrl + right-click loads anything, coal too, also on the back of the truck; a plain click with coal refuels.
            EmptyBed();
            truck.SetFuel(10, forceSync: true);
            EntityPlayer hand = FakeDriver();
            hand.Controls.CtrlKey = true;
            var coal = new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:charcoal")), 20));
            truck.OnInteract(hand, coal, new Vec3d(), EnumInteractMode.Interact);
            Check("truck: Ctrl + right-click with charcoal loads it", coal.Empty && truck.Cargo.Sum(s => s.StackSize) == 20 && Math.Abs(truck.Fuel - 10) < 0.01,
                $"{coal.StackSize} left in the hand, {Text(Total(truck.Cargo))} in the bed, fuel {truck.Fuel}");
            hand.EntitySelection = new EntitySelection { Entity = truck, SelectionBoxIndex = 2 };   // the CargoAP box
            var stones = new DummySlot(new ItemStack(gravel, 7));
            truck.OnInteract(hand, stones, new Vec3d(), EnumInteractMode.Interact);
            Check("truck: Ctrl + right-click on the back loads too", stones.Empty && truck.Cargo.Sum(s => s.StackSize) == 27, $"{stones.StackSize} left in the hand");
            hand.EntitySelection = null;
            hand.Controls.CtrlKey = false;
            coal.Itemstack = new ItemStack(world.GetItem(new AssetLocation("game:charcoal")), 2);
            truck.OnInteract(hand, coal, new Vec3d(), EnumInteractMode.Interact);
            Check("truck: a plain right-click with charcoal still refuels", truck.Fuel > 10 && coal.StackSize < 2 && truck.Cargo.Sum(s => s.StackSize) == 27, $"fuel {truck.Fuel}");

            // Taken away while somebody still has its bed open: nothing more goes in, so nothing is lost.
            var late = new DummySlot(new ItemStack(gravel, 9));
            bool openBefore = second.CargoInv[5].CanTakeFrom(late) && second.EngineInv[0].CanTakeFrom(new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:charcoal")))));
            second.Die(EnumDespawnReason.Removed);
            int went = late.TryPutInto(world, second.CargoInv[5], 9);
            Check("truck: the bed and engine of a truck that is gone take nothing more", openBefore && went == 0 && late.StackSize == 9
                && !second.EngineInv[0].CanHold(new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:charcoal"))))), $"before {openBefore}, {went} went in");
            EmptyBed();
            truck.SaveCargo();
        }

        private static ItemStack Aged(Item food, int n, float hours)
        {
            var s = new ItemStack(food, n);
            food.SetTransitionState(s, EnumTransitionType.Perish, hours);
            return s;
        }

        private static float Age(IWorldAccessor world, EntityMachine m, int slot)
        {
            ItemSlot s = m.CargoInv[slot];
            return s.Itemstack?.Collectible.UpdateAndGetTransitionStates(world, s)?.FirstOrDefault(t => t?.Props.Type == EnumTransitionType.Perish)?.TransitionedHours ?? -1;
        }

        private static string Ages(IWorldAccessor world, EntityMachine m)
        {
            return string.Join(", ", Enumerable.Range(0, m.Cargo.Count).Select(i => Age(world, m, i).ToString("0.0")));
        }

        /// <summary>A driver whose connection is lost: the machine must not drive on or burn fuel, and the seat is free again.</summary>
        private void DriverTests(IWorldAccessor world)
        {
            EntityPlayer driver = FakeDriver();
            IMountableSeat seat = dozer.GetBehavior<EntityBehaviorSeatable>().Seats[0];
            Check("driver: climbs in", driver.TryMount(seat) && dozer.DriverSeat()?.Passenger == driver, "refused");
            seat.Controls.Forward = true;
            dozer.SetFuel(500, forceSync: true);
            for (int i = 0; i < 3; i++) dozer.OnGameTick(0.5f);
            float driving = dozer.Fuel;
            Check("driver: with a driver holding forward the bulldozer drives and burns fuel", driving < 500 && dozer.ForwardSpeed > 0, $"fuel {driving}, speed {dozer.ForwardSpeed}");
            dozer.PlayerLeft("somebody-else");
            Check("driver: somebody else leaving changes nothing", dozer.DriverSeat()?.Passenger == driver, "unseated");
            dozer.PlayerLeft(driver.PlayerUID);
            for (int i = 0; i < 100; i++) dozer.OnGameTick(0.5f);   // 50 seconds
            Check("driver: after the driver left, the bulldozer stands still and burns nothing", dozer.DriverSeat() == null && !dozer.AnyoneAboard()
                && dozer.ForwardSpeed == 0 && Math.Abs(dozer.Fuel - driving) < 1.01 && !seat.Controls.TriesToMove, $"speed {dozer.ForwardSpeed}, fuel {driving} -> {dozer.Fuel}");
            // Back on the server the player is a new entity; the old one must not be in its way.
            EntityPlayer again = FakeDriver();
            bool sits = dozer.GetBehavior<EntityBehaviorSeatable>().CanSitOn(seat) && again.TryMount(seat) && dozer.DriverSeat()?.Passenger == again;
            seat.Controls.Forward = true;
            for (int i = 0; i < 3; i++) dozer.OnGameTick(0.5f);
            Check("driver: back on the server the same player climbs in and drives", sits && dozer.ForwardSpeed > 0, $"sits {sits}, speed {dozer.ForwardSpeed}");
            dozer.PlayerLeft(again.PlayerUID);
        }

        private void TractorTests(IWorldAccessor world, IBlockAccessor ba)
        {
            Check("tractor: work is the plough, steers like a car", tractor.Work == "plough" && !tractor.TurnInPlace, tractor.Work);
            // Standing on farmland (15/16 high) or a slab must not shift the work areas a row down.
            double y0 = tractor.Pos.Y;
            var heights = new List<string>();
            bool rowsOk = true;
            foreach (double top in new[] { 1.0, 0.9375, 0.5 })
            {
                tractor.Pos.Y = floor.Y + top;
                bool ok = tractor.GroundY == floor.Y + 1 && tractor.HarvestTargets().All(p => p.Y == floor.Y + 1)
                          && tractor.PloughTargets().All(p => p.Y == floor.Y);
                heights.Add($"{top}: ground row {tractor.GroundY - floor.Y}");
                rowsOk &= ok;
            }
            tractor.Pos.Y = y0;
            Check("tractor: on farmland or slabs it still ploughs the ground and harvests the crops on it", rowsOk, string.Join(", ", heights));
            List<BlockPos> strip = tractor.PloughTargets();
            Check("tractor: the plough works a strip 3 wide behind it, in the ground",
                strip.Count >= 3 && strip.All(p => p.Y == floor.Y), string.Join(" ", strip.Select(p => (p.X - floor.X) + "," + (p.Y - floor.Y) + "," + (p.Z - floor.Z))));
            Block grass = world.GetBlock(new AssetLocation("game:tallgrass-tall-free"));
            foreach (BlockPos p in strip) ba.SetBlock(soil.Id, p);
            if (grass != null) ba.SetBlock(grass.Id, strip[0].UpCopy());
            tractor.SetToolDown(true);
            int tilled = tractor.Till(null);
            int farm = strip.Count(p => ba.GetBlock(p).Code.Path.StartsWith("farmland-") && ba.GetBlock(p).Code.Path.EndsWith("-medium"));
            Check("tractor: ploughing turns soil into farmland", tilled == strip.Count && farm == strip.Count,
                $"tilled {tilled}, farmland {farm} of {strip.Count}: {ba.GetBlock(strip[0]).Code}");
            Check("tractor: farmland gets its block entity", ba.GetBlockEntity(strip[0]) is BlockEntityFarmland, ba.GetBlockEntity(strip[0])?.GetType().Name ?? "none");
            if (grass != null) Check("tractor: tall grass on top is cleared", ba.GetBlock(strip[0].UpCopy()).Id == 0, ba.GetBlock(strip[0].UpCopy()).Code.ToString());
            Check("tractor: ploughing again changes nothing", tractor.Till(null) == 0, "tilled farmland again");
            tractor.SetToolDown(false);

            Block ripe = world.GetBlock(new AssetLocation("game:crop-flax-9"));
            Block young = world.GetBlock(new AssetLocation("game:crop-flax-3"));
            if (ripe == null || young == null) { Fail("tractor: flax crop blocks exist", "game:crop-flax-9/-3 missing"); return; }
            Check("tractor: ripe flax counts as ripe, young flax doesn't", EntityMachine.IsRipeCrop(ripe) && !EntityMachine.IsRipeCrop(young), "");
            List<BlockPos> ahead = tractor.HarvestTargets();
            ba.SetBlock(ripe.Id, ahead[0]);
            ba.SetBlock(ripe.Id, ahead[1]);
            ba.SetBlock(young.Id, ahead[2]);
            int harvested = tractor.Harvest(null);
            Check("tractor: harvests the ripe crops in front, leaves young ones", harvested == 2 && ba.GetBlock(ahead[0]).Id == 0
                && ba.GetBlock(ahead[2]).Id == young.Id, $"harvested {harvested}, young now {ba.GetBlock(ahead[2]).Code}");
            ba.SetBlock(0, ahead[2]);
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
