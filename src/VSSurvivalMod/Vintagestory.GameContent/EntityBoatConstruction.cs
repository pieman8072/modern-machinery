using System;
using System.IO;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

public class EntityBoatConstruction : Entity
{
	protected Vec3f launchStartPos = new Vec3f();

	protected RightClickConstruction rcc;

	private EntityAgent launchingEntity;

	public override double FrustumSphereRadius => base.FrustumSphereRadius * 2.0;

	private int CurrentStage
	{
		get
		{
			return WatchedAttributes.GetInt("currentStage");
		}
		set
		{
			WatchedAttributes.SetInt("currentStage", value);
		}
	}

	public override void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
	{
		requirePosesOnServer = true;
		WatchedAttributes.RegisterModifiedListener("currentStage", stagedChanged);
		WatchedAttributes.RegisterModifiedListener("wildcards", () =>
		{
			rcc.FromTreeAttributes(WatchedAttributes);
		});
		base.Initialize(properties, api, InChunkIndex3d);
		ConstructionStage[] stages = properties.Attributes["stages"].AsArray<ConstructionStage>();
		rcc.LateInit(stages, Api, () => Pos.XYZ, "entity " + Code);
		CurrentStage = rcc.CurrentCompletedStage;
	}

	private void stagedChanged()
	{
		if (World.Side != EnumAppSide.Server)
		{
			rcc.CurrentCompletedStage = CurrentStage;
			MarkShapeModified();
		}
	}

	public override void OnTesselation(ref Shape entityShape, string shapePathForLogging)
	{
		if (Properties.Client.Renderer is EntityShapeRenderer entityShapeRenderer)
		{
			entityShapeRenderer.OverrideSelectiveElements = rcc.getShapeElements();
		}
		if (Api is ICoreClientAPI && rcc.StoredWildCards.TryGetValue("wood", out var value))
		{
			setTexture("debarked", new AssetLocation($"block/wood/debarked/{value}"));
			setTexture("planks", new AssetLocation($"block/wood/planks/{value}1"));
		}
		base.OnTesselation(ref entityShape, shapePathForLogging);
	}

	private void setTexture(string code, AssetLocation assetLocation)
	{
		ICoreClientAPI obj = Api as ICoreClientAPI;
		CompositeTexture compositeTexture = (Properties.Client.Textures[code] = new CompositeTexture(assetLocation));
		CompositeTexture compositeTexture3 = compositeTexture;
		obj.EntityTextureAtlas.GetOrInsertTexture(compositeTexture3, out var textureSubId, out var _);
		compositeTexture3.Baked.TextureSubId = textureSubId;
	}

	public EntityBoatConstruction()
	{
		rcc = new RightClickConstruction();
	}

	public override void OnInteract(EntityAgent byEntity, ItemSlot handslot, Vec3d hitPosition, EnumInteractMode mode)
	{
		base.OnInteract(byEntity, handslot, hitPosition, mode);
		if (CurrentStage != rcc.CurrentCompletedStage)
		{
			CurrentStage = rcc.CurrentCompletedStage;
		}
		if (CurrentStage >= rcc.Stages.Length - 1)
		{
			return;
		}
		if (CurrentStage == 0 && handslot.Empty && byEntity.Controls.ShiftKey)
		{
			byEntity.TryGiveItemStack(new ItemStack(Api.World.GetItem(new AssetLocation("roller")), 5));
			Die();
			return;
		}
		if (rcc.OnInteract(byEntity, handslot))
		{
			CurrentStage = rcc.CurrentCompletedStage;
			rcc.ToTreeAttributes(WatchedAttributes);
			WatchedAttributes.MarkPathDirty("wildcards");
			WatchedAttributes.MarkPathDirty("currentStage");
		}
		if (CurrentStage >= rcc.Stages.Length - 2 && !AnimManager.IsAnimationActive("launch"))
		{
			launchingEntity = byEntity;
			launchStartPos = getCenterPos();
			StartAnimation("launch");
		}
	}

