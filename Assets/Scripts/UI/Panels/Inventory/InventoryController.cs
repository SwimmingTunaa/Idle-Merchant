using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Inventory page — item grid on the left, item detail on the right.
/// Implements IBookPage; lives inside BookPanelController as tab 2.
/// </summary>
public class InventoryController : MonoBehaviour, IBookPage
{
    [Header("UXML References")]
    [SerializeField] private VisualTreeAsset itemSlotAsset;

    [Header("Grid Settings")]
    [SerializeField] private int baseSlotCount = 15;
    [SerializeField] private int slotsPerRow = 5;

    [Header("For-Sale Stamp Animation")]
    [Tooltip("Dither-erase played on the badge stamp when un-marking an item (frame 0 = full stamp, last = erased).")]
    [SerializeField] private FrameAnim forsaleDitherAnim = new() { frameMs = 40, end = UIFrameAnimator.EndBehaviour.HideAndReset };
    [Tooltip("Big stamp-slam overlay played across the page when marking an item for sale.")]
    [SerializeField] private FrameAnim stampSlamAnim = new() { frameMs = 40, fadeMs = 150, end = UIFrameAnimator.EndBehaviour.HideAndReset };

    private VisualElement itemGrid;
    private ScrollView itemGridScroll;
    private VisualElement detailPanel;

    private Button tabAll;
    private Button tabForSale;
    private Button tabMaterials;
    private Button tabCrafted;
    private Button tabLuxury;

    private Label categoryTitle;
    private Label capacityLabel;
    private Label goldLabel;

    private VisualElement detailIcon;
    private Label detailName;
    private Label detailDescription;
    private Label detailSource;
    private VisualElement forsaleBadge;
    private Label forsaleLabel;
    private VisualElement forsaleStamp;
    private VisualElement stampAnim;
    private Label itemValueLabel;
    private TextField reserveCountField;          // KEEP floor — typeable, may sit above today's stock
    private VisualElement reserveUpButton;
    private VisualElement reserveDownButton;
    private TextField shipCountField;             // "ship above N" ceiling — the caravan hauls the excess off (0 = off, shown —)
    private VisualElement shipUpButton, shipDownButton;
    private int holdReps;
    private IVisualElementScheduledItem reserveHoldRepeat;
    private const int ReserveHoldInitialDelayMs = 350;
    private const int ReserveHoldIntervalMs = 70;

    private bool filterBarInitialized = false;

    private enum CategoryFilter { All, ForSale, Materials, Crafted, Luxury }
    private CategoryFilter currentCategory = CategoryFilter.All;
    private ItemDef selectedItem = null;
    private Dictionary<ItemDef, VisualElement> itemSlots = new();

    [Header("Debug")]
    [SerializeField] private bool showDebugLogs = false;

    public string PageTitle => "Inventory";

    void Awake() => hideFlags = HideFlags.HideInInspector;

    // ═════════════════════════════════════════════
    // IBOOK PAGE
    // ═════════════════════════════════════════════

