using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vintagestory.GameContent;

[DocumentAsJson]
[AddDocumentationProperty("physics", "A set of properties used for physics modules", "Vintagestory.API.Datastructures.JsonObject", "Optional", "None", true)]
public class EntityBehaviorControlledPhysics : PhysicsBehaviorBase, IPhysicsTickable, IRemotePhysics
{
	protected const double collisionboxReductionForInsideBlocksCheck = 0.009;

	protected bool smoothStepping;

	protected readonly List<PModule> physicsModules = new List<PModule>();

	protected readonly List<PModule> customModules = new List<PModule>();

	protected Vec3d newPos = new Vec3d();

	protected readonly Vec3d prevPos = new Vec3d();

	protected readonly BlockPos tmpPos = new BlockPos(0);

	protected readonly Cuboidd entityBox = new Cuboidd();

	protected readonly List<FastVec3i> traversed = new List<FastVec3i>(4);

	protected readonly List<Block> traversedBlocks = new List<Block>(4);

	protected readonly IComparer<FastVec3i> fastVec3IComparer = new FastVec3iComparer();

	protected readonly Vec3d moveDelta = new Vec3d();

	protected double prevYMotion;

	protected double prevPrevYMotion;

	protected bool onGroundBefore;

	protected bool feetInLiquidBefore;

	protected bool swimmingBefore;

	protected float knockBackCounter;

	protected Cuboidf sneakTestCollisionbox = new Cuboidf();

	protected readonly Cuboidd steppingCollisionBox = new Cuboidd();

	protected readonly Vec3d steppingTestVec = new Vec3d();

	protected readonly Vec3d steppingTestMotion = new Vec3d();

	[DocumentAsJson("Optional", "0.6", false)]
	public float StepHeight = 0.6f;

	[DocumentAsJson("Optional", "0.07", false)]
	public float stepUpSpeed = 0.07f;

	[DocumentAsJson("Optional", "0.07", false)]
	public float climbUpSpeed = 0.07f;

	[DocumentAsJson("Optional", "0.035", false)]
	public float climbDownSpeed = 0.035f;

	[DocumentAsJson("Optional", "0.355", false)]
	public float climbAnywhereStepThreshold = 0.375f;

	public bool EnableModulesApplication { get; set; } = true;

	public Entity Entity => entity;

	public bool Ticking { get; set; }

	public override bool ThreadSafe => true;

	public void SetState(EntityPos pos, float dt)
	{
		float dtFac = dt * 60f;
		Entity entity = base.entity;
		prevPos.Set(pos);
		prevPrevYMotion = prevYMotion;
		prevYMotion = pos.Motion.Y;
		onGroundBefore = entity.OnGround;
		feetInLiquidBefore = entity.FeetInLiquid;
		swimmingBefore = entity.Swimming;
		traversed.Clear();
		traversedBlocks.Clear();
		if (entity.AdjustCollisionBoxToAnimation)
		{
			AdjustCollisionBoxToAnimation(dtFac);
		}
	}

	public EntityBehaviorControlledPhysics(Entity entity)
		: base(entity)
	{
	}

	public virtual void SetModules()
	{
		physicsModules.Add(new PModuleWind());
		physicsModules.Add(new PModuleOnGround());
		physicsModules.Add(new PModuleInLiquid());
		physicsModules.Add(new PModuleInAir());
		physicsModules.Add(new PModuleGravity());
		physicsModules.Add(new PModuleMotionDrag());
		physicsModules.Add(new PModuleKnockback());
	}

	public override void Initialize(EntityProperties properties, JsonObject attributes)
	{
		Init();
		SetProperties(properties, attributes);
		if (entity.Api is ICoreServerAPI coreServerAPI)
		{
			coreServerAPI.Server.AddPhysicsTickable(this);
		}
		entity.PhysicsUpdateWatcher?.Invoke(0f, entity.Pos.XYZ);
		if (entity.Api.Side != EnumAppSide.Client)
		{
			return;
		}
		EnumHandling handled = EnumHandling.Handled;
		OnReceivedServerPos(isTeleport: true, ref handled);
		entity.Attributes.RegisterModifiedListener("dmgkb", () =>
		{
			if (entity.Attributes.GetInt("dmgkb") == 1)
			{
				knockBackCounter = 2f;
			}
		});
	}

	public override void AfterInitialized(bool onFirstSpawn)
	{
		base.AfterInitialized(onFirstSpawn);
	}

	public override void OnGameTick(float deltaTime)
	{
		if (entity.World is IServerWorldAccessor)
		{
			if (mountableSupplier?.Controller is EntityPlayer { Alive: not false })
			{
				callOnEntityInside();
				entity.AfterPhysicsTick?.Invoke();
			}
		}
		else
		{
			entity.AfterPhysicsTick?.Invoke();
		}
	}

