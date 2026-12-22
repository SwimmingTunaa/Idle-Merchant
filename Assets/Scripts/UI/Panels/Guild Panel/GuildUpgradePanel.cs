using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Guild page — star progress on the left, purchasable upgrades on the right.
/// Implements IBookPage; lives inside BookPanelController as tab 1.
/// </summary>
public class GuildUpgradePanel : MonoBehaviour, IBookPage
{
    [Header("UXML References")]
    [SerializeField] private VisualTreeAsset upgradeCardTemplate;
    [SerializeField] private VisualTreeAsset milestoneCardTemplate;

    [Header("Levelled shop upgrades (ShopLevels)")]
    [SerializeField] private Sprite counterIcon;
    [SerializeField] private Sprite shelvesIcon;

    // Left page elements
    private VisualElement starsContainer;
    private VisualElement milestonesContainer;
    private Label currentStarLabel;
    private Label nextStarLabel;

    // Right page elements
    private ScrollView upgradeScrollView;
    private VisualElement upgradeGrid;

    // Data
    private List<GuildUpgradeDef> allUpgrades = new List<GuildUpgradeDef>();
    private Dictionary<GuildUpgradeDef, VisualElement> upgradeCards = new Dictionary<GuildUpgradeDef, VisualElement>();
    private List<GuildUpgradeDef> shownOrder = new List<GuildUpgradeDef>();   // cards in grid order (rebuild check)
    private MilestoneProgressEvents progressEvents;
    private MilestoneTracker coinShower;   // HUD tracker owns the UI coin flight to the gold counter
    private readonly Dictionary<ShopUpgrade, VisualElement> levelCards = new Dictionary<ShopUpgrade, VisualElement>();
    private CounterService counter;   // base serve time for the Quick Counter card's numbers

    [Header("Debug")]
    [SerializeField] private bool showDebugLogs = false;

    public string PageTitle => "Guild";

    void Awake() => hideFlags = HideFlags.HideInInspector;

    // ═════════════════════════════════════════════
    // IBOOK PAGE
    // ═════════════════════════════════════════════

    public void OnPageShown(VisualElement leftPage, VisualElement rightPage)
    {
        TutorialManager.Instance?.Mark("guild");   // the flag pointer has done its job
        // Query left page
        starsContainer = leftPage.Q<VisualElement>("stars-display");
        currentStarLabel = leftPage.Q<Label>("current-star-label");
        nextStarLabel = leftPage.Q<Label>("next-star-label");
        milestonesContainer = leftPage.Q<VisualElement>("milestones-container");

        // Query right page
        upgradeScrollView = rightPage.Q<ScrollView>("upgrade-scroll");
        upgradeGrid = rightPage.Q<VisualElement>("upgrade-grid");

        // Subscribe signals
        coinShower = FindAnyObjectByType<MilestoneTracker>();
        progressEvents = new MilestoneProgressEvents(
            onProgressChanged: RefreshMilestoneProgress,
            onFullRebuild: OnProgressionChanged
        );
        progressEvents.Subscribe();
        GameSignals.GoldChanged += OnGoldChanged;
        ProgressionManager.OnShopLevelChanged += OnShopLevelChanged;
        counter = FindAnyObjectByType<CounterService>();

        // Populate
        LoadUpgrades();
        UpdateLeftPage();
        BuildUpgradeCards();

        if (showDebugLogs)
            Debug.Log("[GuildUpgradePanel] Page shown");
    }

    public void OnPageHidden()
    {
        progressEvents?.Unsubscribe();
        GameSignals.GoldChanged -= OnGoldChanged;
        ProgressionManager.OnShopLevelChanged -= OnShopLevelChanged;
        levelCards.Clear();

        starsContainer = null;
        milestonesContainer = null;
        currentStarLabel = null;
        nextStarLabel = null;
        upgradeScrollView = null;
        upgradeGrid = null;
        upgradeCards.Clear();
        coinShower = null;
    }