    public void OnPageShown(VisualElement leftPage, VisualElement rightPage)
    {
        // Left page queries (filter tabs come from SetFilterBar — they live outside the page template)
        itemGrid = leftPage.Q<VisualElement>("item-grid");
        itemGridScroll = leftPage.Q<ScrollView>("item-grid-scroll");
        categoryTitle = leftPage.Q<Label>("category-title");
        capacityLabel = leftPage.Q<Label>("capacity-label");
        goldLabel = leftPage.Q<Label>("gold-label");

        // Right page queries — rightPage IS the detail panel root
        detailPanel = rightPage;
        detailIcon = rightPage.Q<VisualElement>("detail-icon");
        detailName = rightPage.Q<Label>("detail-name");
        detailDescription = rightPage.Q<Label>("detail-description");
        detailSource = rightPage.Q<Label>("detail-source");
        forsaleBadge = rightPage.Q<VisualElement>("forsale-badge");
        forsaleLabel = rightPage.Q<Label>("forsale-label");
        forsaleStamp = rightPage.Q<VisualElement>("forsale-stamp");
        // Stampanim lives at page-root level (sibling of right-content) so it overlays the whole page.
        stampAnim = (rightPage.parent ?? rightPage).Q<VisualElement>("Stampanim");
        itemValueLabel = rightPage.Q<Label>("item-value");
        reserveCountField = rightPage.Q<TextField>("reserve-count");
        HookCountField(reserveCountField, false);
        reserveUpButton = rightPage.Q<VisualElement>("reserve-up");
        reserveDownButton = rightPage.Q<VisualElement>("reserve-down");
        shipCountField = rightPage.Q<TextField>("ship-count");
        HookCountField(shipCountField, true);
        shipUpButton = rightPage.Q<VisualElement>("ship-up");
        shipDownButton = rightPage.Q<VisualElement>("ship-down");
        if (shipUpButton != null)
        {
            shipUpButton.RegisterCallback<PointerDownEvent>(OnShipUpPointerDown);
            shipUpButton.RegisterCallback<PointerUpEvent>(OnReservePointerRelease);
            shipUpButton.RegisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }
        if (shipDownButton != null)
        {
            shipDownButton.RegisterCallback<PointerDownEvent>(OnShipDownPointerDown);
            shipDownButton.RegisterCallback<PointerUpEvent>(OnReservePointerRelease);
            shipDownButton.RegisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }

        if (reserveUpButton != null)
        {
            reserveUpButton.RegisterCallback<PointerDownEvent>(OnReserveUpPointerDown);
            reserveUpButton.RegisterCallback<PointerUpEvent>(OnReservePointerRelease);
            reserveUpButton.RegisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }
        if (reserveDownButton != null)
        {
            reserveDownButton.RegisterCallback<PointerDownEvent>(OnReserveDownPointerDown);
            reserveDownButton.RegisterCallback<PointerUpEvent>(OnReservePointerRelease);
            reserveDownButton.RegisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }

        if (stampAnim != null) stampAnim.style.display = DisplayStyle.None;

        // Both the "Not For Sale" badge and the "FOR SALE" stamp toggle the state.
        // The handler routes by current state: not-for-sale → slam-in, for-sale → dither-out.
        if (forsaleBadge != null)
            forsaleBadge.RegisterCallback<ClickEvent>(OnForSaleBadgeClicked);
        if (forsaleStamp != null)
            forsaleStamp.RegisterCallback<ClickEvent>(OnForSaleBadgeClicked);

        // Unregister first to prevent double-registration if OnPageShown is called twice
        GameSignals.OnItemAdded -= OnInventoryChanged;
        GameSignals.OnItemSold -= OnInventoryChanged;
        GameSignals.OnProductCrafted -= OnInventoryChanged;
        GameSignals.GoldChanged -= OnGoldChanged;

        GameSignals.OnItemAdded += OnInventoryChanged;
        GameSignals.OnItemSold += OnInventoryChanged;
        GameSignals.OnProductCrafted += OnInventoryChanged;
        GameSignals.GoldChanged += OnGoldChanged;

        UpdateCategoryTabStates();
        UpdateHeaderLabels();
        RefreshGrid();
    }

    public void OnPageHidden()
    {
        GameSignals.OnItemAdded -= OnInventoryChanged;
        GameSignals.OnItemSold -= OnInventoryChanged;
        GameSignals.OnProductCrafted -= OnInventoryChanged;
        GameSignals.GoldChanged -= OnGoldChanged;

        itemGrid = null; itemGridScroll = null; detailPanel = null;
        // Note: tabAll/tabMaterials/tabCrafted/tabLuxury/tabForSale are intentionally kept —
        // they reference the persistent inventory-filter-bar in book-root (set via SetFilterBar).
        categoryTitle = null; capacityLabel = null; goldLabel = null;
        detailIcon = null; detailName = null; detailDescription = null; detailSource = null;
        if (forsaleBadge != null) forsaleBadge.UnregisterCallback<ClickEvent>(OnForSaleBadgeClicked);
        if (forsaleStamp != null) forsaleStamp.UnregisterCallback<ClickEvent>(OnForSaleBadgeClicked);
        if (reserveUpButton != null)
        {
            reserveUpButton.UnregisterCallback<PointerDownEvent>(OnReserveUpPointerDown);
            reserveUpButton.UnregisterCallback<PointerUpEvent>(OnReservePointerRelease);
            reserveUpButton.UnregisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }
        if (reserveDownButton != null)
        {
            reserveDownButton.UnregisterCallback<PointerDownEvent>(OnReserveDownPointerDown);
            reserveDownButton.UnregisterCallback<PointerUpEvent>(OnReservePointerRelease);
            reserveDownButton.UnregisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }
        if (shipUpButton != null)
        {
            shipUpButton.UnregisterCallback<PointerDownEvent>(OnShipUpPointerDown);
            shipUpButton.UnregisterCallback<PointerUpEvent>(OnReservePointerRelease);
            shipUpButton.UnregisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }
        if (shipDownButton != null)
        {
            shipDownButton.UnregisterCallback<PointerDownEvent>(OnShipDownPointerDown);
            shipDownButton.UnregisterCallback<PointerUpEvent>(OnReservePointerRelease);
            shipDownButton.UnregisterCallback<PointerLeaveEvent>(OnReservePointerRelease);
        }
        StopReserveHold();
        forsaleStamp?.Stop();
        stampAnim?.Stop();
        UIManager.Typing = false;   // a field hidden with focus never sends FocusOut
        forsaleBadge = null; forsaleLabel = null; forsaleStamp = null; stampAnim = null; itemValueLabel = null; reserveCountField = null;
        reserveUpButton = null; reserveDownButton = null; shipCountField = null; shipUpButton = null; shipDownButton = null;
        itemSlots.Clear();
        selectedItem = null;
    }

