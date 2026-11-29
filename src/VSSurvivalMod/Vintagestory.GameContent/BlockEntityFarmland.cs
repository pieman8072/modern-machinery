using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

public class BlockEntityFarmland : BlockEntitySoilNutrition, IFarmlandBlockEntity, IAnimalFoodSource, IPointOfInterest
{
	protected bool unripeCropColdDamaged;

	protected bool unripeHeatDamaged;

	protected bool ripeCropColdDamaged;

	protected Block deadCropBlock;

	protected bool allowcropDeath;

	protected double totalHoursForNextStage;

	protected TreeAttribute cropAttrs = new TreeAttribute();

	protected override int RainHeightOffset => (GetCrop() != null) ? 1 : 0;

	protected override bool RecoverFertility
	{
		get
		{
			if (GetCrop() != null)
			{
				return !HasRipeCrop();
			}
			return true;
		}
	}

	public ITreeAttribute CropAttributes => cropAttrs;

	public double TotalHoursForNextStage => totalHoursForNextStage;

	public Vec3d Position => Pos.ToVec3d().Add(0.5, 1.0, 0.5);

	public string Type => "food";

	BlockPos IFarmlandBlockEntity.Pos => Pos;

	public double TotalHoursFertilityCheck
	{
		get
		{
			throw new NotImplementedException();
		}
	}

	public override void Initialize(ICoreAPI api)
	{
		base.Initialize(api);
		if (api is ICoreServerAPI)
		{
			api.ModLoader.GetModSystem<POIRegistry>().AddPOI(this);
		}
		deadCropBlock = Api.World.GetBlock(new AssetLocation("deadcrop"));
		allowcropDeath = Api.World.Config.GetBool("allowCropDeath", defaultValue: true);
	}

	public override void OnCropBlockBroken()
	{
		ripeCropColdDamaged = false;
		unripeCropColdDamaged = false;
		unripeHeatDamaged = false;
		base.OnCropBlockBroken();
	}

	protected override void beginIntervalledUpdate(out FarmlandFastForwardUpdate onInterval, out FarmlandUpdateEnd onEnd)
	{
		Block cropBlock = GetCrop();
		bool hasCrop = cropBlock != null;
		bool hasRipeCrop = HasRipeCrop();
		double hoursNextStage = GetHoursForNextStage();
		base.beginIntervalledUpdate(out onInterval, out onEnd);
		FarmlandFastForwardUpdate prevOnInterval = onInterval;
		onInterval = (double hourIntervall, ClimateCondition conds, double lightGrowthSpeedFactor, bool growthPaused) =>
		{
			prevOnInterval(hourIntervall, conds, lightGrowthSpeedFactor, growthPaused);
			totalHoursForNextStage += hourIntervall * (1.0 - lightGrowthSpeedFactor);
			hasCrop = updateCropDamage(hourIntervall, cropBlock, hasCrop, hasRipeCrop, conds);
			if (growthPaused)
			{
				totalHoursForNextStage += previousHourInterval;
			}
			else if (!((double)moistureLevel < 0.1) && totalHoursLastUpdate >= totalHoursForNextStage)
			{
				TryGrowCrop(totalHoursForNextStage);
				hasRipeCrop = HasRipeCrop();
				totalHoursForNextStage += hoursNextStage;
				hoursNextStage = GetHoursForNextStage();
			}
		};
	}

	protected override void onRollback(double hoursrolledback)
	{
		base.onRollback(hoursrolledback);
		totalHoursForNextStage -= hoursrolledback;
	}

