using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vintagestory.GameContent;

[DocumentAsJson]
[AddDocumentationProperty("saddleBreaksRequired", "How many saddle breaks are required before entity can be ridden", "Vintagestory.API.MathTools.NatFloat", "Optional", "None", true)]
[AddDocumentationProperty("controlScheme", "Use this on a collectible type. Overrides control scheme for when entity is ridden", "System.String", "Recommended", "None", true)]
public class EntityBehaviorRideable(Entity entity) : EntityBehaviorSeatable(entity), IMountable, IRenderer, IDisposable, IMountableListener
{
	public FastSmallDictionary<EnumHabitat, List<GaitMeta>> RideableGaitOrder = new FastSmallDictionary<EnumHabitat, List<GaitMeta>>(1);

	public bool IsInMidJump;

	protected float coyoteTimer;

	protected long lastJumpMs;

	protected bool jumpNow;

	protected EntityAgent eagent = (EntityAgent)entity;

	protected FastSmallDictionary<string, ControlMeta> Controls = new FastSmallDictionary<string, ControlMeta>(1);

	protected FastSmallDictionary<EnumHabitat, string?[]>? GaitOrderCodes;

	protected ICoreClientAPI? capi;

	protected EntityBehaviorGait ebg;

	public int MinGeneration;

	protected GaitMeta? saddleBreakGait;

	protected string? saddleBreakGaitCode;

	protected ControlMeta? curControlMeta;

	protected EnumControlScheme scheme;

	[DocumentAsJson("Optional", "0", false)]
	protected float saddleBreakDayInterval;

	[DocumentAsJson("Optional", "None", false)]
	protected string? tamedEntityCode;

	protected bool prevForwardKey;

	protected bool prevBackwardKey;

	protected bool prevSprintKey;

	protected bool prevPrevForwardKey;

	protected bool prevPrevBackwardKey;

	protected bool prevPrevSprintKey;

	private float angularMotionWild = 0.1f;

	private long mountedTotalMs;

	public Vec3f MountAngle { get; set; } = new Vec3f();

	public EntityPos SeatPosition => entity.Pos;

	public double RenderOrder => 1.0;

	public int RenderRange => 100;

	public virtual float SpeedMultiplier => 1f;

	public Entity Mount => entity;

	public ControlMeta? CurrentControlMeta => curControlMeta;

	public int RemainingSaddleBreaks
	{
		get
		{
			return entity.WatchedAttributes.GetInt("remainingSaddleBreaksRequired");
		}
		set
		{
			entity.WatchedAttributes.SetInt("remainingSaddleBreaksRequired", value);
		}
	}

	public double LastSaddleBreakTotalDays
	{
		get
		{
			return entity.WatchedAttributes.GetDouble("lastSaddlebreakTotalDays");
		}
		set
		{
			entity.WatchedAttributes.SetDouble("lastSaddlebreakTotalDays", value);
		}
	}

	public double LastDismountTotalHours
	{
		get
		{
			return entity.WatchedAttributes.GetDouble("lastDismountTotalHours");
		}
		set
		{
			entity.WatchedAttributes.SetDouble("lastDismountTotalHours", value);
		}
	}

	public event CanRideDelegate? CanRide;

	public event CanRideDelegate? CanTurn;

	protected override IMountableSeat CreateSeat(string seatId, SeatConfig config)
	{
		return new EntityRideableSeat(this, seatId, config);
	}