    // ═════════════════════════════════════════════
    // FILTER BAR (set once from BookPanelController)
    // ═════════════════════════════════════════════

    /// <summary>
    /// Called once by BookPanelController after BuildUI.
    /// The filter bar lives in book-root (outside the page template) so it
    /// persists across page switches — we only wire click handlers once.
    /// </summary>
    public void SetFilterBar(VisualElement filterBar)
    {
        if (filterBar == null || filterBarInitialized) return;

        tabAll      = filterBar.Q<Button>("tab-all");
        tabForSale  = filterBar.Q<Button>("tab-forsale");
        tabMaterials = filterBar.Q<Button>("tab-materials");
        tabCrafted  = filterBar.Q<Button>("tab-crafted");
        tabLuxury   = filterBar.Q<Button>("tab-luxury");

        if (tabAll      != null) tabAll.clicked      += () => OnCategoryTabClicked(CategoryFilter.All);
        if (tabForSale  != null) tabForSale.clicked  += () => OnCategoryTabClicked(CategoryFilter.ForSale);
        if (tabMaterials != null) tabMaterials.clicked += () => OnCategoryTabClicked(CategoryFilter.Materials);
        if (tabCrafted  != null) tabCrafted.clicked  += () => OnCategoryTabClicked(CategoryFilter.Crafted);
        if (tabLuxury   != null) tabLuxury.clicked   += () => OnCategoryTabClicked(CategoryFilter.Luxury);

        // Hover names (Discord #bugs 0006); the category symbols are set per tab in InventoryPanel.uss
        if (tabAll != null) HoverTip.Set(tabAll, "All items", good: true);
        if (tabForSale != null) HoverTip.Set(tabForSale, "For sale", good: true);
        if (tabMaterials != null) HoverTip.Set(tabMaterials, "Materials", good: true);
        if (tabCrafted != null) HoverTip.Set(tabCrafted, "Crafted", good: true);
        if (tabLuxury != null) HoverTip.Set(tabLuxury, "Luxury", good: true);

        filterBarInitialized = true;
    }

    // ═════════════════════════════════════════════
    // CATEGORY TABS
    // ═════════════════════════════════════════════

    private void OnCategoryTabClicked(CategoryFilter category)
    {
        currentCategory = category;
        UpdateCategoryTabStates();
        RefreshGrid();
        if (categoryTitle != null)
        {
            categoryTitle.text = category switch
            {
                CategoryFilter.All => "All Items",
                CategoryFilter.ForSale => "For Sale",
                CategoryFilter.Materials => "Materials",
                CategoryFilter.Crafted => "Crafted Goods",
                CategoryFilter.Luxury => "Luxury Items",
                _ => "Inventory"
            };
        }
    }