    // Star earned / upgrade bought: rebuild the milestone tier and re-gate every upgrade card.
    private void OnProgressionChanged()
    {
        UpdateLeftPage();
        var visible = VisibleUpgrades();
        if (upgradeGrid == null || visible.Count != shownOrder.Count) { BuildUpgradeCards(); return; }
        // Fixed order: a ladder that stepped swaps its card in place (same slot), nothing moves or rebuilds
        for (int i = 0; i < visible.Count; i++)
        {
            if (visible[i] == shownOrder[i]) continue;
            var old = upgradeCards[shownOrder[i]];
            int at = upgradeGrid.IndexOf(old);
            upgradeGrid.RemoveAt(at);
            upgradeCards.Remove(shownOrder[i]);
            var card = CreateUpgradeCard(visible[i]);
            upgradeGrid.Insert(at, card);
            upgradeCards[visible[i]] = card;
        }
        shownOrder = visible;
        OnGoldChanged(0);
    }

    // Page sections, in order; a card's place inside its section is the type's position here (depth ladders by depth).
    private static readonly (string title, UpgradeType[] types)[] Sections =
    {
        ("Shop",      new[] { UpgradeType.QueueRoom }),   // + the levelled Quick Counter / Shelves cards (BuildUpgradeCards)
        ("Workshops", new[] { UpgradeType.ForgingStation, UpgradeType.Smithy, UpgradeType.ArcaneWorkshop }),
        ("Porters",   new[] { UpgradeType.PorterLodging, UpgradeType.PorterPacks, UpgradeType.Elevator, UpgradeType.Teleporter }),   // + the levelled Porter Boots card
    };

    private static int SectionOf(GuildUpgradeDef u)
    {
        for (int s = 0; s < Sections.Length; s++)
            if (System.Array.IndexOf(Sections[s].types, u.upgradeType) >= 0) return s;
        return Sections.Length;   // anything new and unsectioned: an "Other" section at the end
    }

    private static int PlaceInSection(GuildUpgradeDef u)
    {
        int s = SectionOf(u);
        if (u.layerSpecific) return 100 + u.targetLayer;   // depth ladders after the section's global cards, by depth
        return s < Sections.Length ? System.Array.IndexOf(Sections[s].types, u.upgradeType) : (int)u.upgradeType;
    }

    // ═════════════════════════════════════════════
    // DATA LOADING
    // ═════════════════════════════════════════════

    private void LoadUpgrades()
    {
        var upgrades = Resources.LoadAll<GuildUpgradeDef>("Guild Upgrades");
        allUpgrades = new List<GuildUpgradeDef>(upgrades);
        allUpgrades.Sort((a, b) =>
        {
            int c = a.targetLayer.CompareTo(b.targetLayer);   // depth ladders: Elevator then Teleporter; ranks by star then cost
            if (c == 0 && a.layerSpecific && b.layerSpecific) c = ((int)a.upgradeType).CompareTo((int)b.upgradeType);
            if (c == 0) c = a.starRequirement.CompareTo(b.starRequirement);
            return c != 0 ? c : a.goldCost.CompareTo(b.goldCost);
        });
    }

    // One card per ladder: ranked upgrades ladder by UpgradeType (Queue Room I → II → III), depth upgrades by depth
    // (Depth N Elevator → Depth N Teleporter, one card per depth). The card is the first unowned step, or the last
    // step as Owned once the ladder is complete. Single upgrades (stations) are a one-step ladder.
    private static string LadderKey(GuildUpgradeDef u) => u.layerSpecific ? $"depth{u.targetLayer}" : u.upgradeType.ToString();

    private List<GuildUpgradeDef> VisibleUpgrades()
    {
        var pm = ProgressionManager.Instance;
        var shown = new Dictionary<string, GuildUpgradeDef>();
        foreach (var u in allUpgrades)   // sorted by step; keep the first unowned, else the last
        {
            string key = LadderKey(u);
            if (!shown.TryGetValue(key, out var cur) || pm.IsUpgradeOwned(cur)) shown[key] = u;
        }
        var list = new List<GuildUpgradeDef>(shown.Values);
        list.Sort((a, b) =>   // fixed: section, then place — never by owned / price, so buying never moves a card
        {
            int c = SectionOf(a).CompareTo(SectionOf(b));
            return c != 0 ? c : PlaceInSection(a).CompareTo(PlaceInSection(b));
        });
        return list;
    }

