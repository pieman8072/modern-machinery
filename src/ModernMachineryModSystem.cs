using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ModernMachinery
{
    public class ModernMachineryModSystem : ModSystem
    {
        public const string ModId = "modernmachinery";

        /// <summary>Server settings (ModConfig/modernmachinery.json). Clients keep the defaults.</summary>
        public static ModConfig Config { get; private set; } = new ModConfig();

        public override void Start(ICoreAPI api)
        {
            base.Start(api);
            api.RegisterEntity("modernmachinery.Machine", typeof(EntityMachine));
            api.RegisterItemClass("modernmachinery.MachineItem", typeof(ItemMachine));
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            base.StartServerSide(sapi);
            ModConfig config = null;
            bool unreadable = false;
            try
            {
                config = sapi.LoadModConfig<ModConfig>(ModId + ".json");
            }
            catch (System.Exception e)
            {
                unreadable = true; // keep the file: one typo must not cost the owner all their settings
                Mod.Logger.Warning("Could not read ModConfig/{0}.json, using the defaults: {1}", ModId, e.Message);
            }
            if (config == null)
            {
                config = new ModConfig();
                if (!unreadable) try { sapi.StoreModConfig(config, ModId + ".json"); } catch (System.Exception) { }
            }
            Config = config;

            if (config.SelfTestOnStart)
            {
                Mod.Logger.Notification("SelfTestOnStart is on: the self-test will run once the world is loaded.");
                new SelfTest(sapi, Mod.Logger).Schedule();
            }
        }

        public override void Dispose()
        {
            Config = new ModConfig();
            EntityMachine.ClearCaches();
            base.Dispose();
        }
    }

    /// <summary>ModConfig/modernmachinery.json on the server.</summary>
    public class ModConfig
    {
        /// <summary>Seconds of engine running per second of fuel burn time (coal burns about 40 s in a firepit).</summary>
        public float FuelPerBurnSecond { get; set; } = 4f;

        /// <summary>Fuels must burn at least this hot (°C). 1000 allows coal, charcoal and coke but not wood or peat.</summary>
        public int MinFuelTemperature { get; set; } = 1000;

        /// <summary>Let the excavator dig stone too (off by default: it's a digger, not a quarry).</summary>
        public bool AllowDiggingStone { get; set; } = false;

        /// <summary>Machines need fuel to move and work. Turn off for creative-style servers.</summary>
        public bool RequireFuel { get; set; } = true;

        /// <summary>Run the self-test after the world loads (only CI turns this on).</summary>
        public bool SelfTestOnStart { get; set; } = false;
    }
}