    private void UpdateCategoryTabStates()
    {
        tabAll?.RemoveFromClassList("category-tab-selected");
        tabForSale?.RemoveFromClassList("category-tab-selected");
        tabMaterials?.RemoveFromClassList("category-tab-selected");
        tabCrafted?.RemoveFromClassList("category-tab-selected");
        tabLuxury?.RemoveFromClassList("category-tab-selected");

        switch (currentCategory)
        {
            case CategoryFilter.All:      tabAll?.AddToClassList("category-tab-selected"); break;
            case CategoryFilter.ForSale:  tabForSale?.AddToClassList("category-tab-selected"); break;
            case CategoryFilter.Materials: tabMaterials?.AddToClassList("category-tab-selected"); break;
            case CategoryFilter.Crafted:  tabCrafted?.AddToClassList("category-tab-selected"); break;
            case CategoryFilter.Luxury:   tabLuxury?.AddToClassList("category-tab-selected"); break;
        }
    }

    // ═════════════════════════════════════════════
    // GRID
    // ═════════════════════════════════════════════

    private void RefreshGrid()
    {
        if (itemGrid == null) return;
        itemGrid.Clear();
        itemSlots.Clear();

        var allItems = GetFilteredItems();
        foreach (var item in allItems)
            CreateItemSlot(item);

        int totalSlots = CalculateTotalSlots(allItems.Count);
        for (int i = 0; i < totalSlots - allItems.Count; i++)
            CreateEmptySlot();

        if (allItems.Count > 0)
            SelectFirstItem(allItems[0]);
        else
            ShowEmptyDetailPanel();
    }

    private void IncrementalUpdateItem(ItemDef item)
    {
        if (!itemSlots.TryGetValue(item, out var slot)) return;

        int quantity = Inventory.Instance.Get(item.itemCategory, item);
        var quantityLabel = slot.Q<Label>("slot-quantity");
        if (quantityLabel != null) quantityLabel.text = $"x{quantity}";

        UpdateSlotBadges(slot, item);

        if (currentCategory == CategoryFilter.ForSale)
        {
            int available = SalesManager.Instance.GetAvailableForSale(item);
            slot.style.opacity = available > 0 ? 1f : 0.5f;
        }

        if (selectedItem == item) UpdateDetailPanel(item);
    }

    private void SelectFirstItem(ItemDef item)
    {
        selectedItem = item;
        ShowDetailPanel(item);
        if (itemSlots.TryGetValue(item, out var slot))
            slot.AddToClassList("item-slot-selected");
    }

    private void ShowEmptyDetailPanel()
    {
        selectedItem = null;
        if (detailIcon != null) detailIcon.style.backgroundImage = null;
        if (detailName != null) detailName.text = "Select an item";
        if (detailDescription != null) detailDescription.text = "";
        if (detailSource != null) detailSource.text = "";
        if (forsaleLabel != null) { forsaleLabel.text = "Not For Sale"; forsaleLabel.style.display = DisplayStyle.Flex; }
        if (forsaleStamp != null) forsaleStamp.style.display = DisplayStyle.None;
        if (itemValueLabel != null) itemValueLabel.text = "—";
        ShowCount(reserveCountField, 0);
        ShowCount(shipCountField, 0);
        foreach (var kvp in itemSlots) kvp.Value.RemoveFromClassList("item-slot-selected");
    }

    private int CalculateTotalSlots(int itemCount)
    {
        if (itemCount < baseSlotCount) return baseSlotCount;
        int extraRows = Mathf.CeilToInt((itemCount - baseSlotCount) / (float)slotsPerRow);
        return baseSlotCount + ((extraRows + 1) * slotsPerRow);
    }

    private List<ItemDef> GetFilteredItems()
    {
        var snapshot = Inventory.Instance.SnapshotAll();
        var items = new List<ItemDef>();
        foreach (var row in snapshot)
        {
            if (row.qty <= 0) continue;
            bool matches = currentCategory switch
            {
                CategoryFilter.All => true,
                CategoryFilter.ForSale => SalesManager.Instance.IsMarkedForSale(row.item),
                CategoryFilter.Materials => Inventory.Instance.IsRaw(row.item),   // by type, as the tabs are named
                CategoryFilter.Crafted => !Inventory.Instance.IsRaw(row.item),    // (they filtered by tier until 2026-12-24)
                CategoryFilter.Luxury => row.category == ItemCategory.Premium,
                _ => false
            };
            if (matches) items.Add(row.item);
        }

        if (currentCategory == CategoryFilter.ForSale)
            items = items.OrderByDescending(item => SalesManager.Instance.GetAvailableForSale(item)).ToList();

        return items;
    }

