using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

/// <summary>
/// Duty board: a full-height wooden board down the screen's left edge (screen-space UITK under the HUD) that slides
/// out of the way and back from a tab on its right edge. Its top is the event section — the HUD's <c>hud-left</c>
/// column (contract card + running events) sits there and slides with it, a beam under it — and below the beam one
/// sub-board per unlocked depth rides that depth's band as the camera scrolls, clipped under
/// the beam. Sub-boards span their band exactly (floor → floor above), so they tile the column edge to edge and scroll
/// with the world, never popping in or out. A sub-board lists the depth's heroes — the Roster slot (portrait, rank, fit
/// face, bars) + name + one state (class / down), or only a Promote / Choose path button when ready; ready first, then
/// misfits, then the rest, then the fallen — then an empty recess per free place up to capacity (opens the hiring
/// board on that depth; copper coin on the first while a hire is affordable). Row click = Roster focus.
/// </summary>
public class DutyBoard : MonoBehaviour
{
    [SerializeField] private UIDocument uiDocument;
    [SerializeField] private VisualTreeAsset slotTemplate;   // Roster's AdventurerSlot.uxml
    [SerializeField] private StyleSheet styleSheet;
    [SerializeField] private float leftPx = -20f;   // the frame's left rim (5px × 4) off-screen: planks flush to the edge
    [SerializeField] private float slideSeconds = 0.25f;

    /// <summary>Pointer is over the board or its tab — the world clicker, hover and carry ignore it.</summary>
    public static bool PointerOver { get; private set; }
    /// <summary>Share of the screen's width the board covers (0 hidden or slid shut); the camera's left bound gives it back.</summary>
    public static float CoverFraction { get; private set; }

    private VisualElement sidebar, rail, depthsArea, handle, hudLeft, village;
    private Label queueVal, inShopVal, arrivalsVal, servedVal, serveVal;
    private readonly Label[] walkoutVals = new Label[4];   // indexed by WalkoutReason
    private CounterService counter;
    private Label handleArrow;
    private readonly Dictionary<int, Depth> depths = new();
    private float nextRefresh;
    private HireController hire;
    private bool collapsed;
    private float slide;   // 0 = in, 1 = out

    // Drag a hero row onto another depth's board (move) or another depth's hero (swap) — the Roster's rules
    private const float DragStartPx = 8f;
    private AdventurerAgent pressAgent;
    private VisualElement pressRow, ghost, hoverTarget;
    private Vector2 pressPos;
    private bool dragging, justDragged;

    private class Row { public VisualElement root, slot; public Label name, state, promoteLabel, promoteCost; public Button promote; public VisualElement promoteCoin; }

    private class Depth
    {
        public VisualElement board, list;
        public Label count;
        public readonly Dictionary<AdventurerAgent, Row> rows = new();
        public readonly List<VisualElement> empties = new();
    }

    void Start()
    {
        var root = uiDocument != null ? uiDocument.rootVisualElement : null;
        if (root == null || slotTemplate == null) { Debug.LogWarning("[DutyBoard] uiDocument / slotTemplate not set"); enabled = false; return; }
        if (styleSheet != null) root.styleSheets.Add(styleSheet);

        sidebar = new VisualElement { name = "duty-sidebar" };
        sidebar.AddToClassList("duty-sidebar");
        depthsArea = new VisualElement { pickingMode = PickingMode.Ignore }; depthsArea.AddToClassList("duty-depths"); sidebar.Add(depthsArea);
        rail = new VisualElement { pickingMode = PickingMode.Ignore }; rail.AddToClassList("duty-rail"); sidebar.Add(rail);
        var frame = new VisualElement { pickingMode = PickingMode.Ignore }; frame.AddToClassList("duty-frame"); sidebar.Add(frame);
        handle = new VisualElement(); handle.AddToClassList("duty-handle");
        handleArrow = new Label("<") { pickingMode = PickingMode.Ignore }; handleArrow.AddToClassList("duty-handle-arrow"); handle.Add(handleArrow);
        handle.RegisterCallback<ClickEvent>(_ => collapsed = !collapsed);
        sidebar.Add(handle);
        root.Insert(0, sidebar);   // under the HUD and every panel; hud-left's cards draw over its top
        hudLeft = root.Q("hud-left");

        hire = FindFirstObjectByType<HireController>(FindObjectsInactive.Include);
        counter = FindFirstObjectByType<CounterService>();
        BuildVillage();
    }

