using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Vintagestory.API.Common.Entities;

/// <summary>
/// The basic class for all entities in the game
/// </summary>
public abstract class Entity : RegistryObject
{
	/// <summary> Access permissions cache for a specific block for a specific player. Used in packet handling to not have to duplicate work if multiple handlers are interested in validation. </summary>
	/// <remarks> Proper use of this (passdown into handlers) will be introduced in the next version. </remarks>
	public struct CachedAccessPerms(Entity entity, IPlayer player)
	{
		public enum EnumReachability
		{
			Unknown = 0,
			Reachable = 1,
			OutOfReach = -1
		}

		public EnumBlockAccessFlags TestedFlags = EnumBlockAccessFlags.None;

		public EnumBlockAccessFlags GrantedFlags = EnumBlockAccessFlags.None;

		public EnumReachability Reachable = EnumReachability.Unknown;

		/// <summary>Test for permissions and log an audit message if the permission is not given.</summary>
		/// <param name="accessToCheck">These are block access flags that will be checked for the position the entity is located in.</param>
		public bool IsInteractingPlayerAllowedTo(EnumBlockAccessFlags accessToCheck, bool validatePickRange, string thingNameForLog)
		{
			if (validatePickRange)
			{
				if (Reachable == EnumReachability.Unknown)
				{
					Reachable = (player.IsInInteractionRangeOf(entity) ? EnumReachability.Reachable : EnumReachability.OutOfReach);
					if (Reachable != EnumReachability.Reachable)
					{
						entity.World.Logger.Audit("Player {0} sent a packet to {1} at {2} but is too far away. Rejected.", player.PlayerName, thingNameForLog, entity);
					}
				}
				if (Reachable != EnumReachability.Reachable)
				{
					return false;
				}
			}
			if ((accessToCheck & TestedFlags) != accessToCheck)
			{
				if (entity.World.Claims.TryAccess(player, entity.Pos.AsBlockPos, accessToCheck))
				{
					GrantedFlags |= accessToCheck;
				}
				else
				{
					entity.World.Logger.Audit("Player {0} sent a packet to {1} at {2} but has no claim access. Rejected.", player.PlayerName, thingNameForLog, entity);
				}
				TestedFlags |= accessToCheck;
			}
			if ((accessToCheck & GrantedFlags) != accessToCheck)
			{
				return false;
			}
			return true;
		}
	}

	public static WaterSplashParticles SplashParticleProps;

	public static AdvancedParticleProperties[] FireParticleProps;

	public static FloatingSedimentParticles FloatingSedimentParticles;

	public static AirBubbleParticles AirBubbleParticleProps;

	public static SimpleParticleProperties bioLumiParticles;

	public static NormalizedSimplexNoise bioLumiNoise;

	/// <summary>
	/// Color used when the entity is being attacked
	/// </summary>
	protected int HurtColor = ColorUtil.ToRgba(255, 255, 100, 100);

	/// <summary>
	/// World where the entity is spawned in. Available on the game client and server.
	/// </summary>
	public IWorldAccessor World;

	/// <summary>
	/// The api, if you need it. Available on the game client and server.
	/// </summary>
	public ICoreAPI Api;

	/// <summary>
	/// List of current entity tags. Synced after initialization. Synchronization can be triggered by calling 'MarkTagDirty()' method.
	/// <br />Dont set on client side, unless you setting it to the same value on server side at the same time.
	/// <br />If set only on server side, 'MarkTagDirty()' should be called to sync value with clients. This will trigger full entity synchronization, which can be performance heavy.
	/// <br />Tags are not saved into save file, and always loaded from entity type when entity is created. Indexes of tags are dynamically assigned on game start, and are not consistent between saves.
	/// </summary>
	public TagSetFast Tags;

	internal bool tagsDirty;

	/// <summary>
	/// The vanilla physics systems will call this method if a physics behavior was assigned to it. The game client for example requires this to be called for the current player to properly render the player. Available on the game client and server.
	/// </summary>
	public PhysicsTickDelegate PhysicsUpdateWatcher;

	/// <summary>
	/// An uptime value running activities. Available on the game client and server. Not synchronized.
	/// </summary>
	public Dictionary<string, long> ActivityTimers = new Dictionary<string, long>();

	/// <summary>
	/// Server simulated position copy. Needed by Entities server system to send pos updatess only if ServerPos differs noticably from PreviousServerPos
	/// </summary>
	public EntityPos PreviousServerPos = new EntityPos();

	/// <summary>
	/// The position where the entity last had contact with the ground. Set by the game client and server.
	/// </summary>
	public Vec3d PositionBeforeFalling = new Vec3d();

	public long InChunkIndex3d;

	/// <summary>
	/// The entities collision box. Offseted by the animation system when necessary. Set by the game client and server.
	/// </summary>
	public Cuboidf CollisionBox;

	/// <summary>
	/// The entities collision box. Not Offseted. Set by the game client and server.
	/// </summary>
	public Cuboidf OriginCollisionBox;

	/// <summary>
	/// The entities selection box. Offseted by the animation system when necessary. Set by the game client and server.
	/// </summary>
	public Cuboidf SelectionBox;

	/// <summary>
	/// The entities selection box. Not Offseted. Set by the game client and server.
	/// </summary>
	public Cuboidf OriginSelectionBox;

	/// <summary>
	/// Used by the teleporter block
	/// </summary>
	public bool Teleporting;

	/// <summary>
	/// A unique identifier for this entity. Set by the game client and server.
	/// </summary>
	public long EntityId;

	/// <summary>
	/// The range in blocks the entity has to be to a client to do physics and AI. When outside range, then <seealso cref="F:Vintagestory.API.Common.Entities.Entity.State" /> will be set to inactive
	/// </summary>
	public int SimulationRange;

	/// <summary>
	/// The face the entity is climbing on. Null if the entity is not climbing. Set by the game client and server.
	/// </summary>
	public BlockFacing ClimbingOnFace;

	public BlockFacing ClimbingIntoFace;

	/// <summary>
	/// Set by the game client and server.
	/// </summary>
	public Cuboidf ClimbingOnCollBox;

	/// <summary>
	/// True if this entity is in touch with the ground. Set by the game client and server.
	/// </summary>
	public bool OnGround;

	/// <summary>
	/// True if the bottom of the collisionbox is inside a liquid. Set by the game client and server.
	/// </summary>
	public bool FeetInLiquid;

	protected bool resetLightHsv;

	public bool InLava;

	public long InLavaBeginTotalMs;

	public long OnFireBeginTotalMs;

	/// <summary>
	/// True if the collisionbox is 2/3rds submerged in liquid. Set by the game client and server.
	/// </summary>
	public bool Swimming;

	/// <summary>
	/// True if the entity is in touch with something solid on the vertical axis. Set by the game client and server.
	/// </summary>
	public bool CollidedVertically;

	/// <summary>
	/// True if the entity is in touch with something solid on both horizontal axes. Set by the game client and server.
	/// </summary>
	public bool CollidedHorizontally;

	/// <summary>
	/// The current entity state. NOT stored in WatchedAttributes in from/tobytes when sending to client as always set to Active on client-side Initialize().  Server-side if saved it would likely initially be Despawned when an entity is first loaded from the save due to entities being despawned during the UnloadChunks process, so let's make it always Despawned for consistent behavior (it will be set to Active/Inactive during Initialize() anyhow)
	/// </summary>
	public EnumEntityState State = EnumEntityState.Despawned;

	public EntityDespawnData DespawnReason;

	/// <summary>
	/// Permanently stored entity attributes that are sent to client everytime they have been changed
	/// </summary>
	public SyncedTreeAttribute WatchedAttributes = new SyncedTreeAttribute();

	/// <summary>
	/// If entity debug mode is on, this info will be transitted to client and displayed above the entities head
	/// </summary>
	public SyncedTreeAttribute DebugAttributes = new SyncedTreeAttribute();

	/// <summary>
	/// Permanently stored entity attributes that are only client or only server side
	/// </summary>
	public SyncedTreeAttribute Attributes = new SyncedTreeAttribute();

	/// <summary>
	/// Set by the client renderer when the entity was rendered last frame
	/// </summary>
	public bool IsRendered;

	/// <summary>
	/// Set by the client renderer when the entity shadow was rendered last frame
	/// </summary>
	public bool IsShadowRendered;

	public EntityStats Stats;

	protected float fireDamageAccum;

	/// <summary>
	/// Set during initialization by calling Entity.GetTouchDistance().  A mod wishing to change the value returned by .GetTouchDistance() dynamically should probably call .updateColSelBoxes() or update this field directly
	/// </summary>
	public double touchDistance;

	public double touchDistanceSq;

	[Obsolete("Unused but retained for mod API backwards compatibility")]
	public bool hasRepulseBehavior;

	[Obsolete("Unused but retained for mod API backwards compatibility")]
	public bool customRepulseBehavior;

	/// <summary>
	/// The Entity's BehaviorRepulseAgents, if it has one - here for critical performance reasons. This may also be accessed from Physics ticking
	/// </summary>
	public EntityBehavior BHRepulseAgents;

	/// <summary>
	/// Invoked once per server tick, immediately following the physics ticking, if this Entity has any of the Physics behaviors. Example use, anything which requires an update of the entity's current position, such as BehaviorRepulseAgents
	/// </summary>
	public Action AfterPhysicsTick;

	/// <summary>
	/// Used by PhysicsManager. Added here to increase performance
	/// 0 = not tracked, 1 = lowResTracked, 2 = fullyTracked
	/// </summary>
	public byte IsTracked;

	/// <summary>
	/// Used by PhysicsManager. Added here to increase performance
	/// Set to true when position packet prepared during physics ticking, set to false following AfterPhysicsTick()
	/// </summary>
	public bool PositionTicked;

	/// <summary>
	/// Used by the PhysicsManager to tell connected clients that the next entity position packet should not have its position change get interpolated. Gets set to false after the packet was sent
	/// </summary>
	public bool IsTeleport;

	/// <summary>
	/// If true, will call EntityBehavior.IntersectsRay. Default off to increase performance.
	/// </summary>
	public bool trickleDownRayIntersects;

	/// <summary>
	/// If true, will fully simulate animations on the server so one has access to the positions of all attachment points.
	/// If false, only root level attachment points will be available server side
	/// </summary>
	public bool requirePosesOnServer;

	/// <summary>
	/// Used for efficiency in multi-player servers, to avoid regenerating the packet again for each connected client
	/// </summary>
	public object packet;

	/// <summary>
	/// Used for efficiency in multi-player servers, to speed up iterating over relevant behaviors only. These are the behaviors returning Threadsafe == false (which is the default)
	/// </summary>
	public EntityBehavior[] ServerBehaviorsMainThread;

	/// <summary>
	/// Used for efficiency in multi-player servers, to speed up iterating over relevant behaviors only. These are the behaviors returning Threadsafe == true;
	/// These behaviors may have their regular ticking (including ShouldExecute() etc) called EITHER from the main thread OR from another physics thread, depending on PhysicsManager logic
	/// </summary>
	public EntityBehavior[] ServerBehaviorsThreadsafe;