    private void CreateItemSlot(ItemDef item)
    {
        if (itemSlotAsset == null) return;
        var slot = itemSlotAsset.CloneTree().Q<VisualElement>("item-slot");
        if (slot == null) return;

        var icon = slot.Q<VisualElement>("slot-icon");
        if (icon != null && item.icon != null)
            icon.style.backgroundImage = new StyleBackground(item.icon);

        int quantity = Inventory.Instance.Get(item.itemCategory, item);
        var quantityLabel = slot.Q<Label>("slot-quantity");
        if (quantityLabel != null) quantityLabel.text = $"x{quantity}";

        UpdateSlotBadges(slot, item);

        var forsaleSticker = slot.Q<VisualElement>("forsale-sticker");
        if (forsaleSticker != null)   // the template shows it by default: set it both ways
            forsaleSticker.style.display = SalesManager.Instance.IsMarkedForSale(item) ? DisplayStyle.Flex : DisplayStyle.None;

        if (currentCategory == CategoryFilter.ForSale)
        {
            int available = SalesManager.Instance.GetAvailableForSale(item);
            if (available <= 0) slot.style.opacity = 0.5f;
        }

        slot.RegisterCallback<ClickEvent>(evt => OnItemSlotClicked(item));
        itemGrid.Add(slot);
        itemSlots[item] = slot;
    }

    private void CreateEmptySlot()
    {
        if (itemSlotAsset == null) return;
        var slot = itemSlotAsset.CloneTree().Q<VisualElement>("item-slot");
        if (slot == null) return;
        slot.AddToClassList("item-slot-empty");
        slot.Q<Label>("slot-quantity")?.SetDisplay(DisplayStyle.None);
        slot.Q<Label>("slot-reserved")?.SetDisplay(DisplayStyle.None);
        slot.Q<Label>("slot-forsale")?.SetDisplay(DisplayStyle.None);
        slot.Q<VisualElement>("forsale-sticker")?.SetDisplay(DisplayStyle.None);
        itemGrid.Add(slot);
    }

    private void UpdateSlotBadges(VisualElement slot, ItemDef item)
    {
        if (slot == null || item == null) return;
        int reserved = Inventory.Instance.GetFloor(item);
        int forSale = SalesManager.Instance.GetAvailableForSale(item);

        var reservedBadge = slot.Q<Label>("slot-reserved");
        if (reservedBadge != null)
        {
            reservedBadge.style.display = reserved > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (reserved > 0) reservedBadge.text = $"Keep: {reserved}";
        }

        var forSaleBadge = slot.Q<Label>("slot-forsale");
        if (forSaleBadge != null)
        {
            forSaleBadge.style.display = forSale > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (forSale > 0) forSaleBadge.text = $"Sale: {forSale}";
        }
    }

    private void OnItemSlotClicked(ItemDef item)
    {
        selectedItem = item;
        ShowDetailPanel(item);
        foreach (var kvp in itemSlots)
            kvp.Value.EnableInClassList("item-slot-selected", kvp.Key == item);
    }

    private void ShowDetailPanel(ItemDef item)
    {
        if (detailPanel == null) return;
        UpdateDetailPanel(item);
    }

    private void UpdateDetailPanel(ItemDef item)
    {
        if (item == null || detailPanel == null) return;

        if (detailIcon != null)
            detailIcon.style.backgroundImage = item.icon != null ? new StyleBackground(item.icon) : null;
        if (detailName != null) detailName.text = item.displayName;
        if (detailDescription != null) detailDescription.text = item.description;
        if (detailSource != null) detailSource.text = SourceOf(item);

        int reserved = Inventory.Instance.GetFloor(item);
        bool isForSale = SalesManager.Instance.IsMarkedForSale(item);

        if (forsaleLabel != null) forsaleLabel.style.display = isForSale ? DisplayStyle.None : DisplayStyle.Flex;
        if (forsaleStamp != null) forsaleStamp.style.display = isForSale ? DisplayStyle.Flex : DisplayStyle.None;
        if (itemValueLabel != null) itemValueLabel.text = $"{item.sellPrice}";
        ShowCount(reserveCountField, reserved);
        ShowCount(shipCountField, Inventory.Instance.GetCeiling(item));
    }

