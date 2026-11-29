using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

public class BlockEntitySoilNutrition : BlockEntityFastForwardGrowth, ITexPositionSource
{
	protected enum EnumWaterSearchResult
	{
		Found,
		NotFound,
		Deferred
	}

	public static Vintagestory.API.Datastructures.OrderedDictionary<string, float> Fertilities = new Vintagestory.API.Datastructures.OrderedDictionary<string, float>
	{
		{ "verylow", 5f },
		{ "low", 25f },
		{ "medium", 50f },
		{ "compost", 65f },
		{ "high", 80f }
	};

	protected HashSet<string> PermaBoosts = new HashSet<string>();

	protected float totalHoursWaterRetention;

	protected float[] nutrients = new float[3];

	protected float[] slowReleaseNutrients = new float[3];

	protected Dictionary<string, float> fertilizerOverlayStrength;

	protected float moistureLevel;

	protected double lastWaterSearchedTotalHours;

	protected int[] originalFertility = new int[3];

	protected bool saltExposed;

	protected bool farmlandIsAtChunkEdge;

	protected float[] damageAccum = new float[Enum.GetValues(typeof(EnumCropStressType)).Length];

	protected Vec3d tmpPos = new Vec3d();

	protected float lastWaterDistance = 99f;

	protected double lastMoistureLevelUpdateTotalDays;

	protected float fertilityRecoverySpeed = 0.25f;

	protected float growthRateMul = 1f;

	protected TextureAtlasPosition fertilizerTexturePos;

	protected ICoreClientAPI capi;

	public MeshData FertilizerQuad;

	public int Roomness => roomness;

	public bool IsVisiblyMoist => (double)moistureLevel > 0.1;

	protected virtual bool RecoverFertility => true;

	protected virtual bool ConsidersMoistureLevels => true;

	public float[] Nutrients => nutrients;

	public float MoistureLevel => moistureLevel;

	public int[] OriginalFertility => originalFertility;

	public BlockPos UpPos => upPos;

	public Size2i AtlasSize => capi.BlockTextureAtlas.Size;

	public TextureAtlasPosition this[string textureCode] => fertilizerTexturePos;

	public override void Initialize(ICoreAPI api)
	{
		base.Initialize(api);
		capi = api as ICoreClientAPI;
		totalHoursWaterRetention = Api.World.Calendar.HoursPerDay * 4f;
		fertilityRecoverySpeed = Api.World.Config.GetFloat("fertilityRecoverySpeed", fertilityRecoverySpeed);
		growthRateMul = (float)Api.World.Config.GetDecimal("cropGrowthRateMul", growthRateMul);
		updateFertilizerQuad();
	}

	public override void OnCreatedFromSoil(Block block, TreeAttribute existingFertilityData = null)
	{
		base.OnCreatedFromSoil(block, existingFertilityData);
		if (existingFertilityData == null)
		{
			string text = block.Variant["fertility"];
			float value = 0f;
			if (text == null || !Fertilities.TryGetValue(text, out value))
			{
				value = 25f;
			}
			originalFertility[0] = (int)value;
			originalFertility[1] = (int)value;
			originalFertility[2] = (int)value;
			nutrients[0] = originalFertility[0];
			nutrients[1] = originalFertility[1];
			nutrients[2] = originalFertility[2];
		}
		else
		{
			loadEnvData(existingFertilityData);
		}
		tryUpdateMoistureLevel(Api.World.Calendar.TotalDays, searchNearbyWater: true);
	}