    void OnDisable() => PointerOver = CoverFractionOff();
    void OnDestroy() { PointerOver = CoverFractionOff(); sidebar?.RemoveFromHierarchy(); }
    static bool CoverFractionOff() { CoverFraction = 0f; return false; }

    void LateUpdate()
    {
        if (sidebar == null) return;
        var cam = Camera.main;
        // Fades with the HUD (the main menu fades hud-left), so it's gone under the book cover
        float alpha = hudLeft != null ? hudLeft.resolvedStyle.opacity : 1f;
        bool show = cam != null && alpha > 0.01f;
        sidebar.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        sidebar.style.opacity = alpha;
        sidebar.pickingMode = alpha > 0.5f ? PickingMode.Position : PickingMode.Ignore;
        sidebar.style.left = leftPx;
        var panel = sidebar.panel;

        // Slide: the board (and the event cards on it) moves off by its visible width; the tab stays on screen
        slide = Mathf.MoveTowards(slide, collapsed ? 1f : 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, slideSeconds));
        float e = slide * slide * (3f - 2f * slide);
        float shift = -(sidebar.resolvedStyle.width + leftPx) * e;
        sidebar.style.translate = new Translate(shift, 0f);
        if (hudLeft != null) hudLeft.style.translate = new Translate(shift, 0f);
        handleArrow.text = collapsed ? ">" : "<";
        float panelW = panel != null ? panel.visualTree.layout.width : 0f;
        CoverFraction = show && panelW > 0f ? Mathf.Clamp01((sidebar.layout.xMax + shift) / panelW) : 0f;   // layout (on the root, at leftPx) excludes the slide's translate

