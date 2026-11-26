namespace FleetSurvival.Core
{
    public sealed class InspectShipCommand
    {
        public InstanceId TargetId { get; }

        public InspectShipCommand(InstanceId targetId)
        {
            targetId.RequireValid(nameof(targetId));
            TargetId = targetId;
        }
    }

    public sealed class ShipCreatedEvent
    {
        public InstanceId ShipId { get; }
        public DefinitionId HullId { get; }

        public ShipCreatedEvent(ShipSnapshot createdShip)
        {
            createdShip.Id.RequireValid(nameof(createdShip));
            ShipId = createdShip.Id;
            HullId = createdShip.HullId;
        }
    }
}
