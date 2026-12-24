using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Hosts the unified Book UI — a 1200x900 open-book overlay with bookmark tabs.
/// Tabs: 0=Roster, 1=Guild, 2=Inventory, 3=Crafting, 4=Settings, 5=Cursor, 6=Contracts.
/// All page content is embedded in BookPanel.uxml as merged page-N instances.
/// SwitchToTab shows/hides the active page TemplateContainer and passes
/// its left-content / right-content children to the IBookPage controller.
/// </summary>
public class BookPanelController : BasePanelController
{
    [Header("Book Pages")]
    [SerializeField] private MonoBehaviour rosterPage;
    [SerializeField] private MonoBehaviour guildPage;
    [SerializeField] private MonoBehaviour inventoryPage;
    [SerializeField] private MonoBehaviour craftingPage;
    [SerializeField] private MonoBehaviour settingsPage;
    [SerializeField] private MonoBehaviour cursorPage;
    [SerializeField] private MonoBehaviour contractsPage;

    public override string PanelID => "BookPanel";

    private const int TAB_COUNT = 7;
    public const int ContractsTab = 6;

    // Cached UI elements
    private readonly Button[] tabButtons = new Button[TAB_COUNT];
    private readonly VisualElement[] tabBadges = new VisualElement[TAB_COUNT];
    private readonly VisualElement[] pageContainers = new VisualElement[TAB_COUNT];

    private VisualElement inventoryFilterBar;
    private const int CraftingTab = 3;   // bookmark hidden until a station is owned
    private const int SettingsTab = 4;

    private MonoBehaviour[] _pages;
    private int lastActiveTab = 0;

    // ═════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════

    void Awake()
    {
        hideFlags = HideFlags.HideInInspector;
        if (uiDocument == null)
            uiDocument = GetComponent<UIDocument>();

        _pages = new MonoBehaviour[] { rosterPage, guildPage, inventoryPage, craftingPage, settingsPage, cursorPage, contractsPage };

        GameSignals.OnAdventurerFocusRequested += OnAdventurerFocusRequested;
    }

    protected override void Start()
    {
        BuildUI();
        base.Start(); // registers "BookPanel" with UIManager
        WireBadgeSignals();
        // The grey fourth top-nav bookmark had no scene binding (Discord #bugs 0003: "settings does nothing") → Settings
        var settingsMark = uiDocument?.rootVisualElement?.Q<Button>("research-bookmark-button");
        if (settingsMark != null) settingsMark.clicked += () => OpenToTab(SettingsTab);
        // A loaded save doesn't raise OnUpgradePurchased, so the bookmarks re-check on a slow beat too
        uiDocument?.rootVisualElement?.schedule.Execute(RefreshCraftingTab).Every(500);
    }

    protected override void OnDestroy()
    {
        GameSignals.OnAdventurerPromoted -= OnAdventurerPromotedForBadge;
        ProgressionManager.OnUpgradePurchased -= OnUpgradeForCraftingTab;
        GameSignals.OnAdventurerFocusRequested -= OnAdventurerFocusRequested;
        base.OnDestroy();
    }

    // World right-click on an adventurer → open the book to the Roster, focused on them.
    // Only fires when the book is closed (the clicker guards on IsPanelOpen), so OpenToTab
    // always opens fresh rather than toggling.
    private void OnAdventurerFocusRequested(AdventurerAgent agent)
    {
        OpenToTab(0);
        (rosterPage as RosterPanelController)?.FocusAgent(agent);
    }

    // ═════════════════════════════════════════════
    // UI SETUP
    // ═════════════════════════════════════════════

    protected override void BuildUI()
    {
        if (uiDocument == null) return;

        panel = uiDocument.rootVisualElement.Q<VisualElement>("book-root");
        if (panel == null)
        {
            Debug.LogError("[BookPanel] 'book-root' not found in UIDocument. Ensure BookPanel is in MainUI.uxml.");
            return;
        }
        // Leave TemplateContainer hidden (display:none in UXML); Open() will show it
        panel.style.display = DisplayStyle.Flex;
        panel.style.opacity = 1f;

        // Cache per-tab page containers (TemplateContainers) and hide all of them
        for (int i = 0; i < TAB_COUNT; i++)
        {
            pageContainers[i] = panel.Q<VisualElement>($"page-{i}");
            if (pageContainers[i] != null) pageContainers[i].style.display = DisplayStyle.None;
        }

        // Wire tab buttons and collect badge refs
        string[] tabNames = { "tab-roster", "tab-guild", "tab-inventory", "tab-crafting", "tab-settings", "tab-cursor", "tab-contracts" };
        for (int i = 0; i < TAB_COUNT; i++)
        {
            int idx = i;
            tabButtons[i] = panel.Q<Button>(tabNames[i]);
            if (tabButtons[i] == null) continue;

            tabButtons[i].clicked += () => { SfxManager.Instance?.Play(SfxId.PageFlip); SwitchToTab(idx); };
            tabBadges[i] = tabButtons[i].Q<VisualElement>("tab-badge");
        }

        // Close button
        panel.Q<Button>("book-close-button")?.RegisterCallback<ClickEvent>(_ => UIManager.Instance.ClosePanel(this));

        // Inventory filter bar — lives in book-root, shown only when tab 2 is active
        inventoryFilterBar = panel.Q<VisualElement>("inventory-filter-bar");
        if (inventoryFilterBar != null)
        {
            inventoryFilterBar.style.display = DisplayStyle.None;
            (_pages[2] as InventoryController)?.SetFilterBar(inventoryFilterBar);
        }
    }