	public void SetProperties(EntityProperties properties, JsonObject attributes)
	{
		StepHeight = attributes["stepHeight"].AsFloat(0.6f);
		stepUpSpeed = attributes["stepUpSpeed"].AsFloat(0.07f);
		climbUpSpeed = attributes["climbUpSpeed"].AsFloat(0.07f);
		climbDownSpeed = attributes["climbDownSpeed"].AsFloat(0.035f);
		climbAnywhereStepThreshold = attributes["climbAnywhereStepThreshold"].AsFloat(0.375f);
		sneakTestCollisionbox = entity.CollisionBox.Clone().OmniNotDownGrowBy(-0.1f);
		sneakTestCollisionbox.Y2 /= 2f;
		SetModules();
		JsonObject config = properties?.Attributes?["physics"];
		for (int i = 0; i < physicsModules.Count; i++)
		{
			physicsModules[i].Initialize(config, entity);
		}
	}

	public void OnReceivedClientPos(int version)
	{
		if (version > previousVersion)
		{
			previousVersion = version;
			HandleRemotePhysics(1f / 15f, isTeleport: true);
		}
		else
		{
			HandleRemotePhysics(1f / 15f, isTeleport: false);
		}
	}

	public void HandleRemotePhysics(float dt, bool isTeleport)
	{
		EntityPos pos = entity.Pos;
		if (nPos == null)
		{
			nPos = new Vec3d();
			nPos.Set(pos);
		}
		float num = dt * 60f;
		lPos.SetFrom(nPos);
		nPos.Set(pos);
		if (isTeleport)
		{
			lPos.SetFrom(nPos);
		}
		lPos.Dimension = entity.Pos.Dimension;
		tmpPos.dimension = lPos.Dimension;
		lPos.Motion.X = (nPos.X - lPos.X) / (double)num;
		lPos.Motion.Y = (nPos.Y - lPos.Y) / (double)num;
		lPos.Motion.Z = (nPos.Z - lPos.Z) / (double)num;
		if (lPos.Motion.Length() > 20.0)
		{
			lPos.Motion.Set(0.0, 0.0, 0.0);
		}
		entity.Pos.Motion.Set(lPos.Motion);
		pos.Motion.Set(lPos.Motion);
		PhysicsBehaviorBase.collisionTester.NewTick(lPos);
		EntityAgent entityAgent = entity as EntityAgent;
		if (entityAgent?.MountedOn != null)
		{
			entity.Swimming = false;
			entity.OnGround = false;
			if (capi != null)
			{
				entity.Pos.SetPos(entityAgent.MountedOn.SeatPosition);
			}
			pos.Motion.X = 0.0;
			pos.Motion.Y = 0.0;
			pos.Motion.Z = 0.0;
		}
		else
		{
			SetState(lPos, dt);
			RemoteMotionAndCollision(lPos, num);
			ApplyTests(lPos, ((EntityAgent)entity).Controls, dt, remote: true);
			if (knockBackCounter > 0f)
			{
				knockBackCounter -= dt;
				return;
			}
			knockBackCounter = 0f;
			entity.Attributes.SetInt("dmgkb", 0);
		}
	}

	public void RemoteMotionAndCollision(EntityPos pos, float dtFactor)
	{
		double num = (double)(1f / 60f * dtFactor) + Math.Max(0.0, -0.014999999664723873 * pos.Motion.Y * (double)dtFactor);
		pos.Motion.Y -= num;
		PhysicsBehaviorBase.collisionTester.ApplyTerrainCollision(entity, pos, dtFactor, ref newPos, 0f, 0f);
		bool flag = lPos.Motion.Y < 0.0;
		entity.OnGround = entity.CollidedVertically & flag;
		pos.Motion.Y += num;
		pos.SetPos(nPos);
	}

	public void MotionAndCollision(EntityPos pos, EntityControls controls, float dt)
	{
		if (!EnableModulesApplication)
		{
			return;
		}
		Entity entity = base.entity;
		foreach (PModule physicsModule in physicsModules)
		{
			if (physicsModule.Applicable(entity, pos, controls))
			{
				physicsModule.DoApply(dt, entity, pos, controls);
			}
		}
		foreach (PModule customModule in customModules)
		{
			if (customModule.Applicable(entity, pos, controls))
			{
				customModule.DoApply(dt, entity, pos, controls);
			}
		}
	}

