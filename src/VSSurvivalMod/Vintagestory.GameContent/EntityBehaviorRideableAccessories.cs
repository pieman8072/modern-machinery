using System.Collections.Generic;
using Vintagestory.API;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace Vintagestory.GameContent;

[DocumentAsJson]
[AddDocumentationProperty("isBridle", "Use this on a collectible type. If True, this collectible is recognized as a bridle when attached to an entity", "System.Boolean", "Optional", "False", true)]
[AddDocumentationProperty("isSaddle", "Use this on a collectible type. If True, this collectible is recognized as a saddle when attached to an entity?", "System.Boolean", "Optional", "False", true)]
public class EntityBehaviorRideableAccessories : EntityBehaviorAttachable
{
	public EntityBehaviorRideableAccessories(Entity entity)
		: base(entity)
	{
	}

	public override void AfterInitialized(bool onFirstSpawn)
	{
		base.AfterInitialized(onFirstSpawn);
		EntityBehaviorRideable behavior = entity.GetBehavior<EntityBehaviorRideable>();
		if (behavior != null)
		{
			behavior.CanRide += EntityBehaviorDressable_CanRide;
			behavior.CanTurn += Bh_CanTurn;
		}
	}

	protected virtual bool Bh_CanTurn(IMountableSeat seat, out string? errorMessage)
	{
		bool flag = false;
		foreach (ItemSlot item in Inventory)
		{
			if (!item.Empty && item.Itemstack.Collectible.Attributes != null && item.Itemstack.Collectible.Attributes.IsTrue("isBridle"))
			{
				flag = true;
				break;
			}
		}
		errorMessage = (flag ? null : "nobridle");
		return flag;
	}

	protected virtual bool EntityBehaviorDressable_CanRide(IMountableSeat seat, out string? errorMessage)
	{
		bool flag = false;
		foreach (ItemSlot item in Inventory)
		{
			if (!item.Empty && item.Itemstack.Collectible.Attributes != null && item.Itemstack.Collectible.Attributes.IsTrue("isSaddle"))
			{
				flag = true;
				break;
			}
		}
		errorMessage = (flag ? null : "nosaddle");
		return flag;
	}

	public override bool TryEarlyLoadCollectibleMappings(IWorldAccessor worldForCollectibleResolve, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, bool resolveImports, EntityProperties entityProperties, JsonObject behaviorConfig)
	{
		if (entity is EntityArmorStand entityArmorStand)
		{
			entityArmorStand.TryEarlyUpdateOldArmorStandInventory(worldForCollectibleResolve);
		}
		return base.TryEarlyLoadCollectibleMappings(worldForCollectibleResolve, oldBlockIdMapping, oldItemIdMapping, resolveImports, entityProperties, behaviorConfig);
	}
}
