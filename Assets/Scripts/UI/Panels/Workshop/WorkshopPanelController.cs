using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Workshop panel (WorkshopPanel.uxml, instanced in MainUI.uxml) — opened by clicking a station prop in the guild.
/// The station's wall (stone / timber / plum, per-station USS class) with the prop's hero frames lit in the middle of its
/// left side (tinted glow behind; cold frame while unowned) and a wooden board of work orders on the right: one parchment per slot (icon in its progress ring, stock,
/// ingredient chips red when short, a SHORT / FULL stamp when stopped), a dark recess per empty slot and a "+ Slot"
/// recess with its gold + material cost. A slot click opens the recipe picker (a smaller board over a shade; + Clear
/// slot). Mock: claude.ai artifact "Forging station panel".
/// </summary>
public class WorkshopPanelController : BasePanelController
{
    public override string PanelID => "WorkshopPanel";

    private const int TickMs = 100;
    private const float HeroFps = 6f;
    private const float HeroMaxW = 400f, HeroMaxH = 480f;   // the stage left of the board

    private class Chip { public RecipeDef.Ingredient ing; public VisualElement el; }
    private class OrderView { public StatusFrame frame; public Label stock, stamp; public readonly List<Chip> chips = new(); }
    private class PickRow { public readonly List<Chip> chips = new(); }

    private WorkshopProp prop;
    private CraftingStation station;
    private int pickSlot = -1;

    private VisualElement card, hero, heroProp, glow, slotList, shade, pick, pickList;
    private Label title, titleShadow, lockedMsg, pickTitle;
    private Button buyButton;
    private Label buyCost;
    private VisualElement buyMat;
    private Label buyLabel;

    private bool SlotShortOnRaw()
    {
        var cm = CraftingManager.Instance; var inv = Inventory.Instance;
        var raw = cm.GetSlotMaterial(station);
        return inv == null || inv.Get(raw.itemCategory, raw) < cm.GetSlotMaterialCost(station);
    }
    private readonly Dictionary<int, OrderView> orders = new();
    private readonly List<PickRow> pickRows = new();
    private IVisualElementScheduledItem tick;

    void Awake()
    {
        hideFlags = HideFlags.HideInInspector;
        if (uiDocument == null) uiDocument = GetComponentInParent<UIDocument>();
    }

    protected override void Start()
    {
        BuildUI();
        base.Start();
    }

    /// <summary>Open (or retarget, if already open) for the clicked prop's station.</summary>
    public void OpenFor(WorkshopProp p)
    {
        if (p == null || panel == null) return;
        prop = p;
        station = p.Station;
        if (State == PanelState.Open) Rebuild();
        else UIManager.Instance.OpenPanel(this);
    }

    protected override void BuildUI()
    {
        if (uiDocument == null) return;
        panel = uiDocument.rootVisualElement.Q<VisualElement>("workshop-panel");
        if (panel == null)
        {
            Debug.LogError("[WorkshopPanelController] 'workshop-panel' not found — is WorkshopPanel instanced in MainUI.uxml?");
            return;
        }
        panel.style.display = DisplayStyle.None;
        panel.style.opacity = 0f;
        if (panel.parent != null) panel.parent.pickingMode = PickingMode.Ignore;   // full-screen TemplateContainer

        card = panel.Q("wp-card");
        hero = panel.Q("wp-hero");
        heroProp = panel.Q("wp-hero-prop");
        glow = panel.Q("wp-glow");
        slotList = panel.Q("wp-slots");
        shade = panel.Q("wp-shade");
        pick = panel.Q("wp-pick");
        pickList = panel.Q("wp-pick-list");
        title = panel.Q<Label>("wp-title");
        titleShadow = panel.Q<Label>("wp-title-shadow");
        lockedMsg = panel.Q<Label>("wp-locked");
        pickTitle = panel.Q<Label>("wp-pick-title");
        panel.Q<Button>("wp-close").clicked += () => UIManager.Instance.ClosePanel(this);

        // Any press outside the open picker closes it (the shade covers the board, so slots can't be hit under it)
        panel.RegisterCallback<PointerDownEvent>(e =>
        {
            if (pickSlot < 0 || e.target is not VisualElement t || pick.Contains(t)) return;
            ClosePick();
        }, TrickleDown.TrickleDown);

        tick = panel.schedule.Execute(Tick).Every(TickMs);
        tick.Pause();
    }

