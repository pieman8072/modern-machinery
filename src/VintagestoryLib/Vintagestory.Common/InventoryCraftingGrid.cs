using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Vintagestory.Common;

public class InventoryCraftingGrid : InventoryBasePlayer
{
	private int GridSize = 3;

	private int GridSizeSq = 9;

	private ItemSlot[] slots;

	private ItemSlotCraftingOutput outputSlot;

	public GridRecipe MatchingRecipe;

	private bool isCrafting;

	public override int Count => GridSizeSq + 1;

	public override ItemSlot this[int slotId]
	{
		get
		{
			if (slotId < 0 || slotId >= Count)
			{
				return null;
			}
			if (slotId == GridSizeSq)
			{
				return outputSlot;
			}
			return slots[slotId];
		}
		set
		{
			if (slotId < 0 || slotId >= Count)
			{
				throw new ArgumentOutOfRangeException("slotId");
			}
			if (value == null)
			{
				throw new ArgumentNullException("value");
			}
			if (slotId == GridSizeSq)
			{
				outputSlot = (ItemSlotCraftingOutput)value;
			}
			else
			{
				slots[slotId] = value;
			}
		}
	}

	public InventoryCraftingGrid(string inventoryID, ICoreAPI api)
		: base(inventoryID, api)
	{
		slots = GenEmptySlots(GridSizeSq);
		outputSlot = new ItemSlotCraftingOutput(this);
		InvNetworkUtil = new CraftingInventoryNetworkUtil(this, api);
	}

	public InventoryCraftingGrid(string className, string instanceID, ICoreAPI api)
		: base(className, instanceID, api)
	{
		slots = GenEmptySlots(GridSizeSq);
		outputSlot = new ItemSlotCraftingOutput(this);
		InvNetworkUtil = new CraftingInventoryNetworkUtil(this, api);
	}

	public override void LateInitialize(string inventoryID, ICoreAPI api)
	{
		base.LateInitialize(inventoryID, api);
		(InvNetworkUtil as CraftingInventoryNetworkUtil).Api = api;
	}

	internal void BeginCraft()
	{
		isCrafting = true;
	}

	internal void EndCraft()
	{
		isCrafting = false;
		FindMatchingRecipe();
	}

	public bool CanStillCraftCurrent(GridRecipe justCraftedRecipe)
	{
		if (MatchingRecipe != null && MatchingRecipe == justCraftedRecipe)
		{
			return MatchingRecipe.Matches(Api.World.PlayerByUid(playerUID), Api.World, slots, GridSize);
		}
		return false;
	}

	public override float GetTransitionSpeedMul(EnumTransitionType transType, ItemStack stack)
	{
		if (stack == outputSlot.Itemstack)
		{
			return 0f;
		}
		return base.GetTransitionSpeedMul(transType, stack);
	}

	public override object ActivateSlot(int slotId, ItemSlot sourceSlot, ref ItemStackMoveOperation op)
	{
		object result;
		if (slotId == GridSizeSq)
		{
			BeginCraft();
			result = base.ActivateSlot(slotId, sourceSlot, ref op);
			if (!outputSlot.Empty && op.ShiftDown)
			{
				if (Api.Side == EnumAppSide.Client)
				{
					outputSlot.Itemstack = null;
				}
				else
				{
					Player.InventoryManager.DropItem(outputSlot, fullStack: true);
				}
			}
			EndCraft();
		}
		else
		{
			result = base.ActivateSlot(slotId, sourceSlot, ref op);
		}
		return result;
	}

	public override void OnItemSlotModified(ItemSlot slot)
	{
		if (!isCrafting && !(slot is ItemSlotCraftingOutput))
		{
			DropSlotIfHot(slot, Player);
			FindMatchingRecipe();
		}
	}

	public override void DidModifyItemSlot(ItemSlot slot, ItemStack extractedStack = null)
	{
		base.DidModifyItemSlot(slot, extractedStack);
	}

