using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace Vintagestory.GameContent;

public class EntityElevatorSeat : EntityRideableSeat
{
	public string? actionAnim;

	public override EnumMountAngleMode AngleMode => EnumMountAngleMode.Unaffected;

	private Dictionary<string, string> animations => (Entity as EntityElevator).MountAnimations;

	public override AnimationMetaData SuggestedAnimation
	{
		get
		{
			if (actionAnim == null)
			{
				return null;
			}
			Entity passenger = Passenger;
			AnimationMetaData value = default;
			if (passenger != null && passenger.Properties?.Client.AnimationsByMetaCode?.TryGetValue(actionAnim, out value) == true)
			{
				return value;
			}
			return null;
		}
	}

	public EntityElevatorSeat(IMountable mountablesupplier, string seatId, SeatConfig config)
		: base(mountablesupplier, seatId, config)
	{
		RideableClassName = "elevator";
	}

	public override bool CanUnmount(EntityAgent entityAgent)
	{
		if (Entity is EntityElevator { IsMoving: not false })
		{
			return false;
		}
		return true;
	}

	public override bool CanMount(EntityAgent entityAgent)
	{
		if (Entity is EntityElevator { IsMoving: not false })
		{
			return false;
		}
		return base.CanMount(entityAgent);
	}

	public override void DidMount(EntityAgent entityAgent)
	{
		base.DidMount(entityAgent);
		entityAgent.AnimManager.StartAnimation(animations["idle"]);
	}

	public override void DidUnmount(EntityAgent entityAgent)
	{
		if (Passenger != null)
		{
			Passenger.AnimManager?.StopAnimation(animations["idle"]);
		}
		base.DidUnmount(entityAgent);
	}

	protected override void tryTeleportToFreeLocation()
	{
		Passenger?.TeleportTo(Passenger.Pos.Add(0.0, 0.2, 0.0));
	}
}