	private bool updateCropDamage(double hourIntervall, Block cropBlock, bool hasCrop, bool hasRipeCrop, ClimateCondition conds)
	{
		if (!hasCrop)
		{
			ripeCropColdDamaged = false;
			unripeCropColdDamaged = false;
			unripeHeatDamaged = false;
			for (int i = 0; i < damageAccum.Length; i++)
			{
				damageAccum[i] = 0f;
			}
		}
		else
		{
			if (cropBlock?.CropProps != null && conds.Temperature < cropBlock.CropProps.ColdDamageBelow)
			{
				if (hasRipeCrop)
				{
					ripeCropColdDamaged = true;
				}
				else
				{
					unripeCropColdDamaged = true;
					damageAccum[2] += (float)hourIntervall;
				}
			}
			else
			{
				damageAccum[2] = Math.Max(0f, damageAccum[2] - (float)hourIntervall / 10f);
			}
			if ((cropBlock?.CropProps != null && conds.Temperature > cropBlock.CropProps.HeatDamageAbove) & hasCrop)
			{
				unripeHeatDamaged = true;
				damageAccum[1] += (float)hourIntervall;
			}
			else
			{
				damageAccum[1] = Math.Max(0f, damageAccum[1] - (float)hourIntervall / 10f);
			}
			for (int j = 0; j < damageAccum.Length; j++)
			{
				float num = damageAccum[j];
				if (!allowcropDeath)
				{
					num = (damageAccum[j] = 0f);
				}
				if (num > 48f)
				{
					Api.World.BlockAccessor.SetBlock(deadCropBlock.Id, upPos);
					BlockEntityDeadCrop obj = Api.World.BlockAccessor.GetBlockEntity(upPos) as BlockEntityDeadCrop;
					obj.Inventory[0].Itemstack = new ItemStack(cropBlock);
					obj.deathReason = (EnumCropStressType)j;
					hasCrop = false;
					break;
				}
			}
		}
		return hasCrop;
	}

	public double GetHoursForNextStage()
	{
		Block crop = GetCrop();
		if (crop == null)
		{
			return 99999999.0;
		}
		float totalGrowthDays = crop.CropProps.TotalGrowthDays;
		totalGrowthDays = ((!(totalGrowthDays > 0f)) ? (crop.CropProps.TotalGrowthMonths * (float)Api.World.Calendar.DaysPerMonth) : (totalGrowthDays / 12f * (float)Api.World.Calendar.DaysPerMonth));
		return Api.World.Calendar.HoursPerDay * totalGrowthDays / (float)Math.Max(1, crop.CropProps.GrowthStages - 1) * (1f / GetGrowthRate(crop.CropProps.RequiredNutrient)) * (float)(0.9 + 0.2 * BlockEntityFastForwardGrowth.rand.NextDouble()) / growthRateMul;
	}

	public bool TryPlant(Block block, ItemSlot itemslot, EntityAgent byEntity, BlockSelection blockSel)
	{
		if (CanPlant() && block.CropProps != null)
		{
			Api.World.BlockAccessor.SetBlock(block.BlockId, upPos);
			totalHoursForNextStage = Api.World.Calendar.TotalHours + GetHoursForNextStage();
			CropBehavior[] behaviors = block.CropProps.Behaviors;
			for (int i = 0; i < behaviors.Length; i++)
			{
				behaviors[i].OnPlanted(Api, itemslot, byEntity, blockSel);
			}
			return true;
		}
		return false;
	}

	public bool CanPlant()
	{
		Block block = Api.World.BlockAccessor.GetBlock(upPos);
		if (block != null)
		{
			return block.BlockMaterial == EnumBlockMaterial.Air;
		}
		return true;
	}

	public bool HasRipeCrop()
	{
		Block crop = GetCrop();
		if (crop != null)
		{
			return GetCropStage(crop) >= crop.CropProps.GrowthStages;
		}
		return false;
	}

	public bool TryGrowCrop(double currentTotalHours)
	{
		Block crop = GetCrop();
		if (crop == null)
		{
			return false;
		}
		int cropStage = GetCropStage(crop);
		if (cropStage < crop.CropProps.GrowthStages)
		{
			int newGrowthStage = cropStage + 1;
			Block block = Api.World.GetBlock(crop.CodeWithParts(newGrowthStage.ToString() ?? ""));
			if (block == null)
			{
				return false;
			}
			if (crop.CropProps.Behaviors != null)
			{
				EnumHandling handling = EnumHandling.PassThrough;
				bool result = false;
				CropBehavior[] behaviors = crop.CropProps.Behaviors;
				for (int i = 0; i < behaviors.Length; i++)
				{
					result = behaviors[i].TryGrowCrop(Api, this, currentTotalHours, newGrowthStage, ref handling);
					if (handling == EnumHandling.PreventSubsequent)
					{
						return result;
					}
				}
				if (handling == EnumHandling.PreventDefault)
				{
					return result;
				}
			}
			if (Api.World.BlockAccessor.GetBlockEntity(upPos) == null)
			{
				Api.World.BlockAccessor.SetBlock(block.BlockId, upPos);
			}
			else
			{
				Api.World.BlockAccessor.ExchangeBlock(block.BlockId, upPos);
			}
			ConsumeNutrients(crop);
			return true;
		}
		return false;
	}