	/// <summary>
	/// Used only when deserialising an entity, otherwise null
	/// </summary>
	private Dictionary<string, string> codeRemaps;

	protected bool alive = true;

	public float NearestPlayerDistance;

	private int prevInvulnerableTime;

	protected bool shapeFresh;

	/// <summary>
	/// Used by AItasks for perfomance. When searching for nearby entities we distinguish between (A) Creatures and (B) Inanimate entitie. Inanimate entities are items on the ground, projectiles, armor stands, rafts, falling blocks etc
	/// <br />Note 1: Dead creatures / corpses count as a Creature. EntityPlayer is a Creature of course.
	/// <br />Note 2: Straw Dummy we count as a Creature, because weapons can target it and bees can attack it. In contrast, Armor Stand we count as Inanimate, because nothing should ever attack or target it.
	/// </summary>
	public virtual bool IsCreature => false;

	public virtual bool CanStepPitch => Properties.Habitat != EnumHabitat.Air;

	public virtual bool CanSwivel
	{
		get
		{
			if (Properties.Habitat != EnumHabitat.Air)
			{
				if (Properties.Habitat == EnumHabitat.Land)
				{
					return !Swimming;
				}
				return true;
			}
			return false;
		}
	}

	public virtual bool CanSwivelNow => OnGround;

	public virtual bool CanAttackInside => false;

	/// <summary>
	/// Server simulated animations. Only takes care of stopping animations once they're done
	/// Set and Called by the Entities ServerSystem
	/// </summary>
	public virtual IAnimationManager AnimManager { get; set; }

	/// <summary>
	/// Client position
	/// </summary>
	public EntityPos Pos { get; private set; } = new EntityPos();

	[Obsolete("Use Pos instead.")]
	public EntityPos ServerPos => Pos;

	[Obsolete("Use Pos instead.")]
	public EntityPos SidedPos => Pos;

	public bool IsOnFire
	{
		get
		{
			return WatchedAttributes.GetBool("onFire");
		}
		set
		{
			if (value != WatchedAttributes.GetBool("onFire"))
			{
				WatchedAttributes.SetBool("onFire", value);
			}
		}
	}

	public EntityProperties Properties { get; protected set; }

	public EntitySidedProperties SidedProperties
	{
		get
		{
			if (Properties == null)
			{
				return null;
			}
			if (World.Side.IsClient())
			{
				return Properties.Client;
			}
			return Properties.Server;
		}
	}

	/// <summary>
	/// Should return true when this entity should be interactable by a player or other entities
	/// </summary>
	public virtual bool IsInteractable => true;

	/// <summary>
	/// Used for passive physics simulation, together with the MaterialDensity to check how deep in the water the entity should float
	/// </summary>
	public virtual double SwimmingOffsetY => (double)SelectionBox.Y1 + (double)SelectionBox.Y2 * 0.66;

	/// <summary>
	/// CollidedVertically || CollidedHorizontally.
	/// <br />Note, this flag is only effective on the Server side for most entities (because there is no client-side physics and therefore no client-side collision detection, and this flag is not synced)
	/// </summary>
	public bool Collided
	{
		get
		{
			if (!CollidedVertically)
			{
				return CollidedHorizontally;
			}
			return true;
		}
	}

	/// <summary>
	/// The height of the eyes for the given entity.
	/// </summary>
	public virtual Vec3d LocalEyePos { get; set; } = new Vec3d();

	/// <summary>
	/// If gravity should applied to this entity
	/// </summary>
	public virtual bool ApplyGravity
	{
		get
		{
			if (Properties.Habitat != EnumHabitat.Land)
			{
				if (Properties.Habitat == EnumHabitat.Sea || Properties.Habitat == EnumHabitat.Underwater)
				{
					return !Swimming;
				}
				return false;
			}
			return true;
		}
	}

	/// <summary>
	/// Determines on whether an entity floats on liquids or not and how strongly items get pushed by water. Water has a density of 1000.
	/// A density below 1000 means the entity floats on top of water if has a physics simulation behavior attached to it.
	/// </summary>
	public virtual float MaterialDensity => 3000f;

	/// <summary>
	/// If set, the entity will emit dynamic light
	/// </summary>
	public virtual byte[] LightHsv { get; set; }

	/// <summary>
	/// If the entity should despawn next server tick. By default returns !Alive for non-creatures and creatures that don't have a Decay behavior
	/// </summary>
	public virtual bool ShouldDespawn => !Alive;

	/// <summary>
	/// Players and whatever the player rides on will be stored seperatly
	/// </summary>
	public virtual bool StoreWithChunk => true;

	public virtual bool AllowOutsideLoadedRange => false;

	/// <summary>
	/// Whether this entity should always stay in Active model, regardless on how far away other player are
	/// </summary>
	public virtual bool AlwaysActive { get; set; }

	/// <summary>
	/// True if the entity is in state active or inactive, or generally not dead (for non-living entities, 'dead' means ready to despawn)
	/// </summary>
	public virtual bool Alive
	{
		get
		{
			return alive;
		}
		set
		{
			WatchedAttributes.SetInt("entityDead", (!value) ? 1 : 0);
			alive = value;
		}
	}

	public virtual bool AdjustCollisionBoxToAnimation
	{
		get
		{
			if (alive)
			{
				return AnimManager.AdjustCollisionBoxToAnimation;
			}
			return true;
		}
	}

	public float IdleSoundChanceModifier
	{
		get
		{
			return WatchedAttributes.GetFloat("idleSoundChanceModifier", 1f);
		}
		set
		{
			WatchedAttributes.SetFloat("idleSoundChanceModifier", value);
		}
	}

	/// <summary>
	/// Used by some renderers to apply an overal color tint on the entity
	/// </summary>
	public int RenderColor { get; set; } = -1;

	/// <summary>
	/// A small offset used to prevent players from clipping through the blocks above ladders: relevant if the entity's collision box is sometimes adjusted by the game code
	/// </summary>
	public virtual double LadderFixDelta => 0.0;

	/// <summary>
	/// The chance that this entity, walking or jumping on or falling onto a block, will trigger a block-update - so potentially unstable dirt or sand falling, avalanche etc.
	/// </summary>
	public virtual float ImpactBlockUpdateChance { get; set; }

	public bool ShapeFresh => shapeFresh;

	public virtual double FrustumSphereRadius => Math.Max(3f, Math.Max(SelectionBox?.XSize ?? 1f, SelectionBox?.YSize ?? 1f));

	public event Action OnInitialized;

