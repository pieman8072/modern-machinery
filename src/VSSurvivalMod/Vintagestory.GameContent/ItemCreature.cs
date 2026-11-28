using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

public class ItemCreature : Item
{
	private CompositeShape[] stepParentShapes;

	public override void OnLoaded(ICoreAPI api)
	{
		base.OnLoaded(api);
		stepParentShapes = Attributes?["stepParentShapes"].AsObject<CompositeShape[]>();
	}

	public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
	{
		if (stepParentShapes != null && stepParentShapes.Length != 0)
		{
			Dictionary<AssetLocation, MultiTextureMeshRef> orCreate = ObjectCacheUtil.GetOrCreate(capi, "itemcreaturemeshrefs", () => new Dictionary<AssetLocation, MultiTextureMeshRef>());
			if (orCreate.TryGetValue(Code, out var value))
			{
				renderinfo.ModelRef = value;
			}
			else
			{
				orCreate[Code] = (renderinfo.ModelRef = CreateOverlaidMeshRef(capi, Shape, stepParentShapes));
			}
		}
		base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
	}

	private MultiTextureMeshRef CreateOverlaidMeshRef(ICoreClientAPI capi, CompositeShape cshape, CompositeShape[] stepParentShapes)
	{
		Dictionary<string, CompositeTexture> textures = Textures;
		Shape shape = capi.Assets.TryGet(cshape.Base.WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"))?.ToObject<Shape>();
		if (shape == null)
		{
			capi.Logger.Error("Entity {0} defines a shape {1}, but no such file found. Will use default shape.", Code, cshape.Base);
			return capi.TesselatorManager.GetDefaultItemMeshRef(this);
		}
		foreach (CompositeShape compositeShape in stepParentShapes)
		{
			Shape shape2 = capi.Assets.TryGet(compositeShape.Base.WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"))?.ToObject<Shape>();
			if (shape2 == null)
			{
				capi.Logger.Error("Entity {0} defines a shape overlay {1}, but no such file found. Will ignore.", Code, compositeShape.Base);
				continue;
			}
			string texturePrefixCode = null;
			JsonObject attributes = Attributes;
			if (attributes != null && attributes["wearableTexturePrefixCode"].Exists)
			{
				texturePrefixCode = Attributes["wearableTexturePrefixCode"].AsString();
			}
			shape2.SubclassForStepParenting(texturePrefixCode);
			shape.StepParentShape(shape2, compositeShape.Base.ToShortString(), cshape.Base.ToShortString(), capi.Logger, (string texcode, AssetLocation tloc) =>
			{
				if (texturePrefixCode != null || !textures.ContainsKey(texcode))
				{
					CompositeTexture compositeTexture = (textures[texturePrefixCode + texcode] = new CompositeTexture(tloc));
					CompositeTexture compositeTexture3 = compositeTexture;
					compositeTexture3.Bake(capi.Assets);
					capi.ItemTextureAtlas.GetOrInsertTexture(compositeTexture3.Baked.TextureFilenames[0], out var textureSubId, out var _);
					compositeTexture3.Baked.TextureSubId = textureSubId;
				}
			});
		}
		TesselationMetaData meta = new TesselationMetaData
		{
			QuantityElements = cshape.QuantityElements,
			SelectiveElements = cshape.SelectiveElements,
			IgnoreElements = cshape.IgnoreElements,
			TexSource = capi.Tesselator.GetTextureSource(this),
			WithJointIds = false,
			WithDamageEffect = false,
			TypeForLogging = "item",
			Rotation = new Vec3f(cshape.rotateX, cshape.rotateY, cshape.rotateZ)
		};
		capi.Tesselator.TesselateShape(meta, shape, out var modeldata);
		return capi.Render.UploadMultiTextureMesh(modeldata);
	}

	public override string GetHeldTpUseAnimation(ItemSlot activeHotbarSlot, Entity byEntity)
	{
		return null;
	}

	public override void OnUnloaded(ICoreAPI api)
	{
		Dictionary<AssetLocation, MultiTextureMeshRef> dictionary = ObjectCacheUtil.TryGet<Dictionary<AssetLocation, MultiTextureMeshRef>>(api, "itemcreaturemeshrefs");
		if (dictionary != null)
		{
			foreach (MultiTextureMeshRef value in dictionary.Values)
			{
				value.Dispose();
			}
		}
		base.OnUnloaded(api);
	}

	public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handHandling)
	{
		if (blockSel == null)
		{
			return;
		}
		IPlayer player = byEntity.World.PlayerByUid((byEntity as EntityPlayer).PlayerUID);
		if (!byEntity.World.Claims.TryAccess(player, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak))
		{
			return;
		}
		if (!(byEntity is EntityPlayer) || player.WorldData.CurrentGameMode != EnumGameMode.Creative)
		{
			slot.TakeOut(1);
			slot.MarkDirty();
		}
		AssetLocation assetLocation = new AssetLocation(Code.Domain, CodeEndWithoutParts(1));
		EntityProperties entityType = byEntity.World.GetEntityType(assetLocation);
		if (entityType == null)
		{
			byEntity.World.Logger.Error("ItemCreature: No such entity - {0}", assetLocation);
			if (api.World.Side == EnumAppSide.Client)
			{
				(api as ICoreClientAPI).TriggerIngameError(this, "nosuchentity", $"No such entity loaded - '{assetLocation}'.");
			}
			return;
		}
		Entity entity = byEntity.World.ClassRegistry.CreateEntity(entityType);
		if (entity == null)
		{
			return;
		}
		entity.Pos.X = (float)(blockSel.Position.X + ((!blockSel.DidOffset) ? blockSel.Face.Normali.X : 0)) + 0.5f;
		entity.Pos.Y = blockSel.Position.Y + ((!blockSel.DidOffset) ? blockSel.Face.Normali.Y : 0);
		entity.Pos.Z = (float)(blockSel.Position.Z + ((!blockSel.DidOffset) ? blockSel.Face.Normali.Z : 0)) + 0.5f;
		entity.Pos.Yaw = byEntity.Pos.Yaw + (float)Math.PI;
		entity.Pos.Dimension = blockSel.Position.dimension;
		entity.PositionBeforeFalling.Set(entity.Pos.X, entity.Pos.Y, entity.Pos.Z);
		entity.Attributes.SetString("origin", "playerplaced");
		JsonObject attributes = Attributes;
		if (attributes != null && attributes.IsTrue("setGuardedEntityAttribute"))
		{
			entity.WatchedAttributes.SetLong("guardedEntityId", byEntity.EntityId);
			if (byEntity is EntityPlayer entityPlayer)
			{
				entity.WatchedAttributes.SetString("guardedPlayerUid", entityPlayer.PlayerUID);
			}
		}
		entity.WatchedAttributes.SetBool("noSpawnAnim", value: true);
		byEntity.World.SpawnEntity(entity);
		handHandling = EnumHandHandling.PreventDefaultAction;
	}

	public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
	{
		return new WorldInteraction[1]
		{
			new WorldInteraction
			{
				ActionLangCode = "heldhelp-place",
				MouseButton = EnumMouseButton.Right
			}
		}.Append(base.GetHeldInteractionHelp(inSlot));
	}

	public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
	{
		if (FirstCodePart(1) == "butterfly")
		{
			base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
			dsc.Insert(0, "<font color=\"#ccc\"><i>");
			dsc.Append("</i></font>");
			dsc.AppendLine(Lang.Get("itemdesc-creature-butterfly-all"));
		}
		else
		{
			base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
		}
	}
}
