using System.Collections.Generic;
using System.Linq;
using Helpers;
using Model;
using UI.Builder;

namespace MuAeControl
{
    internal static class MuInspectorTab
    {
        private const string OptionDisabled = "MU Control Disabled";
        private const string OptionMaster = "Master Unit";
        private const string OptionSlave = "Slave Unit";

        internal static void Populate(UIPanelBuilder builder, DieselLocomotive diesel)
        {
            if (diesel == null)
                return;

            // Rebuild this tab automatically whenever any coupled diesel's MU role changes.
            List<DieselLocomotive> coupledDiesels = MuState.GetCoupledDiesels(diesel);
            foreach (DieselLocomotive d in coupledDiesels)
            {
                if (d != null && d.KeyValueObject != null)
                {
                    builder.RebuildOnPropertyChange(
                        new KeyValueProperties(d.KeyValueObject, MuState.PropsPrefix),
                        MuState.RoleKey);
                }
            }

            MuRole currentRole = MuState.GetRole(diesel);
            DieselLocomotive otherMaster = MuState.FindMasterInConsist(diesel, exclude: diesel);
            DieselLocomotive activeMaster = currentRole == MuRole.Master ? diesel : otherMaster;

            // Build dropdown options according to rules:
            // - Master cannot be set to Slave.
            // - Slave is only available when another Diesel in the consist is Master.
            var options = new List<string> { OptionDisabled, OptionMaster };
            var roles = new List<MuRole> { MuRole.Disabled, MuRole.Master };

            bool allowSlave = currentRole != MuRole.Master && otherMaster != null;
            if (allowSlave)
            {
                options.Add(OptionSlave);
                roles.Add(MuRole.Slave);
            }

            int selectedIndex = roles.IndexOf(currentRole);
            if (selectedIndex < 0)
                selectedIndex = 0;

            builder.AddField("MU Mode", builder.AddDropdown(options, selectedIndex, index =>
            {
                if (index < 0 || index >= roles.Count)
                    return;

                MuRole chosen = roles[index];
                if (chosen != MuState.GetRole(diesel))
                {
                    MuState.SetRole(diesel, chosen);
                    builder.Rebuild();
                }
            }));

            // Consist summary
            string masterText = activeMaster == null
                ? "None"
                : activeMaster == diesel
                    ? $"{activeMaster.DisplayName} (This unit)"
                    : activeMaster.DisplayName;
            builder.AddField("Master Unit", masterText);

            List<DieselLocomotive> slaves = MuState.FindSlavesInConsist(diesel);
            string slavesText = slaves.Count == 0
                ? "None"
                : string.Join(", ", slaves.Select(s => s.DisplayName));
            builder.AddField("Slave Units", slavesText);

            builder.Spacer(6f);

            // Contextual hint
            if (currentRole == MuRole.Master)
            {
                builder.AddLabel("This unit controls all Slave diesels in the train (including DPU). Set Auto Engineer orders on this unit.");
            }
            else if (currentRole == MuRole.Slave && activeMaster != null)
            {
                builder.AddLabel($"Slaved to {activeMaster.DisplayName}. Throttle, reverser, and independent brakes follow the Master.");
            }
            else if (otherMaster != null)
            {
                builder.AddLabel($"Select Slave Unit to link to {otherMaster.DisplayName}, or Master Unit to take over as Master.");
            }
            else
            {
                builder.AddLabel("Set one diesel in the train to Master Unit to enable Slave selection on other coupled diesels.");
            }

            builder.AddExpandingVerticalSpacer();
        }
    }
}