    private void WireBadgeSignals()
    {
        GameSignals.OnAdventurerPromoted += OnAdventurerPromotedForBadge;
        ProgressionManager.OnUpgradePurchased += OnUpgradeForCraftingTab;
    }

    private void OnUpgradeForCraftingTab(GuildUpgradeDef _) => RefreshCraftingTab();

    // The Crafting bookmarks (the book's tab and the HUD's top-nav banner) only show once there's a station to craft at
    private void RefreshCraftingTab()
    {
        var pm = ProgressionManager.Instance;
        bool any = pm != null && (pm.HasUpgrade(UpgradeType.ForgingStation) || pm.HasUpgrade(UpgradeType.Smithy) || pm.HasUpgrade(UpgradeType.ArcaneWorkshop));
        var display = any ? DisplayStyle.Flex : DisplayStyle.None;
        if (tabButtons[CraftingTab] != null) tabButtons[CraftingTab].style.display = display;
        hudCraftingButton ??= uiDocument != null ? uiDocument.rootVisualElement?.Q<Button>("crafting-button") : null;
        if (hudCraftingButton != null && hudCraftingButton.style.display != display) hudCraftingButton.style.display = display;
    }
    private Button hudCraftingButton;

    private void OnAdventurerPromotedForBadge(EntityBase entity, string oldRole, string newRole)
    {
        if (State != PanelState.Open || lastActiveTab != 0)
            SetTabBadge(0, true);
    }

    // ═════════════════════════════════════════════
    // PANEL LIFECYCLE OVERRIDES
    // ═════════════════════════════════════════════

    // Open/Close toggle the active page instance — book-root stays visible always
    public override bool Open()
    {
        if (State == PanelState.Opening || State == PanelState.Open) return false;
        State = PanelState.Opening;
        if (panel.parent != null) panel.parent.style.display = DisplayStyle.Flex;
        SetTopNavBookmarksVisible(false);
        RefreshCraftingTab();
        SwitchToTab(lastActiveTab);
        State = PanelState.Open;
        SfxManager.Instance?.Play(SfxId.PageFlip);
        InvokeOnOpenComplete();
        return true;
    }

    public override bool Close()
    {
        if (State != PanelState.Open) return false;
        State = PanelState.Closing;
        (_pages[lastActiveTab] as IBookPage)?.OnPageHidden();
        if (pageContainers[lastActiveTab] != null) pageContainers[lastActiveTab].style.display = DisplayStyle.None;
        if (inventoryFilterBar != null) inventoryFilterBar.style.display = DisplayStyle.None;
        if (panel.parent != null) panel.parent.style.display = DisplayStyle.None;
        SetTopNavBookmarksVisible(true);
        State = PanelState.Closed;
        SfxManager.Instance?.Play(SfxId.PageFlip);
        InvokeOnCloseComplete();
        return true;
    }

    // The book's own edge tabs replace the top-nav bookmarks while it's open.
    private void SetTopNavBookmarksVisible(bool visible)
    {
        uiDocument?.rootVisualElement?.Q<VisualElement>("bookmarks-container")
            ?.EnableInClassList("bookmarks-container--hidden", !visible);
    }

    // ═════════════════════════════════════════════
    // TAB MANAGEMENT
    // ═════════════════════════════════════════════

    public void OpenToTab(int index)
    {
        if (index < 0 || index >= TAB_COUNT) return;

        if (State == PanelState.Closed)
        {
            lastActiveTab = index;
            UIManager.Instance.OpenPanel(this);
        }
        else if (State == PanelState.Open)
        {
            // Same tab pressed again — toggle close
            if (lastActiveTab == index)
                UIManager.Instance.ClosePanel(this);
            else
                SwitchToTab(index);
        }
    }

    /// <summary>The open page's tab index, −1 while the book is closed (tutorial triggers poll it).</summary>
    public int CurrentTab => State == PanelState.Open ? lastActiveTab : -1;

    private void SwitchToTab(int index)
    {
        if (index < 0 || index >= TAB_COUNT) return;

        // Hide previous page
        (_pages[lastActiveTab] as IBookPage)?.OnPageHidden();
        if (pageContainers[lastActiveTab] != null) pageContainers[lastActiveTab].style.display = DisplayStyle.None;

        lastActiveTab = index;

        // Show new page container
        if (pageContainers[index] != null) pageContainers[index].style.display = DisplayStyle.Flex;

        // Update tab active class
        for (int i = 0; i < TAB_COUNT; i++)
            tabButtons[i]?.EnableInClassList("book-tab--active", i == index);

        // Show inventory filter bar only when on inventory tab
        if (inventoryFilterBar != null)
            inventoryFilterBar.style.display = index == 2 ? DisplayStyle.Flex : DisplayStyle.None;

        // Clear badge on newly opened tab
        SetTabBadge(index, false);

        // Notify page — pass left-content and right-content from within the merged page
        var leftContent  = pageContainers[index]?.Q<VisualElement>("left-content");
        var rightContent = pageContainers[index]?.Q<VisualElement>("right-content");
        (_pages[index] as IBookPage)?.OnPageShown(leftContent, rightContent);
    }

    public void SetTabBadge(int tabIndex, bool visible)
    {
        if (tabIndex < 0 || tabIndex >= tabBadges.Length) return;
        tabBadges[tabIndex]?.EnableInClassList("tab-badge--visible", visible);
    }
}
