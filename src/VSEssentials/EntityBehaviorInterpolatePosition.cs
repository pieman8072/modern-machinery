using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vintagestory.API;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

[DocumentAsJson]
public class EntityBehaviorInterpolatePosition : EntityBehavior, IRenderer, IDisposable
{
	public ICoreClientAPI capi;

	public EntityAgent agent;

	public IMountable mountableSupplier;

	public float dtAccum;

	public PositionSnapshot pL;

	public PositionSnapshot pN;

	public Queue<PositionSnapshot> positionQueue = new Queue<PositionSnapshot>();

	public float currentYaw;

	public float targetYaw;

	public float currentPitch;

	public float targetPitch;

	public float currentRoll;

	public float targetRoll;

	public float currentHeadYaw;

	public float targetHeadYaw;

	public float currentHeadPitch;

	public float targetHeadPitch;

	public float currentBodyYaw;

	public float targetBodyYaw;

	public const float interval = 1f / 15f;

	public int queueCount;

	public IRemotePhysics physics;

	public int wait;

	public float targetSpeed = 0.6f;

	public double RenderOrder => 0.0;

	public int RenderRange => 9999;

	public EntityBehaviorInterpolatePosition(Entity entity)
		: base(entity)
	{
		if (entity.World.Side == EnumAppSide.Server)
		{
			throw new Exception("Remove server interpolation behavior from " + entity.Code.Path + ".");
		}
		capi = entity.Api as ICoreClientAPI;
		capi.Event.RegisterRenderer(this, EnumRenderStage.Before, "interpolateposition");
		agent = entity as EntityAgent;
	}

	public override void AfterInitialized(bool onFirstSpawn)
	{
		mountableSupplier = entity.GetInterface<IMountable>();
	}

	public void PushQueue(PositionSnapshot snapshot)
	{
		positionQueue.Enqueue(snapshot);
		queueCount++;
	}

	public void PopQueue(bool clear)
	{
		dtAccum -= pN.interval;
		if (dtAccum < 0f)
		{
			dtAccum = 0f;
		}
		if (dtAccum > 1f)
		{
			dtAccum = 0f;
		}
		pL = pN;
		pN = positionQueue.Dequeue();
		queueCount--;
		if (clear && queueCount > 1)
		{
			PopQueue(clear: true);
		}
		IMountable mountable = mountableSupplier;
		if (mountable == null || !mountable.IsBeingControlled())
		{
			entity.Pos.SetPos(pN.x, pN.y, pN.z);
			physics?.HandleRemotePhysics(Math.Max(pN.interval, 1f / 15f), pN.isTeleport);
		}
	}

	public override void Initialize(EntityProperties properties, JsonObject attributes)
	{
		currentYaw = entity.Pos.Yaw;
		targetYaw = entity.Pos.Yaw;
		PushQueue(new PositionSnapshot(entity.Pos, 1f / 15f, isTeleport: false));
		targetYaw = entity.Pos.Yaw;
		targetPitch = entity.Pos.Pitch;
		targetRoll = entity.Pos.Roll;
		currentYaw = entity.Pos.Yaw;
		currentPitch = entity.Pos.Pitch;
		currentRoll = entity.Pos.Roll;
		if (agent != null)
		{
			targetHeadYaw = entity.Pos.HeadYaw;
			targetHeadPitch = entity.Pos.HeadPitch;
			targetBodyYaw = agent.BodyYawServer;
			currentHeadYaw = entity.Pos.HeadYaw;
			currentHeadPitch = entity.Pos.HeadPitch;
			currentBodyYaw = agent.BodyYawServer;
		}
		foreach (EntityBehavior behavior in entity.SidedProperties.Behaviors)
		{
			if (behavior is IRemotePhysics)
			{
				physics = behavior as IRemotePhysics;
				break;
			}
		}
	}

