using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ModernMachinery
{
    public class ModernMachineryModSystem : ModSystem
    {
        public const string ModId = "modernmachinery";

        /// <summary>The server's MinFuelTemperature in the world config, which the game sends to every client.</summary>
        public const string MinFuelKey = "modernmachineryMinFuelTemperature";

        /// <summary>Server settings (ModConfig/modernmachinery.json). Clients keep the defaults, except for MinFuelTemperature.</summary>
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
            sapi.World.Config.SetInt(MinFuelKey, config.MinFuelTemperature);

            sapi.Event.PlayerDisconnect += player =>
            {
                if (player == null || sapi.Server.IsShuttingDown) return;   // the world is closing: who sits, sits next time
                foreach (EntityMachine m in sapi.World.LoadedEntities.Values.OfType<EntityMachine>()) m.PlayerLeft(player.PlayerUID);
            };

            if (config.SelfTestOnStart)
            {
                Mod.Logger.Notification("SelfTestOnStart is on: the self-test will run once the world is loaded.");
                new SelfTest(sapi, Mod.Logger).Schedule();
            }
        }

        /// <summary>
        /// The client decides itself whether a right-click pours fuel in or climbs in, so it needs the server's limit: with
        /// a lower one the server took the fuel while the player's own game put them in the seat.
        /// </summary>
        public override void StartClientSide(ICoreClientAPI capi)
        {
            base.StartClientSide(capi);
            capi.Event.LevelFinalize += () => Config.MinFuelTemperature = capi.World.Config.GetInt(MinFuelKey, Config.MinFuelTemperature);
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