	public override bool TryMoveItemStack(IPlayer player, string[] invIds, int[] slotIds, ref ItemStackMoveOperation op)
	{
		bool flag = base.TryMoveItemStack(player, invIds, slotIds, ref op);
		if (flag)
		{
			FindMatchingRecipe();
		}
		return flag;
	}

	internal void FindMatchingRecipe()
	{
		MatchingRecipe = null;
		outputSlot.Itemstack = null;
		List<GridRecipe> list = new List<GridRecipe>();
		IPlayer forPlayer = Api.World.PlayerByUid(playerUID);
		System.Collections.Generic.OrderedDictionary<IRecipeIngredientBase, List<IRecipeBase>> fastSearchRecipesByIngredient = Api.World.FastSearchRecipesByIngredient;
		ItemSlot[] array = slots;
		for (int i = 0; i < array.Length; i++)
		{
			ItemStack itemstack = array[i].Itemstack;
			if (itemstack == null || itemstack.StackSize == 0)
			{
				continue;
			}
			foreach (KeyValuePair<IRecipeIngredientBase, List<IRecipeBase>> item in fastSearchRecipesByIngredient)
			{
				if (!item.Key.SatisfiesAsIngredient(itemstack, checkStackSize: false))
				{
					continue;
				}
				foreach (IRecipeBase item2 in item.Value)
				{
					if (item2 is GridRecipe { Enabled: not false } gridRecipe)
					{
						list.AddIfNotPresent(gridRecipe);
					}
				}
			}
		}
		foreach (GridRecipe item3 in list)
		{
			if (!item3.Shapeless && item3.Matches(forPlayer, Api.World, slots, GridSize))
			{
				FoundMatch(item3);
				return;
			}
		}
		foreach (GridRecipe item4 in list)
		{
			if (item4.Shapeless && item4.Matches(forPlayer, Api.World, slots, GridSize))
			{
				FoundMatch(item4);
				return;
			}
		}
		dirtySlots.Add(GridSizeSq);
	}

	private void FoundMatch(GridRecipe recipe)
	{
		MatchingRecipe = recipe;
		MatchingRecipe.GenerateOutputStack(slots, outputSlot);
		dirtySlots.Add(GridSizeSq);
	}

	internal GridRecipe ConsumeIngredients(ItemSlot outputSlot)
	{
		if (MatchingRecipe == null || outputSlot.Itemstack == null)
		{
			return null;
		}
		GridRecipe matchingRecipe = MatchingRecipe;
		if (!outputSlot.Itemstack.Collectible.ConsumeCraftingIngredients(slots, outputSlot, MatchingRecipe) && MatchingRecipe.ConsumeInput(Api.World.PlayerByUid(playerUID), slots, GridSize))
		{
			FindMatchingRecipe();
		}
		for (int i = 0; i < GridSizeSq + 1; i++)
		{
			dirtySlots.Add(i);
		}
		return matchingRecipe;
	}

	public override WeightedSlot GetBestSuitedSlot(ItemSlot sourceSlot, ItemStackMoveOperation op, List<ItemSlot> skipSlots = null)
	{
		return new WeightedSlot
		{
			slot = null,
			weight = 0f
		};
	}

	public override void FromTreeAttributes(ITreeAttribute tree)
	{
		ItemSlot[] array = SlotsFromTreeAttributes(tree);
		if (array?.Length == slots.Length)
		{
			slots = array;
		}
	}

	public override void ToTreeAttributes(ITreeAttribute tree)
	{
		SlotsToTreeAttributes(slots, tree);
		ResolveBlocksOrItems();
	}

	public override void OnOwningEntityDeath(Vec3d pos)
	{
		using IEnumerator<ItemSlot> enumerator = GetEnumerator();
		while (enumerator.MoveNext())
		{
			ItemSlot current = enumerator.Current;
			if (!(current is ItemSlotCraftingOutput) && !current.Empty)
			{
				Api.World.SpawnItemEntity(current.Itemstack, pos);
				current.Itemstack = null;
				current.MarkDirty();
			}
		}
	}
}
