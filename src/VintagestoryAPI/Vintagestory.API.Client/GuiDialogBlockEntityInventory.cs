using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vintagestory.API.Client;

/// <summary>
/// A block entity inventory system for things like a campfire, or other things like that.
/// </summary>
public class GuiDialogBlockEntityInventory : GuiDialogBlockEntity
{
	private int cols;

	private EnumPosFlag screenPos;

	public int packetIdOffset;

	public override double DrawOrder => 0.2;

	public GuiDialogBlockEntityInventory(string dialogTitle, InventoryBase inventory, BlockPos blockEntityPos, int cols, ICoreClientAPI capi)
		: this(dialogTitle, inventory, blockEntityPos, 0, cols, capi)
	{
	}

	public GuiDialogBlockEntityInventory(string dialogTitle, InventoryBase inventory, BlockPos blockEntityPos, int packetIdOffset, int cols, ICoreClientAPI capi)
		: base(dialogTitle, inventory, blockEntityPos, capi)
	{
		if (IsDuplicate)
		{
			return;
		}
		this.cols = cols;
		this.packetIdOffset = packetIdOffset;
		double elementToDialogPadding = GuiStyle.ElementToDialogPadding;
		double unscaledSlotPadding = GuiElementItemSlotGridBase.unscaledSlotPadding;
		int num = (int)Math.Ceiling((float)inventory.Count / (float)cols);
		int num2 = Math.Min(num, 7);
		ElementBounds elementBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding, unscaledSlotPadding, cols, num2);
		ElementBounds elementBounds2 = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0.0, 0.0, cols, num);
		ElementBounds elementBounds3 = elementBounds.ForkBoundingParent(6.0, 6.0, 6.0, 6.0);
		screenPos = GetFreePos("smallblockgui");
		if (num2 < num)
		{
			ElementBounds elementBounds4 = elementBounds.CopyOffsetedSibling();
			elementBounds4.fixedHeight -= 3.0;
			ElementBounds elementBounds5 = elementBounds3.ForkBoundingParent(elementToDialogPadding, elementToDialogPadding + 30.0, elementToDialogPadding + 20.0, elementToDialogPadding).WithFixedAlignmentOffset(IsRight(screenPos) ? (0.0 - GuiStyle.DialogToScreenPadding) : GuiStyle.DialogToScreenPadding, 0.0).WithAlignment(IsRight(screenPos) ? EnumDialogArea.RightMiddle : EnumDialogArea.LeftMiddle);
			if (!capi.Settings.Bool["immersiveMouseMode"])
			{
				elementBounds5.fixedOffsetY += (elementBounds5.fixedHeight + 10.0) * (double)YOffsetMul(screenPos);
				elementBounds5.fixedOffsetX += (elementBounds5.fixedWidth + 10.0) * (double)XOffsetMul(screenPos);
			}
			ElementBounds bounds = ElementStdBounds.VerticalScrollbar(elementBounds3).WithParent(elementBounds5);
			SingleComposer = capi.Gui.CreateCompo("blockentityinventory" + blockEntityPos?.ToString() + packetIdOffset, elementBounds5).AddShadedDialogBG(ElementBounds.Fill).AddDialogTitleBar(dialogTitle, CloseIconPressed)
				.AddInset(elementBounds3)
				.AddVerticalScrollbar(OnNewScrollbarvalue, bounds, "scrollbar")
				.BeginClip(elementBounds4)
				.AddItemSlotGrid(inventory, DoSendPacketWithOffset, cols, elementBounds2, "slotgrid")
				.EndClip()
				.Compose();
			SingleComposer.GetScrollbar("scrollbar").SetHeights((float)elementBounds.fixedHeight, (float)(elementBounds2.fixedHeight + unscaledSlotPadding));
		}
		else
		{
			ElementBounds elementBounds6 = elementBounds3.ForkBoundingParent(elementToDialogPadding, elementToDialogPadding + 20.0, elementToDialogPadding, elementToDialogPadding).WithFixedAlignmentOffset(IsRight(screenPos) ? (0.0 - GuiStyle.DialogToScreenPadding) : GuiStyle.DialogToScreenPadding, 0.0).WithAlignment(IsRight(screenPos) ? EnumDialogArea.RightMiddle : EnumDialogArea.LeftMiddle);
			if (!capi.Settings.Bool["immersiveMouseMode"])
			{
				elementBounds6.fixedOffsetY += (elementBounds6.fixedHeight + 10.0) * (double)YOffsetMul(screenPos);
				elementBounds6.fixedOffsetX += (elementBounds6.fixedWidth + 10.0) * (double)XOffsetMul(screenPos);
			}
			SingleComposer = capi.Gui.CreateCompo("blockentityinventory" + blockEntityPos?.ToString() + packetIdOffset, elementBounds6).AddShadedDialogBG(ElementBounds.Fill).AddDialogTitleBar(dialogTitle, CloseIconPressed)
				.AddInset(elementBounds3)
				.AddItemSlotGrid(inventory, DoSendPacketWithOffset, cols, elementBounds, "slotgrid")
				.Compose();
		}
		SingleComposer.UnfocusOwnElements();
	}

	/// <summary>
	/// We tunnel our packet through a block entity packet so the block entity can handle all the network stuff
	/// </summary>
	/// <param name="p"></param>
	protected void DoSendPacketWithOffset(object p)
	{
		capi.Network.SendBlockEntityPacketWithOffset(BlockEntityPosition.X, BlockEntityPosition.InternalY, BlockEntityPosition.Z, packetIdOffset, p);
	}

	public override void OnGuiClosed()
	{
		if (packetIdOffset == 0)
		{
			base.OnGuiClosed();
		}
		else
		{
			if (Inventory != null)
			{
				capi.World.Player.InventoryManager.CloseInventoryAndSync(Inventory);
			}
			capi.Network.SendBlockEntityPacket(BlockEntityPosition, 1001 + packetIdOffset);
			capi.Gui.PlaySound(CloseSound);
		}
		FreePos("smallblockgui", screenPos);
	}

	public override void OnGuiOpened()
	{
		base.OnGuiOpened();
		if (capi.Gui.GetDialogPosition(SingleComposer.DialogName) == null)
		{
			OccupyPos("smallblockgui", screenPos);
		}
	}
}