	public void ApplyTests(EntityPos pos, EntityControls controls, float dt, bool remote)
	{
		Entity entity = base.entity;
		EntityProperties properties = entity.Properties;
		IBlockAccessor blockAccessor = entity.World.BlockAccessor;
		float num = dt * 60f;
		BlockPos blockPos = tmpPos;
		blockPos.SetDimension(pos.Dimension);
		Cuboidd cuboidd = entityBox;
		Vec3d motion = pos.Motion;
		Vec3d newPosition = newPos;
		if (double.IsNaN(motion.X) || double.IsNaN(motion.Y) || double.IsNaN(motion.Z) || double.IsNaN(pos.X) || double.IsNaN(pos.Y) || double.IsNaN(pos.Z))
		{
			throw new ArgumentException("Given pos contained NaN: " + pos?.ToString() + " for entity " + entity?.Code);
		}
		if (float.IsNaN(dt))
		{
			throw new ArgumentException("Given dt was NaN for entity " + entity?.Code);
		}
		controls.IsClimbing = false;
		entity.ClimbingOnFace = null;
		entity.ClimbingIntoFace = null;
		if (properties.CanClimb)
		{
			bool flag = properties.CanClimbAnywhere && entity.Alive;
			int layer = ((!flag) ? 1 : 0);
			int num2 = (int)Math.Ceiling(entity.CollisionBox.Y2);
			cuboidd.SetAndTranslate(entity.CollisionBox, pos.X, pos.Y, pos.Z);
			blockPos.Set((int)pos.X, 0, (int)pos.Z);
			for (int i = 0; i < num2; i++)
			{
				blockPos.Y = (int)pos.Y + i;
				Block block = blockAccessor.GetBlock(blockPos, layer);
				if (!block.IsClimbable(blockPos) && !flag)
				{
					continue;
				}
				Cuboidf[] collisionBoxes = block.GetCollisionBoxes(blockAccessor, blockPos);
				if (collisionBoxes == null)
				{
					continue;
				}
				for (int j = 0; j < collisionBoxes.Length; j++)
				{
					double num3 = cuboidd.ShortestDistanceFrom(collisionBoxes[j], blockPos);
					controls.IsClimbing |= num3 < (double)properties.ClimbTouchDistance;
					if (controls.IsClimbing)
					{
						entity.ClimbingOnFace = null;
						break;
					}
				}
			}
			if (flag && controls.WalkVector.LengthSq() > 1E-05)
			{
				BlockFacing blockFacing = BlockFacing.FromVector(controls.WalkVector.X, controls.WalkVector.Y, controls.WalkVector.Z);
				if (blockFacing != null)
				{
					double num4 = pos.Y + (double)blockFacing.Normali.Y;
					blockPos.Set((int)pos.X + blockFacing.Normali.X, (int)pos.Y + blockFacing.Normali.Y, (int)pos.Z + blockFacing.Normali.Z);
					Cuboidf[] collisionBoxes2 = blockAccessor.GetBlock(blockPos, 0).GetCollisionBoxes(blockAccessor, blockPos);
					if (collisionBoxes2 == null || collisionBoxes2.Length == 0)
					{
						entity.ClimbingIntoFace = null;
					}
					else
					{
						entity.ClimbingIntoFace = ((!entity.OnGround || (double)collisionBoxes2.Max((Cuboidf box) => box.Y2) > (double)climbAnywhereStepThreshold + num4 - (double)(int)num4) ? blockFacing : null);
					}
				}
			}
			if (!controls.IsClimbing && !controls.IsStepping)
			{
				float climbTouchDistance = properties.ClimbTouchDistance;
				int num5 = (int)pos.Y;
				for (int num6 = 0; num6 < 4; num6++)
				{
					blockPos.IterateHorizontalOffsets(num6);
					Cuboidf[] collisionBoxes3;
					int num8;
					for (int num7 = 0; num7 < num2; num7++)
					{
						blockPos.Y = num5 + num7;
						Block block2 = blockAccessor.GetBlock(blockPos, layer);
						if (!block2.IsClimbable(blockPos) && !flag)
						{
							continue;
						}
						collisionBoxes3 = block2.GetCollisionBoxes(blockAccessor, blockPos);
						if (collisionBoxes3 == null)
						{
							continue;
						}
						num8 = 0;
						while (num8 < collisionBoxes3.Length)
						{
							double num9 = cuboidd.ShortestDistanceFrom(collisionBoxes3[num8], blockPos);
							if ((!((double)collisionBoxes3[num8].Y2 > (double)climbAnywhereStepThreshold + pos.Y - (double)(int)pos.Y) && entity.OnGround) || !(num9 < (double)climbTouchDistance))
							{
								num8++;
								continue;
							}
							goto IL_03fc;
						}
					}
					continue;
					IL_03fc:
					controls.IsClimbing = true;
					entity.ClimbingOnFace = BlockFacing.HORIZONTALS[num6];
					entity.ClimbingOnCollBox = collisionBoxes3[num8];
					break;
				}
			}
		}
		if (double.IsNaN(motion.X) || double.IsNaN(motion.Y) || double.IsNaN(motion.Z))
		{
			throw new Exception("Partially updated motion contains NaN: " + motion?.ToString() + " for entity " + entity?.Code);
		}
		if (!remote)
		{
			if (controls.IsClimbing && controls.WalkVector.Y == 0.0)
			{
				if (double.IsNaN(climbUpSpeed) || double.IsNaN(climbDownSpeed))
				{
					throw new ArgumentException("Unexpected NaN: climbUpSpeed=" + climbUpSpeed + ", climbDownSpeed=" + climbDownSpeed + " for entity " + entity?.Code);
				}
				motion.Y = (controls.Sneak ? Math.Max(0f - climbUpSpeed, motion.Y - (double)climbUpSpeed) : motion.Y);
				if (controls.Jump)
				{
					motion.Y = climbDownSpeed * dt * 60f;
				}
			}
			double num10 = motion.X * (double)num + pos.X;
			double num11 = motion.Y * (double)num + pos.Y;
			double num12 = motion.Z * (double)num + pos.Z;
			moveDelta.Set(motion.X * (double)num, prevYMotion * (double)num, motion.Z * (double)num);
			PhysicsBehaviorBase.collisionTester.ApplyTerrainCollision(entity, pos, num, ref newPosition, 0f, CollisionYExtra);
			controls.IsStepping = HandleSteppingOnBlocks(pos, moveDelta, num, controls);
			HandleSneaking(pos, controls, dt);
			int num13 = (int)pos.X;
			int num14 = (int)pos.Y;
			int num15 = (int)pos.Z;
			if (entity.CollidedHorizontally && !controls.IsClimbing && !controls.IsStepping && properties.Habitat != EnumHabitat.Underwater)
			{
				if (blockAccessor.GetBlockRaw(num13, (int)(pos.InternalY + 0.5), num15, 2).LiquidLevel >= 7 || blockAccessor.GetBlockRaw(num13, (int)pos.InternalY, num15, 2).LiquidLevel >= 7 || blockAccessor.GetBlockRaw(num13, (int)(pos.InternalY - 0.05), num15, 2).LiquidLevel >= 7)
				{
					motion.Y += 0.2 * (double)dt;
					controls.IsStepping = true;
				}
				else
				{
					double num16 = Math.Abs(motion.X);
					double num17 = Math.Abs(motion.Z);
					if (num16 > num17)
					{
						if (num17 < 0.001)
						{
							motion.Z += ((motion.Z < 0.0) ? (-0.0025) : 0.0025);
						}
					}
					else if (num16 < 0.001)
					{
						motion.X += ((motion.X < 0.0) ? (-0.0025) : 0.0025);
					}
				}
			}
			if (double.IsNaN(motion.X) || double.IsNaN(motion.Y) || double.IsNaN(motion.Z))
			{
				throw new Exception("Proposed motion contains NaN: " + motion?.ToString() + " for entity " + entity?.Code);
			}
			float num18 = entity.CollisionBox.Width / 2f;
			if (blockAccessor.IsNotTraversable((int)(num10 + (double)(num18 * (float)Math.Sign(motion.X))), num14, num15, pos.Dimension))
			{
				newPosition.X = pos.X;
			}
			if (blockAccessor.IsNotTraversable(num13, (int)num11, num15, pos.Dimension))
			{
				newPosition.Y = pos.Y;
			}
			if (blockAccessor.IsNotTraversable(num13, num14, (int)(num12 + (double)(num18 * (float)Math.Sign(motion.Z))), pos.Dimension))
			{
				newPosition.Z = pos.Z;
			}
			pos.SetPos(newPosition);
			if ((num10 < newPosition.X && motion.X < 0.0) || (num10 > newPosition.X && motion.X > 0.0))
			{
				motion.X = 0.0;
			}
			if ((num11 < newPosition.Y && motion.Y < 0.0) || (num11 > newPosition.Y && motion.Y > 0.0))
			{
				motion.Y = 0.0;
			}
			if ((num12 < newPosition.Z && motion.Z < 0.0) || (num12 > newPosition.Z && motion.Z > 0.0))
			{
				motion.Z = 0.0;
			}
		}
		bool flag2 = prevYMotion <= 0.0;
		entity.OnGround = entity.CollidedVertically & flag2;
		float num19 = entity.CollisionBox.X2 - entity.OriginCollisionBox.X2;
		float num20 = entity.CollisionBox.Z2 - entity.OriginCollisionBox.Z2;
		int x = (int)(pos.X + (double)num19);
		int num21 = (int)pos.InternalY;
		int z = (int)(pos.Z + (double)num20);
		int num22 = (int)(pos.InternalY + entity.SwimmingOffsetY);
		Block blockRaw = blockAccessor.GetBlockRaw(x, num21, z, 2);
		Block block3 = ((num22 == num21) ? blockRaw : blockAccessor.GetBlockRaw(x, num22, z, 2));
		entity.Swimming = block3.IsLiquid();
		entity.OnGround = ((entity.CollidedVertically & flag2) && !controls.IsClimbing) || controls.IsStepping;
		if (blockRaw.IsLiquid())
		{
			Block blockRaw2 = blockAccessor.GetBlockRaw(x, num21 + 1, z, 2);
			entity.FeetInLiquid = (double)((float)(blockRaw.LiquidLevel + ((blockRaw2.LiquidLevel > 0) ? 1 : 0)) / 8f) >= pos.Y - (double)(int)pos.Y;
			entity.InLava = blockRaw.LiquidCode == "lava";
			if (!feetInLiquidBefore && entity.FeetInLiquid && !IsFirstTick(entity))
			{
				entity.OnCollideWithLiquid();
			}
		}
		else
		{
			entity.FeetInLiquid = false;
			entity.InLava = false;
		}
		if (!onGroundBefore && entity.OnGround)
		{
			entity.OnFallToGround(Math.Min(prevPrevYMotion, prevYMotion));
		}
		if ((swimmingBefore || feetInLiquidBefore) && !entity.Swimming && !entity.FeetInLiquid)
		{
			entity.OnExitedLiquid();
		}
		if (!flag2 || entity.OnGround || controls.IsClimbing)
		{
			entity.PositionBeforeFalling.Set(pos);
		}
		Cuboidd cuboidd2 = PhysicsBehaviorBase.collisionTester.entityBox;
		int num23 = (int)(cuboidd2.X2 - 0.009);
		int num24 = (int)(cuboidd2.Y2 - 0.009);
		int num25 = (int)(cuboidd2.Z2 - 0.009);
		int num26 = (int)(cuboidd2.X1 + 0.009);
		int num27 = (int)(cuboidd2.Z1 + 0.009);
		for (int num28 = (int)(cuboidd2.Y1 + 0.009); num28 <= num24; num28++)
		{
			for (int num29 = num26; num29 <= num23; num29++)
			{
				for (int num30 = num27; num30 <= num25; num30++)
				{
					blockPos.Set(num29, num28, num30);
					Block block4 = blockAccessor.GetBlock(blockPos);
					if (block4.Id != 0)
					{
						FastVec3i item = new FastVec3i(num29, num28, num30);
						int num31 = traversed.BinarySearch(item, fastVec3IComparer);
						if (num31 < 0)
						{
							num31 = ~num31;
						}
						traversed.Insert(num31, item);
						traversedBlocks.Insert(num31, block4);
					}
				}
			}
		}
		entity.PhysicsUpdateWatcher?.Invoke(0f, prevPos);
	}