    // ═════════════════════════════════════════════
    // LEFT PAGE
    // ═════════════════════════════════════════════

    private void UpdateLeftPage()
    {
        UpdateStarDisplay();
        UpdateMilestoneList();
    }

    private void UpdateStarDisplay()
    {
        if (starsContainer == null) return;

        int currentStars = ProgressionManager.Instance.GetCurrentStars();
        for (int i = 1; i <= 5; i++)
        {
            var star = starsContainer.Q<VisualElement>($"star-{i}");
            if (star != null)
            {
                star.EnableInClassList("star-filled", i <= currentStars);
                star.EnableInClassList("star-empty", i > currentStars);
            }
        }


        if (nextStarLabel != null)
            nextStarLabel.text = currentStars >= 5 ? "Max Stars Achieved!" : $"Progress to {currentStars + 1}★:";
    }

    private void UpdateMilestoneList()
    {
        if (milestonesContainer == null) return;
        milestonesContainer.Clear();

        int currentStars = ProgressionManager.Instance.GetCurrentStars();
        if (currentStars >= 5)
        {
            var maxLabel = new Label("All milestones complete!");
            maxLabel.AddToClassList("milestone-complete-label");
            milestonesContainer.Add(maxLabel);
            return;
        }

        int nextStar = currentStars + 1;
        foreach (var milestone in ProgressionManager.Instance.GetMilestonesForStar(nextStar))
            milestonesContainer.Add(CreateMilestoneRow(milestone));
        RefreshMilestoneProgress();
    }

    // Same card + claim flow as the HUD tracker (MilestoneTracker.BindCard/RefreshCard); claims fly coins
    // through the tracker's UI shower, else ProgressionManager's world-burst/direct fallback banks the gold.
    private VisualElement CreateMilestoneRow(StarMilestoneDef milestone)
    {
        var card = milestoneCardTemplate.CloneTree();
        card.userData = milestone;
        var row = card.Q<VisualElement>("card-root");

        MilestoneTracker.BindCard(row, milestone,
            (source, count, land) => coinShower != null && coinShower.LaunchCoins(source, count, land));

        return card;
    }

    private void RefreshMilestoneProgress()
    {
        if (milestonesContainer == null) return;
        var pm = ProgressionManager.Instance;
        int claimed = 0, total = 0;
        foreach (var card in milestonesContainer.Children())
        {
            if (card.userData is not StarMilestoneDef def) continue;
            MilestoneTracker.RefreshCard(card.Q<VisualElement>("card-root"), def);
            total++;
            if (pm.IsMilestoneClaimed(def)) claimed++;
        }

        int stars = pm.GetCurrentStars();
        if (nextStarLabel != null && stars < 5)
            nextStarLabel.text = $"Progress to {stars + 1}★ - {claimed}/{total} claimed";
    }

    // ═════════════════════════════════════════════
    // RIGHT PAGE
    // ═════════════════════════════════════════════

    private void BuildUpgradeCards()
    {
        if (upgradeGrid == null || upgradeCardTemplate == null) return;
        upgradeGrid.Clear();
        upgradeCards.Clear();

        levelCards.Clear();
        shownOrder = VisibleUpgrades();
        int section = -1;
        foreach (var upgrade in shownOrder)
        {
            int s = SectionOf(upgrade);
            if (s != section)   // full-width header row in the wrapping grid
            {
                AddLevelCards(section);   // a section's levelled cards close it
                section = s;
                var head = CraftingController.Subhead(s < Sections.Length ? Sections[s].title : "Other");
                head.style.width = Length.Percent(100);
                upgradeGrid.Add(head);
            }
            var card = CreateUpgradeCard(upgrade);
            upgradeGrid.Add(card);
            upgradeCards[upgrade] = card;
        }
        AddLevelCards(section);
    }