    protected override void OnOpenStart()
    {
        GameSignals.OnCraftingConfigChanged += Rebuild;
        ProgressionManager.OnUpgradePurchased += OnUpgradePurchased;
        Rebuild();
        tick.Resume();
    }

    protected override void OnCloseStart()
    {
        GameSignals.OnCraftingConfigChanged -= Rebuild;
        ProgressionManager.OnUpgradePurchased -= OnUpgradePurchased;
        ClosePick();
        tick.Pause();
    }

    protected override void OnDestroy()
    {
        GameSignals.OnCraftingConfigChanged -= Rebuild;
        ProgressionManager.OnUpgradePurchased -= OnUpgradePurchased;
        base.OnDestroy();
    }

    private void OnUpgradePurchased(GuildUpgradeDef _) => Rebuild();

    // ═════════════════════════════════════════════
    // BUILD
    // ═════════════════════════════════════════════

    private void Rebuild()
    {
        var cm = CraftingManager.Instance;
        if (cm == null || prop == null) return;
        ClosePick();
        bool owned = cm.IsStationOwned(station);
        title.text = titleShadow.text = CraftingController.StationName(station);
        foreach (CraftingStation s in System.Enum.GetValues(typeof(CraftingStation)))   // per-station wall + glow (USS)
            card.EnableInClassList("ws-card--" + s.ToString().ToLowerInvariant(), s == station);

        SizeHero();
        hero.style.backgroundImage = new StyleBackground(prop.HeroFrames[0]);
        glow.style.display = owned ? DisplayStyle.Flex : DisplayStyle.None;

        slotList.Clear();
        orders.Clear();
        buyButton = null;
        slotList.style.display = owned ? DisplayStyle.Flex : DisplayStyle.None;
        lockedMsg.style.display = owned ? DisplayStyle.None : DisplayStyle.Flex;
        lockedMsg.text = $"{CraftingController.StationName(station)} required";
        if (owned)
        {
            var slots = cm.GetSlots(station);
            for (int i = 0; i < slots.Count; i++) slotList.Add(slots[i] != null ? BuildOrder(i, slots[i]) : BuildEmpty(i));
            slotList.Add(BuildBuy());
        }
        Tick();
    }

    // The hero (+ side prop beside it) at the largest whole scale that fits the stage, centred there
    private void SizeHero()
    {
        var f = prop.HeroFrames[0].rect;
        var side = prop.HeroSideProp;
        float sideW = side != null ? side.rect.width : 0f;
        float scale = Mathf.Max(1f, Mathf.Floor(Mathf.Min(HeroMaxH / f.height, HeroMaxW / (f.width + sideW))));
        hero.style.width = f.width * scale;
        hero.style.height = f.height * scale;
        hero.style.marginRight = sideW * scale;   // keeps hero + prop centred as a pair
        heroProp.style.display = side != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (side != null)
        {
            heroProp.style.backgroundImage = new StyleBackground(side);
            heroProp.style.width = side.rect.width * scale;
            heroProp.style.height = side.rect.height * scale;
            heroProp.style.left = f.width * scale;
        }
    }

    private VisualElement BuildOrder(int index, RecipeDef r)
    {
        var view = new OrderView();
        var row = new VisualElement();
        row.AddToClassList("ws-order");

        view.frame = new StatusFrame(88, 6, 48, 32, 36);
        view.frame.AddToClassList("ws-frame");
        if (r.Output.icon != null) view.frame.Icon.style.backgroundImage = new StyleBackground(r.Output.icon);
        row.Add(view.frame);

        var info = new VisualElement { pickingMode = PickingMode.Ignore };
        info.AddToClassList("ws-order__info");
        info.Add(Text(r.Output.displayName, "ws-order__name"));
        view.stock = Text("", "ws-order__stock");
        info.Add(view.stock);
        row.Add(info);

        row.Add(Chips(r, view.chips));

        view.stamp = Text("", "ws-stamp");
        row.Add(view.stamp);

        row.RegisterCallback<ClickEvent>(_ => OpenPick(index));
        orders[index] = view;
        return row;
    }