	public bool OnBlockInteract(IPlayer byPlayer)
	{
		ItemStack itemstack = byPlayer.InventoryManager.ActiveHotbarSlot.Itemstack;
		JsonObject jsonObject = itemstack?.Collectible?.Attributes?["fertilizerProps"];
		if (jsonObject == null || !jsonObject.Exists)
		{
			return false;
		}
		FertilizerProps fertilizerProps = jsonObject.AsObject<FertilizerProps>();
		if (fertilizerProps == null)
		{
			return false;
		}
		float num = Math.Min(Math.Max(0f, 150f - slowReleaseNutrients[0]), fertilizerProps.N);
		float num2 = Math.Min(Math.Max(0f, 150f - slowReleaseNutrients[1]), fertilizerProps.P);
		float num3 = Math.Min(Math.Max(0f, 150f - slowReleaseNutrients[2]), fertilizerProps.K);
		slowReleaseNutrients[0] += num;
		slowReleaseNutrients[1] += num2;
		slowReleaseNutrients[2] += num3;
		if (fertilizerProps.PermaBoost != null && !PermaBoosts.Contains(fertilizerProps.PermaBoost.Code))
		{
			originalFertility[0] += fertilizerProps.PermaBoost.N;
			originalFertility[1] += fertilizerProps.PermaBoost.P;
			originalFertility[2] += fertilizerProps.PermaBoost.K;
			PermaBoosts.Add(fertilizerProps.PermaBoost.Code);
		}
		string text = itemstack.Collectible.Attributes["fertilizerTextureCode"].AsString();
		if (text != null)
		{
			if (fertilizerOverlayStrength == null)
			{
				fertilizerOverlayStrength = new Dictionary<string, float>();
			}
			fertilizerOverlayStrength.TryGetValue(text, out var value);
			fertilizerOverlayStrength[text] = value + Math.Max(num, Math.Max(num3, num2));
		}
		updateFertilizerQuad();
		byPlayer.InventoryManager.ActiveHotbarSlot.TakeOut(1);
		byPlayer.InventoryManager.ActiveHotbarSlot.MarkDirty();
		(byPlayer as IClientPlayer)?.TriggerFpAnimation(EnumHandInteract.HeldItemInteract);
		SoundAttributes? soundAttributes = Api.World.BlockAccessor.GetBlock(Pos).Attributes?["fertilizedSound"].AsObject<SoundAttributes?>(null, Block.Code.Domain, randomPitch: true);
		Api.World.PlaySoundAt(soundAttributes ?? new SoundAttributes(AssetLocation.Create("sounds/block/dirt"), withRandomPitch: true)
		{
			Range = 12f
		}, Pos, 0.25, byPlayer);
		MarkDirty();
		return true;
	}

	public virtual void OnCropBlockBroken()
	{
		for (int i = 0; i < damageAccum.Length; i++)
		{
			damageAccum[i] = 0f;
		}
		MarkDirty(redrawOnClient: true);
	}

	protected float GetNearbyWaterDistance(out EnumWaterSearchResult result, float hoursPassed)
	{
		float waterDistance = 99f;
		farmlandIsAtChunkEdge = false;
		bool saltWater = false;
		Api.World.BlockAccessor.SearchFluidBlocks(new BlockPos(Pos.X - 4, Pos.Y, Pos.Z - 4), new BlockPos(Pos.X + 4, Pos.Y, Pos.Z + 4), (Block block, BlockPos pos) =>
		{
			if (block.LiquidCode == "water")
			{
				waterDistance = Math.Min(waterDistance, Math.Max(Math.Abs(pos.X - Pos.X), Math.Abs(pos.Z - Pos.Z)));
			}
			if (block.LiquidCode == "saltwater")
			{
				saltWater = true;
			}
			return true;
		}, (int cx, int cy, int cz) =>
		{
			farmlandIsAtChunkEdge = true;
		});
		if (saltWater)
		{
			damageAccum[4] += hoursPassed;
		}
		result = EnumWaterSearchResult.Deferred;
		if (farmlandIsAtChunkEdge)
		{
			return 99f;
		}
		lastWaterSearchedTotalHours = Api.World.Calendar.TotalHours;
		if (waterDistance < 4f)
		{
			result = EnumWaterSearchResult.Found;
			return waterDistance;
		}
		result = EnumWaterSearchResult.NotFound;
		return 99f;
	}

	protected bool tryUpdateMoistureLevel(double totalDays, bool searchNearbyWater)
	{
		float waterDistance = 99f;
		if (searchNearbyWater)
		{
			waterDistance = GetNearbyWaterDistance(out var result, 0f);
			switch (result)
			{
			case EnumWaterSearchResult.Deferred:
				return false;
			default:
				waterDistance = 99f;
				break;
			case EnumWaterSearchResult.Found:
				break;
			}
			lastWaterDistance = waterDistance;
		}
		if (updateMoistureLevel(totalDays, waterDistance))
		{
			UpdateFarmlandBlock();
		}
		return true;
	}

