using System.Text;
using Vintagestory.API;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

[DocumentAsJson]
[AddDocumentationProperty("quantitySlots", "The amount of slots the inventory should have", "System.Int32", "Optional", "8", false)]
public class EntityBehaviorOpenableContainer : EntityBehavior
{
	protected InventoryGeneric inv;

	protected GuiDialogCreatureContents dlg;

	private WorldInteraction[] interactions;

	public EntityBehaviorOpenableContainer(Entity entity)
		: base(entity)
	{
	}

	public override void OnGameTick(float deltaTime)
	{
		base.OnGameTick(deltaTime);
	}

	private void Inv_SlotModified(int slotid)
	{
		TreeAttribute treeAttribute = new TreeAttribute();
		inv.ToTreeAttributes(treeAttribute);
		entity.WatchedAttributes["harvestableInv"] = treeAttribute;
		entity.WatchedAttributes.MarkPathDirty("harvestableInv");
	}

	public override void Initialize(EntityProperties properties, JsonObject typeAttributes)
	{
		inv = new InventoryGeneric(typeAttributes["quantitySlots"].AsInt(8), "contents-" + entity.EntityId, entity.Api);
		if (entity.WatchedAttributes["harvestableInv"] is TreeAttribute tree)
		{
			inv.FromTreeAttributes(tree);
		}
		inv.PutLocked = false;
		if (entity.World.Side == EnumAppSide.Server)
		{
			inv.SlotModified += Inv_SlotModified;
		}
		base.Initialize(properties, typeAttributes);
	}

	public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode, ref EnumHandling handled)
	{
		if (((byEntity.World.Side != EnumAppSide.Client || !(byEntity.Pos.SquareDistanceTo(entity.Pos) <= 5f)) && (byEntity.World.Side != EnumAppSide.Server || !(byEntity.Pos.SquareDistanceTo(entity.Pos) <= 14f))) || !byEntity.Controls.ShiftKey)
		{
			return;
		}
		EntityPlayer entityPlayer = byEntity as EntityPlayer;
		IPlayer player = entity.World.PlayerByUid(entityPlayer.PlayerUID);
		player.InventoryManager.OpenInventory(inv);
		if (entity.World.Side == EnumAppSide.Client && dlg == null)
		{
			dlg = new GuiDialogCreatureContents(inv, entity, entity.Api as ICoreClientAPI, "invcontents");
			if (dlg.TryOpen())
			{
				(entity.World.Api as ICoreClientAPI).Network.SendPacketClient(inv.Open(player));
			}
			dlg.OnClosed += () =>
			{
				dlg.Dispose();
				dlg = null;
			};
		}
	}

	public override void OnReceivedClientPacket(IServerPlayer player, int packetid, byte[] data, ref EnumHandling handled)
	{
		if (packetid < 1000)
		{
			if (!new Entity.CachedAccessPerms(entity, player).IsInteractingPlayerAllowedTo(EnumBlockAccessFlags.None, validatePickRange: true, "entity behavior openable container"))
			{
				inv.InvNetworkUtil.SendInventoryRollback(player, packetid, data);
				return;
			}
			inv.InvNetworkUtil.HandleClientPacket(player, packetid, data);
			handled = EnumHandling.PreventSubsequent;
		}
		else if (packetid == 1012 && new Entity.CachedAccessPerms(entity, player).IsInteractingPlayerAllowedTo(EnumBlockAccessFlags.None, validatePickRange: true, "entity behavior openable container"))
		{
			player.InventoryManager.OpenInventory(inv);
		}
	}

	public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player, ref EnumHandling handled)
	{
		interactions = ObjectCacheUtil.GetOrCreate(world.Api, "entityContainerInteractions", () => new WorldInteraction[1]
		{
			new WorldInteraction
			{
				ActionLangCode = "blockhelp-open",
				MouseButton = EnumMouseButton.Right,
				HotKeyCode = "shift"
			}
		});
		return interactions;
	}

	public override void GetInfoText(StringBuilder infotext)
	{
		base.GetInfoText(infotext);
	}

	public override string PropertyName()
	{
		return "openablecontainer";
	}
}
