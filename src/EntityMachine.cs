using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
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
    /// A drivable, fuel-burning land machine (excavator or dump truck), built on the game's boat entity so that
    /// mounting, seat syncing, client-side driving and collision with yaw all work the vanilla way.
    /// Differences from a boat: drives on land (not only in water), sinks, steps up one-block ledges, burns fuel,
    /// and has a work action on Jump (dig for the excavator, tip the bed for the truck).
    ///
    /// Orientation: the machine moves towards (sin yaw, cos yaw); see CLAUDE.md.
    /// </summary>
    public class EntityMachine : EntityBoat
    {
        public const string FuelKey = "mmFuel";
        public const string CargoKey = "mmCargo";

        // ---- per-machine settings from the entity JSON attributes ----
        public string MachineType { get; private set; } = "machine";
        public double MaxSpeed { get; private set; } = 0.05;
        public double ReverseFactor { get; private set; } = 0.5;
        public double TurnSpeed { get; private set; } = 0.03;
        public bool TurnInPlace { get; private set; }
        public int CargoSlots { get; private set; }
        public bool CanDig { get; private set; }
        public double DigReachMin { get; private set; } = 2.2;
        public double DigReachMax { get; private set; } = 3.4;
        public int MaxBlocksPerDig { get; private set; } = 6;
        public int DigDepth { get; private set; } = 3;
        public double DumpDistance { get; private set; } = 3.0;
        public int ActionCooldownMs { get; private set; } = 1000;
        public float FuelCapacity { get; private set; } = 1800;
        public float IdleFuelPerSecond { get; private set; } = 0.1f;
        public float MoveFuelPerSecond { get; private set; } = 1f;
        public float FuelPerAction { get; private set; } = 2f;
        public double StepProbe { get; private set; } = 2f;
        private double[] exhaust = { 0, 2, 0 };

        private readonly List<ItemStack> cargo = new List<ItemStack>();
        private double serverFuel;
        private long lastActionMs = -100000;
        private long hopUntilMs;
        private bool wasWorking;
        private ICoreClientAPI capiM;

        private static readonly SimpleParticleProperties Smoke = new SimpleParticleProperties
        {
            MinQuantity = 1,
            AddQuantity = 1,
            Color = ColorUtil.ToRgba(150, 50, 50, 50),
            MinPos = new Vec3d(),
            AddPos = new Vec3d(0.1, 0.1, 0.1),
            MinVelocity = new Vec3f(-0.05f, 0.5f, -0.05f),
            AddVelocity = new Vec3f(0.1f, 0.4f, 0.1f),
            LifeLength = 1.4f,
            GravityEffect = -0.03f,
            MinSize = 0.3f,
            MaxSize = 0.9f,
            ParticleModel = EnumParticleModel.Quad,
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 1.5f),
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -150f),
        };

        /// <summary>Unlike a boat, a machine sinks.</summary>
        public override float MaterialDensity => 2500f;

        public IReadOnlyList<ItemStack> Cargo => cargo;

        public float Fuel => WatchedAttributes.GetFloat(FuelKey);

        public bool HasFuel => Fuel > 0f;

        public override void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
        {
            base.Initialize(properties, api, InChunkIndex3d);
            JsonObject a = properties.Attributes;
            if (a != null)
            {
                MachineType = a["machineType"].AsString(MachineType);
                MaxSpeed = a["maxSpeed"].AsDouble(MaxSpeed);
                ReverseFactor = a["reverseFactor"].AsDouble(ReverseFactor);
                TurnSpeed = a["turnSpeed"].AsDouble(TurnSpeed);
                TurnInPlace = a["turnInPlace"].AsBool(TurnInPlace);
                CargoSlots = a["cargoSlots"].AsInt(CargoSlots);
                CanDig = a["canDig"].AsBool(CanDig);
                DigReachMin = a["digReachMin"].AsDouble(DigReachMin);
                DigReachMax = a["digReachMax"].AsDouble(DigReachMax);
                MaxBlocksPerDig = a["maxBlocksPerDig"].AsInt(MaxBlocksPerDig);
                DigDepth = a["digDepth"].AsInt(DigDepth);
                DumpDistance = a["dumpDistance"].AsDouble(DumpDistance);
                ActionCooldownMs = a["actionCooldownMs"].AsInt(ActionCooldownMs);
                FuelCapacity = a["fuelCapacity"].AsFloat(FuelCapacity);
                IdleFuelPerSecond = a["idleFuelPerSecond"].AsFloat(IdleFuelPerSecond);
                MoveFuelPerSecond = a["moveFuelPerSecond"].AsFloat(MoveFuelPerSecond);
                FuelPerAction = a["fuelPerAction"].AsFloat(FuelPerAction);
                StepProbe = a["stepProbe"].AsDouble(StepProbe);
                double[] ex = a["exhaust"].AsArray<double>(null);
                if (ex != null && ex.Length == 3) exhaust = ex;
            }

            serverFuel = WatchedAttributes.GetFloat(FuelKey);
            LoadCargo();
            capiM = api as ICoreClientAPI;
            if (capiM != null)
            {
                WatchedAttributes.RegisterModifiedListener(CargoKey, () => { LoadCargo(); MarkShapeModified(); });
            }
        }

        // ------------------------------------------------------------------ driving (runs on the driving client)

        /// <summary>The seat with the driver in it, or null.</summary>
        public IMountableSeat DriverSeat()
        {
            IMountableSeat[] seats = GetBehavior<EntityBehaviorSeatable>()?.Seats;
            if (seats == null) return null;
            foreach (IMountableSeat seat in seats)
            {
                if (seat.CanControl && seat.Passenger != null) return seat;
            }
            return null;
        }

        public bool AnyoneAboard()
        {
            IMountableSeat[] seats = GetBehavior<EntityBehaviorSeatable>()?.Seats;
            return seats != null && seats.Any(s => s.Passenger != null);
        }

        /// <summary>Forward direction on the ground: the way the machine drives.</summary>
        public Vec3d Forward => new Vec3d(Math.Sin(Pos.Yaw), 0, Math.Cos(Pos.Yaw));

        /// <summary>World position of a point given in machine coordinates (blocks: forward, up, to the side).</summary>
        public Vec3d Local(double fwd, double up, double side)
        {
            double s = Math.Sin(Pos.Yaw), c = Math.Cos(Pos.Yaw);
            return new Vec3d(Pos.X + s * fwd + c * side, Pos.Y + up, Pos.Z + c * fwd - s * side);
        }

        public override Vec2d SeatsToMotion(float dt)
        {
            // Not used for driving (see updateBoatAngleAndMotion); kept so nothing in the base class drives us.
            return new Vec2d();
        }

        protected override void updateBoatAngleAndMotion(float dt)
        {
            dt = Math.Min(0.5f, dt);
            EntityBehaviorSeatable seatable = GetBehavior<EntityBehaviorSeatable>();
            IMountableSeat seat = DriverSeat();
            if (seatable != null) seatable.Controller = seat?.Passenger;
            EntityControls c = seat?.Controls;

            double targetF = 0, targetA = 0;
            if (c != null && HasFuel)
            {
                if (c.Forward && !c.Backward) targetF = MaxSpeed;
                else if (c.Backward && !c.Forward) targetF = -MaxSpeed * ReverseFactor;
                double steer = (c.Left && !c.Right) ? 1 : (c.Right && !c.Left) ? -1 : 0;
                if (TurnInPlace)
                {
                    targetA = steer * TurnSpeed;
                }
                else
                {
                    double rolling = GameMath.Clamp(Math.Abs(ForwardSpeed) / (MaxSpeed * 0.3), 0, 1);
                    targetA = steer * TurnSpeed * rolling * Math.Sign(ForwardSpeed);
                }
            }

            double accel = targetF == 0 ? 3.0 : 1.2;
            ForwardSpeed += (targetF - ForwardSpeed) * Math.Min(1.0, dt * accel);
            if (targetF == 0 && Math.Abs(ForwardSpeed) < 0.0005) ForwardSpeed = 0;
            AngularVelocity += (targetA - AngularVelocity) * Math.Min(1.0, dt * 6.0);
            if (targetA == 0 && Math.Abs(AngularVelocity) < 0.0005) AngularVelocity = 0;

            EntityPos pos = Pos;
            bool grounded = OnGround || FeetInLiquid || Swimming || World.ElapsedMilliseconds < hopUntilMs;
            if (ForwardSpeed != 0 && grounded)
            {
                pos.Motion.X = Math.Sin(pos.Yaw) * ForwardSpeed;
                pos.Motion.Z = Math.Cos(pos.Yaw) * ForwardSpeed;
                TryStepUp(pos);
            }

            EntityBehaviorPassivePhysicsMultiBox phys = GetBehavior<EntityBehaviorPassivePhysicsMultiBox>();
            float dyaw = (float)AngularVelocity * dt * 30f;
            if (phys != null)
            {
                if (dyaw != 0)
                {
                    if (phys.AdjustCollisionBoxesToYaw(dt, push: true, pos.Yaw + dyaw)) pos.Yaw += dyaw;
                }
                else
                {
                    phys.AdjustCollisionBoxesToYaw(dt, push: true, pos.Yaw);
                }
            }
            else
            {
                pos.Yaw += dyaw;
            }
            pos.Roll = 0f;
        }

        /// <summary>Hop up a one-block ledge when driving into it (passive physics has no step height).</summary>
        private void TryStepUp(EntityPos pos)
        {
            if (!OnGround || !CollidedHorizontally) return;
            double dir = Math.Sign(ForwardSpeed);
            IBlockAccessor ba = World.BlockAccessor;
            int y = (int)Math.Floor(pos.Y + 0.05);
            bool ledge = false;
            foreach (double side in new[] { -0.8, 0, 0.8 })
            {
                Vec3d probe = Local(dir * StepProbe, 0, side);
                BlockPos bp = new BlockPos((int)Math.Floor(probe.X), y, (int)Math.Floor(probe.Z), pos.Dimension);
                if (!Solid(ba, bp)) continue;
                bp.Up();
                if (Solid(ba, bp)) return;          // a wall, not a ledge
                bp.Up();
                if (Solid(ba, bp)) return;
                ledge = true;
            }
            if (!ledge) return;
            // v^2 = 2 a h with a = gravity per 1/60 s step, h = 1.25 blocks
            double g = GlobalConstants.GravityPerSecond / 60.0;
            pos.Motion.Y = Math.Sqrt(2 * g * 1.25);
            hopUntilMs = World.ElapsedMilliseconds + 500;
        }

        private static bool Solid(IBlockAccessor ba, BlockPos bp)
        {
            Cuboidf[] boxes = ba.GetBlock(bp).GetCollisionBoxes(ba, bp);
            return boxes != null && boxes.Length > 0;
        }

        // ------------------------------------------------------------------ server: fuel and the work action

        public override void OnGameTick(float dt)
        {
            base.OnGameTick(dt);
            if (World.Side != EnumAppSide.Server) return;

            if (!ModernMachineryModSystem.Config.RequireFuel)
            {
                if (serverFuel < FuelCapacity) SetFuel(FuelCapacity, forceSync: true);
            }

            IMountableSeat seat = DriverSeat();
            if (seat == null)
            {
                if (wasWorking) { StopAnimation("dig"); wasWorking = false; }
                return;
            }
            EntityControls c = seat.Controls;
            bool moving = c.Forward || c.Backward || c.Left || c.Right;
            if (serverFuel > 0 && ModernMachineryModSystem.Config.RequireFuel)
            {
                SetFuel(serverFuel - (moving ? MoveFuelPerSecond : IdleFuelPerSecond) * dt);
            }

            if (wasWorking && World.ElapsedMilliseconds - lastActionMs > ActionCooldownMs)
            {
                StopAnimation("dig");
                wasWorking = false;
            }

            if (c.Jump && World.ElapsedMilliseconds - lastActionMs > ActionCooldownMs)
            {
                lastActionMs = World.ElapsedMilliseconds;
                IPlayer player = PlayerOf(seat.Passenger);
                if (!HasFuel)
                {
                    Tell(player, "nofuel", Lang.Get("modernmachinery:nofuel"));
                }
                else if (CanDig)
                {
                    int dug = Dig(player, c.Sprint);
                    if (dug == 0) Tell(player, "nothingtodig", Lang.Get("modernmachinery:nothingtodig"));
                }
                else if (CargoSlots > 0)
                {
                    if (Math.Abs(ForwardSpeed) > 0.01 || c.Forward || c.Backward)
                    {
                        Tell(player, "stoptotip", Lang.Get("modernmachinery:stoptotip"));
                    }
                    else if (cargo.Count == 0)
                    {
                        Tell(player, "bedempty", Lang.Get("modernmachinery:bedempty"));
                    }
                    else
                    {
                        Dump();
                    }
                }
            }
        }

        private IPlayer PlayerOf(Entity e)
        {
            return e is EntityPlayer ep ? World.PlayerByUid(ep.PlayerUID) : null;
        }

        private static void Tell(IPlayer player, string code, string text)
        {
            (player as IServerPlayer)?.SendIngameError("modernmachinery-" + code, text);
        }

        public void SetFuel(double value, bool forceSync = false)
        {
            serverFuel = GameMath.Clamp(value, 0, FuelCapacity);
            float synced = WatchedAttributes.GetFloat(FuelKey);
            if (forceSync || Math.Abs(synced - serverFuel) >= 1 || (serverFuel <= 0 && synced > 0))
            {
                WatchedAttributes.SetFloat(FuelKey, (float)serverFuel);
            }
        }

        /// <summary>Seconds of running one item of this stack gives, or 0 if it isn't a usable fuel.</summary>
        public static float FuelValue(ItemStack stack)
        {
            CombustibleProperties cp = stack?.Collectible?.CombustibleProps;
            if (cp == null || cp.BurnDuration <= 0) return 0;
            if (cp.BurnTemperature < ModernMachineryModSystem.Config.MinFuelTemperature) return 0;
            return cp.BurnDuration * ModernMachineryModSystem.Config.FuelPerBurnSecond;
        }

        /// <summary>Pours fuel from the slot into the tank. Returns the number of items used.</summary>
        public int Refuel(ItemSlot slot, IPlayer player)
        {
            float per = FuelValue(slot.Itemstack);
            if (per <= 0)
            {
                Tell(player, "notfuel", Lang.Get("modernmachinery:notfuel"));
                return 0;
            }
            double space = FuelCapacity - serverFuel;
            if (space < 1)
            {
                Tell(player, "tankfull", Lang.Get("modernmachinery:tankfull"));
                return 0;
            }
            int n = Math.Min(slot.StackSize, Math.Max(1, (int)(space / per)));
            if (player?.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                slot.TakeOut(n);
                slot.MarkDirty();
            }
            SetFuel(serverFuel + n * per, forceSync: true);
            Tell(player, "refuelled", Lang.Get("modernmachinery:refuelled", (int)serverFuel, (int)FuelCapacity));
            return n;
        }

        // ------------------------------------------------------------------ digging

        public static bool IsDiggable(Block b)
        {
            if (b == null || b.Id == 0 || b.IsLiquid()) return false;
            switch (b.BlockMaterial)
            {
                case EnumBlockMaterial.Soil:
                case EnumBlockMaterial.Gravel:
                case EnumBlockMaterial.Sand:
                case EnumBlockMaterial.Snow:
                case EnumBlockMaterial.Plant:
                case EnumBlockMaterial.Leaves:
                    return true;
                case EnumBlockMaterial.Stone:
                    return ModernMachineryModSystem.Config.AllowDiggingStone;
                default:
                    return false;
            }
        }

        /// <summary>The blocks the bucket reaches at the given heights (relative to the ground the machine stands on), nearest first.</summary>
        public List<BlockPos> DigTargets(params int[] yOffsets)
        {
            var list = new List<BlockPos>();
            var seen = new HashSet<BlockPos>();
            int baseY = (int)Math.Floor(Pos.Y + 0.05);
            foreach (int dy in yOffsets)
            {
                for (double d = DigReachMin; d <= DigReachMax + 1e-6; d += 0.6)
                {
                    foreach (double side in new[] { 0.0, -0.9, 0.9 })
                    {
                        Vec3d p = Local(d, 0, side);
                        var bp = new BlockPos((int)Math.Floor(p.X), baseY + dy, (int)Math.Floor(p.Z), Pos.Dimension);
                        if (seen.Add(bp)) list.Add(bp);
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// The layers one scoop tries, top first: what sticks up above the ground (ground level and one up), then one
        /// layer at a time below the ground down to <see cref="DigDepth"/>. Each scoop takes the highest layer that has
        /// something diggable, so pressing Jump again and again digs a pit. <paramref name="levelOnly"/> = only above
        /// the ground (for levelling hills without making holes).
        /// </summary>
        public List<int[]> DigLayers(bool levelOnly)
        {
            var layers = new List<int[]> { new[] { 0, 1 } };
            if (!levelOnly)
            {
                for (int dy = -1; dy >= -DigDepth; dy--) layers.Add(new[] { dy });
            }
            return layers;
        }

        /// <summary>Digs with the bucket. Returns how many blocks were dug.</summary>
        public int Dig(IPlayer player, bool levelOnly)
        {
            IBlockAccessor ba = World.BlockAccessor;
            var drops = new List<ItemStack>();
            int dug = 0;
            int dugAt = 0;
            foreach (int[] layer in DigLayers(levelOnly))
            {
                foreach (BlockPos bp in DigTargets(layer))
                {
                    if (dug >= MaxBlocksPerDig) break;
                    Block b = ba.GetBlock(bp);
                    if (!IsDiggable(b)) continue;
                    if (player != null && !World.Claims.TryAccess(player, bp, EnumBlockAccessFlags.BuildOrBreak)) continue;
                    ItemStack[] d = b.GetDrops(World, bp, player);
                    if (d != null) drops.AddRange(d.Where(s => s != null && s.StackSize > 0));
                    ba.BreakBlock(bp, player, 0f);
                    dug++;
                }
                if (dug > 0) { dugAt = layer[0]; break; }
            }
            if (dug == 0) return 0;

            if (ModernMachineryModSystem.Config.RequireFuel) SetFuel(serverFuel - FuelPerAction, forceSync: true);
            StartAnimation("dig");
            wasWorking = true;
            Deliver(drops, Local((DigReachMin + DigReachMax) / 2, dugAt + 1.2, 0));
            return dug;
        }

        /// <summary>Puts dug material into the nearest dump truck with room, or drops it at <paramref name="spill"/>.</summary>
        public void Deliver(List<ItemStack> stacks, Vec3d spill)
        {
            EntityMachine truck = NearestTruck(8);
            foreach (ItemStack s in stacks)
            {
                if (truck != null) truck.AddToCargo(s);
                if (s.StackSize > 0) World.SpawnItemEntity(s, spill);
            }
        }

        public EntityMachine NearestTruck(float range)
        {
            Entity[] near = World.GetEntitiesAround(Pos.XYZ, range, 4, e => e is EntityMachine m && m != this && m.CargoSlots > 0 && m.Alive);
            return near?.OfType<EntityMachine>()
                .Where(m => m.FreeSpaceFor() > 0)
                .OrderBy(m => m.Pos.SquareDistanceTo(Pos.XYZ))
                .FirstOrDefault();
        }

        // ------------------------------------------------------------------ cargo (dump truck)

        private int FreeSpaceFor()
        {
            return cargo.Count < CargoSlots ? 1 : cargo.Any(s => s.StackSize < s.Collectible.MaxStackSize) ? 1 : 0;
        }

        /// <summary>Moves as much of <paramref name="stack"/> as fits into the bed (server). Returns how many items went in.</summary>
        public int AddToCargo(ItemStack stack)
        {
            if (stack == null || stack.StackSize <= 0 || CargoSlots <= 0) return 0;
            int before = stack.StackSize;
            foreach (ItemStack have in cargo)
            {
                if (stack.StackSize <= 0) break;
                if (have.Collectible != stack.Collectible || !have.Equals(World, stack, GlobalConstants.IgnoredStackAttributes)) continue;
                int move = Math.Min(stack.StackSize, have.Collectible.MaxStackSize - have.StackSize);
                if (move <= 0) continue;
                have.StackSize += move;
                stack.StackSize -= move;
            }
            while (stack.StackSize > 0 && cargo.Count < CargoSlots)
            {
                ItemStack part = stack.Clone();
                part.StackSize = Math.Min(Math.Max(1, stack.Collectible.MaxStackSize), stack.StackSize);
                stack.StackSize -= part.StackSize;
                cargo.Add(part);
            }
            int moved = before - stack.StackSize;
            if (moved > 0) SaveCargo();
            return moved;
        }

        /// <summary>Tips the bed: everything in it is dropped behind the truck (server).</summary>
        public int Dump()
        {
            int items = 0;
            Vec3d at = Local(-DumpDistance, 0.6, 0);
            Vec3d back = Forward.Mul(-0.08);
            foreach (ItemStack s in cargo)
            {
                items += s.StackSize;
                var p = at.AddCopy((World.Rand.NextDouble() - 0.5) * 1.2, 0, (World.Rand.NextDouble() - 0.5) * 1.2);
                World.SpawnItemEntity(s, p, new Vec3d(back.X, 0.05, back.Z));
            }
            cargo.Clear();
            SaveCargo();
            StartAnimation("tip");
            World.RegisterCallback(_ => StopAnimation("tip"), 3000);
            return items;
        }

        private void SpillCargo()
        {
            foreach (ItemStack s in cargo) World.SpawnItemEntity(s, Pos.XYZ.AddCopy(0, 1, 0));
            cargo.Clear();
            SaveCargo();
        }

        public void SaveCargo()
        {
            var tree = new TreeAttribute();
            tree.SetInt("count", cargo.Count);
            for (int i = 0; i < cargo.Count; i++) tree.SetItemstack("s" + i, cargo[i]);
            WatchedAttributes[CargoKey] = tree;
            WatchedAttributes.MarkPathDirty(CargoKey);
        }

        public void LoadCargo()
        {
            cargo.Clear();
            if (!(WatchedAttributes[CargoKey] is ITreeAttribute tree)) return;
            int n = tree.GetInt("count");
            for (int i = 0; i < n; i++)
            {
                ItemStack s = tree.GetItemstack("s" + i);
                if (s == null) continue;
                s.ResolveBlockOrItem(World);
                if (s.Collectible != null && s.StackSize > 0) cargo.Add(s);
            }
        }

        public override void OnTesselation(ref Shape entityShape, string shapePathForLogging)
        {
            if (CargoSlots > 0 && cargo.Count == 0)
            {
                entityShape = entityShape.Clone();
                entityShape.RemoveElementByName("Load");
            }
            base.OnTesselation(ref entityShape, shapePathForLogging);
        }

        // ------------------------------------------------------------------ interaction

        public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode)
        {
            if (mode == EnumInteractMode.Interact && byEntity.MountedOn == null && itemslot != null)
            {
                IPlayer player = PlayerOf(byEntity);
                bool server = World.Side == EnumAppSide.Server;

                if (!itemslot.Empty && FuelValue(itemslot.Itemstack) > 0)
                {
                    if (server) Refuel(itemslot, player);
                    return;
                }
                if (!itemslot.Empty && CargoSlots > 0 && byEntity.Controls.CtrlKey)
                {
                    if (server) LoadByHand(itemslot, player);
                    return;
                }
                if (itemslot.Empty && byEntity.Controls.ShiftKey)
                {
                    if (server) TryPickUp(byEntity, player);
                    return;
                }
            }
            base.OnInteract(byEntity, itemslot, hitPosition, mode);
        }

        private void LoadByHand(ItemSlot slot, IPlayer player)
        {
            ItemStack s = slot.Itemstack.Clone();
            int moved = AddToCargo(s);
            if (moved <= 0)
            {
                Tell(player, "bedfull", Lang.Get("modernmachinery:bedfull"));
                return;
            }
            slot.TakeOut(moved);
            slot.MarkDirty();
            Tell(player, "loaded", Lang.Get("modernmachinery:loaded", moved));
        }

        private void TryPickUp(EntityAgent byEntity, IPlayer player)
        {
            if (AnyoneAboard() || cargo.Count > 0)
            {
                Tell(player, "cantpickup", Lang.Get("modernmachinery:cantpickup"));
                return;
            }
            Item item = World.GetItem(Code);
            if (item == null) return;
            var stack = new ItemStack(item);
            if (serverFuel > 0) stack.Attributes.SetFloat(FuelKey, (float)serverFuel);
            if (!byEntity.TryGiveItemStack(stack)) World.SpawnItemEntity(stack, Pos.XYZ);
            World.Logger.Audit("{0} picked up 1x{1} at {2}.", byEntity.GetName(), Code, Pos.AsBlockPos);
            Die();
        }

        public override void OnEntityDespawn(EntityDespawnData despawn)
        {
            if (World.Side == EnumAppSide.Server && despawn?.Reason == EnumDespawnReason.Death && cargo.Count > 0)
            {
                SpillCargo();
            }
            base.OnEntityDespawn(despawn);
        }

        public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player)
        {
            var list = new List<WorldInteraction>(base.GetInteractionHelp(world, es, player) ?? Array.Empty<WorldInteraction>())
            {
                new WorldInteraction { ActionLangCode = "modernmachinery:help-mount", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "modernmachinery:help-refuel", MouseButton = EnumMouseButton.Right, Itemstacks = FuelStacks(world) },
            };
            if (CargoSlots > 0)
            {
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-load", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" });
            }
            list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-pickup", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift" });
            return list.ToArray();
        }

        private static ItemStack[] fuelStacks;

        private static ItemStack[] FuelStacks(IWorldAccessor world)
        {
            if (fuelStacks != null) return fuelStacks;
            var list = new List<ItemStack>();
            foreach (string code in new[] { "game:ore-bituminouscoal", "game:ore-anthracite", "game:charcoal", "game:coke" })
            {
                Item it = world.GetItem(new AssetLocation(code));
                if (it != null) list.Add(new ItemStack(it));
            }
            return fuelStacks = list.ToArray();
        }

        public override string GetInfoText()
        {
            var sb = new StringBuilder(base.GetInfoText());
            sb.AppendLine();
            sb.Append(Lang.Get("modernmachinery:info-fuel", (int)Math.Ceiling(Fuel), (int)FuelCapacity));
            if (CargoSlots > 0)
            {
                sb.AppendLine();
                sb.Append(Lang.Get("modernmachinery:info-cargo", cargo.Count, CargoSlots, cargo.Sum(s => s.StackSize)));
            }
            if (!AnyoneAboard())
            {
                sb.AppendLine();
                sb.Append(Lang.Get("modernmachinery:info-nodriver"));
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ effects

        public override void OnAsyncParticleTick(float dt, IAsyncParticleManager manager)
        {
            // Not calling the boat's version: it makes water splashes.
            if (!HasFuel || DriverSeat() == null) return;
            if (World.Rand.NextDouble() > (Math.Abs(ForwardSpeed) > 0.005 ? 0.9 : 0.35)) return;
            Vec3d p = Local(exhaust[0], exhaust[1], exhaust[2]);
            Smoke.MinPos.Set(p.X - 0.05, p.Y, p.Z - 0.05);
            manager.Spawn(Smoke);
        }
    }
}
