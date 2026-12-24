using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// A small parchment tip over an element while it's hovered, drawn at the document root so clipping parents
/// (the duty board's depth strip, scroll views) can't cut it. Text lives in the target's userData; set it again on refresh.
/// </summary>
public static class HoverTip
{
    private static Label tip;
    private static readonly Color Ink = new Color32(74, 50, 32, 255), Paper = new Color32(247, 238, 216, 255), Warn = new Color32(168, 50, 42, 255);

    public static void Set(VisualElement target, string text, bool good = false)
    {
        target.userData = text;
        target.EnableInClassList("hover-tip--good", good);
        target.pickingMode = PickingMode.Position;   // pointer events still bubble to the row / tab under it
        if (target.ClassListContains("hover-tip-target")) return;
        target.AddToClassList("hover-tip-target");
        target.RegisterCallback<PointerEnterEvent>(_ => Show(target));
        target.RegisterCallback<PointerLeaveEvent>(_ => Hide());
        target.RegisterCallback<DetachFromPanelEvent>(_ => Hide());
    }

    private static void Show(VisualElement target)
    {
        if (target.userData is not string text || string.IsNullOrEmpty(text) || target.panel == null) return;
        var root = target;
        while (root.parent != null && root.parent != target.panel.visualTree) root = root.parent;
        if (tip == null || tip.panel != target.panel)
        {
            tip?.RemoveFromHierarchy();
            tip = new Label { pickingMode = PickingMode.Ignore };
            var s = tip.style;
            s.position = Position.Absolute;
            s.fontSize = 18;
            s.whiteSpace = WhiteSpace.NoWrap;
            s.paddingLeft = s.paddingRight = 10; s.paddingTop = s.paddingBottom = 4;
            s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 3;
            s.borderLeftColor = s.borderRightColor = s.borderTopColor = s.borderBottomColor = Ink;
            s.backgroundColor = Paper;   // the poster fit tip's look
        }
        root.Add(tip);
        tip.text = text;
        // the body font comes from label classes, not inheritance: borrow the nearest label's
        for (var p = target.parent; p != null; p = p.parent)
            if (p.Q<Label>() is Label near && near != tip) { tip.style.unityFontDefinition = near.resolvedStyle.unityFontDefinition; break; }
        tip.style.color = target.ClassListContains("hover-tip--good") ? Ink : Warn;
        var r = root.WorldToLocal(target.worldBound);
        tip.style.left = r.xMin;
        tip.style.top = r.yMin - 6;
        tip.style.translate = new Translate(0, Length.Percent(-100));   // bottom edge 6 px above the target, any height
        tip.style.display = DisplayStyle.Flex;
        tip.BringToFront();
    }

    private static void Hide()
    {
        if (tip != null) tip.style.display = DisplayStyle.None;
    }
}
