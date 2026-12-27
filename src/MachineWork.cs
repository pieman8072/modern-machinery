using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ModernMachinery
{
    /// <summary>
    /// The work of the machines added in 1.2.0, all server-side:
    ///  - bulldozer ("blade"): Jump raises/lowers the blade; lowered + driving forward scrapes the ground in front
    ///    (Sprint held = cut one layer below the ground).
    ///  - tractor ("plough"): Jump raises/lowers the plough; lowered + driving tills a 3-wide strip behind into farmland.
    ///    Sprint + Jump harvests ripe crops in front.
    ///  - front loader ("loader"): Jump scoops loose blocks and dropped items into the bucket; Sprint + Jump (or Jump with
    ///    nothing to scoop) empties the bucket into the nearest dump truck, or onto the ground.
    ///  - mobile crane ("crane"): Jump picks up the block the driver looks at, Jump again sets it down where they look.
    /// </summary>
    public partial class EntityMachine
    {
        public const string ToolDownKey = "mmToolDown";
        public const string HookKey = "mmHook";

        public double BladeReachMin { get; private set; } = 2.0;
        public double BladeReachMax { get; private set; } = 2.6;
        public double BladeHalfWidth { get; private set; } = 1.4;
        public int MaxBlocksPerCut { get; private set; } = 5;
        public int WorkIntervalMs { get; private set; } = 400;
        public double PloughReachMin { get; private set; } = 1.9;
        public double PloughReachMax { get; private set; } = 2.5;
        public double PloughHalfWidth { get; private set; } = 1.0;
        public double HarvestReachMin { get; private set; } = 1.8;
        public double HarvestReachMax { get; private set; } = 3.0;
        public double UnloadRange { get; private set; } = 6;
        public double CraneRange { get; private set; } = 14;

        private long lastWorkMs;

        private void ReadWorkAttributes(JsonObject a)
        {
            BladeReachMin = a["bladeReachMin"].AsDouble(BladeReachMin);
            BladeReachMax = a["bladeReachMax"].AsDouble(BladeReachMax);
            BladeHalfWidth = a["bladeHalfWidth"].AsDouble(BladeHalfWidth);
            MaxBlocksPerCut = a["maxBlocksPerCut"].AsInt(MaxBlocksPerCut);
            WorkIntervalMs = a["workIntervalMs"].AsInt(WorkIntervalMs);
            PloughReachMin = a["ploughReachMin"].AsDouble(PloughReachMin);
            PloughReachMax = a["ploughReachMax"].AsDouble(PloughReachMax);
            PloughHalfWidth = a["ploughHalfWidth"].AsDouble(PloughHalfWidth);
            HarvestReachMin = a["harvestReachMin"].AsDouble(HarvestReachMin);
            HarvestReachMax = a["harvestReachMax"].AsDouble(HarvestReachMax);
            UnloadRange = a["unloadRange"].AsDouble(UnloadRange);
            CraneRange = a["craneRange"].AsDouble(CraneRange);
        }

        // ------------------------------------------------------------------ blade / plough up and down

        public bool ToolDown => WatchedAttributes.GetBool(ToolDownKey);

        public void SetToolDown(bool down)
        {
            WatchedAttributes.SetBool(ToolDownKey, down);
            if (down) StartAnimation("tooldown"); else StopAnimation("tooldown");
        }

        /// <summary>
        /// Draws the blade or plough the way it really is, on the server and on every client. Climbing in stops all of a
        /// machine's animations, so a lowered blade looked raised but went on scraping.
        /// </summary>
        public void ShowTool()
        {
            if ((Work != "blade" && Work != "plough") || AnimManager == null) return;
            if (ToolDown == AnimManager.IsAnimationActive("tooldown")) return;
            if (ToolDown) StartAnimation("tooldown"); else StopAnimation("tooldown");
        }

        /// <summary>Restores the lowered-tool animation after loading (server; animations sync to clients).</summary>
        public override void OnEntitySpawn()
        {
            base.OnEntitySpawn();
            if (World.Side == EnumAppSide.Server && ToolDown) StartAnimation("tooldown");
        }

        public override void OnEntityLoaded()
        {
            base.OnEntityLoaded();
            if (World.Side == EnumAppSide.Server && ToolDown) StartAnimation("tooldown");
        }

        /// <summary>Blade and plough work while the tool is down and the machine is driving.</summary>
        private void TickContinuousWork(IPlayer player, EntityControls c)
        {
            if (!ToolDown || !HasFuel) return;
            if (Work != "blade" && Work != "plough") return;
            bool driving = Work == "blade" ? c.Forward : (c.Forward || c.Backward);
            if (!driving || World.ElapsedMilliseconds - lastWorkMs < WorkIntervalMs) return;
            lastWorkMs = World.ElapsedMilliseconds;
            if (Work == "blade") Scrape(player, c.Sprint);
            else Till(player);
        }

        /// <summary>Block positions in a rectangle relative to the machine (forward range, half width, height offsets).</summary>
        public List<BlockPos> AreaTargets(double fwdMin, double fwdMax, double halfWidth, params int[] yOffsets)
        {
            var list = new List<BlockPos>();
            var seen = new HashSet<BlockPos>();
            int baseY = GroundY;
            // Evenly spaced sample points that include both ends (a fixed step used to stop short of one side).
            int nf = Math.Max(1, (int)Math.Ceiling(Math.Abs(fwdMax - fwdMin) / 0.5));
            int ns = Math.Max(1, (int)Math.Ceiling(2 * halfWidth / 0.5));
            foreach (int dy in yOffsets)
            {
                for (int i = 0; i <= nf; i++)
                {
                    double f = fwdMin + (fwdMax - fwdMin) * i / nf;
                    // centre line first, then outwards, so the work starts in the middle
                    foreach (int j in Enumerable.Range(0, ns + 1).OrderBy(k => Math.Abs(k - ns / 2.0)))
                    {
                        double side = -halfWidth + 2 * halfWidth * j / ns;
                        Vec3d p = Local(f, 0, side);
                        var bp = new BlockPos((int)Math.Floor(p.X), baseY + dy, (int)Math.Floor(p.Z), Pos.Dimension);
                        if (seen.Add(bp)) list.Add(bp);
                    }
                }
            }
            return list;
        }

        private bool MayBreak(IPlayer player, BlockPos bp)
        {
            return !IsReinforced(bp) && MayBuild(player, bp);
        }

        private bool MayBuild(IPlayer player, BlockPos bp)
        {
            return player == null || World.Claims.TryAccess(player, bp, EnumBlockAccessFlags.BuildOrBreak);
        }

        /// <summary>
        /// Reinforced or locked with a padlock. Machines leave those alone: the game doesn't break them in one go, so a
        /// machine got the drops while the block stayed, and the crane simply carried them off.
        /// </summary>
        public bool IsReinforced(BlockPos bp)
        {
            return Api.ModLoader.GetModSystem<ModSystemBlockReinforcement>()?.IsReinforced(bp) == true;
        }

        /// <summary>
        /// Breaks a block the way a hand does and picks up what the game drops for it. Returns null if the block is still
        /// there because something in the game or another mod stopped it. Never ask GetDrops and break with multiplier 0:
        /// reeds, saplings, vines and others drop their items anyway, so the machine got them twice (1.7.1).
        /// </summary>
        public ItemStack[] TakeBlock(IBlockAccessor ba, BlockPos bp, Block b, IPlayer player)
        {
            // In Creative the game drops nothing, so there the machine asks the block what it would give.
            bool creative = player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;
            List<ItemStack> got = creative ? b.GetDrops(World, bp, player)?.Where(s => s != null && s.StackSize > 0).ToList() : null;
            var before = new HashSet<long>(ItemsIn(bp).Select(ei => ei.EntityId));
            ba.BreakBlock(bp, player);
            if (!creative)
            {
                got = new List<ItemStack>();
                foreach (EntityItem ei in ItemsIn(bp))
                {
                    if (before.Contains(ei.EntityId)) continue;   // lay there already
                    got.Add(ei.Itemstack.Clone());
                    ei.Die();
                }
            }
            if (ba.GetBlock(bp).Id == b.Id && (creative || got.Count == 0)) return null;
            return got?.ToArray() ?? Array.Empty<ItemStack>();
        }

        /// <summary>Dropped items inside one block space. What falls off a neighbour (a flower on top) lies in its own.</summary>
        private IEnumerable<EntityItem> ItemsIn(BlockPos bp)
        {
            return World.GetEntitiesAround(bp.ToVec3d().Add(0.5, 0.5, 0.5), 1, 1,
                e => e is EntityItem ei && ei.Alive && ei.Itemstack != null && ei.Pos.AsBlockPos.Equals(bp)).OfType<EntityItem>();
        }

        // ------------------------------------------------------------------ bulldozer

        public List<BlockPos> BladeTargets(bool cut)
        {
            return cut ? AreaTargets(BladeReachMin, BladeReachMax, BladeHalfWidth, -1)
                       : AreaTargets(BladeReachMin, BladeReachMax, BladeHalfWidth, 0, 1);
        }

        /// <summary>Scrapes diggable blocks in front of the blade. Returns how many were removed.</summary>
        public int Scrape(IPlayer player, bool cut)
        {
            IBlockAccessor ba = World.BlockAccessor;
            var drops = new List<ItemStack>();
            int n = 0;
            foreach (BlockPos bp in BladeTargets(cut))
            {
                if (n >= MaxBlocksPerCut) break;
                Block b = ba.GetBlock(bp);
                if (!IsDiggableAt(ba, bp, b) || !MayBreak(player, bp)) continue;
                ItemStack[] d = TakeBlock(ba, bp, b, player);
                if (d == null) continue;
                drops.AddRange(d);
                n++;
            }
            if (n == 0) return 0;
            if (ModernMachineryModSystem.Config.RequireFuel) SetFuel(serverFuel - FuelPerAction, forceSync: true);
            Deliver(drops, Local(BladeReachMax + 0.8, cut ? 0.2 : 1.0, 0));
            return n;
        }

        // ------------------------------------------------------------------ tractor

        public List<BlockPos> PloughTargets()
        {
            return AreaTargets(-PloughReachMax, -PloughReachMin, PloughHalfWidth, -1);
        }

        /// <summary>Tills soil behind the tractor into farmland, the way the vanilla hoe does. Returns how many blocks.</summary>
        public int Till(IPlayer player)
        {
            IBlockAccessor ba = World.BlockAccessor;
            int n = 0;
            foreach (BlockPos bp in PloughTargets())
            {
                Block soil = ba.GetBlock(bp);
                if (soil?.Code == null || !soil.Code.PathStartsWith("soil")) continue;
                if (!MayBreak(player, bp)) continue;
                BlockPos above = bp.UpCopy();
                Block farmland = World.GetBlock(new AssetLocation("farmland-dry-" + soil.LastCodePart(1)));
                if (farmland == null) continue;   // checked first, so nothing on top is destroyed for no reason
                Block up = ba.GetBlock(above);
                if (up.Id != 0)
                {
                    if (up.Replaceable < 6000 || up.IsLiquid() || !MayBreak(player, above)) continue;
                    ba.BreakBlock(above, player, 0f);   // tall grass and the like
                }
                TreeAttribute nutrients = null;
                if (ba.GetBlockEntity(bp) is BlockEntitySoilNutrition sn)
                {
                    nutrients = new TreeAttribute();
                    sn.ToTreeAttributes(nutrients);
                }
                ba.SetBlock(farmland.BlockId, bp);
                if (ba.GetBlockEntity(bp) is BlockEntityFarmland be) be.OnCreatedFromSoil(soil, nutrients);
                ba.MarkBlockDirty(bp);
                n++;
            }
            return n;
        }

        public List<BlockPos> HarvestTargets()
        {
            return AreaTargets(HarvestReachMin, HarvestReachMax, 1.0, 0);
        }

        public static bool IsRipeCrop(Block b)
        {
            return b is BlockCrop crop && crop.CropProps != null && crop.CurrentCropStage >= crop.CropProps.GrowthStages;
        }

        /// <summary>Harvests ripe crops in front of the tractor. Returns how many plants.</summary>
        public int Harvest(IPlayer player)
        {
            IBlockAccessor ba = World.BlockAccessor;
            var drops = new List<ItemStack>();
            int n = 0;
            foreach (BlockPos bp in HarvestTargets())
            {
                Block b = ba.GetBlock(bp);
                if (!IsRipeCrop(b) || !MayBreak(player, bp)) continue;
                ItemStack[] d = TakeBlock(ba, bp, b, player);
                if (d == null) continue;
                drops.AddRange(d);
                n++;
            }
            if (n == 0) return 0;
            if (ModernMachineryModSystem.Config.RequireFuel) SetFuel(serverFuel - FuelPerAction, forceSync: true);
            Deliver(drops, Local((HarvestReachMin + HarvestReachMax) / 2, 0.6, 0));
            return n;
        }

        // ------------------------------------------------------------------ front loader

        public Vec3d BucketPoint => Local(2.6, 0.5, 0);

        /// <summary>Scoops dropped items and loose blocks in front into the bucket. Returns how many things it took.</summary>
        public int LoaderScoop(IPlayer player)
        {
            if (CargoInv == null) return 0;
            if (FreeSpaceFor() == 0)
            {
                Tell(player, "bucketfull", Lang.Get("modernmachinery:bucketfull"));
                return -1;
            }
            int n = 0;
            Entity[] items = World.GetEntitiesAround(BucketPoint, 2.2f, 2f, e => e is EntityItem ei && ei.Alive && ei.Itemstack != null);
            foreach (EntityItem ei in items.OfType<EntityItem>())
            {
                ItemStack s = ei.Itemstack.Clone();
                int moved = AddToCargo(s);
                if (moved <= 0) continue;
                n++;
                if (s.StackSize <= 0) ei.Die();
                else ei.Itemstack = s;
            }

            IBlockAccessor ba = World.BlockAccessor;
            int blocks = 0;
            foreach (BlockPos bp in AreaTargets(DigReachMin, DigReachMax, 0.9, 0, 1))
            {
                if (blocks >= MaxBlocksPerDig || FreeSpaceFor() == 0) break;
                Block b = ba.GetBlock(bp);
                if (!IsDiggableAt(ba, bp, b) || !MayBreak(player, bp)) continue;
                ItemStack[] d = TakeBlock(ba, bp, b, player);
                if (d == null) continue;
                blocks++;
                foreach (ItemStack s in d)
                {
                    AddToCargo(s);
                    if (s.StackSize > 0) World.SpawnItemEntity(s, BucketPoint);
                }
            }
            n += blocks;
            if (n == 0) return 0;
            if (ModernMachineryModSystem.Config.RequireFuel) SetFuel(serverFuel - FuelPerAction, forceSync: true);
            StartAnimation("scoop");
            wasWorking = true;
            return n;
        }

        /// <summary>Empties the bucket into the nearest dump truck in reach, or onto the ground. Returns how many items.</summary>
        public int LoaderUnload(IPlayer player)
        {
            if (CargoInv == null || CargoEmpty)
            {
                Tell(player, "bucketempty", Lang.Get("modernmachinery:bucketempty"));
                return 0;
            }
            List<EntityMachine> trucks = TrucksNear(BucketPoint, (float)UnloadRange);
            int items = 0;
            foreach (ItemSlot slot in CargoInv)
            {
                if (slot.Empty) continue;
                ItemStack s = slot.Itemstack;
                int before = s.StackSize;
                foreach (EntityMachine truck in trucks) truck.AddToCargo(s);
                if (trucks.Count == 0)
                {
                    World.SpawnItemEntity(s.Clone(), Local(3.0, 1.0, 0));
                    s.StackSize = 0;
                }
                items += before - s.StackSize;
                if (s.StackSize <= 0) slot.Itemstack = null;
                slot.MarkDirty();
            }
            if (trucks.Count > 0 && !CargoEmpty) Tell(player, "bedfull", Lang.Get("modernmachinery:bedfull"));
            StartAnimation("scoop");
            wasWorking = true;
            return items;
        }

        // ------------------------------------------------------------------ crane

        /// <summary>The block on the crane hook, or null.</summary>
        public Block HookBlock
        {
            get
            {
                ItemStack s = (WatchedAttributes[HookKey] as ITreeAttribute)?.GetItemstack("block");
                if (s == null) return null;
                s.ResolveBlockOrItem(World);
                return s.Block;
            }
        }

        private void SetHook(Block block)
        {
            if (block == null)
            {
                WatchedAttributes.RemoveAttribute(HookKey);
                return;
            }
            var tree = new TreeAttribute();
            tree.SetItemstack("block", new ItemStack(block));
            WatchedAttributes[HookKey] = tree;
            WatchedAttributes.MarkPathDirty(HookKey);
        }

        private void CraneAction(IPlayer player)
        {
            Entity driver = DriverSeat()?.Passenger;
            if (driver == null) return;
            Vec3d from = driver.Pos.XYZ.Add(driver.LocalEyePos);
            Vec3f d = EntityPos.GetViewVector(driver.Pos.Pitch, driver.Pos.Yaw);
            Vec3d to = from.AddCopy(d.X * CraneRange, d.Y * CraneRange, d.Z * CraneRange);
            BlockSelection bs = null;
            EntitySelection es = null;
            World.RayTraceForSelection(from, to, ref bs, ref es,
                (pos, block) => block != null && block.Id != 0 && !block.IsLiquid(),
                e => false);
            if (bs?.Position == null)
            {
                Tell(player, "cranenotarget", Lang.Get("modernmachinery:cranenotarget"));
                return;
            }
            bool ok = HookBlock == null ? CranePick(bs.Position, player) : CranePlace(bs.Position.AddCopy(bs.Face), player);
            if (!ok)
            {
                Tell(player, HookBlock == null ? "cranecantlift" : "cranecantplace",
                    Lang.Get(HookBlock == null ? "modernmachinery:cranecantlift" : "modernmachinery:cranecantplace"));
            }
        }

        private bool InCraneRange(BlockPos bp)
        {
            return bp.ToVec3d().Add(0.5, 0.5, 0.5).DistanceTo(Pos.XYZ) <= CraneRange + 1;
        }

        public static bool CanLift(IWorldAccessor world, BlockPos bp, Block b)
        {
            if (b == null || b.Id == 0 || b.IsLiquid()) return false;
            if (b.BlockMaterial == EnumBlockMaterial.Mantle) return false;          // bedrock
            if (b is BlockMultiblock) return false;                                 // one part of a bigger block
            if (world.BlockAccessor.GetBlockEntity(bp) != null) return false;      // chests, doors, machines...
            return true;
        }

        /// <summary>Lifts the block at <paramref name="bp"/> onto the hook (server).</summary>
        public bool CranePick(BlockPos bp, IPlayer player)
        {
            if (HookBlock != null || !InCraneRange(bp)) return false;
            IBlockAccessor ba = World.BlockAccessor;
            Block b = ba.GetBlock(bp);
            if (!CanLift(World, bp, b) || !MayBreak(player, bp)) return false;
            SetHook(b);
            ba.SetBlock(0, bp);
            ba.TriggerNeighbourBlockUpdate(bp);
            if (ModernMachineryModSystem.Config.RequireFuel) SetFuel(serverFuel - FuelPerAction, forceSync: true);
            return true;
        }

        /// <summary>Sets the hooked block down at <paramref name="bp"/>, if that spot is free (server).</summary>
        public bool CranePlace(BlockPos bp, IPlayer player)
        {
            Block hook = HookBlock;
            if (hook == null || !InCraneRange(bp)) return false;
            IBlockAccessor ba = World.BlockAccessor;
            Block there = ba.GetBlock(bp);
            if (there.Id != 0 && there.Replaceable < 6000) return false;
            if (!MayBuild(player, bp)) return false;   // a reinforcement still noted here is from a block that is gone
            if (EntityInTheWay(bp, hook)) return false;
            ba.SetBlock(hook.BlockId, bp);
            ba.TriggerNeighbourBlockUpdate(bp);
            SetHook(null);
            return true;
        }

        /// <summary>A creature, player or machine where the block would go (it would be trapped inside it).</summary>
        public bool EntityInTheWay(BlockPos bp, Block block)
        {
            Cuboidf[] boxes = block.GetCollisionBoxes(World.BlockAccessor, bp);
            if (boxes == null || boxes.Length == 0) return false;   // nothing solid: plants and the like
            Entity[] hit = World.GetIntersectingEntities(bp, boxes, e => !(e is EntityItem) && e.Alive);
            return hit != null && hit.Length > 0;
        }

        /// <summary>The machine was destroyed with a block on the hook: drop it as the item you'd get by picking it.</summary>
        private void DropHook(Vec3d at)
        {
            Block hook = HookBlock;
            if (hook == null) return;
            ItemStack stack = null;
            try { stack = hook.OnPickBlock(World, Pos.AsBlockPos); } catch (Exception) { }
            World.SpawnItemEntity(stack ?? new ItemStack(hook), at);
            SetHook(null);
        }

        // ------------------------------------------------------------------ look-at lines for the new machines

        private string WorkInfoText()
        {
            switch (Work)
            {
                case "blade": return Lang.Get(ToolDown ? "modernmachinery:info-blade-down" : "modernmachinery:info-blade-up");
                case "plough": return Lang.Get(ToolDown ? "modernmachinery:info-plough-down" : "modernmachinery:info-plough-up");
                case "crane":
                    Block hook = HookBlock;
                    return hook == null ? Lang.Get("modernmachinery:info-hook-empty")
                                        : Lang.Get("modernmachinery:info-hook", hook.GetPlacedBlockName(World, Pos.AsBlockPos));
                default: return null;
            }
        }
    }
}