	protected bool updateMoistureLevel(double totalDays, float waterDistance)
	{
		bool skyExposed = Api.World.BlockAccessor.GetRainMapHeightAt(Pos.X, Pos.Z) <= Pos.Y + RainHeightOffset;
		return updateMoistureLevel(totalDays, waterDistance, skyExposed);
	}

	protected bool updateMoistureLevel(double totalDays, float waterDistance, bool skyExposed, ClimateCondition baseClimate = null)
	{
		float num = GameMath.Clamp(1f - waterDistance / 4f, 0f, 1f);
		double num2 = Math.Min((totalDays - lastMoistureLevelUpdateTotalDays) * (double)Api.World.Calendar.HoursPerDay, totalHoursWaterRetention);
		if (num2 < 0.029999999329447746)
		{
			if (num2 < 0.0)
			{
				lastMoistureLevelUpdateTotalDays = totalDays;
				return false;
			}
			moistureLevel = Math.Max(moistureLevel, num);
			return false;
		}
		tmpPos.Set((double)Pos.X + 0.5, (double)Pos.Y + 0.5, (double)Pos.Z + 0.5);
		moistureLevel = Math.Max(num, moistureLevel - (float)num2 / totalHoursWaterRetention);
		if (skyExposed)
		{
			if (baseClimate == null && num2 > 0.0)
			{
				baseClimate = Api.World.BlockAccessor.GetClimateAt(Pos, EnumGetClimateMode.WorldGenValues, totalDays - num2 / (double)Api.World.Calendar.HoursPerDay / 2.0);
			}
			while (num2 > 0.0)
			{
				double num3 = msFarming.Wsys.GetPrecipitation(Pos, totalDays - num2 / (double)Api.World.Calendar.HoursPerDay, baseClimate);
				moistureLevel = GameMath.Clamp(moistureLevel + (float)num3 / 3f, 0f, 1f);
				num2--;
			}
		}
		lastMoistureLevelUpdateTotalDays = totalDays;
		return true;
	}

	protected override void ShortUpdate(float dt)
	{
		bool skyExposed = Api.World.BlockAccessor.GetRainMapHeightAt(Pos.X, Pos.Z) <= Pos.Y + RainHeightOffset;
		if (updateMoistureLevel(Api.World.Calendar.TotalDays, lastWaterDistance, skyExposed))
		{
			UpdateFarmlandBlock();
		}
	}

	protected override void beginIntervalledUpdate(out FarmlandFastForwardUpdate onInterval, out FarmlandUpdateEnd onEnd)
	{
		bool nearbyWaterTested = false;
		bool growTallGrass = false;
		float waterDistance = 99f;
		Block upblock = Api.World.BlockAccessor.GetBlock(upPos);
		bool skyExposed = Api.World.BlockAccessor.GetRainMapHeightAt(Pos.X, Pos.Z) <= Pos.Y + RainHeightOffset;
		EnumSoilNutrient? currentlyConsumedNutrient = null;
		if (upblock.CropProps != null)
		{
			currentlyConsumedNutrient = upblock.CropProps.RequiredNutrient;
		}
		onInterval = (double hourIntervall, ClimateCondition conds, double lightGrowthSpeedFactor, bool growthPaused) =>
		{
			if (!nearbyWaterTested)
			{
				waterDistance = GetNearbyWaterDistance(out var result, (float)hourIntervall);
				switch (result)
				{
				case EnumWaterSearchResult.Deferred:
					return;
				case EnumWaterSearchResult.NotFound:
					waterDistance = 99f;
					break;
				}
				nearbyWaterTested = true;
				lastWaterDistance = waterDistance;
			}
			updateMoistureLevel(totalHoursLastUpdate / (double)Api.World.Calendar.HoursPerDay, waterDistance, skyExposed, conds);
			if (!growthPaused)
			{
				updateSoilFertility(currentlyConsumedNutrient, RecoverFertility);
			}
			growTallGrass |= BlockEntityFastForwardGrowth.rand.NextDouble() < 0.006;
		};
		onEnd = () =>
		{
			if (growTallGrass && upblock.BlockMaterial == EnumBlockMaterial.Air)
			{
				double num = BlockEntityFastForwardGrowth.rand.NextDouble() * (double)msFarming.Config.TotalWeedChance;
				for (int i = 0; i < msFarming.Config.WeedBlockCodes.Length; i++)
				{
					num -= (double)msFarming.Config.WeedBlockCodes[i].Chance;
					if (num <= 0.0)
					{
						Block block = Api.World.GetBlock(msFarming.Config.WeedBlockCodes[i].Code);
						if (block != null)
						{
							Api.World.BlockAccessor.SetBlock(block.BlockId, upPos);
						}
						break;
					}
				}
			}
			updateFertilizerQuad();
			UpdateFarmlandBlock();
			Api.World.BlockAccessor.MarkBlockEntityDirty(Pos);
		};
	}