	public override void OnReceivedServerPos(bool isTeleport, ref EnumHandling handled)
	{
		float num = (float)entity.Attributes.GetInt("tickDiff", 1) * (1f / 15f);
		PushQueue(new PositionSnapshot(entity.Pos, num, isTeleport));
		if (isTeleport)
		{
			dtAccum = 0f;
			positionQueue.Clear();
			queueCount = 0;
			PushQueue(new PositionSnapshot(entity.Pos, num, isTeleport: false));
			PushQueue(new PositionSnapshot(entity.Pos, num, isTeleport: false));
			PopQueue(clear: false);
			PopQueue(clear: false);
			currentYaw = entity.Pos.Yaw;
			currentPitch = entity.Pos.Pitch;
			currentRoll = entity.Pos.Roll;
			if (agent != null)
			{
				currentHeadYaw = entity.Pos.HeadYaw;
				currentHeadPitch = entity.Pos.HeadPitch;
				currentBodyYaw = agent.BodyYawServer;
			}
		}
		targetYaw = entity.Pos.Yaw;
		targetPitch = entity.Pos.Pitch;
		targetRoll = entity.Pos.Roll;
		if (agent != null)
		{
			targetHeadYaw = entity.Pos.HeadYaw;
			targetHeadPitch = entity.Pos.HeadPitch;
			targetBodyYaw = agent.BodyYawServer;
		}
		if (queueCount > 20)
		{
			PopQueue(clear: true);
		}
	}

	public void OnRenderFrame(float dt, EnumRenderStage stage)
	{
		if (capi.IsGamePaused)
		{
			return;
		}
		if (queueCount < wait)
		{
			if (mountableSupplier == null)
			{
				entity.Pos.Yaw = LerpRotation(ref currentYaw, targetYaw, dt);
				entity.Pos.Pitch = LerpRotation(ref currentPitch, targetPitch, dt);
				entity.Pos.Roll = LerpRotation(ref currentRoll, targetRoll, dt);
				if (agent != null)
				{
					entity.Pos.HeadYaw = LerpRotation(ref currentHeadYaw, targetHeadYaw, dt);
					entity.Pos.HeadPitch = LerpRotation(ref currentHeadPitch, targetHeadPitch, dt);
					agent.BodyYaw = LerpRotation(ref currentBodyYaw, targetBodyYaw, dt);
				}
			}
			return;
		}
		dtAccum += dt * targetSpeed;
		while (dtAccum > pN.interval)
		{
			if (queueCount > 0)
			{
				if (entity == capi.World.Player.Entity)
				{
					capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
					return;
				}
				PopQueue(clear: false);
				wait = 0;
				continue;
			}
			wait = 1;
			break;
		}
		float v = (float)queueCount * 0.2f + 0.8f;
		targetSpeed = GameMath.Lerp(targetSpeed, v, dt * 4f);
		if (mountableSupplier != null)
		{
			IMountableSeat[] seats = mountableSupplier.Seats;
			foreach (IMountableSeat mountableSeat in seats)
			{
				if (mountableSeat.Passenger != capi.World.Player.Entity)
				{
					mountableSeat.Passenger?.Pos.SetFrom(mountableSeat.SeatPosition);
					continue;
				}
				if (mountableSupplier.Controller == capi.World.Player.Entity)
				{
					currentYaw = entity.Pos.Yaw;
					currentPitch = entity.Pos.Pitch;
					currentRoll = entity.Pos.Roll;
					return;
				}
				entity.OnGround = entity.Pos.Motion.Y == 0.0;
			}
		}
		entity.Pos.Yaw = LerpRotation(ref currentYaw, targetYaw, dt);
		entity.Pos.Pitch = LerpRotation(ref currentPitch, targetPitch, dt);
		entity.Pos.Roll = LerpRotation(ref currentRoll, targetRoll, dt);
		if (agent != null)
		{
			entity.Pos.HeadYaw = LerpRotation(ref currentHeadYaw, targetHeadYaw, dt);
			entity.Pos.HeadPitch = LerpRotation(ref currentHeadPitch, targetHeadPitch, dt);
			agent.BodyYaw = LerpRotation(ref currentBodyYaw, targetBodyYaw, dt);
		}
		if (agent == null || agent.MountedOn == null)
		{
			float num = dtAccum / pN.interval;
			if (wait != 0)
			{
				num = 1f;
			}
			entity.Pos.X = GameMath.Lerp(pL.x, pN.x, num);
			entity.Pos.Y = GameMath.Lerp(pL.y, pN.y, num);
			entity.Pos.Z = GameMath.Lerp(pL.z, pN.z, num);
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static float LerpRotation(ref float current, float target, float dt)
	{
		float num = Math.Abs(GameMath.AngleRadDistance(current, target)) * dt / 0.1f;
		int num2 = Math.Sign(num);
		current += 0.6f * Math.Clamp(GameMath.AngleRadDistance(current, target), (float)(-num2) * num, (float)num2 * num);
		current %= (float)Math.PI * 2f;
		return current;
	}

	public override string PropertyName()
	{
		return "entityinterpolation";
	}

	public override void OnEntityDespawn(EntityDespawnData despawn)
	{
		capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
	}

	public void Dispose()
	{
	}
}