    private VisualElement CreateUpgradeCard(GuildUpgradeDef upgrade)
    {
        var card = upgradeCardTemplate.CloneTree();
        card.style.width = Length.Percent(48.5f);   // the grid sizes the TemplateContainer, not card-root

        if (upgrade.icon != null)
            card.Q<VisualElement>("upgrade-icon").style.backgroundImage = new StyleBackground(upgrade.icon);

        card.Q<Label>("upgrade-name").text = upgrade.upgradeName;
        card.Q<Label>("upgrade-description").text = upgrade.description;
        card.Q<Label>("purchase-label").text = AnimatedNumberUITK.Abbrev(upgrade.goldCost);
        var button = card.Q<Button>("purchase-button");
        button.clicked += () => OnCardButton(card, upgrade);
        if (upgrade.materials.Count > 0)   // just above the bottom slot (UpgradeCard.uss .guild-card--mats)
        {
            // the full cost (gold chip first) lives in the row; the one button is Save up / Saving while short, then Buy
            var row = MaterialRow(upgrade.materials);
            row.Insert(0, GoldChip(upgrade.goldCost));
            card.Q("card-root").Insert(2, row);
            button.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (button.ClassListContains("guild-card-save")) ShowMatTip(button, SaveUpTip);
            });
            button.RegisterCallback<PointerLeaveEvent>(_ => HideMatTip());
            button.RegisterCallback<DetachFromPanelEvent>(_ => HideMatTip());
        }

        UpdateCardState(card, upgrade);
        return card;
    }

    // Exactly one bottom slot: Owned pill / "Requires N★" or "Needs <previous rank>" lock pill / buy button (disabled while unaffordable).
    private void UpdateCardState(VisualElement card, GuildUpgradeDef upgrade)
    {
        var pm = ProgressionManager.Instance;
        bool owned = pm.IsUpgradeOwned(upgrade);
        bool starLocked = !owned && pm.GetCurrentStars() < upgrade.starRequirement;
        var prev = upgrade.requiredUpgrade;
        bool prevLocked = !owned && !starLocked && prev != null && !pm.IsUpgradeOwned(prev);
        bool locked = starLocked || prevLocked;
        card.Q<Label>("lock-label").text = prevLocked ? $"Needs {prev.upgradeName}" : $"Requires {upgrade.starRequirement}";
        card.Q<VisualElement>("lock-pill").EnableInClassList("guild-card-lock--prev", prevLocked);   // small, wrapping label, no star

        card.Q<VisualElement>("card-root").EnableInClassList("guild-card--locked", locked);
        card.Q<VisualElement>("owned-pill").style.display = owned ? DisplayStyle.Flex : DisplayStyle.None;
        card.Q<VisualElement>("lock-pill").style.display = locked ? DisplayStyle.Flex : DisplayStyle.None;

        var button = card.Q<Button>("purchase-button");
        button.style.display = owned || locked ? DisplayStyle.None : DisplayStyle.Flex;
        bool saveMode = ShortOnMaterials(upgrade);
        bool saving = saveMode && pm.IsSavingFor(upgrade);
        button.SetEnabled(saveMode || (Inventory.Instance != null && pm.CanPurchaseUpgrade(upgrade)));
        button.EnableInClassList("guild-card-save", saveMode);
        button.EnableInClassList("btn-success", !saveMode);
        button.EnableInClassList("btn-primary", saveMode && !saving);   // brown "Save up", gold "Saving": never the disabled grey
        button.EnableInClassList("btn-gold", saving);
        button.Q<Label>("purchase-label").text = !saveMode ? AnimatedNumberUITK.Abbrev(upgrade.goldCost) : saving ? "Saving" : "Save up";
        button.Q(className: "btn-coin").style.display = saveMode ? DisplayStyle.None : DisplayStyle.Flex;
        var mats = card.Q("mat-row");
        if (mats == null) return;
        mats.style.display = owned ? DisplayStyle.None : DisplayStyle.Flex;   // a spent cost, like the hidden gold button
        card.Q("card-root").EnableInClassList("guild-card--mats", !owned);
        mats[0].EnableInClassList("mat-chip--short", Inventory.Instance == null || !Inventory.Instance.CanAfford(upgrade.goldCost));
        for (int i = 0; i < upgrade.materials.Count; i++)
            SetChipShort(mats[i + 1], upgrade.materials[i].Item, upgrade.materials[i].Qty);
    }

    // ═════════════════════════════════════════════
    // LEVELLED SHOP UPGRADES (Quick Counter / Shelves — ShopLevels)
    // ═════════════════════════════════════════════

    // levelled cards close their section: Shop (0) after the Queue Room, Porters (2) after the depth ladders
    private void AddLevelCards(int section)
    {
        var ups = section == 0 ? new[] { ShopUpgrade.Counter, ShopUpgrade.Shelves }
                : section == 2 ? new[] { ShopUpgrade.PorterBoots } : null;
        if (ups == null) return;
        foreach (var u in ups)
        {
            var card = upgradeCardTemplate.CloneTree();
            card.style.width = Length.Percent(48.5f);
            var icon = u switch
            {
                ShopUpgrade.Counter => counterIcon,
                ShopUpgrade.Shelves => shelvesIcon,
                _ => Resources.Load<Sprite>("Icons/upgrade-porter-boots"),
            };
            if (icon != null) card.Q<VisualElement>("upgrade-icon").style.backgroundImage = new StyleBackground(icon);
            card.Q<Label>("upgrade-name").text = u switch
            {
                ShopUpgrade.Counter => "Quick Counter", ShopUpgrade.Shelves => "Shelves",
                _ => "Porter Boots",
            };
            card.Q<VisualElement>("lock-pill").style.display = DisplayStyle.None;
            card.Q<VisualElement>("owned-pill").style.display = DisplayStyle.None;
            // hold to repeat: one level on press, then a level every 70 ms (it stops itself when gold runs short)
            var button = card.Q<Button>("purchase-button");
            button.clickable = new Clickable(() => OnLevelButton(u), 350, 70);
            button.RegisterCallback<PointerEnterEvent>(_ => { if (button.ClassListContains("guild-card-save")) ShowMatTip(button, SaveUpTip); });
            button.RegisterCallback<PointerLeaveEvent>(_ => HideMatTip());
            button.RegisterCallback<DetachFromPanelEvent>(_ => HideMatTip());
            upgradeGrid.Add(card);
            levelCards[u] = card;
            RefreshLevelCard(u);
        }
    }

    // Short on the band material: Save up / Saving toggle (once per press — the hold-repeat would flip it back); else buy
    private float levelToggleAt = -1f;
    private void OnLevelButton(ShopUpgrade u)
    {
        var pm = ProgressionManager.Instance;
        if (!LevelShortOnMaterial(u))
        {
            if (pm.TryBuyShopLevel(u)) SfxManager.Instance?.Play(SfxId.UiTick);
            return;
        }
        if (Time.unscaledTime - levelToggleAt < 0.5f) return;
        levelToggleAt = Time.unscaledTime;
        pm.SetSavingFor(u, !pm.IsSavingFor(u));
        SfxManager.Instance?.Play(SfxId.UiTick);
        RefreshLevelCard(u);
    }

    private static bool LevelShortOnMaterial(ShopUpgrade u)
    {
        var pm = ProgressionManager.Instance;
        var m = ShopLevels.Material(u, pm.GetShopLevel(u));
        return m != null && (Inventory.Instance == null || Inventory.Instance.Get(m.itemCategory, m) < ShopLevels.MaterialQty(u, pm.GetShopLevel(u)));
    }

    private void RefreshLevelCard(ShopUpgrade u)
    {
        if (!levelCards.TryGetValue(u, out var card)) return;
        var pm = ProgressionManager.Instance;
        int lv = pm.GetShopLevel(u);
        int cost = pm.ShopLevelCost(u);
        card.Q<Label>("upgrade-description").text = u switch   // multipliers, not %: Ithaca's % reads as a 2 at caption size
        {
            ShopUpgrade.Counter => $"Lv {lv} · Serve {ShopLevels.ServeTime(BaseServe, lv):0.00} s → {ShopLevels.ServeTime(BaseServe, lv + 1):0.00} s",
            ShopUpgrade.Shelves => $"Lv {lv} · Walk-ins x{1f + ShopLevels.WalkInBonus(lv):0.00} → x{1f + ShopLevels.WalkInBonus(lv + 1):0.00}",
            _ => $"Lv {lv} · Speed x{ShopLevels.BootsScale(lv):0.00} → x{ShopLevels.BootsScale(lv + 1):0.00}",
        };
        var button = card.Q<Button>("purchase-button");
        bool saveMode = LevelShortOnMaterial(u);
        bool saving = saveMode && pm.IsSavingFor(u);
        button.SetEnabled(saveMode || pm.CanBuyShopLevel(u));
        button.EnableInClassList("guild-card-save", saveMode);
        button.EnableInClassList("btn-success", !saveMode);
        button.EnableInClassList("btn-primary", saveMode && !saving);
        button.EnableInClassList("btn-gold", saving);
        card.Q<Label>("purchase-label").text = !saveMode ? AnimatedNumberUITK.Abbrev(cost) : saving ? "Saving" : "Save up";
        button.Q(className: "btn-coin").style.display = saveMode ? DisplayStyle.None : DisplayStyle.Flex;

        // the band material from Lv 25: one chip, rebuilt when the band's item changes (its tip binds the item)
        var mat = ShopLevels.Material(u, lv);
        int qty = ShopLevels.MaterialQty(u, lv);
        var root = card.Q("card-root");
        var row = card.Q("mat-row");
        if (row != null && (mat == null || row.userData as ItemDef != mat)) { row.RemoveFromHierarchy(); row = null; }
        if (mat != null && row == null)
        {
            row = new VisualElement { name = "mat-row", pickingMode = PickingMode.Ignore, userData = mat };
            row.AddToClassList("mat-row");
            row.Add(GoldChip(cost));   // full cost in the row (gold first), like the ranked cards: the button may read Save up
            row.Add(MaterialChip(mat, qty));
            root.Insert(2, row);
        }
        root.EnableInClassList("guild-card--mats", mat != null);
        if (row == null) return;
        row[0].Q<Label>().text = AnimatedNumberUITK.Abbrev(cost);
        row[0].EnableInClassList("mat-chip--short", Inventory.Instance == null || !Inventory.Instance.CanAfford(cost));
        row[1].Q<Label>().text = $"x{qty}";
        SetChipShort(row[1], mat, qty);
    }

    private float BaseServe => counter != null ? counter.serveTime : 3f;

    private void OnShopLevelChanged(ShopUpgrade u) => RefreshLevelCard(u);

    // ═════════════════════════════════════════════
    // MATERIAL COST CHIPS — shared with TransportPanelController / WorkshopPanelController
    // ═════════════════════════════════════════════

    /// <summary>Row of "icon x qty" chips (GlobalVariables.uss .mat-*), one per material.</summary>
    public static VisualElement MaterialRow(IReadOnlyList<RecipeDef.Ingredient> mats)
    {
        var row = new VisualElement { name = "mat-row", pickingMode = PickingMode.Ignore };
        row.AddToClassList("mat-row");
        foreach (var m in mats) row.Add(MaterialChip(m.Item, m.Qty));
        return row;
    }

    public static VisualElement MaterialChip(ItemDef item, int qty)
    {
        var chip = new VisualElement();   // pickable for the hover tip; clicks still bubble to a parent button
        chip.AddToClassList("mat-chip");
        chip.RegisterCallback<PointerEnterEvent>(_ => ShowMatTip(chip, item.displayName));
        chip.RegisterCallback<PointerLeaveEvent>(_ => HideMatTip());
        chip.RegisterCallback<DetachFromPanelEvent>(_ => HideMatTip());
        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("mat-chip__icon");
        if (item.icon != null) icon.style.backgroundImage = new StyleBackground(item.icon);
        chip.Add(icon);
        chip.Add(new Label($"x{qty}") { pickingMode = PickingMode.Ignore });
        SetChipShort(chip, item, qty);
        return chip;
    }

    // One shared name tip for every material chip, on the panel root so no card / scroll view clips it. Styled
    // inline (nothing above the UIDocument root carries our USS), font copied from the chip's own label.
    private static Label matTip;

    private static void ShowMatTip(VisualElement chip, string text)
    {
        var root = chip.panel?.visualTree;
        if (root == null) return;
        if (matTip == null)
        {
            matTip = new Label { pickingMode = PickingMode.Ignore };
            var st = matTip.style;
            st.position = Position.Absolute;
            st.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            st.paddingLeft = st.paddingRight = 10; st.paddingTop = st.paddingBottom = 4;
            st.borderLeftWidth = st.borderRightWidth = st.borderTopWidth = st.borderBottomWidth = 3;
            var ink = new Color32(74, 50, 32, 255);   // the duty board / poster tips' ink on parchment
            st.borderLeftColor = st.borderRightColor = st.borderTopColor = st.borderBottomColor = (Color)ink;
            st.color = (Color)ink;
            st.backgroundColor = (Color)new Color32(247, 238, 216, 255);
            st.whiteSpace = WhiteSpace.NoWrap;
            st.fontSize = 18;   // --font-size-caption
        }
        var label = chip.Q<Label>();
        if (label != null) matTip.style.unityFontDefinition = label.resolvedStyle.unityFontDefinition;
        matTip.text = text;
        var r = chip.worldBound;
        matTip.style.left = r.center.x;
        matTip.style.top = r.yMin - 4f;
        root.Add(matTip);   // (re)parent last: on top of everything
    }

    private static void HideMatTip() => matTip?.RemoveFromHierarchy();

    /// <summary>Red while stock (floors ignored, like the purchase) is below qty.</summary>
    public static void SetChipShort(VisualElement chip, ItemDef item, int qty) =>
        chip.EnableInClassList("mat-chip--short", Inventory.Instance == null || Inventory.Instance.Get(item.itemCategory, item) < qty);

    private const string SaveUpTip = "Keeps these materials out of the shop and crafting until you buy this";

    private static bool ShortOnMaterials(GuildUpgradeDef upgrade)
    {
        foreach (var m in upgrade.materials)
            if (Inventory.Instance == null || Inventory.Instance.Get(m.Item.itemCategory, m.Item) < m.Qty) return true;
        return false;
    }

    // Short on materials: the button toggles Save up / Saving; once they're all in stock it buys
    private void OnCardButton(VisualElement card, GuildUpgradeDef upgrade)
    {
        if (!ShortOnMaterials(upgrade)) { OnPurchaseClicked(upgrade); return; }
        var pm = ProgressionManager.Instance;
        pm.SetSavingFor(upgrade, !pm.IsSavingFor(upgrade));
        SfxManager.Instance?.Play(SfxId.UiTick);
        UpdateCardState(card, upgrade);
    }

    private static VisualElement GoldChip(int gold)
    {
        var chip = new VisualElement { pickingMode = PickingMode.Ignore };
        chip.AddToClassList("mat-chip");
        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("mat-chip__icon");
        icon.AddToClassList("mat-chip__icon--gold");
        chip.Add(icon);
        chip.Add(new Label(AnimatedNumberUITK.Abbrev(gold)) { pickingMode = PickingMode.Ignore });
        return chip;
    }

    private void OnPurchaseClicked(GuildUpgradeDef upgrade)
    {
        SfxManager.Instance?.Play(SfxId.UiTick);
        ProgressionManager.Instance.PurchaseUpgrade(upgrade);
    }

    // ═════════════════════════════════════════════
    // SIGNALS
    // ═════════════════════════════════════════════

    private void OnGoldChanged(int newTotal)
    {
        foreach (var kvp in upgradeCards)
            UpdateCardState(kvp.Value, kvp.Key);
        foreach (var u in levelCards.Keys) RefreshLevelCard(u);
    }
}
