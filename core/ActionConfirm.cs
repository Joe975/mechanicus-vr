using System;

namespace MechanicusVr.Core
{
    // Trigger is a pointer. A/X confirms the action already being previewed.
    // Never promote a rejected press when the ray passes over another control.
    public static class ActionConfirm
    {
        internal const string Move = "GameContextBattleControlMe GameContextBattleConfirmMove";
        const string MoveGroup = "UI/Canvas/Shaker/HUDContainerBattle/HUDMoveValidation(Clone)";
        const string MoveButton = "/Pivot/BtnValidate";
        const string Use = "UI/Canvas/Shaker/Battle/UIBottomBar/SkillBarContainer/UISkills/Pivot/" +
            "SkillInfoContainer/PR_Skill_Infos(Clone)/Content/Stat_Use/BtnBackGame";
        const string Skill = "GameContextBattleControlSkill GameContextBattleSkill";
        const string Slot = "Canvas/UIArkMechanicus/ArkCustomization/PositionSlots-NEED_TO_BE_ACTIVE/Offset/ContainerSlots/Slot_";

        const string Canticle = "Canvas/UIArkMechanicus/ArkMission/PositionDeployment-NEED_TO_BE_ACTIVE/Offset/" +
            "WindowE/BG/Content/Canticles/CanticlesLayout/PR_CanticleSlot(Clone)";

        // The native secondary button clears fitted equipment or a selected
        // Canticle. Keep inventory, picker overlays and ordinary menus out.
        public static bool Unplug(string context, string target)
        {
            if (context == "GameContextArkMission GameContextArkMissionDeployment:panel")
                return target == Canticle+"[0]" || target == Canticle+"[1]" || target == Canticle+"[2]";
            return context == "GameContextArkCohortCustomize:panel" && target != null &&
                target.StartsWith(Slot,StringComparison.Ordinal) && target.Length > Slot.Length &&
                target.IndexOf('/', Slot.Length) == -1;
        }

        public static bool Allowed(string context, string target)
        {
            if (string.IsNullOrEmpty(context) || string.IsNullOrEmpty(target)) return false;
            if (context == Move)
            {
                if (!target.StartsWith(MoveGroup, StringComparison.Ordinal) ||
                    !target.EndsWith(MoveButton, StringComparison.Ordinal)) return false;
                // Probe.PathOf adds a sibling index for duplicate GameObjects.
                int start = MoveGroup.Length, end = target.Length - MoveButton.Length;
                if (end == start) return true;
                if (end - start < 3 || target[start] != '[' || target[end-1] != ']') return false;
                for (int i = start+1; i < end-1; i++)
                    if (target[i] < '0' || target[i] > '9') return false;
                return true;
            }
            if (context == "GameContextBattleControlSkillUse") return target == Use;
            if (target != "table" && target != "screen") return false;
            if (!context.StartsWith(Skill, StringComparison.Ordinal)) return false;
            return context.Length > Skill.Length && context.IndexOf(' ', Skill.Length) < 0 &&
                !context.Contains("Menu") && !context.Contains("Info") && !context.Contains("Dialog") &&
                !context.Contains("Tutorial") && !context.Contains("SkillBar") && !context.Contains(":");
        }
    }
}