    private VisualElement BuildEmpty(int index)
    {
        var b = new Button(() => OpenPick(index));
        b.AddToClassList("ws-recess");
        b.Add(Text("+", "ws-empty__box"));
        b.Add(Text("Empty slot", "ws-empty__text"));
        if (index == FirstEmpty() && TutorialManager.Instance != null && TutorialManager.Instance.RecipeCueWanted)
            TutorialManager.AddCue(b, "tut-cue--slot");
        return b;
    }

    private int FirstEmpty()
    {
        var slots = CraftingManager.Instance.GetSlots(station);
        for (int i = 0; i < slots.Count; i++) if (slots[i] == null) return i;
        return -1;
    }

    private VisualElement BuildBuy()
    {
        var cm = CraftingManager.Instance;
        buyButton = new Button(() =>
        {
            // short on the slot's raw: the recess toggles Save up / Saving (the Guild page's rule); else it buys
            if (SlotShortOnRaw())
            {
                var pm = ProgressionManager.Instance;
                pm.SetSavingFor(station, !pm.IsSavingFor(station));   // raises OnCraftingConfigChanged → Refresh
                SfxManager.Instance?.Play(SfxId.UiTick);
                return;
            }
            if (!CraftingManager.Instance.BuyStationSlot(station))
                Debug.Log($"[WorkshopPanelController] Can't afford a {station} slot");
        });
        buyButton.AddToClassList("ws-recess");
        buyButton.AddToClassList("ws-buy");
        buyLabel = Text("+ Slot", "ws-buy__label");
        buyButton.Add(buyLabel);
        var price = new VisualElement { pickingMode = PickingMode.Ignore };
        price.AddToClassList("ws-buy__price");
        var coin = new VisualElement { pickingMode = PickingMode.Ignore };
        coin.AddToClassList("ws-buy__coin");
        price.Add(coin);
        buyCost = Text("", "ws-buy__cost");
        price.Add(buyCost);
        buyMat = GuildUpgradePanel.MaterialChip(cm.GetSlotMaterial(station), cm.GetSlotMaterialCost(station));
        price.Add(buyMat);   // rebuilt on OnCraftingConfigChanged, so qty stays current
        buyButton.Add(price);
        return buyButton;
    }

    // Ingredient chips: icon + "xN", red when the usable stock (above the floor, as crafting counts it) is short
    private VisualElement Chips(RecipeDef r, List<Chip> into)
    {
        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.AddToClassList("ws-chips");
        foreach (var ing in r.Ingredients)
        {
            var chip = GuildUpgradePanel.MaterialChip(ing.Item, ing.Qty);
            chip.AddToClassList("ws-chip");
            row.Add(chip);
            into.Add(new Chip { ing = ing, el = chip });
        }
        return row;
    }

    private static Label Text(string text, string cls)
    {
        var l = new Label(text) { pickingMode = PickingMode.Ignore };
        l.AddToClassList(cls);
        return l;
    }

    // ═════════════════════════════════════════════
    // PICKER
    // ═════════════════════════════════════════════

    private void OpenPick(int index)
    {
        var cm = CraftingManager.Instance;
        var slots = cm.GetSlots(station);
        if (index >= slots.Count) return;
        var current = slots[index];
        pickSlot = index;
        pickTitle.text = $"Slot {index + 1}";
        pickList.Clear();
        pickRows.Clear();

        foreach (var r in cm.GetAllRecipes())
        {
            if (r.Station != station) continue;
            var view = new PickRow();
            var row = new VisualElement();
            row.AddToClassList("ws-order");
            row.AddToClassList("ws-pick-row");
            row.EnableInClassList("ws-pick-row--current", r == current);
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("ws-pick-row__icon");
            if (r.Output.icon != null) icon.style.backgroundImage = new StyleBackground(r.Output.icon);
            row.Add(icon);
            row.Add(Text(r.Output.displayName, "ws-order__name"));
            row.Add(Chips(r, view.chips));
            int other = -1;
            for (int i = 0; i < slots.Count && other < 0; i++) if (i != index && slots[i] == r) other = i;
            if (other >= 0) row.Add(Text($"slot {other + 1}", "ws-pick-row__tag"));
            var rr = r;
            row.RegisterCallback<ClickEvent>(_ => Assign(rr));
            pickList.Add(row);
            pickRows.Add(view);
        }
        if (current != null)
        {
            var clear = new Button(() => Assign(null));
            clear.AddToClassList("ws-recess");
            clear.AddToClassList("ws-pick-clear");
            clear.Add(Text("Clear slot", "ws-empty__text"));
            pickList.Add(clear);
        }

        shade.style.display = DisplayStyle.Flex;
        pick.style.display = DisplayStyle.Flex;
        RefreshPick();
    }