	public virtual void OnPhysicsTick(float dt)
	{
		Entity entity = base.entity;
		if (entity.State != EnumEntityState.Active)
		{
			return;
		}
		EntityPos pos = entity.Pos;
		PhysicsBehaviorBase.collisionTester.AssignToEntity(this, pos.Dimension);
		EntityControls controls = ((EntityAgent)entity).Controls;
		EntityAgent entityAgent = entity as EntityAgent;
		if (entityAgent?.MountedOn != null)
		{
			AdjustMountedPositionFor(entityAgent);
			return;
		}
		SetState(pos, dt);
		MotionAndCollision(pos, controls, dt);
		ApplyTests(pos, controls, dt, remote: false);
		IMountable mountable = mountableSupplier;
		if (mountable == null)
		{
			return;
		}
		IMountableSeat[] seats = mountable.Seats;
		for (int i = 0; i < seats.Length; i++)
		{
			if (seats[i]?.Passenger is EntityAgent { MountedOn: not null } entityAgent2)
			{
				AdjustMountedPositionFor(entityAgent2);
			}
		}
	}

	private void AdjustMountedPositionFor(EntityAgent entity)
	{
		entity.Swimming = false;
		entity.OnGround = false;
		EntityPos pos = entity.Pos;
		if (!(entity is EntityPlayer))
		{
			pos.SetFrom(entity.MountedOn.SeatPosition);
		}
		else
		{
			pos.SetPos(entity.MountedOn.SeatPosition);
		}
		pos.Motion.X = 0.0;
		pos.Motion.Y = 0.0;
		pos.Motion.Z = 0.0;
	}