    // "Dropped by Rat, Bat · Abandoned Mines" (shallowest depth that drops it) or "Made at the Forging Station"
    private static Dictionary<ItemDef, string> sources;

    private static string SourceOf(ItemDef item)
    {
        if (sources == null)
        {
            sources = new Dictionary<ItemDef, string>();
            var depth = new Dictionary<ItemDef, int>();
            var mobs = new Dictionary<ItemDef, List<string>>();
            foreach (var s in Object.FindObjectsByType<Spawner>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var c in s.candidates)
                    if (c is MobDef mob && mob.loot != null)
                        foreach (var it in mob.loot)
                        {
                            if (it == null) continue;
                            if (!depth.TryGetValue(it, out int d) || s.layerIndex < d) { depth[it] = s.layerIndex; mobs[it] = new List<string>(); }
                            if (s.layerIndex == depth[it] && !mobs[it].Contains(mob.displayName)) mobs[it].Add(mob.displayName);
                        }
            foreach (var kv in depth)
                sources[kv.Key] = $"Dropped by {string.Join(", ", mobs[kv.Key])} · {RosterPanelController.GetLayerName(kv.Value)}";
            if (CraftingManager.Instance != null)
                foreach (var r in CraftingManager.Instance.GetAllRecipes())
                    if (r.Output != null && !sources.ContainsKey(r.Output))
                        sources[r.Output] = $"Made at the {CraftingController.StationName(r.Station)}";
        }
        return sources.TryGetValue(item, out var t) ? t : "";
    }

    // ═════════════════════════════════════════════
    // CALLBACKS
    // ═════════════════════════════════════════════

    private void OnForSaleBadgeClicked(ClickEvent evt)
    {
        if (selectedItem == null) return;

        bool newState = !SalesManager.Instance.IsMarkedForSale(selectedItem);
        SalesManager.Instance.SetMarkedForSale(selectedItem, newState);

        var item = selectedItem;

        // Update the slot's sticker badge immediately
        if (itemSlots.TryGetValue(item, out var slot))
        {
            UpdateSlotBadges(slot, item);
            slot.Q<VisualElement>("forsale-sticker")?.SetDisplay(newState ? DisplayStyle.Flex : DisplayStyle.None);
        }

        if (newState)
        {
            // Marking ON: play the big stamp-slam overlay, then settle into the for-sale state
            PlayStampSlamIn(() =>
            {
                if (selectedItem == item) UpdateDetailPanel(item);
            });
        }
        else
        {
            // Marking OFF: play dither-out animation on the stamp, then update panel
            PlayStampDitherOut(() =>
            {
                if (currentCategory == CategoryFilter.ForSale)
                    RefreshGrid();
                else if (selectedItem == item)
                    UpdateDetailPanel(item);
            });
        }
    }

    // KEEP (floor) and SHIP ABOVE (ceiling) steppers — hold-to-repeat: PointerDown steps once, then auto-repeats
    // after a short delay until the pointer is released or leaves; ×10 steps after about a second held.
    private void OnReserveUpPointerDown(PointerDownEvent evt) => StartHold(+1, false);
    private void OnReserveDownPointerDown(PointerDownEvent evt) => StartHold(-1, false);
    private void OnShipUpPointerDown(PointerDownEvent evt) => StartHold(+1, true);
    private void OnShipDownPointerDown(PointerDownEvent evt) => StartHold(-1, true);
    private void OnReservePointerRelease(EventBase evt) => StopReserveHold();

    private void StartHold(int delta, bool ship)
    {
        StopReserveHold();
        holdReps = 0;
        Step(delta, ship); // immediate first step on press
        var host = detailPanel ?? reserveUpButton;
        if (host == null) return;
        reserveHoldRepeat = host.schedule
            .Execute(() => Step(++holdReps >= 14 ? delta * 10 : delta, ship))
            .StartingIn(ReserveHoldInitialDelayMs)
            .Every(ReserveHoldIntervalMs);
    }

    private void StopReserveHold()
    {
        reserveHoldRepeat?.Pause();
        reserveHoldRepeat = null;
    }

    private void Step(int delta, bool ship)
    {
        if (selectedItem == null) return;
        var inv = Inventory.Instance;
        int current = ship ? inv.GetCeiling(selectedItem) : inv.GetFloor(selectedItem);
        Set(Mathf.Max(0, current + delta), ship);   // both may sit above today's stock ("keep 100 once I have them")
    }