	protected override void onRollback(double hoursrolledback)
	{
		base.onRollback(hoursrolledback);
		lastMoistureLevelUpdateTotalDays -= hoursrolledback;
		lastWaterSearchedTotalHours -= hoursrolledback;
	}

	protected void updateSoilFertility(EnumSoilNutrient? currentlyConsumedNutrient, bool recoverFertility)
	{
		float[] array = new float[3]
		{
			recoverFertility ? fertilityRecoverySpeed : 0f,
			recoverFertility ? fertilityRecoverySpeed : 0f,
			recoverFertility ? fertilityRecoverySpeed : 0f
		};
		if (currentlyConsumedNutrient.HasValue)
		{
			array[(int)currentlyConsumedNutrient.Value] /= 3f;
		}
		for (int i = 0; i < 3; i++)
		{
			nutrients[i] += Math.Max(0f, array[i] + Math.Min(0f, (float)originalFertility[i] - nutrients[i] - array[i]));
			if (slowReleaseNutrients[i] > 0f)
			{
				float num = Math.Min(0.25f, slowReleaseNutrients[i]);
				nutrients[i] = Math.Min(100f, nutrients[i] + num);
				slowReleaseNutrients[i] = Math.Max(0f, slowReleaseNutrients[i] - num);
			}
			else if (nutrients[i] > (float)originalFertility[i])
			{
				nutrients[i] = Math.Max(originalFertility[i], nutrients[i] - 0.05f);
			}
		}
		if (fertilizerOverlayStrength == null || fertilizerOverlayStrength.Count <= 0)
		{
			return;
		}
		string[] array2 = fertilizerOverlayStrength.Keys.ToArray();
		foreach (string key in array2)
		{
			float num2 = fertilizerOverlayStrength[key] - fertilityRecoverySpeed;
			if (num2 < 0f)
			{
				fertilizerOverlayStrength.Remove(key);
			}
			else
			{
				fertilizerOverlayStrength[key] = num2;
			}
		}
	}

	public float GetGrowthRate(EnumSoilNutrient nutrient)
	{
		float num = (float)Math.Pow(Math.Max(0.01, (double)(moistureLevel * 100f / 70f) - 0.143), 0.35);
		float num2 = nutrients[(int)nutrient];
		if (!(num2 > 75f))
		{
			if (!(num2 > 50f))
			{
				if (!(num2 > 35f))
				{
					if (!(num2 > 20f))
					{
						if (num2 > 5f)
						{
							return num * 0.3f;
						}
						return num * 0.1f;
					}
					return num * 0.6f;
				}
				return num * 0.9f;
			}
			return num * 1f;
		}
		return num * 1.1f;
	}

	public void ConsumeNutrients(EnumSoilNutrient nutrient, float amount)
	{
		nutrients[(int)nutrient] = Math.Max(0f, nutrients[(int)nutrient] - amount);
		UpdateFarmlandBlock();
		MarkDirty(redrawOnClient: true);
	}

	protected virtual void UpdateFarmlandBlock()
	{
	}

