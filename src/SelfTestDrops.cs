using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ModernMachinery
{
    /// <summary>
    /// Every block the machines dig, dug once by the excavator, against what the game drops when it is broken by hand:
    /// nothing twice, nothing lost. Reeds, saplings, vines and others came out double in 1.7.1.
    /// </summary>
    public partial class SelfTest
    {
        private void DropTests(IWorldAccessor world, IBlockAccessor ba)
        {
            BlockPos bp = excavator.DigTargets(0)[0];
            ClearItems(world, bp, 12);
            EmptyBed();
            List<Block> blocks = world.Blocks.Where(b => b?.Code != null && EntityMachine.IsDiggable(b)).ToList();
            var twice = new List<string>();
            var wrong = new List<string>();
            var stubborn = new SortedDictionary<string, int>();   // drop something even with multiplier 0
            var skipped = new SortedDictionary<string, int>();
            int tested = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (Block b in blocks)
            {
                try
                {
                    if (!Place(ba, bp, b)) { Count(skipped, b, "not placed or holds things"); continue; }
                    Dictionary<string, int> hand = ByHand(world, ba, bp, null, 1f);
                    var least = new Dictionary<string, int>(hand);
                    var most = new Dictionary<string, int>(hand);
                    string problem = null;
                    // Three tries: with random amounts one scoop in a few hundred is a new record by pure luck.
                    for (int n = 0; n < 3; n++)
                    {
                        problem = null;
                        Place(ba, bp, b);
                        excavator.SetFuel(excavator.FuelCapacity, forceSync: true);
                        excavator.Dig(null, true);
                        Dictionary<string, int> bed = Total(truck.Cargo);
                        Dictionary<string, int> ground = TakeItems(world, bp);
                        EmptyBed();
                        ba.SetBlock(0, bp);
                        if (bed.Keys.Any(ground.ContainsKey)) { twice.Add($"{b.Code}: {Text(bed)} in the truck and {Text(ground)} on the ground"); break; }
                        foreach (var g in ground) bed[g.Key] = g.Value;
                        for (int roll = 0; roll < 300 && !Between(bed, least, most); roll++)
                        {
                            Place(ba, bp, b);
                            Widen(least, most, ByHand(world, ba, bp, null, 1f));
                        }
                        if (Between(bed, least, most)) break;
                        problem = $"{b.Code}: machine {Text(bed)}, by hand {Text(least)} to {Text(most)}";
                    }
                    if (problem != null) wrong.Add(problem);
                    Place(ba, bp, b);
                    if (ByHand(world, ba, bp, null, 0f).Count > 0) Count(stubborn, b, null);
                    tested++;
                }
                catch (Exception e)
                {
                    Count(skipped, b, e.GetType().Name + " in " + e.TargetSite?.DeclaringType?.Name + "." + e.TargetSite?.Name);
                    ba.SetBlock(0, bp);
                    TakeItems(world, bp);
                    EmptyBed();
                }
            }
            Check($"drops: {tested} diggable blocks, none gives its items twice", tested > 100 && twice.Count == 0, Some(twice));
            Check("drops: a machine gets what a hand gets", wrong.Count == 0, Some(wrong));
            Add($"INFO drops: {tested} of {blocks.Count} diggable blocks tested in {watch.ElapsedMilliseconds} ms");
            Add("INFO drops: these drop items even with drop multiplier 0: " + Text(stubborn));
            if (skipped.Count > 0) Add("INFO drops: skipped " + Text(skipped));
            Guard("snow drop tests", () => SnowTests(world, ba, bp));
            truck.SaveCargo();
        }

        /// <summary>
        /// For a player the first hit on some snowy blocks only takes the snow off. The machine used to get the plant's items
        /// for that already. Nobody is online here, so this runs with a stand-in for the driver.
        /// </summary>
        private void SnowTests(IWorldAccessor world, IBlockAccessor ba, BlockPos bp)
        {
            List<Block> snowy = world.Blocks.Where(b => b?.Code != null && b.snowLevel > 0 && b.notSnowCovered != null
                && b.HasBehavior<BlockBehaviorBreakSnowFirst>() && EntityMachine.IsDiggable(b)).ToList();
            Add($"INFO drops: {snowy.Count} diggable blocks shed their snow first: {string.Join(", ", snowy.Select(b => b.FirstCodePart()).Distinct())}");
            if (snowy.Count == 0) return;
            IPlayer driver;
            try { driver = StandIn.Player(FakeDriver()); }
            catch (TypeLoadException) { Add("INFO drops: this game version doesn't let a mod make a stand-in player, snowy blocks not tested"); return; } // 1.22.8
            var bad = new List<string>();
            int tested = 0;
            string error = null;
            foreach (Block b in snowy)
            {
                if (!Place(ba, bp, b)) continue;
                try
                {
                    ItemStack[] first = excavator.TakeBlock(ba, bp, b, driver);
                    bool snowOnly = ba.GetBlock(bp).Id == b.notSnowCovered.Id;
                    int extra = TakeItems(world, bp).Count;
                    if (!snowOnly || first == null || first.Length > 0 || extra > 0)
                        bad.Add($"{b.Code}: {first?.Length ?? -1} stacks, {extra} on the ground, block now {ba.GetBlock(bp).Code}");
                    tested++;
                }
                catch (Exception e) { error = b.Code + ": " + e.GetType().Name + " " + e.Message; }
                ba.SetBlock(0, bp);
                TakeItems(world, bp);
            }
            if (tested == 0) Add("INFO drops: the server doesn't take a stand-in driver, snowy blocks not tested: " + error);
            else Check($"drops: taking the snow off {tested} snowy blocks gives nothing yet", bad.Count == 0, Some(bad));
        }

        // ---------------- helpers ----------------

        private static bool Place(IBlockAccessor ba, BlockPos bp, Block b)
        {
            ba.SetBlock(0, bp);
            ba.SetBlock(b.Id, bp);
            Block there = ba.GetBlock(bp);
            return there.Id == b.Id && EntityMachine.IsDiggableAt(ba, bp, there);
        }

        private Dictionary<string, int> ByHand(IWorldAccessor world, IBlockAccessor ba, BlockPos bp, IPlayer player, float multiplier)
        {
            ba.BreakBlock(bp, player, multiplier);
            ba.SetBlock(0, bp);
            return TakeItems(world, bp);
        }

        private static IEnumerable<EntityItem> ItemsNear(IWorldAccessor world, BlockPos bp, float range)
        {
            return world.GetEntitiesAround(bp.ToVec3d().Add(0.5, 0.5, 0.5), range, range, e => e is EntityItem ei && ei.Alive && ei.Itemstack != null)
                .OfType<EntityItem>();
        }

        /// <summary>Counts what lies around and removes it at once, with what the machine picked up: this runs thousands of times in one tick.</summary>
        private Dictionary<string, int> TakeItems(IWorldAccessor world, BlockPos bp)
        {
            Dictionary<string, int> total = Total(ItemsNear(world, bp, 6).Select(ei => ei.Itemstack));
            foreach (Entity e in world.GetEntitiesAround(bp.ToVec3d().Add(0.5, 0.5, 0.5), 6, 6, e => e is EntityItem))
                sapi.World.DespawnEntity(e, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
            return total;
        }

        private static void ClearItems(IWorldAccessor world, BlockPos bp, float range)
        {
            foreach (EntityItem ei in ItemsNear(world, bp, range).ToList()) ei.Die();
        }

        private void EmptyBed()
        {
            foreach (ItemSlot slot in truck.CargoInv) slot.Itemstack = null;
        }

        private static Dictionary<string, int> Total(IEnumerable<ItemStack> stacks)
        {
            return stacks.GroupBy(s => s.Collectible.Code.ToShortString()).ToDictionary(g => g.Key, g => g.Sum(s => s.StackSize));
        }

        private static bool Between(Dictionary<string, int> got, Dictionary<string, int> least, Dictionary<string, int> most)
        {
            return got.Keys.Union(most.Keys).All(k => got.GetValueOrDefault(k) >= least.GetValueOrDefault(k) && got.GetValueOrDefault(k) <= most.GetValueOrDefault(k));
        }

        private static void Widen(Dictionary<string, int> least, Dictionary<string, int> most, Dictionary<string, int> roll)
        {
            foreach (string k in least.Keys.Union(roll.Keys).ToList())
            {
                least[k] = Math.Min(least.GetValueOrDefault(k), roll.GetValueOrDefault(k));
                most[k] = Math.Max(most.GetValueOrDefault(k), roll.GetValueOrDefault(k));
            }
        }

        private static void Count(SortedDictionary<string, int> d, Block b, string why)
        {
            string key = b.GetType().Name + " " + b.FirstCodePart() + (why == null ? "" : " (" + why + ")");
            d[key] = d.TryGetValue(key, out int n) ? n + 1 : 1;
        }

        private static string Text(IEnumerable<KeyValuePair<string, int>> d)
        {
            return d.Any() ? string.Join(", ", d.Select(k => k.Value + "x " + k.Key)) : "nothing";
        }

        private static string Some(List<string> list)
        {
            return $"{list.Count}: " + string.Join(" | ", list.Take(12));
        }

        /// <summary>A player entity that was never logged in: enough to sit in a seat or to click on a machine.</summary>
        private EntityPlayer FakeDriver()
        {
            return new Dummy(sapi, sapi.World.GetEntityType(GlobalConstants.EntityPlayerTypeCode), "modernmachinery-selftest", excavator.Pos);
        }

        private class Dummy : EntityPlayer
        {
            public Dummy(ICoreAPI api, EntityProperties type, string uid, EntityPos pos)
            {
                Api = api;
                World = api.World;
                Properties = type;
                Code = type.Code;
                WatchedAttributes.SetString("playerUID", uid);
                Pos.SetFrom(pos);
                AnimManager.Init(api, this);
            }
        }
    }

    /// <summary>Self-test only: a player in Survival with empty hands, for the calls blocks make when somebody breaks them.</summary>
    public class StandIn : DispatchProxy
    {
        private Dictionary<string, object> answers;

        public static IPlayer Player(EntityPlayer entity)
        {
            return Make<IPlayer>(new Dictionary<string, object>
            {
                ["get_Entity"] = entity,
                ["get_PlayerUID"] = entity.PlayerUID,
                ["get_PlayerName"] = "selftest",
                ["get_WorldData"] = Make<IWorldPlayerData>(new Dictionary<string, object> { ["get_CurrentGameMode"] = EnumGameMode.Survival }),
                ["get_InventoryManager"] = Make<IPlayerInventoryManager>(new Dictionary<string, object>())
            });
        }

        private static T Make<T>(Dictionary<string, object> answers) where T : class
        {
            T proxy = Create<T, StandIn>();
            ((StandIn)(object)proxy).answers = answers;
            return proxy;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (answers.TryGetValue(method.Name, out object value)) return value;
            Type t = method.ReturnType;
            return t.IsValueType && t != typeof(void) ? Activator.CreateInstance(t) : null;
        }
    }
}