	public override void Initialize(EntityProperties properties, JsonObject attributes)
	{
		base.Initialize(properties, attributes);
		capi = entity.Api as ICoreClientAPI;
		if (attributes["saddleBreaksRequired"].Exists)
		{
			if (!entity.WatchedAttributes.HasAttribute("remainingSaddleBreaksRequired") && entity.Api.Side == EnumAppSide.Server)
			{
				RemainingSaddleBreaks = GameMath.RoundRandom(entity.Api.World.Rand, attributes["saddleBreaksRequired"].AsObject<NatFloat>().nextFloat(1f, entity.Api.World.Rand));
			}
			saddleBreakDayInterval = attributes["saddleBreakDayInterval"].AsFloat();
			tamedEntityCode = attributes["tamedEntityCode"].AsString();
			saddleBreakGaitCode = attributes["saddleBreakGait"].AsString();
		}
		Controls = attributes["controls"].AsObject(Controls);
		foreach (KeyValuePair<string, ControlMeta> control in Controls)
		{
			if (control.Value.PassengerAnim == null && !attributes["controls"][control.Key]["passengerAnim"].Exists)
			{
				control.Value.PassengerAnim = control.Value.RiderAnim;
			}
		}
		MinGeneration = attributes["minGeneration"].AsInt();
		GaitOrderCodes = attributes["rideableGaitOrder"].AsObject<FastSmallDictionary<EnumHabitat, string[]>>();
		string[] array = attributes["rideableGaitOrder"].AsArray<string>();
		if (GaitOrderCodes == null && array != null)
		{
			GaitOrderCodes = new FastSmallDictionary<EnumHabitat, string[]>(1);
			GaitOrderCodes[EnumHabitat.Land] = array;
			entity.Api.Logger.Warning(string.Concat("Outdated json format for rideableGaitOrder on entity ", entity.Code, ", should list gaits by environment (e.g. Land, Sea) explicitly"));
		}
		foreach (ControlMeta value in Controls.Values)
		{
			value.RiderAnim?.Init();
			value.PassengerAnim?.Init();
		}
		curControlMeta = Controls["idle"];
		capi?.Event.RegisterRenderer(this, EnumRenderStage.Before, "rideablesim");
		if (entity.Api.Event is IServerEventAPI serverEventAPI)
		{
			serverEventAPI.MountGaitReceived += ReceiveGaitFromClient;
		}
	}

	private void ReceiveGaitFromClient(Entity mountEntity, string gaitCode)
	{
		if (mountEntity == entity && gaitCode != null && !(gaitCode == ebg.CurrentGait.Code))
		{
			ebg.Gaits.TryGetValue(gaitCode, out GaitMeta value);
			if (value != null)
			{
				ebg.CurrentGait = value;
			}
		}
	}

	public override void AfterInitialized(bool onFirstSpawn)
	{
		base.AfterInitialized(onFirstSpawn);
		ebg = eagent.GetBehavior<EntityBehaviorGait>();
		if (ebg == null)
		{
			throw new Exception("EntityBehaviorGait not found on rideable entity. Ensure the entity's json file correctly provides one.");
		}
		ArgumentNullException.ThrowIfNull(GaitOrderCodes, "GaitOrderCodes");
		foreach (KeyValuePair<EnumHabitat, string[]> gaitOrderCode in GaitOrderCodes)
		{
			List<GaitMeta> list = RideableGaitOrder.TryGetValue(gaitOrderCode.Key);
			if (list == null)
			{
				list = new List<GaitMeta>();
				RideableGaitOrder[gaitOrderCode.Key] = list;
			}
			string[] value = gaitOrderCode.Value;
			foreach (string text in value)
			{
				if (text == null)
				{
					throw new Exception("Invalid gait code found in rideable behavior");
				}
				GaitMeta gaitMeta = ebg?.Gaits[text];
				if (gaitMeta == null)
				{
					entity.Api.Logger.Warning($"Unable to find definition of gait {text} from entity {entity.Code}");
					continue;
				}
				if (gaitMeta.Environment != gaitOrderCode.Key)
				{
					entity.Api.Logger.Warning($"Wrong environment list for gait {text} from entity {entity.Code}: entered as part of {gaitOrderCode.Key} but gait has environment {gaitMeta.Environment}");
				}
				list.Add(gaitMeta);
			}
		}
		GaitOrderCodes = null;
		saddleBreakGait = ebg.Gaits.FirstOrDefault((KeyValuePair<string, GaitMeta> g) => g.Value.Code == saddleBreakGaitCode).Value;
	}