	public int GetFertilityLevel(float fertiltyValue)
	{
		int num = 0;
		foreach (KeyValuePair<string, float> fertility in Fertilities)
		{
			if (fertility.Value >= fertiltyValue)
			{
				return num;
			}
			num++;
		}
		return Fertilities.Count - 1;
	}

	protected void updateFertilizerQuad()
	{
		if (capi == null)
		{
			return;
		}
		AssetLocation assetLocation = new AssetLocation();
		if (fertilizerOverlayStrength == null || fertilizerOverlayStrength.Count == 0)
		{
			bool flag = FertilizerQuad != null;
			FertilizerQuad = null;
			if (flag)
			{
				MarkDirty(redrawOnClient: true);
			}
			return;
		}
		int num = 0;
		foreach (KeyValuePair<string, float> item in fertilizerOverlayStrength)
		{
			string text = "low";
			if (item.Value > 50f)
			{
				text = "med";
			}
			if (item.Value > 100f)
			{
				text = "high";
			}
			if (num > 0)
			{
				assetLocation.Path += "++0~";
			}
			AssetLocation assetLocation2 = assetLocation;
			assetLocation2.Path = assetLocation2.Path + "block/soil/farmland/fertilizer/" + item.Key + "-" + text;
			num++;
		}
		capi.BlockTextureAtlas.GetOrInsertTexture(assetLocation, out var _, out var texPos);
		if (fertilizerTexturePos != texPos)
		{
			fertilizerTexturePos = texPos;
			genFertilizerQuad();
			MarkDirty(redrawOnClient: true);
		}
	}

	protected virtual void genFertilizerQuad()
	{
		Shape shapeBase = capi.Assets.TryGet(new AssetLocation("shapes/block/farmland-fertilizer.json")).ToObject<Shape>();
		capi.Tesselator.TesselateShape(new TesselationMetaData
		{
			TypeForLogging = "farmland fertilizer quad",
			TexSource = this
		}, shapeBase, out FertilizerQuad);
	}

	public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
	{
		base.FromTreeAttributes(tree, worldForResolving);
		loadEnvData(tree);
		updateFertilizerQuad();
	}

	protected void loadEnvData(ITreeAttribute tree)
	{
		nutrients[0] = tree.GetFloat("n");
		nutrients[1] = tree.GetFloat("p");
		nutrients[2] = tree.GetFloat("k");
		slowReleaseNutrients[0] = tree.GetFloat("slowN");
		slowReleaseNutrients[1] = tree.GetFloat("slowP");
		slowReleaseNutrients[2] = tree.GetFloat("slowK");
		moistureLevel = tree.GetFloat("moistureLevel");
		lastWaterSearchedTotalHours = tree.GetDouble("lastWaterSearchedTotalHours");
		if (!tree.HasAttribute("originalFertilityN"))
		{
			originalFertility[0] = tree.GetInt("originalFertility");
			originalFertility[1] = tree.GetInt("originalFertility");
			originalFertility[2] = tree.GetInt("originalFertility");
		}
		else
		{
			originalFertility[0] = tree.GetInt("originalFertilityN");
			originalFertility[1] = tree.GetInt("originalFertilityP");
			originalFertility[2] = tree.GetInt("originalFertilityK");
		}
		lastMoistureLevelUpdateTotalDays = tree.GetDouble("lastMoistureLevelUpdateTotalDays");
		lastWaterDistance = tree.GetFloat("lastWaterDistance");
		saltExposed = tree.GetBool("saltExposed");
		string[] stringArray = (tree as TreeAttribute).GetStringArray("permaBoosts");
		if (stringArray != null)
		{
			PermaBoosts.AddRange(stringArray);
		}
		ITreeAttribute treeAttribute = tree.GetTreeAttribute("fertilizerOverlayStrength");
		if (treeAttribute != null)
		{
			fertilizerOverlayStrength = new Dictionary<string, float>();
			{
				foreach (KeyValuePair<string, IAttribute> item in treeAttribute)
				{
					fertilizerOverlayStrength[item.Key] = (item.Value as FloatAttribute).value;
				}
				return;
			}
		}
		fertilizerOverlayStrength = null;
	}