	private Vec3f getCenterPos()
	{
		AttachmentPointAndPose attachmentPointAndPose = AnimManager.Animator?.GetAttachmentPointPose("Center");
		if (attachmentPointAndPose != null)
		{
			Matrixf matrixf = new Matrixf();
			matrixf.RotateY(Pos.Yaw + (float)Math.PI / 2f);
			attachmentPointAndPose.Mul(matrixf);
			return matrixf.TransformVector(new Vec4f(0f, 0f, 0f, 1f)).XYZ;
		}
		return null;
	}

	public override void OnGameTick(float dt)
	{
		base.OnGameTick(dt);
		if ((double)(AnimManager.Animator?.GetAnimationState("launch").AnimProgress ?? 0f) >= 0.99)
		{
			AnimManager.StopAnimation("launch");
			CurrentStage = 0;
			rcc.CurrentCompletedStage = 0;
			MarkShapeModified();
			if (World.Side == EnumAppSide.Server)
			{
				Spawn();
			}
		}
	}

	private void Spawn()
	{
		if (rcc.StoredWildCards.TryGetValue("wood", out var value))
		{
			Vec3f centerPos = getCenterPos();
			Vec3f vec3f = ((centerPos == null) ? new Vec3f() : (centerPos - launchStartPos));
			EntityProperties entityType = World.GetEntityType(new AssetLocation("boat-sailed-" + value));
			Entity entity = World.ClassRegistry.CreateEntity(entityType);
			if ((int)Math.Abs(Pos.Yaw * (180f / (float)Math.PI)) == 90 || (int)Math.Abs(Pos.Yaw * (180f / (float)Math.PI)) == 270)
			{
				vec3f.X *= 1.1f;
			}
			vec3f.Y = 0.5f;
			entity.Pos.SetFrom(Pos).Add(vec3f);
			entity.Pos.Motion.Add((double)vec3f.X / 50.0, 0.0, (double)vec3f.Z / 50.0);
			IPlayer player = (launchingEntity as EntityPlayer)?.Player;
			if (player != null)
			{
				entity.WatchedAttributes.SetString("createdByPlayername", player.PlayerName);
				entity.WatchedAttributes.SetString("createdByPlayerUID", player.PlayerUID);
			}
			World.SpawnEntity(entity);
		}
	}

	public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player)
	{
		WorldInteraction[] interactionHelp = base.GetInteractionHelp(world, es, player);
		WorldInteraction[] interactionHelp2 = rcc.GetInteractionHelp(world, player);
		if (interactionHelp2 == null)
		{
			return interactionHelp;
		}
		interactionHelp = interactionHelp.Append(interactionHelp2);
		if (CurrentStage == 0)
		{
			interactionHelp = interactionHelp.Append(new WorldInteraction
			{
				HotKeyCode = "shift",
				RequireFreeHand = true,
				MouseButton = EnumMouseButton.Right,
				ActionLangCode = "rollers-deconstruct"
			});
		}
		return interactionHelp;
	}

	public override void ToBytes(BinaryWriter writer, bool forClient)
	{
		rcc.ToTreeAttributes(WatchedAttributes);
		base.ToBytes(writer, forClient);
	}

	public override void FromBytes(BinaryReader reader, bool isSync)
	{
		base.FromBytes(reader, isSync);
		rcc.FromTreeAttributes(WatchedAttributes);
	}

	public override string GetInfoText()
	{
		string text = base.GetInfoText() + "\r\n";
		if (rcc.StoredWildCards.TryGetValue("wood", out var value))
		{
			text = text + Lang.Get("Material: {0}", Lang.Get("material-" + value)) + "\r\n";
		}
		return text + Lang.Get("build-stage-current-and-total", CurrentStage + 1, rcc.Stages.Length - 1);
	}
}