	public void SpeedUp(bool toggleFastest)
	{
		ebg.CurrentGait = GetNextGait(forward: true, toggleFastest);
	}

	public void SlowDown()
	{
		ebg.CurrentGait = GetNextGait(forward: false, toggleFastest: false);
	}

	public virtual GaitMeta GetNextGait(bool forward, bool toggleFastest, GaitMeta? currentGait = null)
	{
		if (currentGait == null)
		{
			currentGait = ebg.CurrentGait;
		}
		ArgumentNullException.ThrowIfNull(currentGait, "currentGait");
		List<GaitMeta> list = RideableGaitOrder.TryGetValue(currentGait.Environment);
		if (list == null)
		{
			return currentGait;
		}
		if (this.IsBeingControlled())
		{
			int num = list.FindIndex((GaitMeta g) => g.Code == currentGait.Code);
			if (num < 0)
			{
				return list.FirstOrDefault((GaitMeta g) => (!forward) ? (g.MoveSpeed < currentGait.MoveSpeed) : (g.MoveSpeed > currentGait.MoveSpeed), list[list.Count - 1]);
			}
			int num2 = (forward ? (num + 1) : (num - 1));
			if (num2 < 0)
			{
				num2 = 0;
			}
			toggleFastest = toggleFastest && num > 0 && list[num - 1].HasForwardMotion;
			if (num2 >= list.Count)
			{
				num2 = (toggleFastest ? (num - 1) : (list.Count - 1));
			}
			return list[num2];
		}
		return ebg.IdleGaits.TryGetValue(currentGait.Environment) ?? ebg.IdleGaits[EnumHabitat.Land];
	}

	protected virtual bool IsSprinting()
	{
		List<GaitMeta> list = RideableGaitOrder.TryGetValue(ebg.CurrentGait.Environment);
		if (list == null || list.Count < 2)
		{
			return false;
		}
		if (list[list.Count - 1].Code != ebg.CurrentGait.Code)
		{
			return false;
		}
		for (int num = list.Count - 2; num >= 0; num--)
		{
			if (list[num].HasForwardMotion)
			{
				return true;
			}
		}
		return false;
	}

	public override void OnEntityDespawn(EntityDespawnData despawn)
	{
		base.OnEntityDespawn(despawn);
		capi?.Event.UnregisterRenderer(this, EnumRenderStage.Before);
		if (entity.Api.Event is IServerEventAPI serverEventAPI)
		{
			serverEventAPI.MountGaitReceived -= ReceiveGaitFromClient;
		}
		if (entity.Api.Side == EnumAppSide.Server)
		{
			EntityBehaviorTaskAI behavior = entity.GetBehavior<EntityBehaviorTaskAI>();
			if (behavior != null)
			{
				behavior.TaskManager.OnShouldExecuteTask -= TaskManager_OnShouldExecuteTask;
			}
			EntityBehaviorAttachable behavior2 = entity.GetBehavior<EntityBehaviorAttachable>();
			if (behavior2 != null)
			{
				behavior2.Inventory.SlotModified -= Inventory_SlotModified;
			}
		}
		else
		{
			entity.WatchedAttributes.UnregisterListener(UpdateControlScheme);
			ebg.GaitChangedForEnvironmentDelegate -= BehaviorGait_OnGaitChangedForEnvironment;
		}
	}

	public virtual void UnmountPassengers()
	{
		IMountableSeat[] seats = Seats;
		for (int i = 0; i < seats.Length; i++)
		{
			(seats[i].Passenger as EntityAgent)?.TryUnmount();
		}
	}

	public override void OnEntityLoaded()
	{
		SetupTaskBlocker();
	}

	public override void OnEntitySpawn()
	{
		SetupTaskBlocker();
	}

