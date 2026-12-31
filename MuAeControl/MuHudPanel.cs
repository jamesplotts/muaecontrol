using System.Collections.Generic;
using System.Reflection;
using Game.Messages;
using HarmonyLib;
using Model;
using Model.AI;
using TMPro;
using UI;
using UI.EngineControls;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.UI;

namespace MuAeControl
{
    /// <summary>
    /// Adds "MU Slave" to the Selected Loco HUD mode dropdown and replaces the right-hand
    /// control sliders with a "Select Master Unit" button + MU Master name label while slaved.
    /// </summary>
    internal sealed class MuHudPanel : MonoBehaviour
    {
        internal const int MuSlaveDropdownIndex = 4;
        private const string MuSlaveOptionText = "MU Slave";

        private static readonly FieldInfo ModeDropdownField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "modeDropdown");
        private static readonly FieldInfo ModeTooltipField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "modeDropdownTooltipProvider");
        private static readonly FieldInfo OptionsDropdownField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "optionsDropdown");
        private static readonly FieldInfo ManualControlsField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "manualControls");
        private static readonly FieldInfo ControlSetsField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "_controlSets");
        private static readonly FieldInfo ControlsRootField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "controls");
        private static readonly FieldInfo NameLabelField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "nameLabel");
        private static readonly FieldInfo InfoALabelField =
            AccessTools.Field(typeof(LocomotiveControlsUIAdapter), "infoALabel");
        private static readonly MethodInfo UpdateSelectedControlSetMethod =
            AccessTools.Method(typeof(LocomotiveControlsUIAdapter), "UpdateSelectedControlSet", System.Type.EmptyTypes);

        private static readonly HashSet<LocomotiveControlsUIAdapter> ActiveAdapters =
            new HashSet<LocomotiveControlsUIAdapter>();

        private Button _selectMasterButton;
        private TMP_Text _masterNameLabel;

        internal static void RegisterAdapter(LocomotiveControlsUIAdapter adapter)
        {
            if (adapter != null)
                ActiveAdapters.Add(adapter);
        }

        internal static void UnregisterAdapter(LocomotiveControlsUIAdapter adapter)
        {
            if (adapter != null)
                ActiveAdapters.Remove(adapter);
        }

        internal static void RefreshAllAdapters()
        {
            if (ActiveAdapters.Count == 0)
                return;

            var list = new List<LocomotiveControlsUIAdapter>(ActiveAdapters);
            foreach (LocomotiveControlsUIAdapter adapter in list)
            {
                if (adapter == null)
                {
                    ActiveAdapters.Remove(adapter);
                    continue;
                }
                if (adapter.isActiveAndEnabled && TrainController.Shared?.SelectedLocomotive != null)
                {
                    UpdateSelectedControlSetMethod?.Invoke(adapter, null);
                }
            }
        }

        internal static void RefreshAdapter(LocomotiveControlsUIAdapter adapter)
        {
            if (adapter != null && adapter.isActiveAndEnabled && TrainController.Shared?.SelectedLocomotive != null)
            {
                UpdateSelectedControlSetMethod?.Invoke(adapter, null);
            }
        }

        internal static void ApplyToAdapter(LocomotiveControlsUIAdapter adapter)
        {
            if (adapter == null)
                return;

            BaseLocomotive loco = TrainController.Shared?.SelectedLocomotive;
            if (loco == null)
                return;

            TMP_Dropdown modeDropdown = ModeDropdownField?.GetValue(adapter) as TMP_Dropdown;
            if (modeDropdown == null)
                return;

            MuRole role = MuState.GetRole(loco);
            bool isSlave = role == MuRole.Slave;
            bool isMaster = role == MuRole.Master;
            BaseLocomotive otherMaster = MuState.FindMasterInConsist(loco, exclude: loco);
            bool showSlaveOption = isSlave || (!isMaster && otherMaster != null);

            SyncDropdownOptions(modeDropdown, showSlaveOption);

            MuHudPanel panel = GetOrCreatePanel(adapter);
            if (panel == null)
                return;

            if (!isSlave)
            {
                if (panel.gameObject.activeSelf)
                    panel.gameObject.SetActive(false);
                return;
            }

            // Hide all vanilla control sets (Manual, Simplified, AE Road, AE Yard, AE Waypoint).
            if (ControlSetsField?.GetValue(adapter) is List<EngineControlSetBase> controlSets)
            {
                foreach (EngineControlSetBase set in controlSets)
                {
                    if (set != null)
                        set.gameObject.SetActive(false);
                }
            }

            panel.gameObject.SetActive(true);
            panel.UpdateMasterInfo(otherMaster);

            modeDropdown.SetValueWithoutNotify(MuSlaveDropdownIndex);
            modeDropdown.interactable = true;

            if (ModeTooltipField?.GetValue(adapter) is UITooltipProvider tooltip)
            {
                tooltip.TooltipInfo = new TooltipInfo(
                    "Control Mode",
                    "Controlled by MU Master. Switch modes to disable MU Slave.");
            }

            if (OptionsDropdownField?.GetValue(adapter) is DropdownMenu optionsDropdown)
            {
                optionsDropdown.interactable = false;
            }
        }

        private static void SyncDropdownOptions(TMP_Dropdown dropdown, bool includeSlave)
        {
            bool hasSlave = dropdown.options.Count > MuSlaveDropdownIndex;
            if (includeSlave && !hasSlave)
            {
                dropdown.options.Add(new TMP_Dropdown.OptionData(MuSlaveOptionText));
            }
            else if (!includeSlave && hasSlave)
            {
                dropdown.options.RemoveRange(MuSlaveDropdownIndex, dropdown.options.Count - MuSlaveDropdownIndex);
                if (dropdown.value >= dropdown.options.Count)
                    dropdown.SetValueWithoutNotify(0);
            }
            dropdown.RefreshShownValue();
        }

        private static MuHudPanel GetOrCreatePanel(LocomotiveControlsUIAdapter adapter)
        {
            EngineControlSetBase manual = ManualControlsField?.GetValue(adapter) as EngineControlSetBase;
            if (manual == null || manual.transform.parent == null)
                return null;

            Transform parent = manual.transform.parent;
            Transform existing = parent.Find("MuAeControlSlavePanel");
            if (existing != null)
                return existing.GetComponent<MuHudPanel>();

            var panelGo = new GameObject("MuAeControlSlavePanel", typeof(RectTransform));
            panelGo.transform.SetParent(parent, worldPositionStays: false);

            // Match the RectTransform & LayoutElement of manualControls so it sits in the exact same area.
            RectTransform manualRect = manual.GetComponent<RectTransform>();
            RectTransform panelRect = panelGo.GetComponent<RectTransform>();
            if (manualRect != null)
            {
                panelRect.anchorMin = manualRect.anchorMin;
                panelRect.anchorMax = manualRect.anchorMax;
                panelRect.pivot = manualRect.pivot;
                panelRect.anchoredPosition = manualRect.anchoredPosition;
                panelRect.sizeDelta = manualRect.sizeDelta;
                panelRect.offsetMin = manualRect.offsetMin;
                panelRect.offsetMax = manualRect.offsetMax;
            }

            LayoutElement manualLayout = manual.GetComponent<LayoutElement>();
            if (manualLayout != null)
            {
                LayoutElement layout = panelGo.AddComponent<LayoutElement>();
                layout.minWidth = manualLayout.minWidth;
                layout.minHeight = manualLayout.minHeight;
                layout.preferredWidth = manualLayout.preferredWidth;
                layout.preferredHeight = manualLayout.preferredHeight;
                layout.flexibleWidth = manualLayout.flexibleWidth;
                layout.flexibleHeight = manualLayout.flexibleHeight;
            }

            VerticalLayoutGroup vlg = panelGo.AddComponent<VerticalLayoutGroup>();
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.childControlWidth = false;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;

            // Borrow native styling from existing HUD elements.
            TMP_Text nameTemplate = NameLabelField?.GetValue(adapter) as TMP_Text;
            TMP_Text infoTemplate = InfoALabelField?.GetValue(adapter) as TMP_Text;
            RectTransform controlsRoot = ControlsRootField?.GetValue(adapter) as RectTransform;
            Button templateButton = controlsRoot != null ? controlsRoot.GetComponentInChildren<Button>(true) : null;

            // 1. "Select Master Unit" button
            var btnGo = new GameObject("SelectMasterButton", typeof(RectTransform), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(panelGo.transform, worldPositionStays: false);
            RectTransform btnRect = btnGo.GetComponent<RectTransform>();
            btnRect.sizeDelta = new Vector2(180f, 30f);

            Image btnImg = btnGo.GetComponent<Image>();
            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = btnImg;

            if (templateButton != null)
            {
                if (templateButton.image != null)
                {
                    btnImg.sprite = templateButton.image.sprite;
                    btnImg.type = templateButton.image.type;
                    btnImg.pixelsPerUnitMultiplier = templateButton.image.pixelsPerUnitMultiplier;
                    btnImg.color = templateButton.image.color;
                }
                else
                {
                    btnImg.color = new Color(0.24f, 0.22f, 0.18f, 0.95f);
                }
                btn.transition = templateButton.transition;
                btn.colors = templateButton.colors;
            }
            else
            {
                btnImg.color = new Color(0.24f, 0.22f, 0.18f, 0.95f);
            }

            var btnTextGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            btnTextGo.transform.SetParent(btnGo.transform, worldPositionStays: false);
            RectTransform btnTextRect = btnTextGo.GetComponent<RectTransform>();
            btnTextRect.anchorMin = Vector2.zero;
            btnTextRect.anchorMax = Vector2.one;
            btnTextRect.offsetMin = new Vector2(6f, 2f);
            btnTextRect.offsetMax = new Vector2(-6f, -2f);

            TextMeshProUGUI btnText = btnTextGo.GetComponent<TextMeshProUGUI>();
            CopyFont(btnText, infoTemplate ?? nameTemplate);
            btnText.text = "Select Master Unit";
            btnText.fontSize = 14f;
            btnText.alignment = TextAlignmentOptions.Center;
            btnText.color = Color.white;
            btnText.textWrappingMode = TextWrappingModes.NoWrap;

            // 2. MU Master name label below the button
            var masterLabelGo = new GameObject("MasterNameLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
            masterLabelGo.transform.SetParent(panelGo.transform, worldPositionStays: false);
            RectTransform masterLabelRect = masterLabelGo.GetComponent<RectTransform>();
            masterLabelRect.sizeDelta = new Vector2(220f, 22f);

            TextMeshProUGUI masterLabel = masterLabelGo.GetComponent<TextMeshProUGUI>();
            CopyFont(masterLabel, nameTemplate ?? infoTemplate);
            masterLabel.text = string.Empty;
            masterLabel.fontSize = 14f;
            masterLabel.alignment = TextAlignmentOptions.Center;
            masterLabel.color = new Color(0.92f, 0.89f, 0.82f, 1f);
            masterLabel.textWrappingMode = TextWrappingModes.NoWrap;
            masterLabel.overflowMode = TextOverflowModes.Ellipsis;

            MuHudPanel hudPanel = panelGo.AddComponent<MuHudPanel>();
            hudPanel._selectMasterButton = btn;
            hudPanel._masterNameLabel = masterLabel;

            btn.onClick.AddListener(hudPanel.OnSelectMasterClicked);

            panelGo.SetActive(false);
            return hudPanel;
        }

        private static void CopyFont(TMP_Text target, TMP_Text source)
        {
            if (target == null || source == null)
                return;
            target.font = source.font;
            target.fontSharedMaterial = source.fontSharedMaterial;
        }

        private void UpdateMasterInfo(BaseLocomotive master)
        {
            if (_masterNameLabel != null)
                _masterNameLabel.text = master != null ? master.DisplayName : "No Master Unit";
            if (_selectMasterButton != null)
                _selectMasterButton.interactable = master != null;
        }

        private void OnSelectMasterClicked()
        {
            BaseLocomotive loco = TrainController.Shared?.SelectedLocomotive;
            if (loco == null)
                return;

            BaseLocomotive master = MuState.FindMasterInConsist(loco, exclude: loco);
            if (master != null)
                TrainController.Shared.SelectedCar = master;
        }
    }
}