	public virtual void AfterPhysicsTick(float dt)
	{
		Entity entity = base.entity;
		if (entity.State == EnumEntityState.Active && (mountableSupplier == null || capi != null || !mountableSupplier.IsBeingControlled()))
		{
			BlockPos blockPos = tmpPos;
			List<Block> list = traversedBlocks;
			List<FastVec3i> list2 = traversed;
			for (int i = 0; i < list.Count; i++)
			{
				blockPos.Set(list2[i]);
				list[i].OnEntityInside(entity.World, entity, blockPos);
			}
			entity.AfterPhysicsTick?.Invoke();
		}
	}

	public void HandleSneaking(EntityPos pos, EntityControls controls, float dt)
	{
		if (!controls.Sneak || !entity.OnGround || pos.Motion.Y > 0.0)
		{
			return;
		}
		Vec3d vec3d = new Vec3d();
		vec3d.Set(pos.X, pos.InternalY - (double)(GlobalConstants.GravityPerSecond * dt), pos.Z);
		if (!PhysicsBehaviorBase.collisionTester.IsColliding(entity.World.BlockAccessor, sneakTestCollisionbox, vec3d))
		{
			return;
		}
		tmpPos.Set((int)pos.X, (int)pos.Y - 1, (int)pos.Z);
		Block block = entity.World.BlockAccessor.GetBlock(tmpPos);
		vec3d.Set(newPos.X, newPos.Y - (double)(GlobalConstants.GravityPerSecond * dt) + (double)pos.DimensionYAdjustment, pos.Z);
		if (!PhysicsBehaviorBase.collisionTester.IsColliding(entity.World.BlockAccessor, sneakTestCollisionbox, vec3d))
		{
			if (block.IsClimbable(tmpPos))
			{
				newPos.X += (pos.X - newPos.X) / 10.0;
			}
			else
			{
				newPos.X = pos.X;
			}
		}
		vec3d.Set(pos.X, newPos.Y - (double)(GlobalConstants.GravityPerSecond * dt) + (double)pos.DimensionYAdjustment, newPos.Z);
		if (!PhysicsBehaviorBase.collisionTester.IsColliding(entity.World.BlockAccessor, sneakTestCollisionbox, vec3d))
		{
			if (block.IsClimbable(tmpPos))
			{
				newPos.Z += (pos.Z - newPos.Z) / 10.0;
			}
			else
			{
				newPos.Z = pos.Z;
			}
		}
	}