	protected virtual void SetupTaskBlocker()
	{
		EntityBehaviorAttachable behavior = entity.GetBehavior<EntityBehaviorAttachable>();
		if (entity.Api.Side == EnumAppSide.Server)
		{
			EntityBehaviorTaskAI behavior2 = entity.GetBehavior<EntityBehaviorTaskAI>();
			if (behavior2 != null)
			{
				behavior2.TaskManager.OnShouldExecuteTask += TaskManager_OnShouldExecuteTask;
			}
			if (behavior != null)
			{
				behavior.Inventory.SlotModified += Inventory_SlotModified;
			}
		}
		else
		{
			if (behavior != null)
			{
				entity.WatchedAttributes.RegisterModifiedListener(behavior.InventoryClassName, UpdateControlScheme);
			}
			ebg.GaitChangedForEnvironmentDelegate += BehaviorGait_OnGaitChangedForEnvironment;
		}
	}

	protected virtual void Inventory_SlotModified(int obj)
	{
		UpdateControlScheme();
		ebg?.SetIdle();
	}

	protected virtual void UpdateControlScheme()
	{
		EntityBehaviorAttachable behavior = entity.GetBehavior<EntityBehaviorAttachable>();
		if (behavior == null)
		{
			return;
		}
		scheme = EnumControlScheme.Hold;
		foreach (ItemSlot item in behavior.Inventory)
		{
			if (item.Empty)
			{
				continue;
			}
			string text = item.Itemstack.ItemAttributes?["controlScheme"].AsString();
			if (text != null)
			{
				if (Enum.TryParse<EnumControlScheme>(text, out scheme))
				{
					break;
				}
				scheme = EnumControlScheme.Hold;
			}
		}
	}

	protected virtual void BehaviorGait_OnGaitChangedForEnvironment()
	{
		List<GaitMeta> list = RideableGaitOrder.TryGetValue(ebg.CurrentGait.Environment);
		if (list != null)
		{
			if (!list.Any((GaitMeta g) => g.Code == ebg.CurrentGait.Code))
			{
				SpeedUp(toggleFastest: false);
			}
			if (prevSprintKey && scheme == EnumControlScheme.Hold)
			{
				SpeedUp(toggleFastest: false);
			}
		}
	}

	protected virtual bool TaskManager_OnShouldExecuteTask(IAiTask task)
	{
		if (task is AiTaskWander && entity.Api.World.Calendar.TotalHours - LastDismountTotalHours < 24.0)
		{
			return false;
		}
		return !Seats.Any((IMountableSeat seat) => seat.Passenger != null);
	}

	public virtual void OnRenderFrame(float dt, EnumRenderStage stage)
	{
		if (!capi.IsGamePaused)
		{
			UpdateAngleAndMotion(dt);
		}
	}

	protected virtual void UpdateAngleAndMotion(float dt)
	{
		dt = Math.Min(0.5f, dt);
		float physicsFrameTime = GlobalConstants.PhysicsFrameTime;
		double num = SeatsToMotion(physicsFrameTime);
		if (jumpNow)
		{
			UpdateRidingState();
		}
		ebg.AngularVelocity = num;
		entity.Pos.Yaw += (float)num * dt * 30f;
		entity.Pos.Yaw = entity.Pos.Yaw % ((float)Math.PI * 2f);
		if (entity.World.ElapsedMilliseconds - lastJumpMs < 2000 && entity.World.ElapsedMilliseconds - lastJumpMs > 200 && entity.OnGround)
		{
			eagent.StopAnimation("jump");
			eagent.AnimManager.AnimationsDirty = true;
		}
	}