	public override void ToTreeAttributes(ITreeAttribute tree)
	{
		base.ToTreeAttributes(tree);
		tree.SetFloat("n", nutrients[0]);
		tree.SetFloat("p", nutrients[1]);
		tree.SetFloat("k", nutrients[2]);
		tree.SetFloat("slowN", slowReleaseNutrients[0]);
		tree.SetFloat("slowP", slowReleaseNutrients[1]);
		tree.SetFloat("slowK", slowReleaseNutrients[2]);
		tree.SetFloat("moistureLevel", moistureLevel);
		tree.SetDouble("lastWaterSearchedTotalHours", lastWaterSearchedTotalHours);
		tree.SetInt("originalFertilityN", originalFertility[0]);
		tree.SetInt("originalFertilityP", originalFertility[1]);
		tree.SetInt("originalFertilityK", originalFertility[2]);
		tree.SetBool("saltExposed", damageAccum[4] > 1f);
		tree.SetDouble("lastMoistureLevelUpdateTotalDays", lastMoistureLevelUpdateTotalDays);
		tree.SetFloat("lastWaterDistance", lastWaterDistance);
		(tree as TreeAttribute).SetStringArray("permaBoosts", PermaBoosts.ToArray());
		if (fertilizerOverlayStrength == null)
		{
			return;
		}
		TreeAttribute treeAttribute = (TreeAttribute)(tree["fertilizerOverlayStrength"] = new TreeAttribute());
		foreach (KeyValuePair<string, float> item in fertilizerOverlayStrength)
		{
			treeAttribute.SetFloat(item.Key, item.Value);
		}
	}

	public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
	{
		dsc.AppendLine(Lang.Get("farmland-nutrientlevels", Math.Round(nutrients[0], 1), Math.Round(nutrients[1], 1), Math.Round(nutrients[2], 1)));
		float num = (float)Math.Round(slowReleaseNutrients[0], 1);
		float num2 = (float)Math.Round(slowReleaseNutrients[1], 1);
		float num3 = (float)Math.Round(slowReleaseNutrients[2], 1);
		if (num > 0f || num2 > 0f || num3 > 0f)
		{
			List<string> list = new List<string>();
			if (num > 0f)
			{
				list.Add(Lang.Get("+{0}% N", num));
			}
			if (num2 > 0f)
			{
				list.Add(Lang.Get("+{0}% P", num2));
			}
			if (num3 > 0f)
			{
				list.Add(Lang.Get("+{0}% K", num3));
			}
			dsc.AppendLine(Lang.Get("farmland-activefertilizer", string.Join(", ", list)));
		}
		if (ConsidersMoistureLevels)
		{
			float num4 = (float)Math.Round(moistureLevel * 100f, 0);
			string text = ColorUtil.Int2Hex(GuiStyle.DamageColorGradient[(int)Math.Min(99f, num4)]);
			dsc.AppendLine(Lang.Get("farmland-moisture", text, num4));
		}
		if (roomness > 0)
		{
			dsc.AppendLine(Lang.Get("greenhousetempbonus"));
		}
		if (saltExposed)
		{
			dsc.AppendLine(Lang.Get("farmland-saltdamage"));
		}
	}

	public void WaterFarmland(float dt, bool waterNeightbours = true)
	{
		float num = moistureLevel;
		moistureLevel = Math.Min(1f, moistureLevel + dt / 2f);
		if (waterNeightbours)
		{
			BlockFacing[] hORIZONTALS = BlockFacing.HORIZONTALS;
			foreach (BlockFacing facing in hORIZONTALS)
			{
				BlockPos position = Pos.AddCopy(facing);
				if (Api.World.BlockAccessor.GetBlockEntity(position) is BlockEntityFarmland blockEntityFarmland)
				{
					blockEntityFarmland.WaterFarmland(dt / 3f, waterNeightbours: false);
				}
			}
		}
		updateMoistureLevel(Api.World.Calendar.TotalDays, lastWaterDistance);
		UpdateFarmlandBlock();
		if ((double)(moistureLevel - num) > 0.05)
		{
			MarkDirty(redrawOnClient: true);
		}
	}

	public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
	{
		mesher.AddMeshData(FertilizerQuad);
		return false;
	}
}
