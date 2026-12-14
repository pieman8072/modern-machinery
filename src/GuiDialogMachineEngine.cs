using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ModernMachinery
{
    /// <summary>
    /// The engine bay: a fuel slot (coal, charcoal, coke) that feeds the tank, and the tank level.
    /// Laid out like the vanilla quern dialog. Room is left for upgrade slots in a later version.
    /// </summary>
    public class GuiDialogMachineEngine : GuiDialog
    {
        private readonly InventoryGeneric inv;
        private readonly EntityMachine machine;
        private long tickId;
        private string lastText, lastLook;

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => false;
        public override bool UnregisterOnClose => true;

        public GuiDialogMachineEngine(InventoryGeneric inv, EntityMachine machine, ICoreClientAPI capi) : base(capi)
        {
            this.inv = inv;
            this.machine = machine;
            Compose();
        }

        private void Compose()
        {
            ElementBounds slotBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0.0, 30.0, 1, 1);
            ElementBounds labelBounds = ElementBounds.Fixed(64.0, 30.0, 240.0, 20.0);
            ElementBounds tankBounds = ElementBounds.Fixed(64.0, 52.0, 240.0, 20.0);
            ElementBounds lookBounds = ElementBounds.Fixed(0.0, 92.0, 180.0, 20.0);
            ElementBounds lookBtnBounds = ElementBounds.Fixed(184.0, 88.0, 120.0, 24.0);
            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(slotBounds, labelBounds, tankBounds, lookBounds, lookBtnBounds);
            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle)
                .WithFixedAlignmentOffset(0.0 - GuiStyle.DialogToScreenPadding, 0.0);

            SingleComposer = capi.Gui.CreateCompo("modernmachinery-engine-" + machine.EntityId, dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(Lang.Get("modernmachinery:dlg-engine-title"), () => TryClose())
                .BeginChildElements(bg)
                    .AddItemSlotGrid(inv, SendInvPacket, 1, new[] { 0 }, slotBounds, "fuelslot")
                    .AddStaticText(Lang.Get("modernmachinery:dlg-fuelslot"), CairoFont.WhiteDetailText(), labelBounds)
                    .AddDynamicText(TankText(), CairoFont.WhiteDetailText(), tankBounds, "tank")
                    .AddDynamicText(LookText(), CairoFont.WhiteDetailText(), lookBounds, "look")
                    .AddSmallButton(Lang.Get("modernmachinery:dlg-changelook"), OnChangeLook, lookBtnBounds)
                .EndChildElements()
                .Compose();
        }

        private string TankText()
        {
            return Lang.Get("modernmachinery:dlg-tank", (int)Math.Ceiling(machine.Fuel), (int)machine.FuelCapacity);
        }

        private string LookText() => Lang.Get("modernmachinery:dlg-look", EntityMachine.StyleName(machine.Style));

        private bool OnChangeLook()
        {
            capi.Network.SendEntityPacket(machine.EntityId, EntityMachine.PacketCycleStyle);
            return true;
        }

        private void SendInvPacket(object p)
        {
            capi.Network.SendEntityPacketWithOffset(machine.EntityId, EntityMachine.EnginePacketOffset, p);
        }

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            tickId = capi.Event.RegisterGameTickListener(_ =>
            {
                string t = TankText();
                if (t != lastText)
                {
                    lastText = t;
                    SingleComposer?.GetDynamicText("tank")?.SetNewText(t);
                }
                string l = LookText();
                if (l != lastLook)
                {
                    lastLook = l;
                    SingleComposer?.GetDynamicText("look")?.SetNewText(l);
                }
            }, 250);
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            capi.Event.UnregisterGameTickListener(tickId);
            capi.World.Player.InventoryManager.CloseInventoryAndSync(inv);
            SingleComposer?.GetSlotGrid("fuelslot")?.OnGuiClosed(capi);
        }

        public override void OnFinalizeFrame(float dt)
        {
            base.OnFinalizeFrame(dt);
            if (!machine.Alive || capi.World.Player.Entity.Pos.SquareDistanceTo(machine.Pos.XYZ) > EntityMachine.MaxReach * EntityMachine.MaxReach)
            {
                capi.Event.EnqueueMainThreadTask(() => TryClose(), "modernmachinery-closeengine");
            }
        }
    }
}