	public virtual double SeatsToMotion(float dt)
	{
		double num = 0.0;
		jumpNow = false;
		coyoteTimer -= dt;
		Controller = null;
		IMountableSeat[] seats = Seats;
		foreach (IMountableSeat mountableSeat in seats)
		{
			if (mountableSeat.Config.Controllable && mountableSeat.Passenger != null)
			{
				Controller = mountableSeat.Passenger;
				break;
			}
		}
		seats = Seats;
		foreach (IMountableSeat mountableSeat2 in seats)
		{
			if (entity.OnGround)
			{
				coyoteTimer = 0.15f;
			}
			if (mountableSeat2.Passenger == null)
			{
				continue;
			}
			if (mountableSeat2.Passenger is EntityPlayer entityPlayer)
			{
				entityPlayer.Controls.LeftMouseDown = mountableSeat2.Controls.LeftMouseDown;
				if (entityPlayer.HeadYawLimits == null)
				{
					entityPlayer.BodyYawLimits = new AngleConstraint(entity.Pos.Yaw + mountableSeat2.Config.MountRotation.Y * ((float)Math.PI / 180f), mountableSeat2.Config.BodyYawLimit ?? ((float)Math.PI / 2f));
					entityPlayer.HeadYawLimits = new AngleConstraint(entity.Pos.Yaw + mountableSeat2.Config.MountRotation.Y * ((float)Math.PI / 180f), (float)Math.PI / 2f);
				}
				else
				{
					entityPlayer.BodyYawLimits.X = entity.Pos.Yaw + mountableSeat2.Config.MountRotation.Y * ((float)Math.PI / 180f);
					entityPlayer.BodyYawLimits.Y = mountableSeat2.Config.BodyYawLimit ?? ((float)Math.PI / 2f);
					entityPlayer.HeadYawLimits.X = entity.Pos.Yaw + mountableSeat2.Config.MountRotation.Y * ((float)Math.PI / 180f);
					entityPlayer.HeadYawLimits.Y = (float)Math.PI / 2f;
				}
			}
			if (Controller != mountableSeat2.Passenger)
			{
				continue;
			}
			EntityControls controls = mountableSeat2.Controls;
			bool flag = true;
			bool flag2 = true;
			if (RemainingSaddleBreaks > 0)
			{
				if (entity.Api.World.Rand.NextDouble() < 0.05)
				{
					angularMotionWild = ((float)entity.Api.World.Rand.NextDouble() * 2f - 1f) / 10f;
				}
				num = angularMotionWild;
				flag2 = false;
			}
			if (CanRide != null && (controls.Jump || controls.TriesToMove))
			{
				Delegate[] invocationList = CanRide.GetInvocationList();
				for (int j = 0; j < invocationList.Length; j++)
				{
					if (!((CanRideDelegate)invocationList[j])(mountableSeat2, out var errorMessage))
					{
						if (capi != null && mountableSeat2.Passenger == capi.World.Player.Entity)
						{
							capi.TriggerIngameError(this, "cantride", Lang.Get("cantride-" + errorMessage));
						}
						flag = false;
						break;
					}
				}
			}
			if (CanTurn != null && (controls.Left || controls.Right))
			{
				Delegate[] invocationList = CanTurn.GetInvocationList();
				for (int j = 0; j < invocationList.Length; j++)
				{
					if (!((CanRideDelegate)invocationList[j])(mountableSeat2, out var errorMessage2))
					{
						if (capi != null && mountableSeat2.Passenger == capi.World.Player.Entity)
						{
							capi.TriggerIngameError(this, "cantride", Lang.Get("cantride-" + errorMessage2));
						}
						flag2 = false;
						break;
					}
				}
			}
			if (!flag)
			{
				continue;
			}
			if (controls.Jump && entity.World.ElapsedMilliseconds - lastJumpMs > 1500 && entity.Alive && (entity.OnGround || coyoteTimer > 0f || (entity.Api.Side == EnumAppSide.Client && entity.EntityId != Controller.EntityId)))
			{
				lastJumpMs = entity.World.ElapsedMilliseconds;
				jumpNow = true;
			}
			if (entity.Api.Side != EnumAppSide.Server)
			{
				bool isIdle = ebg.IsIdle;
				if (controls.Forward && !prevForwardKey && !prevPrevForwardKey)
				{
					SpeedUp(toggleFastest: false);
				}
				if (controls.Backward && !prevBackwardKey && !prevPrevBackwardKey)
				{
					SlowDown();
				}
				if (controls.Sprint && (isIdle || (!prevSprintKey && !prevPrevSprintKey)))
				{
					if (ebg.CurrentGait.HasForwardMotion)
					{
						SpeedUp(toggleFastest: true);
					}
					else if (ebg.CurrentGait.HasBackwardMotion)
					{
						SlowDown();
					}
				}
				if (scheme == EnumControlScheme.Hold)
				{
					if (IsSprinting() && !controls.Sprint)
					{
						SlowDown();
					}
					if ((!controls.Forward && !controls.Backward && !ebg.IsIdle) || (!controls.Forward && ebg.CurrentGait.HasForwardMotion) || (!controls.Backward && ebg.CurrentGait.HasBackwardMotion))
					{
						ebg.SetIdle();
					}
					if (controls.Forward && !controls.Backward && !ebg.CurrentGait.HasForwardMotion)
					{
						SpeedUp(toggleFastest: false);
					}
					if (controls.Backward && !controls.Forward && !ebg.CurrentGait.HasBackwardMotion)
					{
						SlowDown();
					}
				}
				prevPrevForwardKey = prevForwardKey;
				prevPrevBackwardKey = prevBackwardKey;
				prevPrevSprintKey = prevSprintKey;
				prevForwardKey = controls.Forward;
				prevBackwardKey = controls.Backward;
				prevSprintKey = controls.Sprint;
			}
			if (flag2 && (controls.Left || controls.Right))
			{
				float num2 = (controls.Left ? 1 : (-1));
				num += (double)(ebg.GetYawMultiplier() * num2 * dt);
			}
		}
		return num;
	}