	protected virtual bool HandleSteppingOnBlocks(EntityPos pos, Vec3d moveDelta, float dtFac, EntityControls controls)
	{
		if (controls.WalkVector.X == 0.0 && controls.WalkVector.Z == 0.0)
		{
			return false;
		}
		if ((!entity.OnGround && !entity.Swimming) || entity.Properties.Habitat == EnumHabitat.Underwater)
		{
			return false;
		}
		steppingCollisionBox.SetAndTranslate(entity.CollisionBox, pos.X, pos.Y, pos.Z);
		steppingCollisionBox.Y2 = Math.Max(steppingCollisionBox.Y1 + (double)StepHeight, steppingCollisionBox.Y2);
		Vec3d walkVector = controls.WalkVector;
		Cuboidd cuboidd = FindSteppableCollisionBox(steppingCollisionBox, moveDelta.Y, walkVector);
		if (cuboidd != null)
		{
			Vec3d vec3d = steppingTestMotion;
			vec3d.Set(moveDelta.X, moveDelta.Y, moveDelta.Z);
			if (TryStep(pos, vec3d, dtFac, cuboidd, steppingCollisionBox))
			{
				return true;
			}
			Vec3d vec3d2 = steppingTestVec;
			vec3d.Z = 0.0;
			if (TryStep(pos, vec3d, dtFac, FindSteppableCollisionBox(steppingCollisionBox, moveDelta.Y, vec3d2.Set(walkVector.X, walkVector.Y, 0.0)), steppingCollisionBox))
			{
				return true;
			}
			vec3d.Set(0.0, moveDelta.Y, moveDelta.Z);
			if (TryStep(pos, vec3d, dtFac, FindSteppableCollisionBox(steppingCollisionBox, moveDelta.Y, vec3d2.Set(0.0, walkVector.Y, walkVector.Z)), steppingCollisionBox))
			{
				return true;
			}
			return false;
		}
		return false;
	}

	public bool TryStep(EntityPos pos, Vec3d moveDelta, float dtFac, Cuboidd steppableBox, Cuboidd entityCollisionBox)
	{
		if (steppableBox == null)
		{
			return false;
		}
		double y = steppableBox.Y2 - entityCollisionBox.Y1 + 0.03;
		Vec3d pos2 = newPos.OffsetCopy(moveDelta.X, y, moveDelta.Z);
		if (!PhysicsBehaviorBase.collisionTester.IsColliding(entity.World.BlockAccessor, entity.CollisionBox, pos2, alsoCheckTouch: false))
		{
			pos.Y += stepUpSpeed * dtFac;
			PhysicsBehaviorBase.collisionTester.ApplyTerrainCollision(entity, pos, dtFac, ref newPos);
			return true;
		}
		return false;
	}

