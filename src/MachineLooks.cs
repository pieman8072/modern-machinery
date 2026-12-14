using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ModernMachinery
{
    /// <summary>
    /// Paint colour and wood type of a machine (1.6.0). Stored in WatchedAttributes, so every client sees them; the
    /// renderer asks GetTextureSource for "paint" / "wood" and gets the machine's own choice from the entity atlas
    /// (all variants are declared as client textures "paint-{colour}" / "wood-{wood}" by gen_assets.py).
    /// Right-click with a liquid container of vanilla dye repaints (1 litre); right-click with 2 planks changes the wood.
    /// </summary>
    public partial class EntityMachine
    {
        public const string PaintKey = "mmPaint";
        public const string WoodKey = "mmWood";
        public const string StyleKey = "mmStyle";
        public const string DefaultStyle = "pixel";
        /// <summary>"pixel" = our pixel art, "real" = the user's Amuse textures (client textures real-*).</summary>
        public static readonly string[] Styles = { "pixel", "real" };
        public const int PacketCycleStyle = 9003;
        public const string DefaultPaint = "yellow";
        public const string DefaultWood = "oak";
        public const float DyeLitresPerCoat = 1f;
        public const int PlanksPerChange = 2;

        /// <summary>The vanilla dye colours (game:dye-{color}); each has a paint texture.</summary>
        public static readonly string[] PaintColors =
            { "yellow", "orange", "red", "green", "blue", "purple", "pink", "white", "gray", "black", "woad" };

        /// <summary>Woods with a plank texture block/wood/planks/{wood}1.</summary>
        public static readonly string[] WoodTypes =
            { "oak", "acacia", "aged", "baldcypress", "birch", "ebony", "kapok", "larch", "maple", "pine",
              "purpleheart", "redwood", "walnut" };

        public string PaintColor => WatchedAttributes.GetString(PaintKey, DefaultPaint);
        public string WoodType => WatchedAttributes.GetString(WoodKey, DefaultWood);
        public string Style => WatchedAttributes.GetString(StyleKey, DefaultStyle);
        public static string StyleName(string style) => Lang.Get($"modernmachinery:look-{style}");

        /// <summary>Switch to the next look (server).</summary>
        public void CycleStyle()
        {
            int i = Array.IndexOf(Styles, Style);
            WatchedAttributes.SetString(StyleKey, Styles[(i + 1) % Styles.Length]);
        }

        public static string PaintName(string color) => Lang.Get($"modernmachinery:paint-{color}");
        public static string WoodName(string wood) => Lang.Get($"modernmachinery:wood-{wood}");

        private void InitLooks()
        {
            if (Api.Side != EnumAppSide.Client) return;
            WatchedAttributes.RegisterModifiedListener(PaintKey, MarkShapeModified);
            WatchedAttributes.RegisterModifiedListener(WoodKey, MarkShapeModified);
            WatchedAttributes.RegisterModifiedListener(StyleKey, MarkShapeModified);
        }

        public override ITexPositionSource GetTextureSource()
        {
            ITexPositionSource inner = base.GetTextureSource();
            if (inner == null) return null;
            string paint = PaintColor, wood = WoodType, style = Style;
            if (paint == DefaultPaint && wood == DefaultWood && style == DefaultStyle) return inner;
            return new MachineTextureSource(inner, paint, wood, style == "real");
        }

        // ------------------------------------------------------------------ what's in the hand

        /// <summary>Dye colour in a liquid container stack (bucket, jug...), or null. litres = how much dye is in it.</summary>
        public static string DyeIn(ItemStack stack, out float litres)
        {
            litres = 0;
            if (stack?.Collectible is not BlockLiquidContainerBase container) return null;
            ItemStack content = container.GetContent(stack);
            if (content?.Collectible?.Code == null) return null;
            AssetLocation code = content.Collectible.Code;
            if (code.Domain != "game" || !code.Path.StartsWith("dye-")) return null;
            string color = code.Path.Substring(4);
            if (!PaintColors.Contains(color)) return null;
            float perLitre = BlockLiquidContainerBase.GetContainableProps(content)?.ItemsPerLitre ?? 100f;
            litres = content.StackSize / perLitre;
            return color;
        }

        /// <summary>Wood type of a plank item (game:plank-{wood}), or null.</summary>
        public static string PlankWood(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null || code.Domain != "game" || !code.Path.StartsWith("plank-")) return null;
            string wood = stack.Collectible.Variant?["wood"] ?? code.Path.Substring(6);
            return WoodTypes.Contains(wood) ? wood : null;
        }

        // ------------------------------------------------------------------ actions (server)

        /// <summary>Repaint with the dye in the held container. Returns false when nothing was done (and tells why).</summary>
        public bool Repaint(EntityAgent byEntity, ItemSlot slot, IPlayer player)
        {
            string color = DyeIn(slot.Itemstack, out float litres);
            if (color == null) return false;
            if (color == PaintColor)
            {
                Tell(player, "alreadypainted", Lang.Get("modernmachinery:alreadypainted", PaintName(color)));
                return false;
            }
            if (litres + 0.001f < DyeLitresPerCoat)
            {
                Tell(player, "needdye", Lang.Get("modernmachinery:needdye"));
                return false;
            }
            bool creative = player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;
            if (!creative)
            {
                var container = (BlockLiquidContainerBase)slot.Itemstack.Collectible;
                ItemStack content = container.GetContent(slot.Itemstack);
                float perLitre = BlockLiquidContainerBase.GetContainableProps(content)?.ItemsPerLitre ?? 100f;
                int items = (int)Math.Round(DyeLitresPerCoat * perLitre);
                container.SplitStackAndPerformAction(byEntity, slot, s =>
                {
                    container.TryTakeContent(s, items);
                    return items;
                });
                slot.MarkDirty();
            }
            WatchedAttributes.SetString(PaintKey, color);
            World.PlaySoundAt(new AssetLocation("game:sounds/effect/water-pour"), this, null, true, 16);
            Inform(player, Lang.Get("modernmachinery:repainted", PaintName(color)));
            return true;
        }

        /// <summary>Change the wooden parts to the held plank's wood.</summary>
        public bool ChangeWood(ItemSlot slot, IPlayer player)
        {
            string wood = PlankWood(slot.Itemstack);
            if (wood == null) return false;
            if (wood == WoodType)
            {
                Tell(player, "alreadywood", Lang.Get("modernmachinery:alreadywood", WoodName(wood)));
                return false;
            }
            bool creative = player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;
            if (!creative)
            {
                if (slot.StackSize < PlanksPerChange)
                {
                    Tell(player, "needplanks", Lang.Get("modernmachinery:needplanks"));
                    return false;
                }
                slot.TakeOut(PlanksPerChange);
                slot.MarkDirty();
            }
            WatchedAttributes.SetString(WoodKey, wood);
            World.PlaySoundAt(new AssetLocation("game:sounds/block/planks"), this, null, true, 16);
            Inform(player, Lang.Get("modernmachinery:rewooded", WoodName(wood)));
            return true;
        }

        /// <summary>Copy the looks onto a picked-up machine item (only when not the defaults, so plain ones still stack).</summary>
        public void SaveLooksTo(ItemStack stack)
        {
            if (PaintColor != DefaultPaint) stack.Attributes.SetString(PaintKey, PaintColor);
            if (WoodType != DefaultWood) stack.Attributes.SetString(WoodKey, WoodType);
            if (Style != DefaultStyle) stack.Attributes.SetString(StyleKey, Style);
        }

        /// <summary>Give a placed machine the looks stored on its item.</summary>
        public static void LoadLooksFrom(ItemStack stack, Vintagestory.API.Common.Entities.Entity entity)
        {
            string paint = stack?.Attributes.GetString(PaintKey);
            string wood = stack?.Attributes.GetString(WoodKey);
            if (paint != null && PaintColors.Contains(paint)) entity.WatchedAttributes.SetString(PaintKey, paint);
            if (wood != null && WoodTypes.Contains(wood)) entity.WatchedAttributes.SetString(WoodKey, wood);
            string style = stack?.Attributes.GetString(StyleKey);
            if (style != null && Styles.Contains(style)) entity.WatchedAttributes.SetString(StyleKey, style);
        }

        public string LooksInfoText() => Lang.Get("modernmachinery:info-looks", PaintName(PaintColor), WoodName(WoodType), StyleName(Style));
    }

    /// <summary>The entity's texture source, with "paint" and "wood" swapped for this machine's variants.</summary>
    public class MachineTextureSource : ITexPositionSource
    {
        private readonly ITexPositionSource inner;
        private readonly string paintKey, woodKey;
        private readonly bool real;

        public MachineTextureSource(ITexPositionSource inner, string paint, string wood, bool real)
        {
            this.inner = inner;
            this.real = real;
            paintKey = real ? "real-paint-" + paint : paint == EntityMachine.DefaultPaint ? null : "paint-" + paint;
            woodKey = wood == EntityMachine.DefaultWood ? null : "wood-" + wood;
        }

        public TextureAtlasPosition this[string textureCode]
        {
            get
            {
                if (textureCode == "paint" && paintKey != null) return inner[paintKey] ?? inner[textureCode];
                if (textureCode == "wood" && woodKey != null) return inner[woodKey] ?? inner[textureCode];
                if (real && (textureCode == "steel" || textureCode == "rubber" || textureCode == "rust"))
                    return inner["real-" + textureCode] ?? inner[textureCode];
                return inner[textureCode];
            }
        }

        public Size2i AtlasSize => inner.AtlasSize;
    }
}
