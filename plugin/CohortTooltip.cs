using System;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly ConfigEntry<bool> fitEquipment;
        readonly ConfigEntry<float> equipmentGap;
        readonly Vector3[] equipmentCorners = new Vector3[4];
        RectTransform tooltip;
        Vector2 originalPosition, placedPosition;
        bool movedTooltip;
        int checkedTooltip = -1;
        string tooltipError;

        void RestoreTooltip()
        {
            // A pooled card can have been laid out again by its game script.
            if (tooltip && movedTooltip && tooltip.anchoredPosition == placedPosition)
                tooltip.anchoredPosition = originalPosition;
            movedTooltip = false;
            tooltip = null;
        }

        RectTransform HoveredEquipment()
        {
            var es = EventSystem.current;
            if (!es || !es.isActiveAndEnabled) return null;
            var pos = UnityEngine.Input.mousePosition;
            var hits = raycasts.Query(es,pos.x,pos.y,reuseRaycastData.Value);
            if (hits.Count == 0 || !hits[0].gameObject || !(hits[0].module is GraphicRaycaster)) return null;
            for (var t=hits[0].gameObject.transform; t; t=t.parent)
            {
                if (t.name != "PR_Blueprint(Clone)" && t.name != "PR_Equipment(Clone)") continue;
                var info = t.Find("PR_Equipment_Infos(Clone)") as RectTransform;
                if (!info || !info.gameObject.activeInHierarchy) return null;
                if (info == tooltip) return tooltip;
                const string root = "Canvas/UIArkMechanicus/ArkCustomization/";
                string path = Probe.PathOf(t);
                if (path.StartsWith(root+"PositionStorage-NEED_TO_BE_ACTIVE/",StringComparison.Ordinal) ||
                    path.StartsWith(root+"PositionSlots-NEED_TO_BE_ACTIVE/",StringComparison.Ordinal))
                    return info;
                return null;
            }
            return null;
        }

        GuideRect ToolBounds(RectTransform rect,Camera camera)
        {
            rect.GetWorldCorners(equipmentCorners);
            var lo = RectTransformUtility.WorldToScreenPoint(camera,equipmentCorners[0]);
            var hi = RectTransformUtility.WorldToScreenPoint(camera,equipmentCorners[2]);
            return new GuideRect(lo.x,Screen.height-hi.y,hi.x-lo.x,hi.y-lo.y);
        }

        void FitEquipment()
        {
            if (checkedTooltip == Time.frameCount) return;
            checkedTooltip = Time.frameCount;
            try
            {
                var info = active && placed && !Table && fitEquipment.Value &&
                    plugin.Build == GameBuild.Steam14431362 &&
                    plugin.LiveContext == "GameContextArkCohortCustomize" ? HoveredEquipment() : null;
                if (info != tooltip) RestoreTooltip();
                if (!info) return;
                bool first = !tooltip;
                tooltip = info;
                var item = info.parent as RectTransform;
                var content = info.Find("Content") as RectTransform;
                var canvas = info.GetComponentInParent<Canvas>();
                if (!item || !content || !canvas || !canvas.isActiveAndEnabled) return;
                var root = canvas.rootCanvas;
                if (!root || root.renderMode == RenderMode.WorldSpace || root.targetDisplay != 0) return;
                var camera = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
                if (root.renderMode != RenderMode.ScreenSpaceOverlay && (!camera || camera.targetTexture)) return;
                var slot = ToolBounds(item,camera);
                var box = ToolBounds(content,camera);
                var fit = CohortFit.Fit(box,slot,Screen.width,Screen.height,equipmentGap.Value*Screen.height/720f);
                if (movedTooltip && info.anchoredPosition != placedPosition) movedTooltip = false;
                bool move = !Mathf.Approximately(fit.X,box.X) || !Mathf.Approximately(fit.Y,box.Y);
                if (move)
                {
                    var from = new Vector2(box.X,Screen.height-box.Y);
                    var to = new Vector2(fit.X,Screen.height-fit.Y);
                    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(item,from,camera,out var a) ||
                        !RectTransformUtility.ScreenPointToLocalPointInRectangle(item,to,camera,out var b)) return;
                    if (!movedTooltip) originalPosition = info.anchoredPosition;
                    info.anchoredPosition += b-a;
                    placedPosition = info.anchoredPosition;
                    movedTooltip = true;
                }
                if ((first || move) && plugin.RunDir != null)
                    plugin.Records.Write(new JsonLine().Str("kind","cohort-tooltip").Int("id",info.GetInstanceID())
                        .Num("slotX",slot.CenterX).Num("slotY",slot.CenterY).Num("x",box.X).Num("y",box.Y)
                        .Num("width",box.W).Num("height",box.H).Num("toX",fit.X).Num("toY",fit.Y));
            }
            catch (Exception e)
            {
                RestoreTooltip();
                if (tooltipError != e.Message) plugin.Log.LogWarning("Equipment hint unavailable: "+e.Message);
                tooltipError = e.Message;
            }
        }
    }
}