        PointerOver = false;
        if (show && alpha > 0.5f && panel != null && Mouse.current != null)
        {
            var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(Mouse.current.position.ReadValue().x, Screen.height - Mouse.current.position.ReadValue().y));
            PointerOver = p.x < sidebar.worldBound.xMax || handle.worldBound.Contains(p);
        }
        if (dragging)
        {
            if (pressRow?.panel == null) EndDrag();   // the dragged row went away under us: never leave a ghost
            else PointerOver = true;                  // a drag over the world isn't a world click
        }
        if (!show || panel == null || slide >= 1f) return;

        // Event section = hud-left's cards; the beam sits under them and the depths clip below it
        float railTop = (hudLeft != null ? Mathf.Max(hudLeft.worldBound.yMax, hudLeft.worldBound.yMin) : 200f) + 6f;
        rail.style.top = railTop;
        float rh = rail.resolvedStyle.height;
        float clipTop = railTop + (float.IsNaN(rh) ? 0f : rh);
        depthsArea.style.top = clipTop;

        int unlocked = ProgressionManager.Instance != null ? ProgressionManager.Instance.maxUnlockedLayer : 1;
        bool refresh = Time.unscaledTime >= nextRefresh;
        if (refresh) { nextRefresh = Time.unscaledTime + 0.5f; RefreshVillage(); }

        // Village stats sit right on top of depth 1's board (bottom = the guild floor, y 0)
        float vh = village.resolvedStyle.height; if (float.IsNaN(vh)) vh = 0f;
        village.style.top = RuntimePanelUtils.CameraTransformWorldToPanel(panel, Vector3.zero, cam).y - vh - clipTop;

        for (int layer = 1; ; layer++)
        {
            var mgr = AdventurerManager.ManagerForLayer(layer);
            if (mgr == null) break;
            bool on = layer <= unlocked && mgr.operationArea != null;
            if (!depths.TryGetValue(layer, out var d)) { if (!on) continue; depths[layer] = d = BuildDepth(layer); }
            d.board.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) continue;

            // Band = this depth's floor → the floor above (the guild floor, y 0, over depth 1)
            var above = layer > 1 ? AdventurerManager.ManagerForLayer(layer - 1) : null;
            float top = above != null && above.operationArea != null ? above.operationArea.bounds.min.y : 0f;
            float yTop = RuntimePanelUtils.CameraTransformWorldToPanel(panel, new Vector3(0, top, 0), cam).y;
            float yBot = RuntimePanelUtils.CameraTransformWorldToPanel(panel, new Vector3(0, mgr.operationArea.bounds.min.y, 0), cam).y;
            // Exactly the band: neighbouring depths' boards meet edge to edge and scroll with the world
            d.board.style.top = yTop - clipTop;
            d.board.style.height = yBot - yTop;

            if (refresh) Refresh(d, mgr);
        }
    }

    // ── Village: shop stats, display only ──
    private void BuildVillage()
    {
        village = new VisualElement { name = "duty-board-village", pickingMode = PickingMode.Ignore };
        village.AddToClassList("duty-board");
        village.AddToClassList("duty-village");
        var head = new VisualElement(); head.AddToClassList("duty-head");
        var title = new Label("Shop"); title.AddToClassList("duty-title"); head.Add(title);
        village.Add(head);
        var plate = new VisualElement(); plate.AddToClassList("duty-stats"); village.Add(plate);
        queueVal = StatRow(plate, "Queue");
        inShopVal = StatRow(plate, "In shop");
        arrivalsVal = StatRow(plate, "Customers/min");
        servedVal = StatRow(plate, "Served/min");
        serveVal = StatRow(plate, "Serve time");
        // Walkouts/min by reason: icon + rate each, no reason text
        var row = new VisualElement(); row.AddToClassList("duty-stat");
        var label = new Label("Walkouts/min"); label.AddToClassList("duty-stat-label"); row.Add(label);
        var icons = new VisualElement(); icons.AddToClassList("duty-walkouts"); row.Add(icons);
        // Hover tip naming the reason: above the icon, right-aligned to it, so it stays on the board and over the
        // depth-1 board below can't cover it (mirrors the hiring poster's trait tip)
        var tip = new Label { pickingMode = PickingMode.Ignore };
        tip.AddToClassList("duty-tip");
        tip.style.display = DisplayStyle.None;
        foreach (var (reason, cls, name) in new[] { (WalkoutReason.NoStock, "duty-walkout--nostock", "Out of stock"), (WalkoutReason.TooExpensive, "duty-walkout--expensive", "Too expensive"), (WalkoutReason.Impatient, "duty-walkout--impatient", "Ran out of patience") })
        {
            var icon = new VisualElement(); icon.AddToClassList("duty-walkout-icon"); icon.AddToClassList(cls); icons.Add(icon);
            icon.RegisterCallback<PointerEnterEvent>(_ =>
            {
                var r = village.WorldToLocal(icon.worldBound);
                tip.text = name;
                tip.style.left = r.xMax;
                tip.style.top = r.yMin - 6f;
                tip.style.display = DisplayStyle.Flex;
            });
            icon.RegisterCallback<PointerLeaveEvent>(_ => tip.style.display = DisplayStyle.None);
            walkoutVals[(int)reason] = new Label(); walkoutVals[(int)reason].AddToClassList("duty-stat-value"); icons.Add(walkoutVals[(int)reason]);
        }
        plate.Add(row);
        AddFrame(village);
        village.Add(tip);   // last: over the frame and the plate
        depthsArea.Add(village);
    }

    private static void AddFrame(VisualElement board)
    {
        var frame = new VisualElement { pickingMode = PickingMode.Ignore }; frame.AddToClassList("duty-frame"); board.Add(frame);
    }

    private static Label StatRow(VisualElement plate, string name)
    {
        var row = new VisualElement(); row.AddToClassList("duty-stat");
        var label = new Label(name); label.AddToClassList("duty-stat-label"); row.Add(label);
        var value = new Label(); value.AddToClassList("duty-stat-value"); row.Add(value);
        plate.Add(row);
        return value;
    }

    private static string Rate(float v) => v < 10f ? v.ToString("0.#") : v.ToString("0");

    private void RefreshVillage()
    {
        var q = QueueController.Instance;
        queueVal.text = q != null ? $"{q.Count}/{q.maxQueueAmount}" : "-";
        inShopVal.text = CustomerSpawner.Instance != null ? CustomerSpawner.Instance.AliveCount.ToString() : "-";
        arrivalsVal.text = Rate(ShopStats.ArrivalsPerMin);
        servedVal.text = SaveManager.Instance != null ? Rate(SaveManager.Instance.ServedPerMin) : "-";
        serveVal.text = counter != null ? $"{counter.ServeTime:0.#}s" : "-";
        foreach (var r in new[] { WalkoutReason.NoStock, WalkoutReason.TooExpensive, WalkoutReason.Impatient })
            walkoutVals[(int)r].text = Rate(ShopStats.WalkoutsPerMin(r));
    }

    private Depth BuildDepth(int layer)
    {
        var d = new Depth { board = new VisualElement { name = $"duty-board-{layer}", userData = AdventurerManager.ManagerForLayer(layer) } };   // userData = drop target
        d.board.AddToClassList("duty-board");
        var head = new VisualElement(); head.AddToClassList("duty-head");
        var title = new Label(RosterPanelController.GetLayerName(layer)); title.AddToClassList("duty-title"); head.Add(title);
        d.count = new Label(); d.count.AddToClassList("duty-count"); head.Add(d.count);
        d.board.Add(head);
        d.list = new VisualElement(); d.list.AddToClassList("duty-list"); d.board.Add(d.list);
        var frame = new VisualElement { pickingMode = PickingMode.Ignore }; frame.AddToClassList("duty-frame"); d.board.Add(frame);

        depthsArea.Add(d.board);
        return d;
    }

    private VisualElement BuildEmpty(int layer)
    {
        var row = new VisualElement();
        row.AddToClassList("duty-row");
        row.AddToClassList("duty-empty");
        var slot = new VisualElement(); slot.AddToClassList("duty-empty-slot");
        var plus = new Label("+"); plus.AddToClassList("duty-empty-plus"); slot.Add(plus);
        var coin = new VisualElement(); coin.AddToClassList("duty-coin"); slot.Add(coin);
        row.Add(slot);
        row.RegisterCallback<ClickEvent>(_ =>
        {
            if (hire != null) hire.OpenAtLayer(layer);
            else UIManager.Instance.OpenPanel("HirePanel");
        });
        return row;
    }

    private void Refresh(Depth d, AdventurerManager mgr)
    {
        var units = mgr.GetAllAdventurers();
        units.RemoveAll(a => a == null);   // the manager's own order (hire / arrival), not re-sorted

        // Drop rows of heroes who left this depth
        var gone = new List<AdventurerAgent>();
        foreach (var kv in d.rows) if (kv.Key == null || !units.Contains(kv.Key)) gone.Add(kv.Key);
        foreach (var a in gone) { d.rows[a].root.RemoveFromHierarchy(); d.rows.Remove(a); }

        int gold = Inventory.Instance != null ? Inventory.Instance.Gold : 0;
        int i = 0;
        foreach (var a in units)
        {
            if (!d.rows.TryGetValue(a, out var r)) d.rows[a] = r = BuildRow(a);
            // Only move a row that's out of place: re-inserting detaches it, which drops a drag's pointer capture
            if (d.list.IndexOf(r.root) != i) d.list.Insert(i, r.root);
            i++;
            RosterPanelController.RefreshSlot(r.slot, a);
            r.name.text = a.TryGetComponent(out IdentityComponent ic) && ic.Identity != null ? ic.Identity.DisplayName : a.name;
            SetState(r, a, gold);
        }

        int open = Mathf.Max(0, mgr.MaxUnits - units.Count);   // capacity is 5 on every depth: 5 rows fill a 357px band
        while (d.empties.Count < open) d.empties.Add(BuildEmpty(mgr.LayerIndex));
        bool canHire = hire != null && hire.MinHireCost != int.MaxValue && Inventory.Instance != null && Inventory.Instance.CanAfford(hire.MinHireCost);
        for (int e = 0; e < d.empties.Count; e++)
        {
            if (e < open) { if (d.list.IndexOf(d.empties[e]) != i) d.list.Insert(i, d.empties[e]); i++; }
            else d.empties[e].RemoveFromHierarchy();
            d.empties[e].EnableInClassList("duty-empty--coin", canHire && e == 0);
        }

        d.count.text = $"{units.Count}/{mgr.MaxUnits}";
    }

    // Promote-ready = only an action button (Choose path is free; Promote greys out while short)
    private static void SetState(Row r, AdventurerAgent a, int gold)
    {
        var h = a.GetComponent<Health>();
        bool dead = h != null && h.IsDead;
        bool ready = !dead && a.CanPromote;
        r.promote.style.display = ready ? DisplayStyle.Flex : DisplayStyle.None;
        r.state.style.display = ready ? DisplayStyle.None : DisplayStyle.Flex;
        r.name.style.display = ready ? DisplayStyle.None : DisplayStyle.Flex;
        if (ready)
        {
            bool free = a.NeedsPathPick;
            r.promoteLabel.text = free ? "Choose path" : "Promote";
            r.promoteCost.text = free ? "" : AnimatedNumberUITK.Abbrev(a.PromoteCost);
            r.promoteCost.style.display = r.promoteCoin.style.display = free ? DisplayStyle.None : DisplayStyle.Flex;
            r.promote.SetEnabled(free || gold >= a.PromoteCost);
            return;
        }
        r.state.text = dead ? "Down"
            : a.def != null && !string.IsNullOrEmpty(a.def.displayName) ? a.def.displayName : a.RankName;
        r.state.EnableInClassList("duty-state--down", dead);
    }

    // Same paths as the Roster's Promote button: a Novice's promotion (or owed path pick) is the class picker,
    // anyone else promotes in place and follows the fit (PromoteAndFollow queues the world promote fx)
    private void Promote(AdventurerAgent a)
    {
        if (a == null || !a.CanPromote) return;
        if (a.Line == ClassLine.Novice)
            FindAnyObjectByType<ClassPickPanelController>()?.OpenFor(a, _ => nextRefresh = 0f);
        else if (AdventurerManager.PromoteAndFollow(a, ClassLine.Novice, out _, out _))
            nextRefresh = 0f;
    }

    private Row BuildRow(AdventurerAgent a)
    {
        var r = new Row { root = new VisualElement() };
        r.root.AddToClassList("duty-row");
        r.root.AddToClassList("duty-unit");   // parchment plate behind the slot + text
        r.slot = slotTemplate.Instantiate();
        r.slot.AddToClassList("adv-slot-container");
        r.slot.AddToClassList("duty-slot");
        r.slot.pickingMode = PickingMode.Ignore;
        // Rank/level badge beside the portrait, not over it: moved out of the frame to the slot's own row (still under r.slot,
        // so RefreshSlot finds it). The template positions it absolute + inline top/right, which USS can't beat
        var badge = r.slot.Q("rank-container");
        if (badge != null)
        {
            badge.style.position = Position.Relative;
            badge.style.top = StyleKeyword.Auto;
            badge.style.right = StyleKeyword.Auto;
            r.slot.Add(badge);
        }
        r.root.Add(r.slot);
        var text = new VisualElement(); text.AddToClassList("duty-text");
        r.name = new Label(); r.name.AddToClassList("duty-name"); text.Add(r.name);
        r.state = new Label(); r.state.AddToClassList("duty-state"); text.Add(r.state);
        r.promote = new Button(() => Promote(a));
        r.promote.AddToClassList("btn-gold");
        r.promote.AddToClassList("duty-promote");
        var arrow = new VisualElement(); arrow.AddToClassList("duty-promote-arrow"); r.promote.Add(arrow);   // the slot badge's arrow, moved here
        r.promoteLabel = new Label(); r.promoteLabel.AddToClassList("duty-promote-label"); r.promote.Add(r.promoteLabel);
        r.promoteCost = new Label(); r.promoteCost.AddToClassList("duty-promote-cost"); r.promote.Add(r.promoteCost);
        r.promoteCoin = new VisualElement(); r.promoteCoin.AddToClassList("btn-coin"); r.promoteCoin.AddToClassList("duty-promote-coin"); r.promote.Add(r.promoteCoin);
        r.promote.RegisterCallback<ClickEvent>(ev => ev.StopPropagation());   // the button, not the row's focus click
        text.Add(r.promote);
        r.root.Add(text);
        r.root.userData = a;   // swap target
        r.root.RegisterCallback<ClickEvent>(_ =>
        {
            if (justDragged) { justDragged = false; return; }   // a drag's release isn't a focus click
            if (a != null) GameSignals.RaiseAdventurerFocusRequested(a);
        });
        // Press + move past DragStartPx = drag; press + release = the focus click above
        r.root.RegisterCallback<PointerDownEvent>(e =>
        {
            if (e.button != 0 || (e.target is VisualElement t && r.promote.Contains(t))) return;
            pressAgent = a; pressRow = r.root; pressPos = e.position; dragging = justDragged = false;
            r.root.CapturePointer(e.pointerId);
        });
        r.root.RegisterCallback<PointerMoveEvent>(e => { if (pressRow == r.root && r.root.HasPointerCapture(e.pointerId)) DragMove(e.position); });
        r.root.RegisterCallback<PointerUpEvent>(e =>
        {
            if (pressRow != r.root) return;
            justDragged = dragging;
            if (dragging) Drop(e.position);
            r.root.ReleasePointer(e.pointerId);
            EndDrag();
        });
        r.root.RegisterCallback<PointerCaptureOutEvent>(_ => { if (pressRow == r.root) EndDrag(); });
        return r;
    }

    private void DragMove(Vector2 pos)
    {
        if (pressAgent == null) return;
        if (!dragging)
        {
            if ((pos - pressPos).sqrMagnitude < DragStartPx * DragStartPx) return;
            dragging = true;
            pressRow.AddToClassList("duty-drag-source");
            ghost = new VisualElement { pickingMode = PickingMode.Ignore };   // the portrait under the cursor
            ghost.AddToClassList("duty-ghost");
            var icon = pressRow.Q<VisualElement>("unit-icon");
            if (icon != null) ghost.style.backgroundImage = icon.style.backgroundImage;
            uiDocument.rootVisualElement.Add(ghost);   // where DutyBoard.uss applies; full-screen, so panel coords
        }
        ghost.style.left = pos.x - 28f;
        ghost.style.top = pos.y - 28f;
        SetHover(TargetAt(pos, out var cls), cls);
    }

    // Another depth's hero (swap) wins over another depth's board (move); own depth = no target
    private VisualElement TargetAt(Vector2 pos, out string cls)
    {
        cls = null;
        for (var e = sidebar.panel.Pick(pos); e != null; e = e.parent)
        {
            if (e.userData is AdventurerAgent other)
            {
                if (other == pressAgent || other.layerIndex == pressAgent.layerIndex) return null;
                cls = AdventurerManager.SwapBlocker(pressAgent, other) == null ? "duty-drop-ok" : "duty-drop-bad";
                return e;
            }
            if (e.userData is AdventurerManager m)
            {
                if (m.LayerIndex == pressAgent.layerIndex) return null;
                cls = AdventurerManager.MoveBlocker(pressAgent, m) == null ? "duty-drop-ok" : "duty-drop-bad";
                return e;
            }
        }
        return null;
    }

    private void SetHover(VisualElement target, string cls)
    {
        if (hoverTarget != null) { hoverTarget.RemoveFromClassList("duty-drop-ok"); hoverTarget.RemoveFromClassList("duty-drop-bad"); }
        hoverTarget = target;
        if (hoverTarget != null && cls != null) hoverTarget.AddToClassList(cls);
    }

    private void Drop(Vector2 pos)
    {
        var target = TargetAt(pos, out var cls);
        if (target == null || cls != "duty-drop-ok") return;
        if (target.userData is AdventurerAgent other) AdventurerManager.Swap(pressAgent, other, out _, out _);
        else if (target.userData is AdventurerManager m) AdventurerManager.Move(pressAgent, m);
        nextRefresh = 0f;   // both respawn the unit: rebuild the rows now
    }

    private void EndDrag()
    {
        SetHover(null, null);
        ghost?.RemoveFromHierarchy();
        ghost = null;
        pressRow?.RemoveFromClassList("duty-drag-source");
        pressRow = null;
        pressAgent = null;
        dragging = false;
    }
}
