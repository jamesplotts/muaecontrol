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

        internal static void Populate(UIPanelBuilder builder, BaseLocomotive loco)
        {
            if (loco == null)
                return;

            // Rebuild this tab automatically whenever any coupled locomotive's MU role changes.
            List<BaseLocomotive> coupledLocos = MuState.GetCoupledLocomotives(loco);
            foreach (BaseLocomotive other in coupledLocos)
            {
                if (other != null && other.KeyValueObject != null)
                {
                    builder.RebuildOnPropertyChange(
                        new KeyValueProperties(other.KeyValueObject, MuState.PropsPrefix),
                        MuState.RoleKey);
                }
            }

            MuRole currentRole = MuState.GetRole(loco);
            BaseLocomotive otherMaster = MuState.FindMasterInConsist(loco, exclude: loco);
            BaseLocomotive activeMaster = currentRole == MuRole.Master ? loco : otherMaster;

            // Build dropdown options according to rules:
            // - Master cannot be set to Slave.
            // - Slave is only available when another locomotive in the consist is Master.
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
                if (chosen != MuState.GetRole(loco))
                {
                    MuState.SetRole(loco, chosen);
                    builder.Rebuild();
                }
            }));

            // Consist summary
            string masterText = activeMaster == null
                ? "None"
                : activeMaster == loco
                    ? $"{activeMaster.DisplayName} (This unit)"
                    : activeMaster.DisplayName;
            builder.AddField("Master Unit", masterText);

            List<BaseLocomotive> slaves = MuState.FindSlavesInConsist(loco);
            string slavesText = slaves.Count == 0
                ? "None"
                : string.Join(", ", slaves.Select(s => s.DisplayName));
            builder.AddField("Slave Units", slavesText);

            builder.Spacer(6f);

            // Contextual hint
            if (currentRole == MuRole.Master)
            {
                builder.AddLabel("This unit controls all Slave locomotives in the train (including DPU). Set Auto Engineer orders on this unit.");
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
                builder.AddLabel("Set one locomotive in the train to Master Unit to enable Slave selection on other coupled locomotives.");
            }

            builder.AddExpandingVerticalSpacer();
        }
    }
}
