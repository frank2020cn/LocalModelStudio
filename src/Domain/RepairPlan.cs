using System.Collections.Generic;

namespace LocalModelStudio.Domain
{
    internal enum RepairRisk
    {
        Safe,
        ConfirmationRequired,
        AdministratorRequired,
        ManualOnly
    }

    internal sealed class RepairAction
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public RepairRisk Risk { get; set; }
        public bool IsRequired { get; set; }
        public bool CanAutomate { get; set; }
    }

    internal sealed class RepairPlan
    {
        public List<RepairAction> Actions { get; private set; }
        public RepairPlan() { Actions = new List<RepairAction>(); }
    }
}
