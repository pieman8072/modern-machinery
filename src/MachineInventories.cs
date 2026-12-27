using System;
using System.Collections.Generic;
using System.Linq;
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
    /// The machine's two inventories, opened by right-clicking parts of the machine:
    ///  - engine bay (hood of the truck, engine house of the excavator): a fuel slot that feeds the tank,
    ///  - bed (back of the dump truck): the load.
    /// Same pattern as vanilla EntityBehaviorOpenableContainer: InventoryGeneric saved to WatchedAttributes on change,
    /// opened through the player's InventoryManager on both sides, slot clicks sent as entity packets.
    /// The clicked part = a selection box (EntityBehaviorSelectionBoxes) on an attachment point of the shape.
    /// </summary>
    public partial class EntityMachine
    {
        public const string EngineAP = "EngineAP";
        public const string CargoAP = "CargoAP";
        public const string EngineInvKey = "mmEngineInv";
        public const string CargoInvKey = "mmCargoInv";
        private const string OldCargoKey = "mmCargo";   // 1.0.x: plain list of stacks

        /// <summary>Entity packet ids: inventory packets are offset so the two inventories don't mix.</summary>
        public const int EnginePacketOffset = 0;
        public const int CargoPacketOffset = 5000;
        public const int PacketOpenEngine = 9001;
        public const int PacketOpenCargo = 9002;

        public InventoryGeneric EngineInv { get; private set; }
        public InventoryGeneric CargoInv { get; private set; }

        private GuiDialogMachineEngine engineDlg;
        private GuiDialogCreatureContents cargoDlg;
        private float feedAccum;

        /// <summary>Stacks in the bed (non-empty slots).</summary>
        public IReadOnlyList<ItemStack> Cargo =>
            CargoInv == null ? Array.Empty<ItemStack>() : CargoInv.Where(sl => !sl.Empty).Select(sl => sl.Itemstack).ToList();

        public bool CargoEmpty => CargoInv == null || CargoInv.Empty;

        private void InitInventories()
        {
            EngineInv = new InventoryGeneric(1, "mmengine-" + EntityId, Api, (id, inv) => new ItemSlotMachineFuel(inv));
            LoadInv(EngineInv, EngineInvKey);
            EngineInv.PutLocked = false;

            if (CargoSlots > 0)
            {
                CargoInv = new InventoryGeneric(CargoSlots, "mmcargo-" + EntityId, Api);
                LoadInv(CargoInv, CargoInvKey);
                CargoInv.PutLocked = false;
                if (World.Side == EnumAppSide.Server) MigrateOldCargo();
            }

            if (World.Side == EnumAppSide.Server)
            {
                EngineInv.SlotModified += _ => SaveInv(EngineInv, EngineInvKey);
                if (CargoInv != null) CargoInv.SlotModified += _ => SaveInv(CargoInv, CargoInvKey);
            }
            else
            {
                // keep the client's copy (and the load heap on the model) in step with the server
                WatchedAttributes.RegisterModifiedListener(EngineInvKey, () => LoadInv(EngineInv, EngineInvKey));
                if (CargoInv != null)
                {
                    WatchedAttributes.RegisterModifiedListener(CargoInvKey, () =>
                    {
                        bool wasEmpty = CargoInv.Empty;
                        LoadInv(CargoInv, CargoInvKey);
                        if (wasEmpty != CargoInv.Empty) MarkShapeModified();
                    });
                }
            }
        }

        private void LoadInv(InventoryGeneric inv, string key)
        {
            if (WatchedAttributes[key] is ITreeAttribute tree) inv.FromTreeAttributes(tree);
        }

        private void SaveInv(InventoryGeneric inv, string key)
        {
            var tree = new TreeAttribute();
            inv.ToTreeAttributes(tree);
            WatchedAttributes[key] = tree;
            WatchedAttributes.MarkPathDirty(key);
        }

        /// <summary>Saves the bed now (normally done on every slot change).</summary>
        public void SaveCargo()
        {
            if (CargoInv != null) SaveInv(CargoInv, CargoInvKey);
        }

        /// <summary>Reloads the bed from the saved attributes (used by the self-test).</summary>
        public void LoadCargo()
        {
            if (CargoInv != null) LoadInv(CargoInv, CargoInvKey);
        }

        /// <summary>Trucks saved by 1.0.x kept their load as a plain list; move it into the bed inventory once.</summary>
        private void MigrateOldCargo()
        {
            if (!(WatchedAttributes[OldCargoKey] is ITreeAttribute old)) return;
            int n = old.GetInt("count");
            var spill = new List<ItemStack>();
            for (int i = 0; i < n; i++)
            {
                ItemStack s = old.GetItemstack("s" + i);
                if (s == null) continue;
                s.ResolveBlockOrItem(World);
                if (s.Collectible == null) continue;
                AddToCargo(s);
                if (s.StackSize > 0) spill.Add(s);
            }
            WatchedAttributes.RemoveAttribute(OldCargoKey);
            foreach (ItemStack s in spill) World.SpawnItemEntity(s, Pos.XYZ.AddCopy(0, 1, 0));
            SaveCargo();
        }

        // ------------------------------------------------------------------ cargo

        public int FreeSpaceFor()
        {
            if (CargoInv == null) return 0;
            return CargoInv.Any(sl => sl.Empty || sl.StackSize < sl.Itemstack.Collectible.MaxStackSize) ? 1 : 0;
        }

        /// <summary>Moves as much of <paramref name="stack"/> as fits into the bed (server). Returns how many items went in.</summary>
        public int AddToCargo(ItemStack stack)
        {
            if (stack == null || stack.StackSize <= 0 || CargoInv == null) return 0;
            int before = stack.StackSize;
            // Merged the game's way: age and heat are averaged, and food of a very different age gets a slot of its own.
            var from = new DummySlot(stack);
            UpdateAge(from);
            foreach (ItemSlot slot in CargoInv)
            {
                if (from.Empty) break;
                if (slot.Itemstack?.Collectible != from.Itemstack.Collectible) continue;
                UpdateAge(slot);
                if (slot.Itemstack?.Collectible == from.Itemstack.Collectible) from.TryPutInto(World, slot, from.StackSize);
            }
            if (from.Empty) stack.StackSize = 0;
            foreach (ItemSlot slot in CargoInv)
            {
                if (stack.StackSize <= 0) break;
                if (!slot.Empty) continue;
                ItemStack part = stack.Clone();
                part.StackSize = Math.Min(Math.Max(1, stack.Collectible.MaxStackSize), stack.StackSize);
                stack.StackSize -= part.StackSize;
                slot.Itemstack = part;
                slot.MarkDirty();
            }
            return before - stack.StackSize;
        }

        /// <summary>
        /// Brings the age of the stack in a slot up to date. Food that has gone off turns into rot here; if that happened
        /// inside the game's own merge, the merge would fail with an error.
        /// </summary>
        private void UpdateAge(ItemSlot slot)
        {
            slot.Itemstack?.Collectible?.UpdateAndGetTransitionStates(World, slot);
        }

        private float ageAccum;

        private void TickCargoAge(float dt)
        {
            ageAccum += dt;
            if (ageAccum < 10f) return;   // as often as a chest
            ageAccum = 0;
            AgeCargo();
        }

        /// <summary>
        /// Food in the bed ages like food in a chest (server). The game only looks after the inventories of players and
        /// blocks: a harvest was fresh again each time the world was opened, and never turned to rot in the truck.
        /// </summary>
        public void AgeCargo()
        {
            if (CargoEmpty) return;
            ITreeAttribute saved = (WatchedAttributes[CargoInvKey] as ITreeAttribute)?.GetTreeAttribute("slots");
            bool save = false;
            for (int i = 0; i < CargoInv.Count; i++)
            {
                UpdateAge(CargoInv[i]);
                // the first time a stack gets an age it has to be saved, or it would start again with the next session
                save |= HasAge(CargoInv[i].Itemstack) && !HasAge(saved?.GetItemstack(i.ToString()));
            }
            if (save) SaveCargo();
        }

        private static bool HasAge(ItemStack s) => s?.Attributes?.HasAttribute("transitionstate") == true;

        /// <summary>Tips the bed: everything in it is dropped behind the truck (server). Returns the number of items.</summary>
        public int Dump()
        {
            if (CargoInv == null) return 0;
            int items = 0;
            Vec3d at = Local(-DumpDistance, 0.6, 0);
            Vec3d back = Forward.Mul(-0.08);
            foreach (ItemSlot slot in CargoInv)
            {
                if (slot.Empty) continue;
                ItemStack s = slot.TakeOutWhole();
                items += s.StackSize;
                var p = at.AddCopy((World.Rand.NextDouble() - 0.5) * 1.2, 0, (World.Rand.NextDouble() - 0.5) * 1.2);
                World.SpawnItemEntity(s, p, new Vec3d(back.X, 0.05, back.Z));
                slot.MarkDirty();
            }
            StartAnimation("tip");
            World.RegisterCallback(_ => StopAnimation("tip"), 3000);
            return items;
        }

        private void SpillInventories()
        {
            Vec3d at = Pos.XYZ.AddCopy(0, 1, 0);
            EngineInv?.DropAll(at);
            CargoInv?.DropAll(at);
        }

        /// <summary>
        /// The machine is gone but another player may still have its bed or engine open: whatever they put in now would be
        /// lost, so the slots stop taking things and the game hands the items back.
        /// </summary>
        private void LockInventories()
        {
            if (EngineInv != null) EngineInv.PutLocked = true;
            if (CargoInv != null) CargoInv.PutLocked = true;
        }

        private void GiveEngineContents(EntityAgent byEntity)
        {
            foreach (ItemSlot slot in EngineInv)
            {
                if (slot.Empty) continue;
                ItemStack s = slot.TakeOutWhole();
                if (!byEntity.TryGiveItemStack(s)) World.SpawnItemEntity(s, Pos.XYZ.AddCopy(0, 1, 0));
                slot.MarkDirty();
            }
        }

        // ------------------------------------------------------------------ engine: the fuel slot feeds the tank

        /// <summary>Burns fuel items from the engine's fuel slot into the tank while there is room (server).</summary>
        public int FeedFromFuelSlot()
        {
            ItemSlot slot = EngineInv?[0];
            if (slot == null || slot.Empty) return 0;
            float per = FuelValue(slot.Itemstack);
            if (per <= 0) return 0;
            int n = 0;
            while (!slot.Empty && FuelCapacity - serverFuel >= per)
            {
                slot.TakeOut(1);
                SetFuel(serverFuel + per, forceSync: true);
                n++;
            }
            if (n > 0) slot.MarkDirty();
            return n;
        }

        private void TickFuelSlot(float dt)
        {
            feedAccum += dt;
            if (feedAccum < 1f) return;
            feedAccum = 0;
            FeedFromFuelSlot();
        }

        // ------------------------------------------------------------------ which part was clicked

        /// <summary>The attachment point code of the selection box the player is looking at, or null for the body.</summary>
        public string ClickedPart(EntityAgent byEntity)
        {
            int index = ((byEntity as EntityPlayer)?.EntitySelection?.SelectionBoxIndex ?? 0) - 1;
            AttachmentPointAndPose[] boxes = GetBehavior<EntityBehaviorSelectionBoxes>()?.selectionBoxes;
            if (boxes == null || index < 0 || index >= boxes.Length) return null;
            return boxes[index].AttachPoint?.Code;
        }

        public const double MaxReach = 8;

        private bool InReach(EntityAgent byEntity)
        {
            return byEntity.Pos.SquareDistanceTo(Pos.XYZ) <= MaxReach * MaxReach;   // same as the dialogs
        }

        // ------------------------------------------------------------------ opening the dialogs

        private void OpenEngine(EntityAgent byEntity, IPlayer player)
        {
            if (player == null || !InReach(byEntity)) return;
            if (World.Side == EnumAppSide.Server)
            {
                OpenOnServer(player, EngineInv);
                return;
            }
            var capi = (ICoreClientAPI)Api;
            if (engineDlg != null) { engineDlg.TryClose(); return; }
            player.InventoryManager.OpenInventory(EngineInv);
            engineDlg = new GuiDialogMachineEngine(EngineInv, this, capi);
            if (engineDlg.TryOpen())
            {
                capi.Network.SendPacketClient(EngineInv.Open(player));
                capi.Network.SendEntityPacket(EntityId, PacketOpenEngine);
            }
            engineDlg.OnClosed += () => { engineDlg?.Dispose(); engineDlg = null; };
        }

        private void OpenCargo(EntityAgent byEntity, IPlayer player)
        {
            if (player == null || CargoInv == null || !InReach(byEntity)) return;
            if (World.Side == EnumAppSide.Server)
            {
                OpenOnServer(player, CargoInv);
                return;
            }
            var capi = (ICoreClientAPI)Api;
            if (cargoDlg != null) { cargoDlg.TryClose(); return; }
            player.InventoryManager.OpenInventory(CargoInv);
            cargoDlg = new GuiDialogCreatureContents(CargoInv, this, capi, "modernmachinery-cargo", "modernmachinery:dlg-cargo-title")
            {
                packetIdOffset = CargoPacketOffset
            };
            if (cargoDlg.TryOpen())
            {
                capi.Network.SendPacketClient(CargoInv.Open(player));
                capi.Network.SendEntityPacket(EntityId, PacketOpenCargo);
            }
            cargoDlg.OnClosed += () => { cargoDlg?.Dispose(); cargoDlg = null; };
        }

        /// <summary>Opens the inventory for the player on the server and sends them its full contents.</summary>
        private void OpenOnServer(IPlayer player, InventoryGeneric inv)
        {
            player.InventoryManager.OpenInventory(inv);
            for (int i = 0; i < inv.Count; i++) inv.MarkSlotDirty(i);
        }

        public override void OnReceivedClientPacket(IServerPlayer player, int packetid, byte[] data)
        {
            bool allowed = player?.Entity != null && InReach(player.Entity) && Alive;
            if (packetid == PacketOpenEngine || packetid == PacketOpenCargo)
            {
                InventoryGeneric inv = packetid == PacketOpenEngine ? EngineInv : CargoInv;
                if (allowed && inv != null) OpenOnServer(player, inv);
                return;
            }
            if (packetid == PacketCycleStyle)
            {
                if (allowed) CycleStyle();
                return;
            }
            if (packetid >= CargoPacketOffset && packetid < CargoPacketOffset + 1000)
            {
                if (CargoInv == null) return;
                if (!allowed) { CargoInv.InvNetworkUtil.SendInventoryRollback(player, packetid - CargoPacketOffset, data); return; }
                CargoInv.InvNetworkUtil.HandleClientPacket(player, packetid - CargoPacketOffset, data);
                return;
            }
            if (packetid >= EnginePacketOffset && packetid < EnginePacketOffset + 1000)
            {
                if (!allowed) { EngineInv.InvNetworkUtil.SendInventoryRollback(player, packetid - EnginePacketOffset, data); return; }
                EngineInv.InvNetworkUtil.HandleClientPacket(player, packetid - EnginePacketOffset, data);
                return;
            }
            base.OnReceivedClientPacket(player, packetid, data);
        }
    }

    /// <summary>The engine's fuel slot: only takes fuels hot enough to run an engine.</summary>
    public class ItemSlotMachineFuel : ItemSlot
    {
        public ItemSlotMachineFuel(InventoryBase inventory) : base(inventory) { }

        public override bool CanHold(ItemSlot sourceSlot)
        {
            return base.CanHold(sourceSlot) && EntityMachine.FuelValue(sourceSlot?.Itemstack) > 0;
        }

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        {
            return base.CanTakeFrom(sourceSlot, priority) && EntityMachine.FuelValue(sourceSlot?.Itemstack) > 0;
        }
    }
}