    private void Assign(RecipeDef r)
    {
        int slot = pickSlot;
        ClosePick();
        if (slot >= 0) CraftingManager.Instance.AssignSlot(station, slot, r); // raises config changed → Rebuild
    }

    private void ClosePick()
    {
        pickSlot = -1;
        pickRows.Clear();
        if (pick == null) return;
        pick.style.display = DisplayStyle.None;
        shade.style.display = DisplayStyle.None;
    }

    // ═════════════════════════════════════════════
    // TICK — hero frames, rings, stock, stamps, shortages, buy affordability
    // ═════════════════════════════════════════════

    private void Tick()
    {
        var cm = CraftingManager.Instance;
        var inv = Inventory.Instance;
        if (cm == null || inv == null || prop == null) return;
        var frames = prop.HeroFrames;
        if (cm.IsStationOwned(station) && frames.Count > 1)
            hero.style.backgroundImage = new StyleBackground(frames[1 + (int)(Time.unscaledTime * HeroFps) % (frames.Count - 1)]);

        var slots = cm.GetSlots(station);
        foreach (var (i, view) in orders)
        {
            if (i >= slots.Count || slots[i] == null) continue;
            var st = cm.GetSlotState(station, i);
            view.frame.SetState(st switch
            {
                CraftingManager.SlotState.Crafting => StatusFrame.State.Crafting,
                CraftingManager.SlotState.AtCap => StatusFrame.State.Capped,
                CraftingManager.SlotState.MissingMaterials => StatusFrame.State.Blocked,
                _ => StatusFrame.State.Idle,
            }, cm.GetSlotProgress(station, i));
            var output = slots[i].Output;
            view.stock.text = $"{inv.Get(output.itemCategory, output):N0} in stock";
            string stamp = st switch
            {
                CraftingManager.SlotState.MissingMaterials => "SHORT",
                CraftingManager.SlotState.AtCap => "FULL",
                _ => null,
            };
            view.stamp.text = stamp ?? "";
            view.stamp.style.display = stamp != null ? DisplayStyle.Flex : DisplayStyle.None;
            MarkShort(view.chips, inv);
        }

        if (buyButton != null)
        {
            int cost = cm.GetSlotCost(station);
            buyCost.text = $"{cost:N0}";
            buyCost.EnableInClassList("ws-short", inv.Gold < cost);
            var (raw, rawQty) = (cm.GetSlotMaterial(station), cm.GetSlotMaterialCost(station));
            GuildUpgradePanel.SetChipShort(buyMat, raw, rawQty);
            bool saveMode = SlotShortOnRaw();
            bool saving = saveMode && ProgressionManager.Instance.IsSavingFor(station);
            buyButton.SetEnabled(saveMode || inv.Gold >= cost);
            buyLabel.text = !saveMode ? "+ Slot" : saving ? "Saving" : "Save up";
            buyLabel.EnableInClassList("ws-buy__label--saving", saving);
            HoverTip.Set(buyButton, saveMode ? GuildUpgradePanel.SaveUpTip : "", good: true);
        }
        RefreshPick();
    }

    private void RefreshPick()
    {
        if (pickSlot < 0) return;
        foreach (var row in pickRows) MarkShort(row.chips, Inventory.Instance);
    }

    private static void MarkShort(List<Chip> chips, Inventory inv)
    {
        foreach (var c in chips)
        {
            var item = c.ing.Item;
            c.el.EnableInClassList("mat-chip--short", inv.Get(item.itemCategory, item) - inv.Held(item) < c.ing.Qty);
        }
    }
}
