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
    public partial class EntityMachine : EntityBoat
    {
        public const string FuelKey = "mmFuel";

        // ---- per-machine settings from the entity JSON attributes ----
        public string MachineType { get; private set; } = "machine";
        public double MaxSpeed { get; private set; } = 0.05;
        public double ReverseFactor { get; private set; } = 0.5;
        public double TurnSpeed { get; private set; } = 0.03;
        public bool TurnInPlace { get; private set; }
        public int CargoSlots { get; private set; }
        public bool CanDig { get; private set; }
        /// <summary>What Jump does: dig, dump, blade, plough, loader, crane.</summary>
        public string Work { get; private set; } = "";
        /// <summary>Excavators, bulldozers and loaders unload into machines with this (the dump truck).</summary>
        public bool AcceptsLoads { get; private set; }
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

        private double serverFuel;
        private long lastActionMs = -100000;
        private long hopUntilMs;
        private bool wasWorking;
        private ICoreClientAPI capiM;

        // One per machine: the async particle thread ticks every machine, so a shared instance mixed up their positions.
        private readonly SimpleParticleProperties Smoke = new SimpleParticleProperties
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
                AcceptsLoads = a["acceptsLoads"].AsBool(AcceptsLoads);
                Work = a["work"].AsString(CanDig ? "dig" : CargoSlots > 0 ? "dump" : "");
                ReadWorkAttributes(a);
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
            capiM = api as ICoreClientAPI;
            InitInventories();
            InitLooks();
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

        /// <summary>
        /// The player lost the connection or left (server). The game leaves them in the seat, so the machine went on burning
        /// fuel and driving with the last keys they held, nobody else could get in, and after coming back they sat in a seat
        /// that didn't know them. They stay where they are, next to the controls, and can climb straight back in.
        /// </summary>
        public void PlayerLeft(string playerUid)
        {
            IMountableSeat[] seats = GetBehavior<EntityBehaviorSeatable>()?.Seats;
            if (seats == null || playerUid == null) return;
            foreach (IMountableSeat seat in seats)
            {
                if (!(seat.Passenger is EntityPlayer p) || p.PlayerUID != playerUid) continue;
                seat.DoTeleportOnUnmount = false;   // moving a player who is just leaving isn't safe
                p.TryUnmount();
                if (seat.Passenger == p) seat.DidUnmount(p);
                seat.DoTeleportOnUnmount = true;
                seat.Controls.StopAllMovement();
            }
        }

        /// <summary>
        /// The block row just above the ground the machine stands on. Rounded, not floored: on farmland, paths or slabs
        /// the machine's feet are inside the top block's row (e.g. y = k + 0.9375 on farmland at k), and flooring put
        /// every work area one row too low (the tractor couldn't harvest or plough from farmland).
        /// </summary>
        public int GroundY => (int)Math.Floor(Pos.Y + 0.5);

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
            TrackLocalDriver(seat);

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

        private bool drivenHere;

        /// <summary>
        /// While this client drives, the game ignores (but keeps queueing) server positions for the machine in its
        /// position interpolator. When the driver climbs out, the interpolator would replay that stale queue, so the
        /// machine jumped back to where the driver got in and slid over. Reset it to where the machine really is.
        /// </summary>
        private void TrackLocalDriver(IMountableSeat seat)
        {
            if (capiM == null) return;
            bool here = seat?.Passenger != null && seat.Passenger == capiM.World.Player?.Entity;
            if (drivenHere && !here) ResetInterpolation();
            drivenHere = here;
        }

        public void ResetInterpolation()
        {
            EntityBehaviorInterpolatePosition ip = GetBehavior<EntityBehaviorInterpolatePosition>();
            if (ip == null) return;
            EnumHandling handled = EnumHandling.PassThrough;
            ip.OnReceivedServerPos(true, ref handled);
        }

        /// <summary>Hop up a one-block ledge when driving into it (passive physics has no step height).</summary>
        private void TryStepUp(EntityPos pos)
        {
            if (!OnGround || !CollidedHorizontally) return;
            double dir = Math.Sign(ForwardSpeed);
            IBlockAccessor ba = World.BlockAccessor;
            int y = GroundY;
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
            ShowTool();
            if (World.Side != EnumAppSide.Server) return;

            TickCargoAge(dt);
            if (!ModernMachineryModSystem.Config.RequireFuel)
            {
                if (serverFuel < FuelCapacity) SetFuel(FuelCapacity, forceSync: true);
            }
            else
            {
                TickFuelSlot(dt);
            }

            IMountableSeat seat = DriverSeat();
            if (seat == null)
            {
                // the loader's scoop animation repeats, so it must be stopped too when the driver gets out
                if (wasWorking) { StopAnimation("dig"); StopAnimation("scoop"); wasWorking = false; }
                jumpWasDown = false;
                return;
            }
            ProcessControls(PlayerOf(seat.Passenger), seat.Controls, dt);
        }

        private bool jumpWasDown;

        /// <summary>
        /// Fuel use and the Jump action for one server tick. Digging, scooping and harvesting repeat while Jump is held;
        /// switches (blade, plough) and the crane act once per press, otherwise holding Jump flipped the blade up and
        /// down, or put the crane's block straight back where it was picked up.
        /// </summary>
        public void ProcessControls(IPlayer player, EntityControls c, float dt)
        {
            bool moving = c.Forward || c.Backward || c.Left || c.Right;
            if (serverFuel > 0 && ModernMachineryModSystem.Config.RequireFuel)
            {
                SetFuel(serverFuel - (moving ? MoveFuelPerSecond : IdleFuelPerSecond) * dt);
            }

            if (wasWorking && World.ElapsedMilliseconds - lastActionMs > ActionCooldownMs)
            {
                StopAnimation("dig");
                StopAnimation("scoop");
                wasWorking = false;
            }

            bool pressed = c.Jump && !jumpWasDown;
            jumpWasDown = c.Jump;
            bool repeats = Work == "dig" || Work == "loader" || (Work == "plough" && c.Sprint);
            if ((repeats ? c.Jump : pressed) && World.ElapsedMilliseconds - lastActionMs > ActionCooldownMs)
            {
                lastActionMs = World.ElapsedMilliseconds;
                if (!HasFuel) Tell(player, "nofuel", Lang.Get("modernmachinery:nofuel"));
                else DoAction(player, c);
            }
            TickContinuousWork(player, c);
        }

        /// <summary>Lets the self-test press Jump again straight away.</summary>
        public void ResetActionCooldown()
        {
            lastActionMs = -100000;
        }

        /// <summary>What the Jump key does, by machine.</summary>
        private void DoAction(IPlayer player, EntityControls c)
        {
            switch (Work)
            {
                case "dig":
                    if (Dig(player, c.Sprint) == 0) Tell(player, "nothingtodig", Lang.Get("modernmachinery:nothingtodig"));
                    break;
                case "dump":
                    if (Math.Abs(ForwardSpeed) > 0.01 || c.Forward || c.Backward) Tell(player, "stoptotip", Lang.Get("modernmachinery:stoptotip"));
                    else if (CargoEmpty) Tell(player, "bedempty", Lang.Get("modernmachinery:bedempty"));
                    else Dump();
                    break;
                case "blade":
                case "plough":
                    if (Work == "plough" && c.Sprint)
                    {
                        if (Harvest(player) == 0) Tell(player, "nothingtoharvest", Lang.Get("modernmachinery:nothingtoharvest"));
                    }
                    else
                    {
                        SetToolDown(!ToolDown);
                    }
                    break;
                case "loader":
                    if (c.Sprint) LoaderUnload(player);
                    else if (LoaderScoop(player) == 0)
                    {
                        if (CargoEmpty) Tell(player, "nothingtoscoop", Lang.Get("modernmachinery:nothingtoscoop"));
                        else LoaderUnload(player);
                    }
                    break;
                case "crane":
                    CraneAction(player);
                    break;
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

        /// <summary>Good news (refuelled, loaded) as a normal notification, not as a red error.</summary>
        private static void Inform(IPlayer player, string text)
        {
            (player as IServerPlayer)?.SendMessage(GlobalConstants.CurrentChatGroup, text, EnumChatType.Notification);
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
            Inform(player, Lang.Get("modernmachinery:refuelled", (int)serverFuel, (int)FuelCapacity));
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

        /// <summary>
        /// Diggable and safe to break: never a block holding an inventory (ground storage piles, baskets and the like).
        /// </summary>
        public static bool IsDiggableAt(IBlockAccessor ba, BlockPos bp, Block b)
        {
            if (!IsDiggable(b)) return false;
            return !(ba.GetBlockEntity(bp) is IBlockEntityContainer);
        }

        /// <summary>The blocks the bucket reaches at the given heights (relative to the ground the machine stands on), nearest first.</summary>
        public List<BlockPos> DigTargets(params int[] yOffsets)
        {
            var list = new List<BlockPos>();
            var seen = new HashSet<BlockPos>();
            int baseY = GroundY;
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
                    if (!IsDiggableAt(ba, bp, b)) continue;
                    if (!MayBreak(player, bp)) continue;
                    ItemStack[] d = TakeBlock(ba, bp, b, player);
                    if (d == null) continue;
                    drops.AddRange(d);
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

        /// <summary>Puts dug material into the dump trucks nearby, the nearest first, and drops the rest at <paramref name="spill"/>.</summary>
        public void Deliver(List<ItemStack> stacks, Vec3d spill)
        {
            List<EntityMachine> trucks = TrucksNear(Pos.XYZ, 8);
            foreach (ItemStack s in stacks)
            {
                foreach (EntityMachine truck in trucks) truck.AddToCargo(s);
                if (s.StackSize > 0) World.SpawnItemEntity(s, spill);
            }
        }

        /// <summary>The dump trucks in range that aren't completely full, nearest first.</summary>
        public List<EntityMachine> TrucksNear(Vec3d from, float range)
        {
            Entity[] near = World.GetEntitiesAround(from, range, 4, e => e is EntityMachine m && m != this && m.AcceptsLoads && m.Alive);
            return near.OfType<EntityMachine>()
                .Where(m => m.FreeSpaceFor() > 0)
                .OrderBy(m => m.Pos.SquareDistanceTo(from))
                .ToList();
        }

        public override void OnTesselation(ref Shape entityShape, string shapePathForLogging)
        {
            if (CargoSlots > 0 && CargoEmpty)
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

                if (itemslot.Empty && byEntity.Controls.ShiftKey)
                {
                    if (server) TryPickUp(byEntity, player);
                    return;
                }
                // Ctrl + right-click throws the stack in, whatever it is (coal, planks, dye) and wherever it hits the machine.
                if (!itemslot.Empty && CargoSlots > 0 && byEntity.Controls.CtrlKey)
                {
                    if (server) LoadByHand(itemslot, player);
                    return;
                }
                // Dye in a bucket/jug repaints, planks change the wood (1.6.0); anywhere on the machine.
                if (!itemslot.Empty && (DyeIn(itemslot.Itemstack, out _) != null || PlankWood(itemslot.Itemstack) != null))
                {
                    if (server)
                    {
                        if (PlankWood(itemslot.Itemstack) != null) ChangeWood(itemslot, player);
                        else Repaint(byEntity, itemslot, player);
                    }
                    return;
                }
                // Right-click on the hood / engine house opens the engine, on the back of the truck the bed.
                string part = ClickedPart(byEntity);
                if (part == EngineAP)
                {
                    OpenEngine(byEntity, player);
                    return;
                }
                if (part == CargoAP && CargoSlots > 0)
                {
                    OpenCargo(byEntity, player);
                    return;
                }
                if (!itemslot.Empty && FuelValue(itemslot.Itemstack) > 0)
                {
                    if (server) Refuel(itemslot, player);
                    return;
                }
            }
            base.OnInteract(byEntity, itemslot, hitPosition, mode);
        }

        private void LoadByHand(ItemSlot slot, IPlayer player)
        {
            int moved = AddToCargo(slot.Itemstack);   // takes what fits out of the stack in the hand
            if (moved <= 0)
            {
                Tell(player, "bedfull", Lang.Get("modernmachinery:bedfull"));
                return;
            }
            if (slot.StackSize <= 0) slot.Itemstack = null;
            slot.MarkDirty();
            Inform(player, Lang.Get("modernmachinery:loaded", moved));
        }

        private void TryPickUp(EntityAgent byEntity, IPlayer player)
        {
            if (!Alive) return;   // two clicks in one tick must not give two machines
            if (AnyoneAboard() || !CargoEmpty || HookBlock != null)
            {
                Tell(player, "cantpickup", Lang.Get("modernmachinery:cantpickup"));
                return;
            }
            Item item = World.GetItem(Code);
            if (item == null) return;
            var stack = new ItemStack(item);
            if (serverFuel > 0) stack.Attributes.SetFloat(FuelKey, (float)serverFuel);
            SaveLooksTo(stack);
            GiveEngineContents(byEntity);
            if (!byEntity.TryGiveItemStack(stack)) World.SpawnItemEntity(stack, Pos.XYZ);
            World.Logger.Audit("{0} picked up 1x{1} at {2}.", byEntity.GetName(), Code, Pos.AsBlockPos);
            Die();
        }

        /// <summary>
        /// Destroyed (fire, or anything else that kills it): drop the engine bay, the bed and the hooked block right
        /// away. Doing it in OnEntityDespawn was too late: the game removes a dead entity a moment after it dies.
        /// </summary>
        public override void Die(EnumDespawnReason reason = EnumDespawnReason.Death, DamageSource damageSourceForDeath = null)
        {
            if (Alive && World.Side == EnumAppSide.Server)
            {
                if (reason == EnumDespawnReason.Death)
                {
                    SpillInventories();
                    DropHook(Pos.XYZ.AddCopy(0, 1, 0));
                }
                LockInventories();
            }
            base.Die(reason, damageSourceForDeath);
        }

        /// <summary>Gone (picked up, destroyed, out of sight): the screens of its engine and bed close with it (client).</summary>
        public override void OnEntityDespawn(EntityDespawnData despawn)
        {
            if (capiM?.World?.Player?.Entity != null)
            {
                cargoDlg?.TryClose();
                engineDlg?.TryClose();
            }
            base.OnEntityDespawn(despawn);
        }

        private static ItemStack[] dyeBucketStacks, plankStacks;

        private static ItemStack[] DyeBucketStacks(IWorldAccessor world)
        {
            if (dyeBucketStacks != null) return dyeBucketStacks;
            var list = new List<ItemStack>();
            Block bucket = world.GetBlock(new AssetLocation("game:woodbucket"));
            if (bucket is BlockLiquidContainerBase lc)
            {
                foreach (string c in PaintColors)
                {
                    Item dye = world.GetItem(new AssetLocation("game:dye-" + c));
                    if (dye == null) continue;
                    var s = new ItemStack(bucket);
                    lc.SetContent(s, new ItemStack(dye, (int)(lc.CapacityLitres * 100)));
                    list.Add(s);
                }
            }
            return dyeBucketStacks = list.ToArray();
        }

        private static ItemStack[] PlankStacks(IWorldAccessor world)
        {
            return plankStacks ??= WoodTypes.Select(w => world.GetItem(new AssetLocation("game:plank-" + w)))
                .Where(i => i != null).Select(i => new ItemStack(i, PlanksPerChange)).ToArray();
        }

        public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player)
        {
            int index = (es?.SelectionBoxIndex ?? 0) - 1;
            AttachmentPointAndPose[] boxes = GetBehavior<EntityBehaviorSelectionBoxes>()?.selectionBoxes;
            string part = boxes != null && index >= 0 && index < boxes.Length ? boxes[index].AttachPoint?.Code : null;
            var list = new List<WorldInteraction>();
            if (part == EngineAP)
            {
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-openengine", MouseButton = EnumMouseButton.Right });
            }
            else if (part == CargoAP && CargoSlots > 0)
            {
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-opencargo", MouseButton = EnumMouseButton.Right });
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-load", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" });
            }
            else
            {
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-mount", MouseButton = EnumMouseButton.Right });
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-refuel", MouseButton = EnumMouseButton.Right, Itemstacks = FuelStacks(world) });
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-repaint", MouseButton = EnumMouseButton.Right, Itemstacks = DyeBucketStacks(world) });
                list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-rewood", MouseButton = EnumMouseButton.Right, Itemstacks = PlankStacks(world) });
                if (CargoSlots > 0)
                {
                    list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-load", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" });
                }
            }
            list.Add(new WorldInteraction { ActionLangCode = "modernmachinery:help-pickup", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift" });
            return list.ToArray();
        }

        private static ItemStack[] fuelStacks;

        /// <summary>Forget world-specific caches (called when the mod unloads, e.g. leaving a world).</summary>
        public static void ClearCaches()
        {
            fuelStacks = null;
            dyeBucketStacks = null;
            plankStacks = null;
        }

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
            return base.GetInfoText() + "\n" + MachineInfoText();
        }

        /// <summary>Our lines of the look-at text (fuel, load, empty seat). Separate so the server self-test can check it:
        /// the base GetInfoText includes the selection-box behaviour, which only works on a client.</summary>
        public string MachineInfoText()
        {
            var sb = new StringBuilder();
            sb.Append(Lang.Get("modernmachinery:info-fuel", (int)Math.Ceiling(Fuel), (int)FuelCapacity));
            if (PaintColor != DefaultPaint || WoodType != DefaultWood || Style != DefaultStyle)
            {
                sb.AppendLine();
                sb.Append(LooksInfoText());
            }
            if (CargoSlots > 0)
            {
                sb.AppendLine();
                sb.Append(Lang.Get(Work == "loader" ? "modernmachinery:info-bucket" : "modernmachinery:info-cargo",
                    Cargo.Count, CargoSlots, Cargo.Sum(s => s.StackSize)));
            }
            string work = WorkInfoText();
            if (work != null)
            {
                sb.AppendLine();
                sb.Append(work);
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
