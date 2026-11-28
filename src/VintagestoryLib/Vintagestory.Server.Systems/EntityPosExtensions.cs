using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace Vintagestory.Server.Systems;

public static class EntityPosExtensions
{
	private const int maxMovePerPacket = 128;

	private const int maxMotionChangePerPacket = 64;

	public static bool SetFromPacket(this EntityPos pos, Packet_EntityPosition packet, Entity entity, bool sanityCheck = true)
	{
		double num = CollectibleNet.DeserializeDoublePrecise(packet.X);
		double num2 = CollectibleNet.DeserializeDoublePrecise(packet.Y);
		double num3 = CollectibleNet.DeserializeDoublePrecise(packet.Z);
		if (sanityCheck)
		{
			if (Math.Abs(pos.X - num) > 128.0)
			{
				return false;
			}
			if (Math.Abs(pos.Y - num2) > 128.0)
			{
				return false;
			}
			if (Math.Abs(pos.Z - num3) > 128.0)
			{
				return false;
			}
		}
		pos.X = num;
		pos.Y = num2;
		pos.Z = num3;
		float num4 = CollectibleNet.DeserializeFloatPrecise(packet.Yaw) % ((float)Math.PI * 2f);
		float num5 = CollectibleNet.DeserializeFloatPrecise(packet.Pitch) % ((float)Math.PI * 2f);
		float num6 = CollectibleNet.DeserializeFloatPrecise(packet.Roll) % ((float)Math.PI * 2f);
		pos.Yaw = ((num4 < 0f) ? (num4 + (float)Math.PI * 2f) : num4);
		pos.Pitch = ((num5 < 0f) ? (num5 + (float)Math.PI * 2f) : num5);
		pos.Roll = ((num6 < 0f) ? (num6 + (float)Math.PI * 2f) : num6);
		num4 = CollectibleNet.DeserializeFloatPrecise(packet.HeadYaw) % ((float)Math.PI * 2f);
		num5 = CollectibleNet.DeserializeFloatPrecise(packet.HeadPitch) % ((float)Math.PI * 2f);
		pos.HeadYaw = ((num4 < 0f) ? (num4 + (float)Math.PI * 2f) : num4);
		pos.HeadPitch = ((num5 < 0f) ? (num5 + (float)Math.PI * 2f) : num5);
		num = CollectibleNet.DeserializeDoublePrecise(packet.MotionX);
		num2 = CollectibleNet.DeserializeDoublePrecise(packet.MotionY);
		num3 = CollectibleNet.DeserializeDoublePrecise(packet.MotionZ);
		Vec3d motion = pos.Motion;
		if (sanityCheck)
		{
			if (Math.Abs(motion.X - num) > 64.0)
			{
				return false;
			}
			if (Math.Abs(motion.Y - num2) > 64.0)
			{
				return false;
			}
			if (Math.Abs(motion.Z - num3) > 64.0)
			{
				return false;
			}
		}
		motion.X = num;
		motion.Y = num2;
		motion.Z = num3;
		if (entity is EntityAgent entityAgent)
		{
			num4 = CollectibleNet.DeserializeFloatPrecise(packet.BodyYaw) % ((float)Math.PI * 2f);
			entityAgent.BodyYawServer = ((num4 < 0f) ? (num4 + (float)Math.PI * 2f) : num4);
		}
		((entity.SidedProperties == null) ? null : entity.GetInterface<IMountable>()?.ControllingControls)?.FromInt(packet.MountControls);
		return true;
	}
}
