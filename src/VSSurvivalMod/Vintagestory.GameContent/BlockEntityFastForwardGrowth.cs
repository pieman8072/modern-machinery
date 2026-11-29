using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vintagestory.GameContent;

public class BlockEntityFastForwardGrowth : BlockEntity
{
	protected static Random rand = new Random();

	protected double totalHoursLastUpdate;

	protected bool allowundergroundfarming;

	protected double previousHourInterval;

	protected BlockPos upPos;

	protected ModSystemFarming msFarming;

	protected int roomness;

	protected virtual int RainHeightOffset => 0;

	public double TotalHoursLastUpdate => totalHoursLastUpdate;

	public override void Initialize(ICoreAPI api)
	{
		base.Initialize(api);
		msFarming = api.ModLoader.GetModSystem<ModSystemFarming>();
		allowundergroundfarming = Api.World.Config.GetBool("allowUndergroundFarming");
		upPos = Pos.UpCopy();
		registerTickListener(api);
	}

	protected virtual void registerTickListener(ICoreAPI api)
	{
		if (api.Side != EnumAppSide.Server || !Api.World.Config.GetBool("processCrops", defaultValue: true))
		{
			return;
		}
		RegisterGameTickListener((float dt) =>
		{
			if ((Api as ICoreServerAPI).World.IsFullyLoadedChunk(Pos))
			{
				Update(dt);
			}
		}, 4500, rand.Next(4500));
	}

	protected virtual void Update(float dt)
	{
		double num = Api.World.Calendar.TotalHours - totalHoursLastUpdate;
		double num2 = 3.0 + rand.NextDouble();
		if (num < num2)
		{
			if (num < 0.0)
			{
				onRollback(0.0 - num);
				totalHoursLastUpdate = Api.World.Calendar.TotalHours;
			}
			ShortUpdate(dt);
			return;
		}
		IWorldAccessor world = Api.World;
		IBlockAccessor blockAccessor = world.BlockAccessor;
		float hoursPerDay = world.Calendar.HoursPerDay;
		if (num > (double)((float)world.Calendar.DaysPerYear * hoursPerDay))
		{
			float num3 = (float)world.Calendar.DaysPerYear * hoursPerDay;
			totalHoursLastUpdate += num - (double)num3;
			num = num3;
		}
		ClimateCondition climateAt = blockAccessor.GetClimateAt(Pos, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, totalHoursLastUpdate / (double)hoursPerDay);
		if (climateAt == null)
		{
			return;
		}
		int num4 = 0;
		if (!allowundergroundfarming)
		{
			num4 = Math.Max(0, world.SeaLevel - Pos.Y);
		}
		int lightLevel = blockAccessor.GetLightLevel(upPos, (!allowundergroundfarming) ? EnumLightLevelType.OnlySunLight : EnumLightLevelType.MaxLight);
		double lightGrowthSpeedFactor = GameMath.Clamp(1f - (float)(msFarming.Config.DelayGrowthBelowSunLight - (lightLevel - num4)) * msFarming.Config.LossPerLevel, 0f, 1f);
		if (blockAccessor.GetRainMapHeightAt(Pos.X, Pos.Z) > Pos.Y + RainHeightOffset)
		{
			if (num > 12.0 || ((((int)(totalHoursLastUpdate + num) / 12) ^ ((int)totalHoursLastUpdate / 12)) & 1) == 1)
			{
				roomness = GetRoomness();
			}
		}
		else
		{
			roomness = 0;
		}
		beginIntervalledUpdate(out var onInterval, out var onEnd);
		float delayGrowthBelowTemperature = msFarming.Config.DelayGrowthBelowTemperature;
		float lossPerDegree = msFarming.Config.LossPerDegree;
		while (num > num2)
		{
			num -= num2;
			totalHoursLastUpdate += num2;
			previousHourInterval = num2;
			num2 = 3.0 + rand.NextDouble();
			blockAccessor.GetClimateAt(Pos, climateAt, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, totalHoursLastUpdate / (double)hoursPerDay);
			if (roomness > 0)
			{
				climateAt.Temperature += 5f;
			}
			double num5 = 1f + (climateAt.Temperature - delayGrowthBelowTemperature) * lossPerDegree;
			bool growthPaused = rand.NextDouble() > num5;
			onInterval?.Invoke(num2, climateAt, lightGrowthSpeedFactor, growthPaused);
		}
		onEnd?.Invoke();
	}

	protected virtual int GetRoomness()
	{
		Room room = msFarming.Roomreg?.GetRoomForPosition(upPos);
		if (room == null || room.SkylightCount <= room.NonSkylightCount || room.ExitCount != 0)
		{
			return 0;
		}
		return 1;
	}

	protected virtual void ShortUpdate(float dt)
	{
	}

	protected virtual void onRollback(double hoursrolledback)
	{
	}

	protected virtual void beginIntervalledUpdate(out FarmlandFastForwardUpdate onInterval, out FarmlandUpdateEnd onEnd)
	{
		onInterval = null;
		onEnd = null;
	}

	public override void OnBlockPlaced(ItemStack byItemStack = null)
	{
		base.OnBlockPlaced(byItemStack);
		totalHoursLastUpdate = Api.World.Calendar.TotalHours;
	}

	public virtual void OnCreatedFromSoil(Block block, TreeAttribute existingFertilityData = null)
	{
		totalHoursLastUpdate = Api.World.Calendar.TotalHours;
	}

	public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
	{
		base.FromTreeAttributes(tree, worldAccessForResolve);
		if (tree.HasAttribute("totalHoursFertilityCheck"))
		{
			totalHoursLastUpdate = tree.GetDouble("totalHoursFertilityCheck");
		}
		else
		{
			totalHoursLastUpdate = tree.GetDouble("totalDaysFertilityCheck") * 24.0;
		}
		roomness = tree.GetInt("roomness");
	}

	public override void ToTreeAttributes(ITreeAttribute tree)
	{
		base.ToTreeAttributes(tree);
		tree.SetDouble("totalHoursFertilityCheck", totalHoursLastUpdate);
		tree.SetInt("roomness", roomness);
	}

	public virtual void SendFullUpdateToClient(ICoreServerAPI sapi, IServerPlayer player)
	{
		int num = roomness;
		bool flag = sapi.World.BlockAccessor.GetRainMapHeightAt(Pos.X, Pos.Z) <= Pos.Y + RainHeightOffset;
		roomness = ((!flag) ? GetRoomness() : 0);
		if (roomness != num)
		{
			MarkDirty();
		}
	}
}