	protected void ConsumeNutrients(Block cropBlock)
	{
		float amount = cropBlock.CropProps.NutrientConsumption / (float)Math.Max(1, cropBlock.CropProps.GrowthStages - 1);
		ConsumeNutrients(cropBlock.CropProps.RequiredNutrient, amount);
	}

	public Block GetCrop()
	{
		Block block = Api.World.BlockAccessor.GetBlock(upPos);
		if (block == null || block.CropProps == null)
		{
			return null;
		}
		return block;
	}

	public int GetCropStage(Block block)
	{
		int.TryParse(block.LastCodePart(), out var result);
		return result;
	}

	public ItemStack[] GetDrops(ItemStack[] drops)
	{
		BlockEntityDeadCrop blockEntityDeadCrop = Api.World.BlockAccessor.GetBlockEntity(upPos) as BlockEntityDeadCrop;
		bool flag = blockEntityDeadCrop != null;
		if (!ripeCropColdDamaged && !unripeCropColdDamaged && !unripeHeatDamaged && !flag)
		{
			return drops;
		}
		if (!Api.World.Config.GetString("harshWinters").ToBool(defaultValue: true))
		{
			return drops;
		}
		List<ItemStack> list = new List<ItemStack>();
		BlockCropProperties blockCropProperties = GetCrop()?.CropProps;
		if (blockCropProperties == null)
		{
			return drops;
		}
		float num = 1f;
		if (ripeCropColdDamaged)
		{
			num = blockCropProperties.ColdDamageRipeMul;
		}
		if (unripeHeatDamaged || unripeCropColdDamaged)
		{
			num = blockCropProperties.DamageGrowthStuntMul;
		}
		if (flag)
		{
			num = ((blockEntityDeadCrop.deathReason == EnumCropStressType.Eaten) ? 0f : Math.Max(blockCropProperties.ColdDamageRipeMul, blockCropProperties.DamageGrowthStuntMul));
		}
		string[] needles = Block.Attributes?["debuffUnaffectedDrops"].AsArray<string>();
		foreach (ItemStack itemStack in drops)
		{
			if (WildcardUtil.Match(needles, itemStack.Collectible.Code.ToShortString()))
			{
				list.Add(itemStack);
				continue;
			}
			float num2 = (float)itemStack.StackSize * num;
			float num3 = num2 - (float)(int)num2;
			itemStack.StackSize = (int)num2 + ((Api.World.Rand.NextDouble() > (double)num3) ? 1 : 0);
			if (itemStack.StackSize > 0)
			{
				list.Add(itemStack);
			}
		}
		MarkDirty(redrawOnClient: true);
		return list.ToArray();
	}

	public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
	{
		base.FromTreeAttributes(tree, worldForResolving);
		if (tree.HasAttribute("totalHoursForNextStage"))
		{
			totalHoursForNextStage = tree.GetDouble("totalHoursForNextStage");
		}
		else
		{
			totalHoursForNextStage = tree.GetDouble("totalDaysForNextStage") * 24.0;
		}
		cropAttrs = tree["cropAttrs"] as TreeAttribute;
		if (cropAttrs == null)
		{
			cropAttrs = new TreeAttribute();
		}
		unripeCropColdDamaged = tree.GetBool("unripeCropExposedToFrost");
		ripeCropColdDamaged = tree.GetBool("ripeCropExposedToFrost");
		unripeHeatDamaged = tree.GetBool("unripeHeatDamaged");
	}

	public override void ToTreeAttributes(ITreeAttribute tree)
	{
		base.ToTreeAttributes(tree);
		tree.SetDouble("totalHoursForNextStage", totalHoursForNextStage);
		tree.SetBool("ripeCropExposedToFrost", ripeCropColdDamaged);
		tree.SetBool("unripeCropExposedToFrost", unripeCropColdDamaged);
		tree.SetBool("unripeHeatDamaged", unripeHeatDamaged);
		tree["cropAttrs"] = cropAttrs;
	}