	static Entity()
	{
		SplashParticleProps = new WaterSplashParticles();
		FireParticleProps = new AdvancedParticleProperties[3];
		FloatingSedimentParticles = new FloatingSedimentParticles();
		AirBubbleParticleProps = new AirBubbleParticles();
		FireParticleProps[0] = new AdvancedParticleProperties
		{
			HsvaColor = new NatFloat[4]
			{
				NatFloat.createUniform(30f, 20f),
				NatFloat.createUniform(255f, 50f),
				NatFloat.createUniform(255f, 50f),
				NatFloat.createUniform(255f, 0f)
			},
			GravityEffect = NatFloat.createUniform(0f, 0f),
			Velocity = new NatFloat[3]
			{
				NatFloat.createUniform(0.2f, 0.05f),
				NatFloat.createUniform(0.5f, 0.1f),
				NatFloat.createUniform(0.2f, 0.05f)
			},
			Size = NatFloat.createUniform(0.25f, 0f),
			Quantity = NatFloat.createUniform(0.25f, 0f),
			VertexFlags = 128,
			SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.QUADRATIC, -0.5f),
			SelfPropelled = true
		};
		FireParticleProps[1] = new AdvancedParticleProperties
		{
			HsvaColor = new NatFloat[4]
			{
				NatFloat.createUniform(30f, 20f),
				NatFloat.createUniform(255f, 50f),
				NatFloat.createUniform(255f, 50f),
				NatFloat.createUniform(255f, 0f)
			},
			OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.QUADRATIC, -16f),
			GravityEffect = NatFloat.createUniform(0f, 0f),
			Velocity = new NatFloat[3]
			{
				NatFloat.createUniform(0f, 0.02f),
				NatFloat.createUniform(0f, 0.02f),
				NatFloat.createUniform(0f, 0.02f)
			},
			Size = NatFloat.createUniform(0.3f, 0.05f),
			Quantity = NatFloat.createUniform(0.25f, 0f),
			VertexFlags = 128,
			SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, 1f),
			LifeLength = NatFloat.createUniform(0.5f, 0f),
			ParticleModel = EnumParticleModel.Quad
		};
		FireParticleProps[2] = new AdvancedParticleProperties
		{
			HsvaColor = new NatFloat[4]
			{
				NatFloat.createUniform(0f, 0f),
				NatFloat.createUniform(0f, 0f),
				NatFloat.createUniform(40f, 30f),
				NatFloat.createUniform(220f, 50f)
			},
			OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.QUADRATIC, -16f),
			GravityEffect = NatFloat.createUniform(0f, 0f),
			Velocity = new NatFloat[3]
			{
				NatFloat.createUniform(0f, 0.05f),
				NatFloat.createUniform(0.2f, 0.3f),
				NatFloat.createUniform(0f, 0.05f)
			},
			Size = NatFloat.createUniform(0.3f, 0.05f),
			Quantity = NatFloat.createUniform(0.25f, 0f),
			SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, 1.5f),
			LifeLength = NatFloat.createUniform(1.5f, 0f),
			ParticleModel = EnumParticleModel.Quad,
			SelfPropelled = true
		};
		bioLumiParticles = new SimpleParticleProperties
		{
			Color = ColorUtil.ToRgba(255, 0, 230, 142),
			MinSize = 0.02f,
			MaxSize = 0.07f,
			MinQuantity = 1f,
			GravityEffect = 0f,
			LifeLength = 1f,
			ParticleModel = EnumParticleModel.Quad,
			ShouldDieInAir = true,
			VertexFlags = 255,
			MinPos = new Vec3d(),
			AddPos = new Vec3d()
		};
		bioLumiParticles.ShouldDieInAir = true;
		bioLumiParticles.OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -150f);
		bioLumiParticles.MinSize = 0.02f;
		bioLumiParticles.MaxSize = 0.07f;
		bioLumiNoise = new NormalizedSimplexNoise(new double[2] { 1.0, 0.5 }, new double[2] { 5.0, 10.0 }, 97901L);
	}

	/// <summary>
	/// Creates a new instance of an entity
	/// </summary>
	public Entity()
	{
		SimulationRange = GlobalConstants.DefaultSimulationRange;
		AnimManager = new AnimationManager();
		Stats = new EntityStats(this);
		WatchedAttributes.SetAttribute("animations", new TreeAttribute());
		WatchedAttributes.SetAttribute("extraInfoText", new TreeAttribute());
	}

	/// <summary>
	/// Creates a minimally populated entity with configurable tracking range, no Stats, no AnimManager and no animations attribute. Currently used by EntityItem.
	/// </summary>
	/// <param name="trackingRange"></param>
	protected Entity(int trackingRange)
	{
		SimulationRange = trackingRange;
		WatchedAttributes.SetAttribute("extraInfoText", new TreeAttribute());
	}

	/// <summary>
	/// Called when the entity got hurt. On the client side, dmgSource is null
	/// </summary>
	/// <param name="dmgSource"></param>
	/// <param name="damage"></param>
	public virtual void OnHurt(DamageSource dmgSource, float damage)
	{
	}

	/// <summary>
	/// Called when this entity got created or loaded
	/// </summary>
	/// <param name="properties"></param>
	/// <param name="api"></param>
	/// <param name="InChunkIndex3d"></param>
	public virtual void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
	{
		World = api.World;
		Api = api;
		Properties = properties;
		Class = properties.Class;
		this.InChunkIndex3d = InChunkIndex3d;
		Tags = properties.Tags;
		Stats.Initialize(api);
		alive = WatchedAttributes.GetInt("entityDead") == 0;
		WatchedAttributes.RegisterModifiedListener("onFire", updateOnFire);
		WatchedAttributes.RegisterModifiedListener("entityDead", updateColSelBoxes);
		if (World.Side == EnumAppSide.Client && Properties.Client.SizeGrowthFactor != 0f)
		{
			WatchedAttributes.RegisterModifiedListener("grow", () =>
			{
				if (World != null && Properties != null)
				{
					float sizeGrowthFactor = Properties.Client.SizeGrowthFactor;
					if (sizeGrowthFactor != 0f)
					{
						EntityClientProperties client = World.GetEntityType(Code).Client;
						Properties.Client.Size = client.Size + WatchedAttributes.GetTreeAttribute("grow").GetFloat("age") * sizeGrowthFactor;
					}
				}
			});
		}
		if (Properties.CollisionBoxSize != null || properties.SelectionBoxSize != null)
		{
			updateColSelBoxes();
		}
		DoInitialActiveCheck(api);
		if (api.Side == EnumAppSide.Server && properties.Client != null && properties.Client.TexturesAlternatesCount > 0 && !WatchedAttributes.HasAttribute("textureIndex"))
		{
			WatchedAttributes.SetInt("textureIndex", World.Rand.Next(properties.Client.TexturesAlternatesCount + 1));
		}
		Properties.Initialize(this, api);
		Properties.Client.DetermineLoadedShape(EntityId);
		if (api.Side == EnumAppSide.Server)
		{
			AnimManager.LoadAnimator(api, this, properties.Client.LoadedShapeForEntity, null, requirePosesOnServer, null, "head");
			AnimManager.OnServerTick(0f);
		}
		else
		{
			AnimManager.Init(api, this);
		}
		LocalEyePos.Y = Properties.EyeHeight;
		float num = Math.Max(0f, 0.75f - CollisionBox.Height);
		ImpactBlockUpdateChance = Attributes.GetFloat("impactBlockUpdateChance", 0.2f - num);
		TriggerOnInitialized();
	}

	public virtual void AfterInitialized(bool onFirstSpawn)
	{
		touchDistance = GetTouchDistance();
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.AfterInitialized(onFirstSpawn);
		}
		if (Api is ICoreServerAPI)
		{
			CacheServerBehaviors();
		}
	}

	protected void TriggerOnInitialized()
	{
		OnInitialized?.Invoke();
	}

	protected void DoInitialActiveCheck(ICoreAPI api)
	{
		if (AlwaysActive || api.Side == EnumAppSide.Client)
		{
			State = EnumEntityState.Active;
			return;
		}
		State = EnumEntityState.Inactive;
		IPlayer[] allOnlinePlayers = World.AllOnlinePlayers;
		for (int i = 0; i < allOnlinePlayers.Length; i++)
		{
			EntityPlayer entity = allOnlinePlayers[i].Entity;
			if (entity != null && Pos.InRangeOf(entity.Pos, SimulationRange * SimulationRange))
			{
				State = EnumEntityState.Active;
				break;
			}
		}
	}

	public virtual bool InRangeOf(Vec3d position, float horRangeSq, float vertRange)
	{
		return Pos.InRangeOf(position, horRangeSq, vertRange);
	}

	protected void updateColSelBoxes()
	{
		if (WatchedAttributes.GetInt("entityDead") == 0 || Properties.DeadCollisionBoxSize == null)
		{
			SetCollisionBox(Properties.CollisionBoxSize.X, Properties.CollisionBoxSize.Y);
			Vec2f vec2f = Properties.SelectionBoxSize ?? Properties.CollisionBoxSize;
			SetSelectionBox(vec2f.X, vec2f.Y);
		}
		else
		{
			SetCollisionBox(Properties.DeadCollisionBoxSize.X, Properties.DeadCollisionBoxSize.Y);
			Vec2f vec2f2 = Properties.DeadSelectionBoxSize ?? Properties.DeadCollisionBoxSize;
			SetSelectionBox(vec2f2.X, vec2f2.Y);
		}
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.UpdateColSelBoxes();
		}
		double num = (touchDistance = GetTouchDistance());
		touchDistanceSq = num * num;
	}

	protected void updateOnFire()
	{
		bool isOnFire = IsOnFire;
		if (isOnFire)
		{
			OnFireBeginTotalMs = World.ElapsedMilliseconds;
		}
		if (isOnFire && LightHsv == null)
		{
			LightHsv = new byte[3] { 5, 7, 10 };
			resetLightHsv = true;
		}
		if (!isOnFire && resetLightHsv)
		{
			LightHsv = null;
		}
	}

	/// <summary>
	/// Called when something tries to given an itemstack to this entity
	/// </summary>
	/// <param name="itemstack"></param>
	/// <returns></returns>
	public virtual bool TryGiveItemStack(ItemStack itemstack)
	{
		EnumHandling handling = EnumHandling.PassThrough;
		bool flag = false;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			flag |= behavior.TryGiveItemStack(itemstack, ref handling);
			if (handling == EnumHandling.PreventSubsequent)
			{
				return flag;
			}
		}
		return flag;
	}

	/// <summary>
	/// Is called before the entity is killed, should return what items this entity should drop. Return null or empty array for no drops.
	/// </summary>
	/// <param name="world"></param>
	/// <param name="pos"></param>
	/// <param name="byPlayer"></param>
	/// <returns></returns>
	public virtual ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer)
	{
		EnumHandling handling = EnumHandling.PassThrough;
		ItemStack[] result = null;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			result = behavior.GetDrops(world, pos, byPlayer, ref handling);
			if (handling == EnumHandling.PreventSubsequent)
			{
				return result;
			}
		}
		if (handling == EnumHandling.PreventDefault)
		{
			return result;
		}
		if (Properties.Drops == null)
		{
			return null;
		}
		List<ItemStack> list = new List<ItemStack>();
		float num = 1f;
		JsonObject attributes = Properties.Attributes;
		if ((attributes == null || !attributes["isMechanical"].AsBool()) && byPlayer?.Entity != null)
		{
			num = byPlayer.Entity.Stats.GetBlended("animalLootDropRate");
		}
		for (int i = 0; i < Properties.Drops.Length; i++)
		{
			BlockDropItemStack blockDropItemStack = Properties.Drops[i];
			float num2 = 1f;
			if (blockDropItemStack.DropModbyStat != null && byPlayer?.Entity != null)
			{
				num2 = byPlayer.Entity.Stats.GetBlended(blockDropItemStack.DropModbyStat);
			}
			ItemStack itemStack = blockDropItemStack.GetNextItemStack(num * num2);
			if (itemStack != null)
			{
				if (itemStack.Collectible is IResolvableCollectible resolvableCollectible)
				{
					DummySlot dummySlot = new DummySlot(itemStack);
					resolvableCollectible.Resolve(dummySlot, world);
					itemStack = dummySlot.Itemstack;
				}
				list.Add(itemStack);
				if (blockDropItemStack.LastDrop)
				{
					break;
				}
			}
		}
		return list.ToArray();
	}

	/// <summary>
	/// Teleports the entity to given position. Actual teleport is delayed until target chunk is loaded.
	/// </summary>
	/// <param name="x"></param>
	/// <param name="y"></param>
	/// <param name="z"></param>
	/// <param name="onTeleported"></param>
	public virtual void TeleportToDouble(double x, double y, double z, Action onTeleported = null)
	{
		Teleporting = true;
		ICoreServerAPI sapi = World.Api as ICoreServerAPI;
		if (sapi == null)
		{
			return;
		}
		sapi.WorldManager.LoadChunkColumnPriority((int)x / 32, (int)z / 32, new ChunkLoadOptions
		{
			OnLoaded = () =>
			{
				IsTeleport = true;
				Pos.SetPos(x, y, z);
				PositionBeforeFalling.Set(x, y, z);
				Pos.Motion.Set(0.0, 0.0, 0.0);
				onTeleported?.Invoke();
				Teleporting = false;
				IMountable mountable = GetInterface<IMountable>();
				if (mountable != null)
				{
					IMountableSeat[] seats = mountable.Seats;
					for (int i = 0; i < seats.Length; i++)
					{
						if (seats[i].Passenger is EntityPlayer entityPlayer)
						{
							entityPlayer.Onplrteleported(x, y, z, null, sapi);
						}
					}
				}
			}
		});
	}

	/// <summary>
	/// Teleports the entity to given position
	/// </summary>
	/// <param name="x"></param>
	/// <param name="y"></param>
	/// <param name="z"></param>
	public virtual void TeleportTo(int x, int y, int z)
	{
		TeleportToDouble(x, y, z);
	}

	/// <summary>
	/// Teleports the entity to given position
	/// </summary>
	/// <param name="position"></param>
	public virtual void TeleportTo(Vec3d position)
	{
		TeleportToDouble(position.X, position.Y, position.Z);
	}

	/// <summary>
	/// Teleports the entity to given position
	/// </summary>
	/// <param name="position"></param>
	public virtual void TeleportTo(BlockPos position)
	{
		TeleportToDouble(position.X, position.Y, position.Z);
	}

	/// <summary>
	/// Teleports the entity to given position
	/// </summary>
	/// <param name="position"></param>
	/// <param name="onTeleported"></param>
	public virtual void TeleportTo(EntityPos position, Action onTeleported = null)
	{
		Pos.Yaw = position.Yaw;
		Pos.Pitch = position.Pitch;
		Pos.Roll = position.Roll;
		TeleportToDouble(position.X, position.Y, position.Z, onTeleported);
	}

	/// <summary>
	/// Called when the entity should be receiving damage from given source
	/// </summary>
	/// <param name="damageSource"></param>
	/// <param name="damage"></param>
	/// <returns>True if the entity actually received damage</returns>
	public virtual bool ReceiveDamage(DamageSource damageSource, float damage)
	{
		if ((!Alive || (IsActivityRunning("invulnerable") && !damageSource.IgnoreInvFrames)) && damageSource.Type != EnumDamageType.Heal)
		{
			return false;
		}
		if (ShouldReceiveDamage(damageSource, damage))
		{
			foreach (EntityBehavior behavior in SidedProperties.Behaviors)
			{
				behavior.OnEntityReceiveDamage(damageSource, ref damage);
			}
			if (damageSource.Type != EnumDamageType.Heal && damage > 0f && damageSource.TicksPerDuration < 2)
			{
				WatchedAttributes.SetInt("onHurtCounter", WatchedAttributes.GetInt("onHurtCounter") + 1);
				WatchedAttributes.SetFloat("onHurt", damage);
				if (damage > 0.05f)
				{
					AnimManager.StartAnimation("hurt");
				}
			}
			if (damageSource.GetSourcePosition() != null && damageSource.TicksPerDuration < 2)
			{
				bool flag = false;
				if (damageSource.GetAttackAngle(Pos.XYZ, out var _, out var attackPitch))
				{
					flag = Math.Abs(attackPitch) > 1.3962633609771729 || Math.Abs(attackPitch) < 0.1745329201221466;
				}
				Vec3d vec3d = (Pos.XYZ - damageSource.GetSourcePosition()).Normalize();
				if (flag)
				{
					vec3d.Y = 0.05000000074505806;
					vec3d.Normalize();
				}
				else
				{
					vec3d.Y = 0.699999988079071;
				}
				vec3d.Y /= damageSource.YDirKnockbackDiv;
				float num = damageSource.KnockbackStrength * GameMath.Clamp((1f - Properties.KnockbackResistance) / 10f, 0f, 1f);
				WatchedAttributes.SetFloat("onHurtDir", (float)Math.Atan2(vec3d.X, vec3d.Z));
				WatchedAttributes.SetDouble("kbdirX", vec3d.X * (double)num);
				WatchedAttributes.SetDouble("kbdirY", vec3d.Y * (double)num);
				WatchedAttributes.SetDouble("kbdirZ", vec3d.Z * (double)num);
			}
			else
			{
				WatchedAttributes.SetDouble("kbdirX", 0.0);
				WatchedAttributes.SetDouble("kbdirY", 0.0);
				WatchedAttributes.SetDouble("kbdirZ", 0.0);
				WatchedAttributes.SetFloat("onHurtDir", -999f);
			}
			return damage > 0f;
		}
		return false;
	}

	/// <summary>
	/// Should return true if the entity can get damaged by given damageSource. Is called by ReceiveDamage.
	/// </summary>
	/// <param name="damageSource"></param>
	/// <param name="damage"></param>
	/// <returns></returns>
	public virtual bool ShouldReceiveDamage(DamageSource damageSource, float damage)
	{
		return true;
	}

	/// <summary>
	/// Called every 20ms
	/// </summary>
	/// <param name="dt"></param>
	public virtual void OnGameTick(float dt)
	{
		IWorldAccessor world = World;
		if (world.EntityDebugMode)
		{
			UpdateDebugAttributes();
			DebugAttributes.MarkAllDirty();
		}
		if (Api is ICoreClientAPI)
		{
			int num = RemainingActivityTime("invulnerable");
			if (prevInvulnerableTime != num)
			{
				RenderColor = ColorUtil.ColorOverlay(HurtColor, -1, 1f - (float)num / 500f);
				prevInvulnerableTime = num;
			}
			alive = WatchedAttributes.GetInt("entityDead") == 0;
			if (world.FrameProfiler.Enabled)
			{
				world.FrameProfiler.Enter("behaviors");
				foreach (EntityBehavior behavior in Properties.Client.Behaviors)
				{
					behavior.OnGameTick(dt);
					world.FrameProfiler.Mark(behavior.ProfilerName);
				}
				world.FrameProfiler.Leave();
			}
			else
			{
				foreach (EntityBehavior behavior2 in Properties.Client.Behaviors)
				{
					behavior2.OnGameTick(dt);
				}
			}
			if (world.Rand.NextDouble() < (double)(IdleSoundChanceModifier * Properties.IdleSoundChance) / 100.0 && Alive)
			{
				PlayEntitySound("idle");
			}
		}
		else
		{
			if (requirePosesOnServer && !shapeFresh)
			{
				CompositeShape shape = Properties.Client.Shape;
				Shape entityShape = Properties.Client.LoadedShapeForEntity;
				if (entityShape != null)
				{
					OnTesselation(ref entityShape, shape.Base.ToString());
					OnTesselated();
				}
			}
			if (Properties.Server.Behaviors.Count != ServerBehaviorsMainThread.Length + ServerBehaviorsThreadsafe.Length)
			{
				CacheServerBehaviors();
			}
			EntityBehavior[] serverBehaviorsMainThread = ServerBehaviorsMainThread;
			if (world.FrameProfiler.Enabled)
			{
				FrameProfilerUtil frameProfiler = world.FrameProfiler;
				frameProfiler.Enter("behaviors");
				foreach (EntityBehavior entityBehavior in serverBehaviorsMainThread)
				{
					entityBehavior.OnGameTick(dt);
					frameProfiler.Mark(entityBehavior.ProfilerName);
				}
				frameProfiler.Leave();
			}
			else
			{
				for (int j = 0; j < serverBehaviorsMainThread.Length; j++)
				{
					serverBehaviorsMainThread[j].OnGameTick(dt);
				}
			}
			if (InLava)
			{
				Ignite();
			}
		}
		if (IsOnFire)
		{
			Block block = world.BlockAccessor.GetBlock(Pos.AsBlockPos, 2);
			if (((block.IsLiquid() && block.LiquidCode != "lava") || world.ElapsedMilliseconds - OnFireBeginTotalMs > 12000) && !InLava)
			{
				IsOnFire = false;
			}
			else
			{
				if (world.Side == EnumAppSide.Client)
				{
					int num2 = Math.Min(FireParticleProps.Length - 1, Api.World.Rand.Next(FireParticleProps.Length + 1));
					AdvancedParticleProperties advancedParticleProperties = FireParticleProps[num2];
					advancedParticleProperties.basePos.Set(Pos.X, Pos.InternalY + (double)(SelectionBox.YSize / 2f), Pos.Z);
					advancedParticleProperties.PosOffset[0].var = SelectionBox.XSize / 2f;
					advancedParticleProperties.PosOffset[1].var = SelectionBox.YSize / 2f;
					advancedParticleProperties.PosOffset[2].var = SelectionBox.ZSize / 2f;
					advancedParticleProperties.Velocity[0].avg = (float)Pos.Motion.X * 10f;
					advancedParticleProperties.Velocity[1].avg = (float)Pos.Motion.Y * 5f;
					advancedParticleProperties.Velocity[2].avg = (float)Pos.Motion.Z * 10f;
					advancedParticleProperties.Quantity.avg = GameMath.Sqrt(advancedParticleProperties.PosOffset[0].var + advancedParticleProperties.PosOffset[1].var + advancedParticleProperties.PosOffset[2].var) * num2 switch
					{
						1 => 3f, 
						0 => 0.5f, 
						_ => 1.25f, 
					};
					Api.World.SpawnParticles(advancedParticleProperties);
				}
				else
				{
					ApplyFireDamage(dt);
				}
				if (!alive && InLava && !(this is EntityPlayer))
				{
					DieInLava();
				}
			}
		}
		if (State == EnumEntityState.Active && world.Side == EnumAppSide.Server)
		{
			try
			{
				AnimManager.OnServerTick(dt);
			}
			catch (Exception)
			{
				world.Logger.Error("Error ticking animations for entity " + Code.ToShortString() + " at " + Pos.AsBlockPos);
				throw;
			}
			world.FrameProfiler.Mark("entity-animation-ticking");
		}
	}

	protected void ApplyFireDamage(float dt)
	{
		fireDamageAccum += dt;
		if (fireDamageAccum > 1f)
		{
			ReceiveDamage(new DamageSource
			{
				Source = EnumDamageSource.Internal,
				Type = EnumDamageType.Fire
			}, 0.5f);
			fireDamageAccum = 0f;
		}
	}

	protected void DieInLava()
	{
		float quantity = GameMath.Clamp(SelectionBox.XSize * SelectionBox.YSize * SelectionBox.ZSize * 150f, 10f, 150f);
		Api.World.SpawnParticles(quantity, ColorUtil.ColorFromRgba(20, 20, 20, 255), new Vec3d(Pos.X + (double)SelectionBox.X1, Pos.InternalY + (double)SelectionBox.Y1, Pos.Z + (double)SelectionBox.Z1), new Vec3d(Pos.X + (double)SelectionBox.X2, Pos.InternalY + (double)SelectionBox.Y2, Pos.Z + (double)SelectionBox.Z2), new Vec3f(-1f, -1f, -1f), new Vec3f(2f, 2f, 2f), 2f, 1f, 1f, EnumParticleModel.Cube);
		Die(EnumDespawnReason.Combusted);
	}

	public virtual void OnAsyncParticleTick(float dt, IAsyncParticleManager manager)
	{
	}

	public virtual void Ignite()
	{
		IsOnFire = true;
	}

	public virtual ITexPositionSource GetTextureSource()
	{
		if (Api.Side != EnumAppSide.Client)
		{
			return null;
		}
		ITexPositionSource result = null;
		List<EntityBehavior> list = Properties.Client?.Behaviors;
		EnumHandling handling = EnumHandling.PassThrough;
		if (list != null)
		{
			foreach (EntityBehavior item in list)
			{
				result = item.GetTextureSource(ref handling);
				if (handling == EnumHandling.PreventSubsequent)
				{
					return result;
				}
			}
		}
		if (handling == EnumHandling.PreventDefault)
		{
			return result;
		}
		int altTextureNumber = WatchedAttributes.GetInt("textureIndex");
		return (Api as ICoreClientAPI).Tesselator.GetTextureSource(this, null, altTextureNumber);
	}

	public virtual void MarkShapeModified()
	{
		shapeFresh = false;
	}

	/// <summary>
	/// Called by EntityShapeRenderer.cs before tesselating the entity shape
	/// </summary>
	/// <param name="entityShape"></param>
	/// <param name="shapePathForLogging"></param>
	public virtual void OnTesselation(ref Shape entityShape, string shapePathForLogging)
	{
		shapeFresh = true;
		try
		{
			bool shapeIsCloned = false;
			OnTesselation(ref entityShape, shapePathForLogging, ref shapeIsCloned);
			if (shapeIsCloned && entityShape.Animations != null)
			{
				Animation[] animations = entityShape.Animations;
				for (int i = 0; i < animations.Length; i++)
				{
					animations[i].PrevNextKeyFrameByFrame = null;
				}
			}
		}
		catch (Exception innerException)
		{
			Api.Logger.Warning(new Exception("Cannot tesselate shape " + shapePathForLogging + " for entity " + Code.ToShortString() + ", may be invisible", innerException));
		}
	}

	protected virtual void OnTesselation(ref Shape entityShape, string shapePathForLogging, ref bool shapeIsCloned)
	{
		shapeFresh = true;
		CompositeShape shape = Properties.Client.Shape;
		if (shape?.Overlays != null && shape.Overlays.Length != 0)
		{
			shapeIsCloned = true;
			entityShape = entityShape.Clone();
			IDictionary<string, CompositeTexture> textures = Properties.Client.Textures;
			CompositeShape[] overlays = shape.Overlays;
			foreach (CompositeShape compositeShape in overlays)
			{
				Shape shape2 = Api.Assets.TryGet(compositeShape.Base.WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"))?.ToObject<Shape>();
				if (shape2 == null)
				{
					Api.Logger.Error("Entity {0} defines a shape overlay {1}, but no such file found. Will ignore.", Code, compositeShape.Base);
					continue;
				}
				string texturePrefixCode = null;
				JsonObject attributes = Properties.Attributes;
				if (attributes != null && attributes["wearableTexturePrefixCode"].Exists)
				{
					texturePrefixCode = Properties.Attributes["wearableTexturePrefixCode"].AsString();
				}
				entityShape.StepParentShape(shape2, compositeShape.Base.ToShortString(), shapePathForLogging, Api.Logger, (string texcode, AssetLocation tloc) =>
				{
					if (Api is ICoreClientAPI coreClientAPI && (texturePrefixCode != null || !textures.ContainsKey(texcode)))
					{
						CompositeTexture compositeTexture = (textures[texturePrefixCode + "-" + texcode] = new CompositeTexture(tloc));
						CompositeTexture compositeTexture3 = compositeTexture;
						compositeTexture3.Bake(Api.Assets);
						coreClientAPI.EntityTextureAtlas.GetOrInsertTexture(compositeTexture3.Baked.TextureFilenames[0], out var textureSubId, out var _);
						compositeTexture3.Baked.TextureSubId = textureSubId;
					}
				});
			}
		}
		string[] willDeleteElements = null;
		JsonObject attributes2 = Properties.Attributes;
		if (attributes2 != null && attributes2["disableElements"].Exists)
		{
			willDeleteElements = Properties.Attributes["disableElements"].AsArray<string>();
		}
		List<EntityBehavior> list = ((World.Side != EnumAppSide.Server) ? Properties.Client?.Behaviors : Properties.Server?.Behaviors);
		EnumHandling enumHandling = EnumHandling.PassThrough;
		if (list != null)
		{
			foreach (EntityBehavior item in list)
			{
				item.OnTesselation(ref entityShape, shapePathForLogging, ref shapeIsCloned, ref willDeleteElements);
				if (enumHandling == EnumHandling.PreventSubsequent)
				{
					break;
				}
			}
		}
		if (willDeleteElements != null && willDeleteElements.Length != 0)
		{
			if (!shapeIsCloned)
			{
				Shape shape3 = entityShape.Clone();
				entityShape = shape3;
				shapeIsCloned = true;
			}
			entityShape.RemoveElements(willDeleteElements);
		}
		if (shapeIsCloned)
		{
			AnimManager.LoadAnimator(World.Api, this, entityShape, AnimManager.Animator?.Animations, requirePosesOnServer, willDeleteElements, "head");
		}
		else
		{
			AnimManager.LoadAnimatorCached(World.Api, this, entityShape, AnimManager.Animator?.Animations, requirePosesOnServer, willDeleteElements, "head");
		}
	}

	public virtual void OnTesselated()
	{
		List<EntityBehavior> list = ((World.Side != EnumAppSide.Server) ? Properties.Client?.Behaviors : Properties.Server?.Behaviors);
		if (list == null)
		{
			return;
		}
		foreach (EntityBehavior item in list)
		{
			item.OnTesselated();
		}
	}

	/// <summary>
	/// Called when the entity collided vertically
	/// </summary>
	/// <param name="motionY"></param>
	public virtual void OnFallToGround(double motionY)
	{
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnFallToGround(PositionBeforeFalling, motionY);
		}
	}

	/// <summary>
	/// Called when the entity collided with something solid and <see cref="P:Vintagestory.API.Common.Entities.Entity.Collided" /> was false before
	/// </summary>
	public virtual void OnCollided()
	{
	}

	/// <summary>
	/// Called when the entity got in touch with a liquid
	/// </summary>
	public virtual void OnCollideWithLiquid()
	{
		if (World.Side != EnumAppSide.Client)
		{
			float num = (float)Math.Abs(PositionBeforeFalling.Y - Pos.Y);
			double num2 = SelectionBox.XSize;
			double num3 = SelectionBox.YSize;
			double num4 = (double)(2f * GameMath.Sqrt(num2 * num3)) + Pos.Motion.Length() * 10.0;
			if (!(num4 < 0.4000000059604645) && !(num < 0.25f))
			{
				doSplashEffects(num4, num4);
			}
		}
	}

	protected void doSplashEffects(double splashStrength, double particleStrength)
	{
		EntityPos pos = Pos;
		string domainAndPath = (new string[3] { "sounds/environment/smallsplash", "sounds/environment/mediumsplash", "sounds/environment/largesplash" })[(int)GameMath.Clamp(splashStrength / 1.6, 0.0, 2.0)];
		splashStrength = Math.Min(10.0, splashStrength);
		double num = SelectionBox.XSize;
		double num2 = SelectionBox.YSize;
		float num3 = GameMath.Sqrt(num * num2);
		World.PlaySoundAt(new AssetLocation(domainAndPath), (float)pos.X, (float)pos.InternalY, (float)pos.Z);
		BlockPos asBlockPos = pos.AsBlockPos;
		Vec3d pos2 = new Vec3d(Pos.X, (double)asBlockPos.InternalY + 1.02, Pos.Z);
		World.SpawnCubeParticles(asBlockPos, pos2, SelectionBox.XSize, (int)((double)(num3 * 8f) * splashStrength), 0.75f);
		World.SpawnCubeParticles(asBlockPos, pos2, SelectionBox.XSize, (int)((double)(num3 * 8f) * splashStrength), 0.25f);
		if (particleStrength >= 2.0)
		{
			SplashParticleProps.BasePos.Set(pos.X - num / 2.0, pos.Y - 0.75, pos.Z - num / 2.0);
			SplashParticleProps.AddPos.Set(num, 0.75, num);
			SplashParticleProps.AddVelocity.Set((float)GameMath.Clamp(pos.Motion.X * 30.0, -2.0, 2.0), 1f, (float)GameMath.Clamp(pos.Motion.Z * 30.0, -2.0, 2.0));
			SplashParticleProps.QuantityMul = (float)(particleStrength - 1.0) * num3;
			World.SpawnParticles(SplashParticleProps);
		}
		SpawnWaterMovementParticles((float)Math.Min(0.25, splashStrength / 10.0), 0.0, -0.5);
	}

	protected virtual void SpawnWaterMovementParticles(float quantityMul, double offx = 0.0, double offy = 0.0, double offz = 0.0)
	{
		if (World.Side == EnumAppSide.Server)
		{
			return;
		}
		ClimateCondition selfClimateCond = (Api as ICoreClientAPI).World.Player.Entity.selfClimateCond;
		if (selfClimateCond == null)
		{
			return;
		}
		float num = Math.Max(0f, (28f - selfClimateCond.Temperature) / 6f) + Math.Max(0f, (0.8f - selfClimateCond.Rainfall) * 3f);
		double num2 = bioLumiNoise.Noise(Pos.X / 300.0, Pos.Z / 300.0) * 2.0 - 1.0 - (double)num;
		if (!(num2 < 0.0))
		{
			if (this is EntityPlayer && Swimming)
			{
				bioLumiParticles.MinPos.Set(Pos.X + (double)(2f * SelectionBox.X1), Pos.Y + offy + 0.5 + (double)(1.25f * SelectionBox.Y1), Pos.Z + (double)(2f * SelectionBox.Z1));
				bioLumiParticles.AddPos.Set(3f * SelectionBox.XSize, 0.5f * SelectionBox.YSize, 3f * SelectionBox.ZSize);
			}
			else
			{
				bioLumiParticles.MinPos.Set(Pos.X + (double)(1.25f * SelectionBox.X1), Pos.Y + offy + (double)(1.25f * SelectionBox.Y1), Pos.Z + (double)(1.25f * SelectionBox.Z1));
				bioLumiParticles.AddPos.Set(1.5f * SelectionBox.XSize, 1.5f * SelectionBox.YSize, 1.5f * SelectionBox.ZSize);
			}
			bioLumiParticles.MinQuantity = Math.Min(200f, 100f * quantityMul * (float)num2);
			bioLumiParticles.MinVelocity.Set(-0.2f + 2f * (float)Pos.Motion.X, -0.2f + 2f * (float)Pos.Motion.Y, -0.2f + 2f * (float)Pos.Motion.Z);
			bioLumiParticles.AddVelocity.Set(0.4f + 2f * (float)Pos.Motion.X, 0.4f + 2f * (float)Pos.Motion.Y, 0.4f + 2f * (float)Pos.Motion.Z);
			World.SpawnParticles(bioLumiParticles);
		}
	}

	/// <summary>
	/// Called when after the got loaded from the savegame (not called during spawn)
	/// </summary>
	public virtual void OnEntityLoaded()
	{
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnEntityLoaded();
		}
		Properties.Client.Renderer?.OnEntityLoaded();
		MarkShapeModified();
	}

	/// <summary>
	/// Called when the entity spawns (not called when loaded from the savegame).
	/// </summary>
	public virtual void OnEntitySpawn()
	{
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnEntitySpawn();
		}
		Properties.Client.Renderer?.OnEntityLoaded();
		MarkShapeModified();
	}

	/// <summary>
	/// Called when the entity despawns
	/// </summary>
	/// <param name="despawn"></param>
	public virtual void OnEntityDespawn(EntityDespawnData despawn)
	{
		if (SidedProperties == null)
		{
			return;
		}
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnEntityDespawn(despawn);
		}
		AnimManager.Dispose();
		WatchedAttributes.OnModified.Clear();
	}

	/// <summary>
	/// Called when the entity has left a liquid
	/// </summary>
	public virtual void OnExitedLiquid()
	{
	}

	/// <summary>
	/// Called when an entity has interacted with this entity
	/// </summary>
	/// <param name="byEntity"></param>
	/// <param name="itemslot">If being interacted with a block/item, this should be the slot the item is being held in</param>
	/// <param name="hitPosition">Relative position on the entites hitbox where the entity interacted at</param>
	/// <param name="mode">0 = attack, 1 = interact</param>
	public virtual void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode)
	{
		EnumHandling handled = EnumHandling.PassThrough;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnInteract(byEntity, itemslot, hitPosition, mode, ref handled);
			if (handled == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
	}

	/// <summary>
	/// Called when a player looks at the entity with interaction help enabled
	/// </summary>
	/// <param name="world"></param>
	/// <param name="es"></param>
	/// <param name="player"></param>
	/// <returns></returns>
	public virtual WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player)
	{
		EnumHandling handled = EnumHandling.PassThrough;
		List<WorldInteraction> list = new List<WorldInteraction>();
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			WorldInteraction[] interactionHelp = behavior.GetInteractionHelp(world, es, player, ref handled);
			if (interactionHelp != null)
			{
				list.AddRange(interactionHelp);
			}
			if (handled == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
		return list.ToArray();
	}

	/// <summary>
	/// Called by client when a new server pos arrived
	/// </summary>
	public virtual void OnReceivedServerPos(bool isTeleport)
	{
		EnumHandling handled = EnumHandling.PassThrough;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnReceivedServerPos(isTeleport, ref handled);
			if (handled == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
	}

	/// <summary>
	/// Called when on the client side something called capi.Network.SendEntityPacket()
	/// <param name="player"></param>
	/// <param name="packetid"></param>
	/// <param name="data"></param>
	/// </summary>
	public virtual void OnReceivedClientPacket(IServerPlayer player, int packetId, byte[] packetData)
	{
		EnumHandling handled = EnumHandling.PassThrough;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnReceivedClientPacket(player, packetId, packetData, ref handled);
			if (handled == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
	}

	/// <summary>
	/// Called when on the server side something called sapi.Network.SendEntityPacket()
	/// Packetid = 1 is used for teleporting
	/// Packetid = 2 is used for BehaviorHarvestable
	/// </summary>
	/// <param name="packetid"></param>
	/// <param name="data"></param>
	public virtual void OnReceivedServerPacket(int packetid, byte[] data)
	{
		if (packetid == 1)
		{
			Vec3d vec3d = SerializerUtil.Deserialize<Vec3d>(data);
			if (Api is ICoreClientAPI coreClientAPI && coreClientAPI.World.Player.Entity.EntityId == EntityId)
			{
				Pos.SetPosWithDimension(vec3d);
				((EntityPlayer)this).UpdatePartitioning();
			}
			Pos.SetPosWithDimension(vec3d);
			World.BlockAccessor.MarkBlockDirty(vec3d.AsBlockPos);
			return;
		}
		EnumHandling handled = EnumHandling.PassThrough;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnReceivedServerPacket(packetid, data, ref handled);
			if (handled == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
	}

	public virtual void OnReceivedServerAnimations(int[] activeAnimations, int activeAnimationsCount, float[] activeAnimationSpeeds)
	{
		AnimManager.OnReceivedServerAnimations(activeAnimations, activeAnimationsCount, activeAnimationSpeeds);
	}

	/// <summary>
	/// Called by BehaviorCollectEntities of nearby entities. Should return the itemstack that should be collected. If the item stack was fully picked up, BehaviorCollectEntities will kill this entity
	/// </summary>
	/// <param name="byEntity"></param>
	/// <returns></returns>
	public virtual ItemStack OnCollected(Entity byEntity)
	{
		return null;
	}

	/// <summary>
	/// Called on the server when the entity was changed from active to inactive state or vice versa
	/// </summary>
	/// <param name="beforeState"></param>
	public virtual void OnStateChanged(EnumEntityState beforeState)
	{
		EnumHandling handling = EnumHandling.PassThrough;
		foreach (EntityBehavior behavior in Properties.Server.Behaviors)
		{
			behavior.OnStateChanged(beforeState, ref handling);
			if (handling == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
	}

	/// <summary>
	/// Helper method to set the CollisionBox
	/// </summary>
	/// <param name="length"></param>
	/// <param name="height"></param>
	public virtual void SetCollisionBox(float length, float height)
	{
		CollisionBox = new Cuboidf
		{
			X1 = (0f - length) / 2f,
			Z1 = (0f - length) / 2f,
			X2 = length / 2f,
			Z2 = length / 2f,
			Y2 = height
		};
		OriginCollisionBox = CollisionBox.Clone();
	}

	public virtual void SetSelectionBox(float length, float height)
	{
		SelectionBox = new Cuboidf
		{
			X1 = (0f - length) / 2f,
			Z1 = (0f - length) / 2f,
			X2 = length / 2f,
			Z2 = length / 2f,
			Y2 = height
		};
		OriginSelectionBox = SelectionBox.Clone();
	}

	/// <summary>
	/// Adds given behavior to the entities list of active behaviors
	/// </summary>
	/// <param name="behavior"></param>
	public virtual void AddBehavior(EntityBehavior behavior)
	{
		SidedProperties.Behaviors.Add(behavior);
		if (Api is ICoreServerAPI)
		{
			CacheServerBehaviors();
		}
	}

	/// <summary>
	/// Removes given behavior to the entities list of active behaviors. Does nothing if the behavior has already been removed
	/// </summary>
	/// <param name="behavior"></param>
	public virtual void RemoveBehavior(EntityBehavior behavior)
	{
		SidedProperties.Behaviors.Remove(behavior);
		if (Api is ICoreServerAPI)
		{
			CacheServerBehaviors();
		}
	}

	/// <summary>
	/// Create the cached arrays of thread-safe and mainthread behaviors, for ticking performance
	/// </summary>
	public void CacheServerBehaviors()
	{
		int num = 0;
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		for (int i = 0; i < behaviors.Count; i++)
		{
			if (behaviors[i].ThreadSafe)
			{
				num++;
			}
		}
		ServerBehaviorsMainThread = new EntityBehavior[behaviors.Count - num];
		ServerBehaviorsThreadsafe = new EntityBehavior[num];
		int num2 = 0;
		int num3 = 0;
		for (int j = 0; j < behaviors.Count; j++)
		{
			EntityBehavior entityBehavior = behaviors[j];
			if (entityBehavior.ThreadSafe)
			{
				ServerBehaviorsThreadsafe[num3++] = entityBehavior;
			}
			else
			{
				ServerBehaviorsMainThread[num2++] = entityBehavior;
			}
		}
	}

	/// <summary>
	/// Returns true if the entity has given active behavior
	/// </summary>
	/// <param name="behaviorName"></param>
	/// <returns></returns>
	public virtual bool HasBehavior(string behaviorName)
	{
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		if (behaviors == null)
		{
			return false;
		}
		for (int i = 0; i < behaviors.Count; i++)
		{
			EntityBehavior entityBehavior = behaviors[i];
			if (entityBehavior != null && entityBehavior.PropertyName()?.Equals(behaviorName) == true)
			{
				return true;
			}
		}
		return false;
	}

	public virtual bool HasBehavior<TEntityBehavior>() where TEntityBehavior : EntityBehavior
	{
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		if (behaviors == null)
		{
			return false;
		}
		for (int i = 0; i < behaviors.Count; i++)
		{
			if (behaviors[i] is TEntityBehavior)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Returns the behavior instance for given entity. Returns null if it doesn't exist.
	/// </summary>
	/// <param name="name"></param>
	/// <returns></returns>
	public virtual EntityBehavior? GetBehavior(string name)
	{
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		if (behaviors == null)
		{
			return null;
		}
		for (int i = 0; i < behaviors.Count; i++)
		{
			EntityBehavior entityBehavior = behaviors[i];
			if (entityBehavior != null && entityBehavior.PropertyName()?.Equals(name) == true)
			{
				return behaviors[i];
			}
		}
		return null;
	}

	/// <summary>
	/// Returns the first behavior instance for given entity of given type. Returns null if it doesn't exist.
	/// </summary>
	/// <returns></returns>
	public virtual TEntityBehavior? GetBehavior<TEntityBehavior>() where TEntityBehavior : EntityBehavior
	{
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		if (behaviors == null)
		{
			return null;
		}
		for (int i = 0; i < behaviors.Count; i++)
		{
			if (behaviors[i] is TEntityBehavior result)
			{
				return result;
			}
		}
		return null;
	}

	/// <summary>
	/// Returns itself and any behaviors that implement the interface T as a List
	/// </summary>
	/// <typeparam name="TInterface"></typeparam>
	/// <returns></returns>
	public virtual List<TInterface> GetInterfaces<TInterface>() where TInterface : class
	{
		List<TInterface> list = new List<TInterface>();
		if (this is TInterface item)
		{
			list.Add(item);
		}
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		if (behaviors == null)
		{
			return list;
		}
		for (int i = 0; i < behaviors.Count; i++)
		{
			if (behaviors[i] is TInterface item2)
			{
				list.Add(item2);
			}
		}
		return list;
	}

	/// <summary>
	/// Returns itself or the first behavior that implements the interface T
	/// </summary>
	/// <typeparam name="TInterface"></typeparam>
	/// <returns></returns>
	public virtual TInterface? GetInterface<TInterface>() where TInterface : class
	{
		if (this is TInterface)
		{
			return this as TInterface;
		}
		List<EntityBehavior> behaviors = SidedProperties.Behaviors;
		if (behaviors == null)
		{
			return null;
		}
		for (int i = 0; i < behaviors.Count; i++)
		{
			if (behaviors[i] is TInterface result)
			{
				return result;
			}
		}
		return null;
	}

	/// <summary>
	/// Returns true if given activity is running
	/// </summary>
	/// <param name="key"></param>
	/// <returns></returns>
	public virtual bool IsActivityRunning(string key)
	{
		ActivityTimers.TryGetValue(key, out var value);
		return value > World.ElapsedMilliseconds;
	}

	/// <summary>
	/// Returns the remaining time on an activity in milliesconds
	/// </summary>
	/// <param name="key"></param>
	/// <returns></returns>
	public virtual int RemainingActivityTime(string key)
	{
		ActivityTimers.TryGetValue(key, out var value);
		return (int)Math.Max(0L, value - World.ElapsedMilliseconds);
	}

	/// <summary>
	/// Starts an activity for a given duration
	/// </summary>
	/// <param name="key"></param>
	/// <param name="milliseconds"></param>
	public virtual void SetActivityRunning(string key, int milliseconds)
	{
		ActivityTimers[key] = World.ElapsedMilliseconds + milliseconds;
	}

	/// <summary>
	/// Updates the DebugAttributes tree
	/// </summary>
	public virtual void UpdateDebugAttributes()
	{
		if (World.Side == EnumAppSide.Client)
		{
			DebugAttributes.SetString("Entity Id", EntityId.ToString() ?? "");
			DebugAttributes.SetString("Yaw, Pitch", $"{Pos.Yaw * (180f / (float)Math.PI):0.##}, {Pos.Pitch * (180f / (float)Math.PI):0.##}");
			if (AnimManager != null)
			{
				UpdateAnimationDebugAttributes();
			}
		}
	}

	protected virtual void UpdateAnimationDebugAttributes()
	{
		string text = "";
		int num = 0;
		foreach (string key in AnimManager.ActiveAnimationsByAnimCode.Keys)
		{
			if (num++ > 0)
			{
				text += ",";
			}
			text += key;
		}
		num = 0;
		StringBuilder stringBuilder = new StringBuilder();
		if (AnimManager.Animator == null)
		{
			return;
		}
		RunningAnimation[] animations = AnimManager.Animator.Animations;
		foreach (RunningAnimation runningAnimation in animations)
		{
			if (runningAnimation.Running)
			{
				if (num++ > 0)
				{
					stringBuilder.Append(',');
				}
				stringBuilder.Append(runningAnimation.Animation.Code);
			}
		}
		DebugAttributes.SetString("Active Animations", (text.Length > 0) ? text : "-");
		DebugAttributes.SetString("Running Animations", (stringBuilder.Length > 0) ? stringBuilder.ToString() : "-");
	}

	/// <summary>
	/// In order to maintain legacy mod API compatibility of FromBytes(BinaryReader reader, bool isSync), we create an overload which server-side calling code will actually call, and store the remaps parameter in a field
	/// </summary>
	/// <param name="reader"></param>
	/// <param name="isSync"></param>
	/// <param name="serversideRemaps"></param>
	public virtual void FromBytes(BinaryReader reader, bool isSync, Dictionary<string, string> serversideRemaps)
	{
		codeRemaps = serversideRemaps;
		FromBytes(reader, isSync);
		codeRemaps = null;
	}

	/// <summary>
	/// Loads the entity from a stored byte array from the SaveGame
	/// </summary>
	/// <param name="reader"></param>
	/// <param name="isSync">True if this is a sync operation, not a chunk read operation</param>
	public virtual void FromBytes(BinaryReader reader, bool isSync)
	{
		string text = "";
		if (!isSync)
		{
			text = reader.ReadString().DeDuplicate();
		}
		EntityId = reader.ReadInt64();
		WatchedAttributes.FromBytes(reader);
		if (!WatchedAttributes.HasAttribute("extraInfoText"))
		{
			WatchedAttributes["extraInfoText"] = new TreeAttribute();
		}
		if (this is EntityPlayer && text != "" && GameVersion.IsLowerVersionThan(text, "1.7.0"))
		{
			WatchedAttributes.GetTreeAttribute("health")?.SetFloat("basemaxhealth", 15f);
		}
		Pos.FromBytes(reader);
		GetHeadPositionFromWatchedAttributes();
		PositionBeforeFalling.X = reader.ReadDouble();
		PositionBeforeFalling.Y = reader.ReadDouble();
		PositionBeforeFalling.Z = reader.ReadDouble();
		string text2 = reader.ReadString().DeDuplicate();
		if (codeRemaps != null && codeRemaps.TryGetValue(text2, out var value))
		{
			text2 = value;
		}
		Code = new AssetLocation(text2);
		if (!isSync)
		{
			Attributes.FromBytes(reader);
		}
		if (isSync || (text != "" && GameVersion.IsAtLeastVersion(text, "1.8.0-pre.1")))
		{
			TreeAttribute treeAttribute = new TreeAttribute();
			treeAttribute.FromBytes(reader);
			AnimManager?.FromAttributes(treeAttribute, text);
			if (Properties?.Server?.Behaviors != null)
			{
				foreach (EntityBehavior behavior in Properties.Server.Behaviors)
				{
					behavior.FromBytes(isSync);
				}
			}
		}
		if (this is EntityPlayer && text != "" && GameVersion.IsLowerVersionThan(text, "1.10-dev.2"))
		{
			WatchedAttributes.GetTreeAttribute("hunger")?.SetFloat("maxsaturation", 1500f);
		}
		Stats.FromTreeAttributes(WatchedAttributes);
		if (isSync)
		{
			Tags = TagSetFast.FromBytes(reader);
			EntityControls obj = ((SidedProperties == null) ? null : GetInterface<IMountable>()?.ControllingControls);
			int flagsInt = reader.ReadInt32();
			obj?.FromInt(flagsInt);
		}
	}

	/// <summary>
	/// Serializes the slots contents to be stored in the SaveGame
	/// </summary>
	/// <param name="writer"></param>
	/// <param name="forClient">True when being used to send an entity to the client</param>
	public virtual void ToBytes(BinaryWriter writer, bool forClient)
	{
		if (Properties?.Server?.Behaviors != null)
		{
			foreach (EntityBehavior behavior in Properties.Server.Behaviors)
			{
				behavior.ToBytes(forClient);
			}
		}
		if (!forClient)
		{
			writer.Write("1.22.7");
		}
		writer.Write(EntityId);
		SetHeadPositionToWatchedAttributes();
		Stats.ToTreeAttributes(WatchedAttributes, forClient);
		WatchedAttributes.ToBytes(writer);
		Pos.ToBytes(writer);
		writer.Write(PositionBeforeFalling.X);
		writer.Write(PositionBeforeFalling.Y);
		writer.Write(PositionBeforeFalling.Z);
		if (Code == null)
		{
			World.Logger.Error("Entity.ToBytes(): entityType.Code is null?! Entity will probably be incorrectly saved to disk");
		}
		writer.Write(Code?.ToShortString());
		if (!forClient)
		{
			Attributes.ToBytes(writer);
		}
		if (AnimManager is AnimationManager animationManager)
		{
			animationManager.ToAttributeBytes(writer, forClient);
			TreeAttribute.TerminateWrite(writer);
		}
		else if (AnimManager == null || AnimManager is NoAnimationManager)
		{
			TreeAttribute.TerminateWrite(writer);
		}
		else
		{
			TreeAttribute treeAttribute = new TreeAttribute();
			AnimManager.ToAttributes(treeAttribute, forClient);
			treeAttribute.ToBytes(writer);
		}
		if (forClient)
		{
			Tags.ToBytes(writer);
			writer.Write(((SidedProperties == null) ? null : GetInterface<IMountable>()?.ControllingControls)?.ToInt() ?? 0);
		}
	}

	/// <summary>
	/// Relevant only for entities with heads, implemented in EntityAgent.  Other sub-classes of Entity (if not EntityAgent) should similarly override this if the headYaw/headPitch are relevant to them
	/// </summary>
	protected virtual void SetHeadPositionToWatchedAttributes()
	{
	}

	/// <summary>
	/// Relevant only for entities with heads, implemented in EntityAgent.  Other sub-classes of Entity (if not EntityAgent) should similarly override this if the headYaw/headPitch are relevant to them
	/// </summary>
	protected virtual void GetHeadPositionFromWatchedAttributes()
	{
	}

	/// <summary>
	/// Revives the entity and heals for 9999.
	/// </summary>
	public virtual void Revive()
	{
		Alive = true;
		ReceiveDamage(new DamageSource
		{
			Source = EnumDamageSource.Revive,
			Type = EnumDamageType.Heal
		}, 9999f);
		AnimManager?.StopAnimation("die");
		IsOnFire = false;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.OnEntityRevive();
		}
	}

	/// <summary>
	/// Makes the entity despawn. Entities only drop something on EnumDespawnReason.Death
	/// </summary>
	public virtual void Die(EnumDespawnReason reason = EnumDespawnReason.Death, DamageSource damageSourceForDeath = null)
	{
		if (!Alive)
		{
			return;
		}
		Alive = false;
		if (reason == EnumDespawnReason.Death)
		{
			Api.Event.TriggerEntityDeath(this, damageSourceForDeath);
			ItemStack[] drops = GetDrops(World, Pos.AsBlockPos, null);
			if (drops != null)
			{
				for (int i = 0; i < drops.Length; i++)
				{
					World.SpawnItemEntity(drops[i], Pos.XYZ.Add(0.0, 0.25, 0.0));
				}
			}
			AnimManager.ActiveAnimationsByAnimCode.Clear();
			AnimManager.StartAnimation("die");
			WatchedAttributes.SetDouble("deathTotalHours", Api.World.Calendar.TotalHours);
			if (reason == EnumDespawnReason.Death && damageSourceForDeath != null && World.Side == EnumAppSide.Server)
			{
				WatchedAttributes.SetInt("deathReason", (int)damageSourceForDeath.Source);
				WatchedAttributes.SetInt("deathDamageType", (int)damageSourceForDeath.Type);
				Entity causeEntity = damageSourceForDeath.GetCauseEntity();
				if (causeEntity != null)
				{
					WatchedAttributes.SetString("deathByEntity", causeEntity.Code.ToString());
				}
				if (causeEntity is EntityPlayer entityPlayer)
				{
					WatchedAttributes.SetString("deathByPlayer", entityPlayer.Player?.PlayerName);
				}
			}
			foreach (EntityBehavior behavior in SidedProperties.Behaviors)
			{
				behavior.OnEntityDeath(damageSourceForDeath);
			}
		}
		DespawnReason = new EntityDespawnData
		{
			Reason = reason,
			DamageSourceForDeath = damageSourceForDeath
		};
	}

	/// <summary> Call this serverside, and it will play the sound for all nearby clients. </summary>
	/// <param name="type">String code for the sound</param>
	/// <param name="dualCallByPlayer">If also calling clientside, pass in that client's player here</param>
	public virtual void PlayEntitySound(string type, IPlayer dualCallByPlayer = null)
	{
		if (Properties.Sounds != null && Properties.Sounds.TryGetValue(type, out var value) && value.Location != null)
		{
			Properties.ResolvedSounds.TryGetValue(type, out var value2);
			if (value2.Length != 0)
			{
				value.Location = value2[World.Rand.Next(value2.Length)];
				World.PlaySoundAt(value, this, dualCallByPlayer);
			}
		}
	}

	/// <summary>
	/// Should return true if this item can be picked up as an itemstack
	/// </summary>
	/// <param name="byEntity"></param>
	/// <returns></returns>
	public virtual bool CanCollect(Entity byEntity)
	{
		return false;
	}

	/// <summary>
	/// This method pings the Notify() method of all behaviors and ai tasks. Can be used to spread information to other creatures.
	/// </summary>
	/// <param name="key"></param>
	/// <param name="data"></param>
	public virtual void Notify(string key, object data)
	{
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.Notify(key, data);
		}
	}

	/// <summary>
	/// This method is called by the BlockSchematic class a moment before a schematic containing this entity is getting exported.
	/// Since a schematic can be placed anywhere in the world, this method has to make sure the entities position is set to a value
	/// relative of the schematic origin point defined by startPos
	/// Right after calling this method, the world edit system will call .ToBytes() to serialize the entity
	/// </summary>
	/// <param name="startPos"></param>
	public virtual void WillExport(BlockPos startPos)
	{
		Pos.X -= startPos.X;
		Pos.Y -= startPos.Y;
		Pos.Z -= startPos.Z;
		PositionBeforeFalling.X -= startPos.X;
		PositionBeforeFalling.Y -= startPos.Y;
		PositionBeforeFalling.Z -= startPos.Z;
	}

	/// <summary>
	/// This method is called by the BlockSchematic class a moment after a schematic containing this entity has been exported.
	/// Since a schematic can be placed anywhere in the world, this method has to make sure the entities position is set to the correct
	/// position in relation to the target position of the schematic to be imported.
	/// </summary>
	/// <param name="startPos"></param>
	public virtual void DidImportOrExport(BlockPos startPos)
	{
		Pos.X += startPos.X;
		Pos.Y += startPos.Y;
		Pos.Z += startPos.Z;
		Pos.Dimension = startPos.dimension;
		PositionBeforeFalling.X += startPos.X;
		PositionBeforeFalling.Y += startPos.Y;
		PositionBeforeFalling.Z += startPos.Z;
	}

	/// <summary>
	/// Called by the worldedit schematic exporter so that it can also export the mappings of items/blocks stored inside blockentities
	/// </summary>
	/// <param name="blockIdMapping"></param>
	/// <param name="itemIdMapping"></param>
	public virtual void OnStoreCollectibleMappings(Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
	{
		foreach (EntityBehavior behavior in Properties.Server.Behaviors)
		{
			behavior.OnStoreCollectibleMappings(blockIdMapping, itemIdMapping);
		}
	}

	/// <summary>
	/// Called by the blockschematic loader so that you may fix any blockid/itemid mappings against the mapping of the savegame, if you store any collectibles in this blockentity.
	/// Note: Some vanilla blocks resolve randomized contents in this method.
	/// Hint: Use itemstack.FixMapping() to do the job for you.
	/// </summary>
	/// <param name="worldForNewMappings"></param>
	/// <param name="oldBlockIdMapping"></param>
	/// <param name="oldItemIdMapping"></param>
	/// <param name="schematicSeed">If you need some sort of randomness consistency accross an imported schematic, you can use this value</param>
	/// <param name="resolveImports">Turn it off to spawn structures as they are. For example, in this mode, instead of traders, their meta spawners will spawn</param>
	public virtual void OnLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed, bool resolveImports)
	{
		foreach (EntityBehavior behavior in Properties.Server.Behaviors)
		{
			behavior.OnLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, resolveImports);
		}
	}

	/// <summary>
	/// Used only during worldgen when an entity is placed by a schematic. Overall purpose is like OnLoadCollectibleMappings() except that it is called prior to initialising the Entity
	/// <br />Should typically do nothing and return false
	/// <br />May optionally load the collectible mappings here (doing any necessary initialisation itself, e.g. initialising the Inventory) in which case return true. For example, this is useful for Armorstands
	/// </summary>
	/// <param name="worldForNewMappings"></param>
	/// <param name="oldBlockIdMapping"></param>
	/// <param name="oldItemIdMapping"></param>
	/// <param name="schematicSeed"></param>
	/// <param name="resolveImports"></param>
	/// <returns>If returns true, the caller should skip calling OnLoadCollectibleMappings()</returns>
	public virtual bool TryEarlyLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed, bool resolveImports)
	{
		bool flag = false;
		EntityProperties entityType = worldForNewMappings.GetEntityType(Code);
		World = worldForNewMappings;
		List<EntityBehaviorAndConfig> list = entityType?.Server.BehaviorsWithEarlyLoadCollectibleMappings(this, worldForNewMappings);
		if (list != null)
		{
			foreach (EntityBehaviorAndConfig item in list)
			{
				try
				{
					flag |= item.Behavior.TryEarlyLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, resolveImports, entityType, item.BehaviorConfig);
				}
				catch (Exception e)
				{
					worldForNewMappings.Logger.Error($"Error during TryEarlyLoadCollectibleMappings for {item.Behavior.GetType()} on {Code} at {Pos.AsBlockPos}");
					worldForNewMappings.Logger.Error(e);
				}
			}
		}
		return flag;
	}

	/// <summary>
	/// Gets the name for this entity
	/// </summary>
	/// <returns></returns>
	public virtual string GetName()
	{
		string text = null;
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			EnumHandling handling = EnumHandling.PassThrough;
			string name = behavior.GetName(ref handling);
			switch (handling)
			{
			case EnumHandling.PreventSubsequent:
				return text;
			case EnumHandling.PreventDefault:
				text = name;
				break;
			}
		}
		if (text != null)
		{
			return text;
		}
		if (!Alive)
		{
			return Lang.GetMatching(Code.Domain + ":item-dead-creature-" + Code.Path);
		}
		return Lang.GetMatching(Code.Domain + ":item-creature-" + Code.Path);
	}

	/// <summary>
	/// Gets the translated prefix and creature name, e.g. "a goat"
	/// </summary>
	/// <returns></returns>
	public virtual string GetPrefixAndCreatureName(string languageCode = null)
	{
		if (languageCode == null)
		{
			languageCode = Lang.CurrentLocale;
		}
		string key = Code.Domain + ":prefixandcreature-" + Code.Path;
		string key2 = Code.Domain + ":prefixandcreature-" + Code.Path.Replace("-", "");
		return Lang.AvailableLanguages[languageCode].GetMatchingIfExists(key) ?? Lang.AvailableLanguages[languageCode].GetMatchingIfExists(key2) ?? Lang.GetL(languageCode, "generic-wildanimal");
	}

	/// <summary>
	/// gets the info text for the entity.
	/// </summary>
	/// <returns></returns>
	public virtual string GetInfoText()
	{
		StringBuilder stringBuilder = new StringBuilder();
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			behavior.GetInfoText(stringBuilder);
		}
		int num = WatchedAttributes.GetInt("generation");
		if (num > 0)
		{
			stringBuilder.AppendLine(Lang.Get("Generation: {0}", num));
		}
		if (!Alive && WatchedAttributes.HasAttribute("deathByPlayer"))
		{
			stringBuilder.AppendLine(Lang.Get("Killed by Player: {0}", WatchedAttributes.GetString("deathByPlayer")));
		}
		if (WatchedAttributes.HasAttribute("extraInfoText"))
		{
			foreach (KeyValuePair<string, IAttribute> item in WatchedAttributes.GetTreeAttribute("extraInfoText").SortedCopy())
			{
				stringBuilder.AppendLine(item.Value.ToString());
			}
		}
		if (Api is ICoreClientAPI coreClientAPI && coreClientAPI.Settings.Bool["extendedDebugInfo"])
		{
			stringBuilder.AppendLine("<font color=\"#bbbbbb\">Id:" + EntityId + "</font>");
			stringBuilder.AppendLine(string.Concat("<font color=\"#bbbbbb\">Code: ", Code, "</font>"));
			StringBuilder stringBuilder2 = new StringBuilder(1024);
			stringBuilder2.AppendJoin(", ", Api.EntityTagRegistry.SlowEnumerateTagNames(Tags));
			if (stringBuilder2.Length > 0)
			{
				StringBuilder stringBuilder3 = stringBuilder;
				StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(35, 1, stringBuilder3);
				handler.AppendLiteral("<font color=\"#bbbbbb\">Tags: ");
				handler.AppendFormatted(stringBuilder2);
				handler.AppendLiteral("</font>");
				stringBuilder3.AppendLine(ref handler);
			}
		}
		return stringBuilder.ToString();
	}

	/// <summary>
	/// Starts the animation for the entity.
	/// </summary>
	/// <param name="code"></param>
	public virtual void StartAnimation(string code)
	{
		AnimManager.StartAnimation(code);
	}

	/// <summary>
	/// stops the animation for the entity.
	/// </summary>
	/// <param name="code"></param>
	public virtual void StopAnimation(string code)
	{
		AnimManager.StopAnimation(code);
	}

	/// <summary>
	/// To test for player-&gt;entity selection.
	/// </summary>
	/// <param name="ray"></param>
	/// <param name="interesectionTester">Is already preloaded with the ray</param>
	/// <param name="intersectionDistance"></param>
	/// <param name="selectionBoxIndex"></param>
	/// <returns></returns>
	public virtual bool IntersectsRay(Ray ray, AABBIntersectionTest interesectionTester, out double intersectionDistance, ref int selectionBoxIndex)
	{
		if (trickleDownRayIntersects)
		{
			EnumHandling handled = EnumHandling.PassThrough;
			bool flag = false;
			bool flag2 = false;
			intersectionDistance = 0.0;
			foreach (EntityBehavior behavior in SidedProperties.Behaviors)
			{
				flag2 |= behavior.IntersectsRay(ray, interesectionTester, out intersectionDistance, ref selectionBoxIndex, ref handled);
				flag |= handled == EnumHandling.PreventDefault;
				if (handled == EnumHandling.PreventSubsequent)
				{
					return flag2;
				}
			}
			if (flag)
			{
				return flag2;
			}
		}
		if (interesectionTester.RayIntersectsWithCuboid(SelectionBox, Pos.X, Pos.InternalY, Pos.Z))
		{
			intersectionDistance = Pos.SquareDistanceTo(ray.origin);
			return true;
		}
		if (CanAttackInside && SelectionBox.Contains(ray.origin.X - Pos.X, ray.origin.Y - Pos.Y, ray.origin.Z - Pos.Z))
		{
			intersectionDistance = 0.0;
			return true;
		}
		intersectionDistance = 0.0;
		return false;
	}

	/// <summary>
	/// The distance at which entities are counted as "touching" each other, for example used by EntityPartitioning and RepulseAgents
	/// <br />Note: from 1.20.4 this is gathered and cached in a field when each entity is Initialized, if for any reason a mod or behavior needs to change the result later than Initialization then you should also update the Entity field .touchDistance
	/// </summary>
	/// <returns></returns>
	public virtual double GetTouchDistance()
	{
		Cuboidf selectionBox = SelectionBox;
		float num = ((selectionBox != null) ? (selectionBox.XSize / 2f) : 0.25f);
		foreach (EntityBehavior behavior in SidedProperties.Behaviors)
		{
			EnumHandling handling = EnumHandling.PassThrough;
			float num2 = behavior.GetTouchDistance(ref handling);
			if (handling != EnumHandling.PassThrough)
			{
				num = num2;
			}
			if (handling == EnumHandling.PreventSubsequent)
			{
				break;
			}
		}
		return num;
	}

	/// <summary>
	/// Triggers full entity synchronization, including entity tags. Should not be called too frequently.
	/// </summary>
	public void MarkTagsDirty()
	{
		tagsDirty = true;
	}

	[Obsolete("Avoid using in favor of matching directly against Tags.")]
	public virtual bool HasTags(params string[] tags)
	{
		Api.EntityTagRegistry.TryCreateTagSetAndLogIssues(out var set, tags.AsSpan());
		return Tags.IsFullyContainedIn(in set);
	}

	/// <summary>
	/// Add to WatchedAttributes any attributes specified in the Json token
	/// <br />Limited to only the specific WatchedAttributes for which this is implemented - in 1.21.1 for vanilla, that's only "generation"
	/// </summary>
	/// <param name="token"></param>
	public virtual void SetAttributesFrom(JToken token)
	{
		JsonObject jsonObject = new JsonObject(token);
		if (jsonObject.Count != 0 && jsonObject["generation"].Exists)
		{
			WatchedAttributes.SetInt("generation", jsonObject["generation"].AsInt());
		}
	}

	/// <summary>
	/// Gets the bone name from entity properties attributes, or returns the fallback if not defined.
	/// </summary>
	/// <param name="key">The attribute key to look up in entity properties</param>
	/// <param name="fallback">The fallback bone name to use if the attribute is not found</param>
	/// <returns>The bone name from attributes or the fallback value</returns>
	public string GetBoneName(string key, string fallback)
	{
		return Properties.Attributes?[key]?.AsString() ?? fallback;
	}
}