	protected virtual void UpdateRidingState()
	{
		if (!AnyMounted())
		{
			return;
		}
		if (RemainingSaddleBreaks > 0)
		{
			if (entity.Api.World.Rand.NextDouble() < 0.05)
			{
				jumpNow = true;
			}
			if (saddleBreakGait != null)
			{
				ebg.CurrentGait = saddleBreakGait;
			}
			if (entity.Api.World.ElapsedMilliseconds - mountedTotalMs > 4000)
			{
				DoSaddleBreak();
				return;
			}
		}
		bool isInMidJump = IsInMidJump;
		IsInMidJump &= (entity.World.ElapsedMilliseconds - lastJumpMs < 500 || !entity.OnGround) && !entity.Swimming;
		if (isInMidJump && !IsInMidJump)
		{
			ControlMeta controlMeta = Controls["jump"];
			IMountableSeat[] seats = Seats;
			foreach (IMountableSeat mountableSeat in seats)
			{
				AnimationMetaData seatAnimation = controlMeta.GetSeatAnimation(mountableSeat);
				if (seatAnimation != null)
				{
					mountableSeat.Passenger?.AnimManager?.StopAnimation(seatAnimation.Code);
				}
			}
		}
		ControlMeta controlMeta2 = Controls.FirstOrDefault((KeyValuePair<string, ControlMeta> c) => c.Key == ebg.CurrentGait.Code).Value;
		if (controlMeta2 == null)
		{
			controlMeta2 = Controls["idle"];
		}
		eagent.Controls.Jump = jumpNow;
		if (jumpNow)
		{
			IsInMidJump = true;
			jumpNow = false;
			if (eagent.Properties.Client.Renderer is EntityShapeRenderer entityShapeRenderer)
			{
				entityShapeRenderer.LastJumpMs = capi.InWorldEllapsedMilliseconds;
			}
			controlMeta2 = Controls["jump"];
			entity.AnimManager.StartAnimation(ebg.Gaits["jump"]);
			eagent.AnimManager.AnimationsDirty = true;
			IPlayer dualCallByPlayer = ((entity is EntityPlayer entityPlayer) ? entityPlayer.World.PlayerByUid(entityPlayer.PlayerUID) : null);
			entity.PlayEntitySound("jump", dualCallByPlayer);
		}
		curControlMeta = controlMeta2;
	}