	public static bool GetCollidingCollisionBox(IBlockAccessor blockAccessor, Cuboidf entityBoxRel, Vec3d pos, out CachedCuboidList blocks, BlockPos tmpPos, bool alsoCheckTouch = true)
	{
		blocks = new CachedCuboidList();
		Vec3d vec3d = new Vec3d();
		Cuboidd cuboidd = entityBoxRel.ToDouble().Translate(pos);
		int num = (int)((double)entityBoxRel.MinX + pos.X);
		int num2 = (int)((double)entityBoxRel.MinY + pos.Y - 1.0);
		int num3 = (int)((double)entityBoxRel.MinZ + pos.Z);
		int num4 = (int)Math.Ceiling((double)entityBoxRel.MaxX + pos.X);
		int num5 = (int)Math.Ceiling((double)entityBoxRel.MaxY + pos.Y);
		int num6 = (int)Math.Ceiling((double)entityBoxRel.MaxZ + pos.Z);
		for (int i = num2; i <= num5; i++)
		{
			for (int j = num; j <= num4; j++)
			{
				for (int k = num3; k <= num6; k++)
				{
					tmpPos.Set(j, i, k);
					Block block = blockAccessor.GetBlock(tmpPos);
					vec3d.Set(j, i, k);
					Cuboidf[] collisionBoxes = block.GetCollisionBoxes(blockAccessor, tmpPos);
					if (collisionBoxes == null)
					{
						continue;
					}
					foreach (Cuboidf cuboidf in collisionBoxes)
					{
						if (cuboidf != null && (alsoCheckTouch ? cuboidd.IntersectsOrTouches(cuboidf, vec3d) : cuboidd.Intersects(cuboidf, vec3d)))
						{
							blocks.Add(cuboidf, j, tmpPos.InternalY, k, block);
						}
					}
				}
			}
		}
		return blocks.Count > 0;
	}

	public Cuboidd FindSteppableCollisionBox(Cuboidd entityCollisionBox, double motionY, Vec3d walkVector)
	{
		Cuboidd cuboidd = null;
		CachedCuboidListFaster collisionBoxList = PhysicsBehaviorBase.collisionTester.CollisionBoxList;
		int count = collisionBoxList.Count;
		BlockPos blockPos = new BlockPos(entity.Pos.Dimension);
		for (int i = 0; i < count; i++)
		{
			Block block = collisionBoxList.blocks[i];
			if (block.CollisionBoxes != null && !block.CanStep && entity.CollisionBox.Height < 5f * block.CollisionBoxes[0].Height)
			{
				continue;
			}
			blockPos.Set(collisionBoxList.positions[i]);
			if (!block.SideIsSolid(blockPos, 4) && !block.SideIsSolid(blockPos, 5))
			{
				blockPos.Down();
				Block mostSolidBlock = entity.World.BlockAccessor.GetMostSolidBlock(blockPos);
				blockPos.Up();
				if (mostSolidBlock.CollisionBoxes != null && !mostSolidBlock.CanStep && entity.CollisionBox.Height < 5f * mostSolidBlock.CollisionBoxes[0].Height)
				{
					continue;
				}
			}
			Cuboidd cuboidd2 = collisionBoxList.cuboids[i];
			EnumIntersect enumIntersect = CollisionTester.AabbIntersect(cuboidd2, entityCollisionBox, walkVector);
			if (enumIntersect != EnumIntersect.NoIntersect)
			{
				if ((enumIntersect == EnumIntersect.Stuck && !block.AllowStepWhenStuck) || (enumIntersect == EnumIntersect.IntersectY && motionY > 0.0))
				{
					return null;
				}
				double num = cuboidd2.Y2 - entityCollisionBox.Y1;
				if (!(num <= 0.0) && num <= (double)StepHeight && (cuboidd == null || cuboidd.Y2 < cuboidd2.Y2))
				{
					cuboidd = cuboidd2;
				}
			}
		}
		return cuboidd;
	}

	public List<Cuboidd> FindSteppableCollisionboxSmooth(Cuboidd entityCollisionBox, Cuboidd entitySensorBox, double motionY, Vec3d walkVector)
	{
		List<Cuboidd> list = new List<Cuboidd>();
		GetCollidingCollisionBox(entity.World.BlockAccessor, entitySensorBox.ToFloat(), new Vec3d(), out var blocks, tmpPos);
		for (int i = 0; i < blocks.Count; i++)
		{
			Cuboidd cuboidd = blocks.cuboids[i];
			Block block = blocks.blocks[i];
			if (!block.CanStep && block.CollisionBoxes != null && entity.CollisionBox.Height < 5f * block.CollisionBoxes[0].Height)
			{
				continue;
			}
			BlockPos blockPos = blocks.positions[i];
			if (!block.SideIsSolid(blockPos, 4) && !block.SideIsSolid(blockPos, 5))
			{
				blockPos.Down();
				Block mostSolidBlock = entity.World.BlockAccessor.GetMostSolidBlock(blockPos);
				blockPos.Up();
				if (!mostSolidBlock.CanStep && mostSolidBlock.CollisionBoxes != null && entity.CollisionBox.Height < 5f * mostSolidBlock.CollisionBoxes[0].Height)
				{
					continue;
				}
			}
			EnumIntersect enumIntersect = CollisionTester.AabbIntersect(cuboidd, entityCollisionBox, walkVector);
			if ((enumIntersect == EnumIntersect.Stuck && !block.AllowStepWhenStuck) || (enumIntersect == EnumIntersect.IntersectY && motionY > 0.0))
			{
				return null;
			}
			double num = cuboidd.Y2 - entityCollisionBox.Y1;
			if (!(num <= (entity.CollidedVertically ? 0.0 : (-0.05))) && num <= (double)StepHeight)
			{
				list.Add(cuboidd);
			}
		}
		return list;
	}