	public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
	{
		BlockCropProperties blockCropProperties = GetCrop()?.CropProps;
		if (blockCropProperties != null)
		{
			dsc.AppendLine(Lang.Get("Required Nutrient: {0}", blockCropProperties.RequiredNutrient));
			dsc.AppendLine(Lang.Get("Growth Stage: {0} / {1}", GetCropStage(GetCrop()), blockCropProperties.GrowthStages));
			dsc.AppendLine();
		}
		if (blockCropProperties == null)
		{
			float num = (float)Math.Round(100f * GetGrowthRate(EnumSoilNutrient.N), 0);
			float num2 = (float)Math.Round(100f * GetGrowthRate(EnumSoilNutrient.P), 0);
			float num3 = (float)Math.Round(100f * GetGrowthRate(EnumSoilNutrient.K), 0);
			string text = ColorUtil.Int2Hex(GuiStyle.DamageColorGradient[(int)Math.Min(99f, num)]);
			string text2 = ColorUtil.Int2Hex(GuiStyle.DamageColorGradient[(int)Math.Min(99f, num2)]);
			string text3 = ColorUtil.Int2Hex(GuiStyle.DamageColorGradient[(int)Math.Min(99f, num3)]);
			dsc.AppendLine(Lang.Get("farmland-growthspeeds", text, num, text2, num2, text3, num3));
		}
		else
		{
			float num4 = (float)Math.Round(100f * GetGrowthRate(blockCropProperties.RequiredNutrient), 0);
			string text4 = ColorUtil.Int2Hex(GuiStyle.DamageColorGradient[(int)Math.Min(99f, num4)]);
			dsc.AppendLine(Lang.Get("farmland-growthspeed", text4, num4, blockCropProperties.RequiredNutrient));
		}
		if ((ripeCropColdDamaged || unripeCropColdDamaged || unripeHeatDamaged) && blockCropProperties != null)
		{
			if (ripeCropColdDamaged)
			{
				dsc.AppendLine(Lang.Get("farmland-ripecolddamaged", (int)(blockCropProperties.ColdDamageRipeMul * 100f)));
			}
			else if (unripeCropColdDamaged)
			{
				dsc.AppendLine(Lang.Get("farmland-unripecolddamaged", (int)(blockCropProperties.DamageGrowthStuntMul * 100f)));
			}
			else if (unripeHeatDamaged)
			{
				dsc.AppendLine(Lang.Get("farmland-unripeheatdamaged", (int)(blockCropProperties.DamageGrowthStuntMul * 100f)));
			}
		}
		base.GetBlockInfo(forPlayer, dsc);
	}

	public bool IsSuitableFor(Entity entity, CreatureDiet diet)
	{
		if (diet == null)
		{
			return false;
		}
		Block crop = GetCrop();
		if (crop == null)
		{
			return false;
		}
		string[] foodSourceTags = crop.Attributes?["foodTags"].AsArray(Array.Empty<string>()) ?? Array.Empty<string>();
		return diet.Matches(EnumFoodCategory.NoNutrition, foodSourceTags);
	}

	public float ConsumeOnePortion(Entity entity)
	{
		Block crop = GetCrop();
		if (crop == null)
		{
			return 0f;
		}
		Block block = Api.World.GetBlock(new AssetLocation("deadcrop"));
		Api.World.BlockAccessor.SetBlock(block.Id, upPos);
		BlockEntityDeadCrop obj = Api.World.BlockAccessor.GetBlockEntity(upPos) as BlockEntityDeadCrop;
		obj.Inventory[0].Itemstack = new ItemStack(crop);
		obj.deathReason = EnumCropStressType.Eaten;
		return 1f;
	}

	protected override void UpdateFarmlandBlock()
	{
		int fertilityLevel = GetFertilityLevel((originalFertility[0] + originalFertility[1] + originalFertility[2]) / 3);
		Block block = Api.World.BlockAccessor.GetBlock(Pos);
		AssetLocation blockCode = block?.CodeWithVariants(new string[2] { "state", "fertility" }, new string[2]
		{
			IsVisiblyMoist ? "moist" : "dry",
			BlockEntitySoilNutrition.Fertilities.GetKeyAtIndex(fertilityLevel)
		});
		Block block2 = Api.World.GetBlock(blockCode);
		if (block2 != null && block != null && block.BlockId != block2.BlockId)
		{
			Api.World.BlockAccessor.ExchangeBlock(block2.BlockId, Pos);
			Api.World.BlockAccessor.MarkBlockEntityDirty(Pos);
			Api.World.BlockAccessor.MarkBlockDirty(Pos);
		}
	}

	public override void OnBlockRemoved()
	{
		base.OnBlockRemoved();
		if (Api.Side == EnumAppSide.Server)
		{
			Api.ModLoader.GetModSystem<POIRegistry>().RemovePOI(this);
		}
	}

	public override void OnBlockUnloaded()
	{
		base.OnBlockUnloaded();
		ICoreAPI api = Api;
		if (api != null && api.Side == EnumAppSide.Server)
		{
			Api.ModLoader.GetModSystem<POIRegistry>().RemovePOI(this);
		}
	}
}
