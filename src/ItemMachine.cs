using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace ModernMachinery
{
    /// <summary>
    /// The item form of a machine: right-click the ground to set the machine down (like the vanilla boat item).
    /// Fuel left in a machine that was picked up is kept on the item and goes back in when it is placed.
    /// </summary>
    public class ItemMachine : Item
    {
        public AssetLocation EntityCode => new AssetLocation(Attributes?["entityCode"].AsString() ?? Code.ToString());

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handHandling)
        {
            if (blockSel == null || !(byEntity is EntityPlayer ep)) return;
            IPlayer player = byEntity.World.PlayerByUid(ep.PlayerUID);
            if (!byEntity.World.Claims.TryAccess(player, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return;

            EntityProperties type = byEntity.World.GetEntityType(EntityCode);
            if (type == null)
            {
                byEntity.World.Logger.Error("Modern Machinery: no such entity {0}", EntityCode);
                return;
            }
            handHandling = EnumHandHandling.PreventDefaultAction;
            if (byEntity.World.Side != EnumAppSide.Server) return;

            Entity entity = byEntity.World.ClassRegistry.CreateEntity(type);
            if (entity == null) return;
            float fuel = slot.Itemstack.Attributes.GetFloat(EntityMachine.FuelKey);

            var face = blockSel.Face.Normali;
            entity.Pos.X = blockSel.Position.X + (blockSel.DidOffset ? 0 : face.X) + 0.5;
            entity.Pos.Y = blockSel.Position.Y + (blockSel.DidOffset ? 0 : face.Y);
            entity.Pos.Z = blockSel.Position.Z + (blockSel.DidOffset ? 0 : face.Z) + 0.5;
            entity.Pos.Yaw = byEntity.Pos.Yaw;
            entity.PositionBeforeFalling.Set(entity.Pos.X, entity.Pos.Y, entity.Pos.Z);
            entity.Attributes.SetString("origin", "playerplaced");
            entity.WatchedAttributes.SetString("createdByPlayername", player?.PlayerName);
            entity.WatchedAttributes.SetString("createdByPlayerUID", player?.PlayerUID);
            if (fuel > 0) entity.WatchedAttributes.SetFloat(EntityMachine.FuelKey, fuel);
            EntityMachine.LoadLooksFrom(slot.Itemstack, entity);

            if (player?.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                slot.TakeOut(1);
                slot.MarkDirty();
            }
            byEntity.World.SpawnEntity(entity);
            byEntity.World.Logger.Audit("{0} placed a {1} at {2}.", player?.PlayerName, EntityCode, entity.Pos.AsBlockPos);
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            return new[]
            {
                new WorldInteraction { ActionLangCode = "heldhelp-place", MouseButton = EnumMouseButton.Right }
            }.Append(base.GetHeldInteractionHelp(inSlot));
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            float fuel = inSlot.Itemstack?.Attributes.GetFloat(EntityMachine.FuelKey) ?? 0;
            if (fuel > 0) dsc.AppendLine(Lang.Get("modernmachinery:heldinfo-fuel", (int)fuel));
            string paint = inSlot.Itemstack?.Attributes.GetString(EntityMachine.PaintKey);
            string wood = inSlot.Itemstack?.Attributes.GetString(EntityMachine.WoodKey);
            string style = inSlot.Itemstack?.Attributes.GetString(EntityMachine.StyleKey);
            if (paint != null || wood != null || style != null)
            {
                dsc.AppendLine(Lang.Get("modernmachinery:heldinfo-looks", EntityMachine.PaintName(paint ?? EntityMachine.DefaultPaint),
                    EntityMachine.WoodName(wood ?? EntityMachine.DefaultWood), EntityMachine.StyleName(style ?? EntityMachine.DefaultStyle)));
            }
        }
    }
}