	public void AdjustCollisionBoxToAnimation(float dtFac)
	{
		AttachmentPointAndPose attachmentPointAndPose = entity.AnimManager.Animator?.GetAttachmentPointPose("Center");
		if (attachmentPointAndPose != null)
		{
			float[] vec = new float[4] { 0f, 0f, 0f, 1f };
			AttachmentPoint attachPoint = attachmentPointAndPose.AttachPoint;
			CompositeShape shape = entity.Properties.Client.Shape;
			float num = shape?.rotateX ?? 0f;
			float num2 = shape?.rotateY ?? 0f;
			float num3 = shape?.rotateZ ?? 0f;
			Span<float> span = stackalloc float[16];
			Mat4f.NewIdentity(span);
			Mat4f.Translate(span, 0f, entity.CollisionBox.Y2 / 2f, 0f);
			double[] array = Quaterniond.Create();
			Quaterniond.RotateX(array, array, entity.Pos.Pitch + num * ((float)Math.PI / 180f));
			Quaterniond.RotateY(array, array, entity.Pos.Yaw + (num2 + 90f) * ((float)Math.PI / 180f));
			Quaterniond.RotateZ(array, array, entity.Pos.Roll + num3 * ((float)Math.PI / 180f));
			Mat4f.MulQuat(span, array);
			float size = entity.Properties.Client.Size;
			Mat4f.Translate(span, 0f, (0f - entity.CollisionBox.Y2) / 2f, 0f);
			Mat4f.Scale(span, size, size, size);
			Mat4f.Translate(span, -0.5f, 0f, -0.5f);
			Mat4f.Mul(span, attachmentPointAndPose.AnimModelMatrix);
			Mat4f.Translate(span, (float)attachPoint.PosX / 16f, (float)attachPoint.PosY / 16f, (float)attachPoint.PosZ / 16f);
			EntityPos pos = entity.Pos;
			Span<float> output = stackalloc float[3];
			Mat4f.MulWithVec4(span, vec, output);
			float num4 = output[0] - (entity.CollisionBox.X1 - entity.OriginCollisionBox.X1);
			float num5 = output[2] - (entity.CollisionBox.Z1 - entity.OriginCollisionBox.Z1);
			if ((double)Math.Abs(num4) > 1E-05 || (double)Math.Abs(num5) > 1E-05)
			{
				EntityPos entityPos = pos.Copy();
				entityPos.Motion.X = num4;
				entityPos.Motion.Z = num5;
				moveDelta.Set(num4, entityPos.Motion.Y, num5);
				PhysicsBehaviorBase.collisionTester.ApplyTerrainCollision(entity, entityPos, dtFac, ref newPos);
				double x = (newPos.X - pos.X) / (double)dtFac - (double)num4;
				double z = (newPos.Z - pos.Z) / (double)dtFac - (double)num5;
				pos.Motion.X = x;
				pos.Motion.Z = z;
				entity.CollisionBox.Set(entity.OriginCollisionBox);
				entity.CollisionBox.Translate(output[0], 0f, output[2]);
				entity.SelectionBox.Set(entity.OriginSelectionBox);
				entity.SelectionBox.Translate(output[0], 0f, output[2]);
			}
		}
	}

	protected void callOnEntityInside()
	{
		EntityPos pos = entity.Pos;
		IWorldAccessor world = entity.World;
		Cuboidd cuboidd = PhysicsBehaviorBase.collisionTester.entityBox;
		cuboidd.SetAndTranslate(entity.CollisionBox, pos.X, pos.Y, pos.Z);
		cuboidd.RemoveRoundingErrors();
		BlockPos minPos = new BlockPos((int)cuboidd.X1, (int)cuboidd.Y1, (int)cuboidd.Z1, pos.Dimension);
		BlockPos maxPos = new BlockPos((int)cuboidd.X2, (int)cuboidd.Y2, (int)cuboidd.Z2, pos.Dimension);
		world.BlockAccessor.WalkBlocks(minPos, maxPos, (Block block, int x, int y, int z) =>
		{
			if (block.Id != 0)
			{
				minPos.Set(x, y, z);
				block.OnEntityInside(world, entity, minPos);
			}
		});
	}

	protected virtual bool IsFirstTick(Entity entity)
	{
		EntityPos previousServerPos = entity.PreviousServerPos;
		if (previousServerPos.X == 0.0 && previousServerPos.Y == 0.0 && previousServerPos.Z == 0.0 && prevPos.X == 0.0 && prevPos.Y == 0.0)
		{
			return prevPos.Z == 0.0;
		}
		return false;
	}

	public override void OnEntityDespawn(EntityDespawnData despawn)
	{
		if (sapi != null)
		{
			sapi.Server.RemovePhysicsTickable(this);
		}
	}

	public override string PropertyName()
	{
		return "entitycontrolledphysics";
	}
}