	protected virtual void DoSaddleBreak()
	{
		IMountableSeat[] seats = Seats;
		foreach (IMountableSeat mountableSeat in seats)
		{
			if (mountableSeat?.Passenger != null)
			{
				EntityAgent entityAgent = mountableSeat.Passenger as EntityAgent;
				if (entity.Api.World.Rand.NextDouble() < 0.5)
				{
					entityAgent?.ReceiveDamage(new DamageSource
					{
						CauseEntity = entity,
						DamageTier = 1,
						Source = EnumDamageSource.Entity,
						SourcePos = Position.XYZ,
						Type = EnumDamageType.BluntAttack
					}, 1f + (float)entity.Api.World.Rand.Next(8) / 4f);
				}
				entityAgent?.TryUnmount();
			}
		}
		jumpNow = false;
		ebg.SetIdle();
		if (entity.Api.World.Calendar.TotalDays - LastSaddleBreakTotalDays > (double)saddleBreakDayInterval)
		{
			RemainingSaddleBreaks--;
			LastSaddleBreakTotalDays = entity.Api.World.Calendar.TotalDays;
			if (RemainingSaddleBreaks <= 0)
			{
				ConvertToTamedAnimal();
			}
		}
	}

	protected virtual void ConvertToTamedAnimal()
	{
		ICoreAPI api = base.entity.World.Api;
		if (api.Side != EnumAppSide.Client)
		{
			EntityProperties entityType = api.World.GetEntityType(AssetLocation.Create(tamedEntityCode, base.entity.Code.Domain));
			if (entityType != null)
			{
				Entity entity = api.World.ClassRegistry.CreateEntity(entityType);
				entity.Pos.SetFrom(base.entity.Pos);
				entity.WatchedAttributes = base.entity.WatchedAttributes.Clone();
				base.entity.Die(EnumDespawnReason.Expire);
				api.World.SpawnEntity(entity);
			}
		}
	}

	public override void OnEntityDeath(DamageSource damageSourceForDeath)
	{
		IMountableSeat[] seats = Seats;
		for (int i = 0; i < seats.Length; i++)
		{
			(seats[i]?.Entity as EntityAgent)?.TryUnmount();
		}
		base.OnEntityDeath(damageSourceForDeath);
	}

	public override void OnGameTick(float dt)
	{
		if (entity.Api.Side == EnumAppSide.Server)
		{
			UpdateAngleAndMotion(dt);
		}
		UpdateRidingState();
		if (!AnyMounted() && eagent.Controls.TriesToMove && eagent?.MountedOn != null)
		{
			eagent.TryUnmount();
		}
	}

	public override string PropertyName()
	{
		return "rideable";
	}

	public void Dispose()
	{
	}

	public virtual void DidUnmount(EntityAgent entityAgent)
	{
		ebg.SetIdle();
		curControlMeta = null;
		LastDismountTotalHours = entity.World.Calendar.TotalHours;
		if (capi == null)
		{
			return;
		}
		IMountable mountable = entity.GetInterface<IMountable>();
		if (mountable?.Controller != null && mountable.Controller.EntityId == capi.World.Player.Entity.EntityId)
		{
			EntityBehaviorInterpolatePosition behavior = entity.GetBehavior<EntityBehaviorInterpolatePosition>();
			if (behavior != null)
			{
				EnumHandling handled = EnumHandling.Handled;
				behavior.OnReceivedServerPos(isTeleport: true, ref handled);
			}
		}
	}

	public virtual void DidMount(EntityAgent entityAgent)
	{
		UpdateControlScheme();
		mountedTotalMs = entity.Api.World.ElapsedMilliseconds;
	}

	public override bool ToleratesDamageFrom(Entity eOther, ref EnumHandling handling)
	{
		if (eOther != null && Controller == eOther)
		{
			handling = EnumHandling.PreventDefault;
			return true;
		}
		return false;
	}

	public override void GetInfoText(StringBuilder infotext)
	{
		if (RemainingSaddleBreaks > 0)
		{
			infotext.AppendLine(Lang.Get("required-saddlebreak-amount-every-day-amount-to-fully-tame", RemainingSaddleBreaks, saddleBreakDayInterval));
		}
		base.GetInfoText(infotext);
	}
}