    private void Set(int value, bool ship)
    {
        if (selectedItem == null) return;
        var inv = Inventory.Instance;
        value = Mathf.Clamp(value, 0, MaxCount);
        if (value == (ship ? inv.GetCeiling(selectedItem) : inv.GetFloor(selectedItem))) { UpdateDetailPanel(selectedItem); return; }
        if (ship) inv.SetCeiling(selectedItem, value); else inv.SetFloor(selectedItem, value);
        IncrementalUpdateItem(selectedItem);
    }

    // Typed counts commit on Enter / click-away (is-delayed); anything but digits is dropped, empty = 0 (off).
    // While a field has focus, UIManager.Typing keeps the number keys from changing game speed.
    private const int MaxCount = 999999;

    private void HookCountField(TextField field, bool ship)
    {
        if (field == null || field.userData != null) return;   // the page's elements outlive OnPageHidden: hook once
        field.userData = true;
        field.RegisterValueChangedCallback(e =>
        {
            var digits = new string(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(e.newValue ?? "", char.IsDigit)));
            Set(digits.Length == 0 ? 0 : int.Parse(digits), ship);
            if (selectedItem != null) ShowCount(field, ship ? Inventory.Instance.GetCeiling(selectedItem) : Inventory.Instance.GetFloor(selectedItem), true);   // tidy "007" → "7"
        });
        field.RegisterCallback<FocusInEvent>(_ => UIManager.Typing = true);
        field.RegisterCallback<FocusOutEvent>(_ => UIManager.Typing = false);
    }

    // never rewrites a field mid-typing; a ceiling of 0 reads "—" (off)
    private static void ShowCount(TextField field, int value, bool force = false)
    {
        if (field == null || (!force && field.focusController?.focusedElement == field)) return;
        bool dash = value == 0 && field.name == "ship-count";
        field.SetValueWithoutNotify(dash ? "—" : value.ToString());
    }

    // Big stamp-slam overlay (Stampanim) — plays the Stamp sheet across the right page when
    // an item is marked for sale. The persistent badge stamp is revealed at the impact frame
    // (midway through the slam) rather than at the end, so it lands in sync with the slam.
    private void PlayStampSlamIn(System.Action onComplete)
    {
        // Hide the small badge label/stamp during the slam so only the dramatic overlay shows
        if (forsaleLabel != null) forsaleLabel.style.display = DisplayStyle.None;
        if (forsaleStamp != null) forsaleStamp.style.display = DisplayStyle.None;

        BookStamp.SlamIn(stampSlamAnim, stampAnim,
            onImpact: () => { if (forsaleStamp != null) forsaleStamp.style.display = DisplayStyle.Flex; },
            onComplete: onComplete);
    }

    // Pixel-art dither-erase on the badge; "Not For Sale" shows underneath so it reveals as the stamp erases.
    private void PlayStampDitherOut(System.Action onComplete)
    {
        if (forsaleLabel != null) forsaleLabel.style.display = DisplayStyle.Flex;
        BookStamp.DitherOut(forsaleDitherAnim, forsaleStamp, forsaleStamp?.Q<Label>("forsale-stamp-text"), onComplete);
    }

    private void UpdateHeaderLabels()
    {
        if (goldLabel != null)
            goldLabel.text = $"{Inventory.Instance.Gold}";
        if (capacityLabel != null)
        {
            int totalItems = Inventory.Instance.SnapshotAll().Sum(r => r.qty);
            capacityLabel.text = $"Items: {totalItems}";
        }
    }

    private void OnGoldChanged(int newTotal)
    {
        if (goldLabel != null) goldLabel.text = $"{newTotal}g";
    }

    private void OnInventoryChanged(ResourceStack stack)
    {
        if (stack.itemDef != null && itemSlots.ContainsKey(stack.itemDef))
        {
            IncrementalUpdateItem(stack.itemDef);
            UpdateHeaderLabels();
        }
        else
        {
            RefreshGrid();
            UpdateHeaderLabels();
        }
    }
}

// Extension helpers to reduce verbosity
internal static class VisualElementDisplayExtensions
{
    internal static void SetDisplay(this VisualElement ve, DisplayStyle style)
    {
        if (ve != null) ve.style.display = style;
    }
}
