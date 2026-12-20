using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MechanicusVr
{
    internal sealed class UiRaycastQuery : RaycastQuery<EventSystem, PointerEventData, RaycastResult>
    {
        protected override PointerEventData Create(EventSystem system) => new PointerEventData(system);

        protected override bool TryReset(PointerEventData data)
        {
            // In 2017.4 Reset only clears used. Setting pointerPress also
            // changes lastPress, which has no public setter. Discard either
            // reference (including destroyed Unity objects) or foreign hover state.
            if (!ReferenceEquals(data.pointerPress, null) || !ReferenceEquals(data.lastPress, null) ||
                data.hovered == null || data.hovered.Count != 0) return false;

            data.Reset();
            data.pointerEnter = data.rawPointerPress = data.pointerDrag = null;
            data.pointerCurrentRaycast = data.pointerPressRaycast = default;
            data.eligibleForClick = false;
            data.pointerId = -1;
            data.delta = data.pressPosition = data.scrollDelta = Vector2.zero;
#pragma warning disable 0618 // Legacy 2017 fields are independent of the two raycast results.
            data.worldPosition = data.worldNormal = Vector3.zero;
#pragma warning restore 0618
            data.clickTime = 0;
            data.clickCount = 0;
            data.useDragThreshold = true;
            data.dragging = false;
            data.button = PointerEventData.InputButton.Left;
            return true;
        }

        protected override void Cast(EventSystem system, PointerEventData data, float x, float y,
            List<RaycastResult> results)
        {
            data.position = new Vector2(x, y);
            system.RaycastAll(data, results);
        }
    }
}
