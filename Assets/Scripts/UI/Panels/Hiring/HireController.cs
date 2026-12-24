using UnityEngine;
using UnityEngine.UIElements;
using System;
using System.Collections;
using System.Collections.Generic;

// Hire panel controller - the hiring board, in the duty board's wood: one pinned poster (Poster.uxml) per candidate, all on one
// spot (front shown), a filmstrip of tabs under the board picks one; ▶ / tack = slide the front off to the back, ◀ / a tab =
// that poster slides in, Hire = tear off. The depth header over the poster says where a hire goes (HIRING_BOARD_DESIGN.md).
// Candidates have a rank (intrinsic quality), players choose which layer to deploy them to.
public class HireController : BasePanelController
{
    public override string PanelID => "HirePanel";

    [Header("UXML References")]
    [SerializeField] private VisualTreeAsset candidateSlotAsset;

    [Header("Manager References")]
    [SerializeField] private List<AdventurerManager> adventurerManagers = new();
    [SerializeField] private List<PorterManager> porterManagers = new();

    [Header("Refresh Settings")]
    [SerializeField] private float refreshIntervalSeconds = 180f;
    [SerializeField][Range(0f, 1f)] private float traitChance = 0.7f;

    [Header("Roster Settings")]
    [SerializeField] private int maxRosterSize = 5;
    [Tooltip("Porter weight per pool layer (index 0 = layer 1). Adventurer tier odds live on Resources/ClassCatalog.")]
    [SerializeField] private float[] rankWeights = { 40f, 25f, 20f, 10f, 5f };

    [Header("Top-Bar Sign")]
    [Tooltip("Stopwatch frames shown on the hiring sign before pools refresh (full → empty).")]
    [SerializeField] private Sprite[] stopwatchFrames;
    [Tooltip("Stopwatch appears when the next pool refresh is within this many seconds")]
    [SerializeField] private float stopwatchShowSeconds = 120f;

    [Header("Hire Stamp")]
    [Tooltip("Stamp hand slam (Book UI Stamp.png frames, same as the Crafting page); the HIRED badge shows on its impact frame.")]
    [SerializeField] private FrameAnim stampSlamAnim = new() { frameMs = 40, fadeMs = 150, end = UIFrameAnimator.EndBehaviour.HideAndReset };

    // Posters share one spot (HirePanel.uss .poster-card), each with a persistent tilt in ±1.5°
    private const float PosterTiltMax = 1.5f;
    private const float SlideSeconds = 0.28f; // matches .poster-card in HirePanel.uss
    private const float TearSeconds = 0.35f; // matches .poster-card--torn in HirePanel.uss
    private const float SlamPerPosterWidth = 2.2f; // stamp overlay size vs poster width (face ≈ poster wide)
    private const float StampHoldSeconds = 0.4f;   // HIRED stays readable before the tear-off

    // UI Elements
    private VisualElement stackContainer;
    private VisualElement filmstrip;
    private VisualElement slamOverlay;
    private Label emptyTimerLabel;
    private int shownTimerSeconds = -1;
    private TabView tabView;

    // Layer selector UI
    private Button layerPrevButton;
    private Button layerNextButton;
    private Label layerLabel;
    private Label layerCountLabel;
    private int selectedLayer = 1;

    // Tabs
    private enum TabType { Adventurers = 0, Porters = 1 }
    private TabType currentTab = TabType.Adventurers;

    // Pools
    private readonly Dictionary<(HireRole role, int rank, EntityDef def), CandidatePool> candidatePools = new();
    private readonly List<CandidatePool> adventurerPools = new();
    private readonly List<CandidatePool> porterPools = new();

    // Roster + cards
    private List<HiringCandidate> adventurerRoster = new();
    private List<HiringCandidate> porterRoster = new();
    // The dealt posters persist until the stock changes (pool restock, favour, rush order, new depth);
    // hiring only removes. Flushed in Update while open, or on the next Open.
    private bool rosterDirty = true;
    private List<VisualElement> adventurerCards = new();
    private List<VisualElement> porterCards = new();

    private readonly Dictionary<HiringCandidate, CandidatePool> candidateToPool = new();
    private readonly Dictionary<VisualElement, float> rotationByCard = new();
    private readonly Dictionary<VisualElement, VisualElement> tabByCard = new();   // poster → its filmstrip tab

    private bool isHireAnimating;
    private bool isSliding;
    private bool tabPending;   // tab clicked mid-hire, applied when the hire lands

    // Top-bar sign: badge = coin (can afford a hire, wiggles) > "!" (new stock while closed); stopwatch = refresh countdown
    private Label hiringBadge;
    private VisualElement hiringStopwatch;
    private bool hasNewStock;
    private bool affordPending = true;

    private List<HiringCandidate> CurrentRoster =>
        currentTab == TabType.Adventurers ? adventurerRoster : porterRoster;

    private List<VisualElement> CurrentCards =>
        currentTab == TabType.Adventurers ? adventurerCards : porterCards;

    private List<CandidatePool> CurrentPools =>
        currentTab == TabType.Adventurers ? adventurerPools : porterPools;

    // ═════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════

    void OnEnable()
    {
        GameSignals.OnLayerUnlocked += OnLayerUnlocked;
        GameSignals.GoldChanged += OnGoldChanged;
    }

    void OnDisable()
    {
        GameSignals.OnLayerUnlocked -= OnLayerUnlocked;
        GameSignals.GoldChanged -= OnGoldChanged;
    }

    private void OnGoldChanged(int total)
    {
        affordPending = true;
        UpdateHireButtonState();
    }

    void Awake()
    {
        hideFlags = HideFlags.HideInInspector;
        if (uiDocument == null)
            uiDocument = GetComponent<UIDocument>();
    }

    protected override void Start()
    {
        BuildUI();
        InitializeCandidatePools();
        base.Start(); // Registers with UIManager
    }

    void Update()
    {
        // Update candidate pools; badge the top-bar sign when fresh candidates
        // arrive while the player isn't looking (cleared on open).
        bool poolRefreshed = false;
        foreach (var pool in candidatePools.Values)
            poolRefreshed |= pool.Update(Time.deltaTime);

        if (poolRefreshed)
            OnPoolsChanged();

        if (rosterDirty && State == PanelState.Open && !isHireAnimating && !isSliding)
        {
            rosterDirty = false;
            RebuildRosters();
            BuildStack();
        }

        if (tabPending && !isHireAnimating)
        {
            tabPending = false;
            currentTab = (TabType)tabView.selectedTabIndex;
            BuildStack();
        }

        if (affordPending)
        {
            affordPending = false;
            RefreshHiringBadge();
        }

        if (State == PanelState.Open)
            UpdateEmptyTimer();
    }

    // ═════════════════════════════════════════════
    // OPEN AT SPECIFIC LAYER (called from Roster empty slots)
    // ═════════════════════════════════════════════

    /// <summary>Opens the board on a tab (0 Adventurers, 1 Porters) — tutorial Show me.</summary>
    public void OpenTab(int tab)
    {
        if (tabView != null) tabView.selectedTabIndex = tab;
        UIManager.Instance.OpenPanel(PanelID);
    }

    public void OpenAtLayer(int layerIndex)
    {
        int maxLayer = ProgressionManager.Instance != null ? ProgressionManager.Instance.maxUnlockedLayer : 1;
        selectedLayer = Mathf.Clamp(layerIndex, 1, maxLayer);
        UIManager.Instance.OpenPanel(PanelID);
    }

    // ═════════════════════════════════════════════
    // OVERRIDE OPEN FOR ROSTER REBUILD
    // ═════════════════════════════════════════════

    public override bool Open()
    {
        if (State != PanelState.Closed)
            return false;

        State = PanelState.Opening;
        if (rosterDirty)
        {
            rosterDirty = false;
            RebuildRosters();
        }
        BuildStack();
        UpdateLayerSelector();
        TutorialManager.Instance?.Mark("board");   // the sign's LMB cue stops once the board has been opened

        OnOpenStart();
        StartCoroutine(OpenAnimation());
        return true;
    }

    // ═════════════════════════════════════════════
    // TOP-BAR SIGN STATE (hiring-board-button affordances)
    // ═════════════════════════════════════════════

    protected override void OnOpenStart()
    {
        base.OnOpenStart();
        SetSignOpenState(true);
        SetHiringBadge(false); // player is looking — clear the attention badge
    }

    protected override void OnCloseStart()
    {
        base.OnCloseStart();
        SetSignOpenState(false);
    }

    // Keeps the top-bar hanging sign visually "pressed" while the panel is open.
    private void SetSignOpenState(bool open)
    {
        uiDocument?.rootVisualElement?.Q<Button>("hiring-board-button")
            ?.EnableInClassList("hiring-menu-button--open", open);
    }

    /// <summary>
    /// Shows/hides the new-candidates ("!") badge on the top-bar hiring sign.
    /// Cleared automatically when the panel opens.
    /// </summary>
    public void SetHiringBadge(bool visible)
    {
        hasNewStock = visible;
        RefreshHiringBadge();
        UpdateStopwatch();
    }

    /// <summary>Cheapest candidate across every pool (int.MaxValue when none) — hiring sign + duty board coin.</summary>
    public int MinHireCost
    {
        get
        {
            int minCost = int.MaxValue;
            foreach (var pool in candidatePools.Values)
                minCost = Mathf.Min(minCost, pool.MinHireCost);
            return minCost;
        }
    }

    // Coin look + wiggle when gold covers the cheapest candidate in any pool; else "!" while new stock is unseen.
    private void RefreshHiringBadge()
    {
        if (hiringBadge == null)
            return;

        int minCost = MinHireCost;
        bool affordable = minCost != int.MaxValue && Inventory.Instance != null && Inventory.Instance.CanAfford(minCost);
        hiringBadge.EnableInClassList("hiring-badge--coin", affordable);
        hiringBadge.text = affordable ? "" : "!";
        UIManager.SetBoardBadge(hiringBadge, affordable || hasNewStock, affordable);
    }

    // Once per second: stopwatch drains over the final stopwatchShowSeconds of the (synced) pool refresh cycle.
    private void UpdateStopwatch()
    {
        if (hiringStopwatch == null)
            return;

        float remaining = float.MaxValue;
        foreach (var pool in candidatePools.Values)
            remaining = Mathf.Min(remaining, pool.GetTimeUntilRefresh());

        bool show = !hasNewStock && remaining <= stopwatchShowSeconds && stopwatchFrames != null && stopwatchFrames.Length > 0;
        hiringStopwatch.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        if (!show)
            return;

        int frame = Mathf.Clamp((int)(stopwatchFrames.Length * (stopwatchShowSeconds - remaining) / stopwatchShowSeconds), 0, stopwatchFrames.Length - 1);
        hiringStopwatch.style.backgroundImage = new StyleBackground(stopwatchFrames[frame]);
    }

    // ═════════════════════════════════════════════
    // OVERRIDE CANCLOSE TO PREVENT CLOSE DURING HIRE
    // ═════════════════════════════════════════════

    public override bool CanClose()
    {
        return !isHireAnimating;
    }

    // ═════════════════════════════════════════════
    // OVERRIDE ANIMATIONS (Simple fade for now)
    // ═════════════════════════════════════════════

    protected override IEnumerator OpenAnimation()
    {
        if (RootElement == null)
        {
            State = PanelState.Open;
            InvokeOnOpenComplete();
            yield break;
        }

        if (panel.parent != null) panel.parent.style.display = DisplayStyle.Flex;
        panel.style.display = DisplayStyle.Flex;
        if (hasOverlay && overlayElement != null)
            overlayElement.style.display = DisplayStyle.Flex;

        float elapsed = 0f;
        while (elapsed < openCloseDuration)
        {
            elapsed += GetDeltaTime();
            float t = Mathf.Clamp01(elapsed / openCloseDuration);

            panel.style.opacity = t;
            if (hasOverlay && overlayElement != null)
                overlayElement.style.opacity = t * overlayColor.a;

            yield return null;
        }

        panel.style.opacity = 1f;
        if (hasOverlay && overlayElement != null)
            overlayElement.style.opacity = overlayColor.a;

        State = PanelState.Open;
        InvokeOnOpenComplete();

        if (showDebugLogs)
            Debug.Log("[HirePanel] Open animation complete");
    }

    protected override IEnumerator CloseAnimation()
    {
        if (RootElement == null)
        {
            State = PanelState.Closed;
            InvokeOnCloseComplete();
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < openCloseDuration)
        {
            elapsed += GetDeltaTime();
            float t = 1f - Mathf.Clamp01(elapsed / openCloseDuration);
            
            panel.style.opacity = t;
            if (hasOverlay && overlayElement != null)
                overlayElement.style.opacity = t * overlayColor.a;
            
            yield return null;
        }

        panel.style.opacity = 0f;
        panel.style.display = DisplayStyle.None;
        if (panel.parent != null) panel.parent.style.display = DisplayStyle.None;
        if (hasOverlay && overlayElement != null)
        {
            overlayElement.style.opacity = 0f;
            overlayElement.style.display = DisplayStyle.None;
        }

        State = PanelState.Closed;
        InvokeOnCloseComplete();

        if (showDebugLogs)
            Debug.Log("[HirePanel] Close animation complete");
    }

    // ═════════════════════════════════════════════
    // UI SETUP
    // ═════════════════════════════════════════════

    protected override void BuildUI()
    {
        if (uiDocument == null) return;

        hiringBadge = uiDocument.rootVisualElement.Q<Label>("hiring-badge");
        hiringStopwatch = uiDocument.rootVisualElement.Q<VisualElement>("hiring-stopwatch");
        hiringStopwatch?.schedule.Execute(UpdateStopwatch).Every(1000);
        panel = uiDocument.rootVisualElement.Q<VisualElement>("hire-panel");
        if (panel == null)
        {
            Debug.LogError("[HirePanel] 'hire-panel' not found in UIDocument. Ensure it is present in MainUI.uxml.");
            return;
        }
        slamOverlay = panel.Q<VisualElement>("Stampanim");

        // Query elements
        stackContainer = panel.Q<VisualElement>("poster-stack");
        filmstrip = panel.Q<VisualElement>("filmstrip");
        emptyTimerLabel = panel.Q<Label>("empty-timer");
        tabView = panel.Q<TabView>("unit-type-tabs");

        // Each tab sign gets the board's rim (under its label: the frame's centre is clear)
        foreach (var header in tabView.Query(className: "unity-tab__header").ToList())
        {
            var rim = new VisualElement { pickingMode = PickingMode.Ignore };
            rim.AddToClassList("hb-frame");
            rim.AddToClassList("hb-frame--small");
            rim.AddToClassList("hb-fill");
            header.Insert(0, rim);
        }

        // Layer selector
        layerPrevButton = panel.Q<Button>("layer-prev-button");
        layerNextButton = panel.Q<Button>("layer-next-button");
        layerLabel = panel.Q<Label>("layer-label");
        layerCountLabel = panel.Q<Label>("layer-count");

        if (candidateSlotAsset == null)
            Debug.LogError("[HirePanel] Candidate Slot Asset (Poster.uxml) not assigned on the Hiring Menu");

        // Hook up callbacks
        tabView.activeTabChanged += OnTabChanged;

        // Layer selector callbacks
        if (layerPrevButton != null)
            layerPrevButton.clicked += OnLayerPrev;
        if (layerNextButton != null)
            layerNextButton.clicked += OnLayerNext;

        panel.Q<Button>("pile-prev-button").clicked += OnPrevPoster;
        panel.Q<Button>("pile-next-button").clicked += OnNextPoster;

        // Initial visibility — hide TC so it doesn't intercept events when closed
        panel.style.display = DisplayStyle.None;
        panel.style.opacity = 0f;
        if (panel.parent != null) panel.parent.style.display = DisplayStyle.None;

        UpdateLayerSelector();
    }

    // ═════════════════════════════════════════════
    // LAYER SELECTOR
    // ═════════════════════════════════════════════

    private void OnLayerPrev()
    {
        if (selectedLayer > 1)
        {
            selectedLayer--;
            UpdateLayerSelector();
            UpdateHireButtonState();
        }
    }

    private void OnLayerNext()
    {
        int maxLayer = ProgressionManager.Instance != null
            ? ProgressionManager.Instance.maxUnlockedLayer
            : 1;

        if (selectedLayer < maxLayer)
        {
            selectedLayer++;
            UpdateLayerSelector();
            UpdateHireButtonState();
        }
    }

    private void UpdateLayerSelector()
    {
        int maxLayer = ProgressionManager.Instance != null
            ? ProgressionManager.Instance.maxUnlockedLayer
            : 1;

        // Clamp selected layer
        selectedLayer = Mathf.Clamp(selectedLayer, 1, maxLayer);

        if (layerLabel != null)
            layerLabel.text = RosterPanelController.GetLayerName(selectedLayer);
        RefreshDepthCount();

        // Disable arrows at bounds
        if (layerPrevButton != null)
            layerPrevButton.SetEnabled(selectedLayer > 1);
        if (layerNextButton != null)
            layerNextButton.SetEnabled(selectedLayer < maxLayer);
    }

    // ═════════════════════════════════════════════
    // POOL MANAGEMENT
    // ═════════════════════════════════════════════

    private void InitializeCandidatePools()
    {
        for (int i = 0; i < adventurerManagers.Count; i++)
            if (adventurerManagers[i] == null)
                Debug.LogError($"[HireController] Adventurer manager slot {i + 1} is empty — assign that layer's manager on the Hiring Menu");

        CreatePools(HireRole.Adventurer);
        CreatePools(HireRole.Porter);
    }

    // Creates candidate pools gated by maxUnlockedLayer (def.rank <= unlocked layer); skips existing keys.
    // Adventurers: one pool per ClassCatalog def, pool "layer" = the def's tier, which HireRoster weights by.
    // Porters: one pool per (manager layer, hireable def).
    private void CreatePools(HireRole role)
    {
        int maxLayer = ProgressionManager.Instance != null
            ? ProgressionManager.Instance.maxUnlockedLayer
            : 1;

        bool adv = role == HireRole.Adventurer;
        var outList = adv ? adventurerPools : porterPools;
        Func<int> owned = adv ? () => OwnedCount(adventurerManagers) : () => OwnedCount(porterManagers);

        foreach (var (layer, def) in HireableDefs(role))
        {
            if (def == null) continue;

            // Gate by rank — higher rank candidates only appear when that layer is unlocked
            if (def.rank > maxLayer)
                continue;

            var key = (role, layer, def);
            if (candidatePools.ContainsKey(key)) continue;

            var pool = new CandidatePool(role, layer, def, refreshIntervalSeconds, traitChance, owned);
            candidatePools[key] = pool;
            outList.Add(pool);
        }
    }

    private IEnumerable<(int layer, EntityDef def)> HireableDefs(HireRole role)
    {
        if (role == HireRole.Adventurer)
        {
            var catalog = ClassCatalog.Instance;
            if (catalog == null)
            {
                Debug.LogError("[HireController] Resources/ClassCatalog missing — no adventurer candidates");
                yield break;
            }
            foreach (var d in catalog.defs)
                if (d != null) yield return (d.rank, d);
            yield break;
        }

        // A rebuilt dungeon level leaves empty slots here; one empty slot used to NRE every pool's cost lambda
        for (int i = 0; i < porterManagers.Count; i++)
        {
            var m = porterManagers[i];
            if (m == null)
            {
                Debug.LogError($"[HireController] Porter manager slot {i + 1} is empty — assign that layer's manager on the Hiring Menu");
                continue;
            }
            foreach (var d in ((IUnitManager)m).HireableDefs)
                yield return (m.LayerIndex, d);
        }
    }

    // Guild-wide units of a role (null slots skipped) — drives the ×1.12-per-owned price
    private static int OwnedCount<T>(List<T> managers) where T : IUnitManager
    {
        int owned = 0;
        foreach (var m in managers) if (m != null) owned += m.GetTotalCount();
        return owned;
    }

    private float[] AdventurerTierWeights()
    {
        var catalog = ClassCatalog.Instance;
        return catalog == null ? rankWeights : catalog.tierWeights;
    }

    // Called when a new layer is unlocked mid-session (and re-raised by a save restore).
    // Delegates to CreatePools which already skips existing keys.
    private void OnLayerUnlocked(int layer)
    {
        CreatePools(HireRole.Adventurer);
        CreatePools(HireRole.Porter);
        UpdateLayerSelector();
        affordPending = true;
        rosterDirty = true;

        if (showDebugLogs)
            Debug.Log($"[HirePanel] Layer {layer} unlocked — new rank {layer} candidate pools created");
    }

    // ═════════════════════════════════════════════
    // SEAL SHOP (ContractManager)
    // ═════════════════════════════════════════════

    public bool CanGrantFavor => adventurerPools.Count > 0;

    /// <summary>Recruitment Favor: a Novice that joins promoted (rank = guild stars + 1, min Bronze) and survives
    /// pool refreshes until hired; as a Novice above Wood it gets the free path pick on its first Roster visit.</summary>
    // Regular pools regenerate on load; only unhired favors persist (SaveManager → ContractSave.favors).
    public void GrantRecruitmentFavor()
    {
        var best = NovicePool();
        if (best == null) return;

        int stars = ProgressionManager.Instance != null ? ProgressionManager.Instance.GetCurrentStars() : 0;
        int maxRank = best.EntityDef is AdventurerDef ad ? ad.maxRank : 5;
        var c = best.AddFavored(Mathf.Clamp(stars + 1, 2, maxRank));
        OnPoolsChanged();
        if (showDebugLogs) Debug.Log($"[HirePanel] Recruitment Favor: {c.DisplayName} joins at rank {c.startRank}");
    }

    /// <summary>Unhired favors, one entry each. Hiring consumes them from the pool, so they drop out of the next save.</summary>
    public List<FavorSave> FavorsToSave()
    {
        var list = new List<FavorSave>();
        foreach (var p in adventurerPools)
            foreach (var c in p.Favored)
                list.Add(new FavorSave
                {
                    def = p.EntityDef.name, layer = p.LayerIndex, identity = c.identity, traits = c.traits,
                    appearance = c.appearanceIndices, startRank = c.startRank, hireCost = c.hireCost,
                    cursedCombo = c.cursedCombo != null ? c.cursedCombo.name : null,
                });
        return list;
    }

    /// <summary>Cold-boot restore (SaveManager.ApplyLate, after the layer signals so every saved pool exists).</summary>
    public void RestoreFavors(List<FavorSave> favors)
    {
        foreach (var f in favors)
        {
            // By def only: pools are per catalog def now (pre-classes saves keyed by layer too)
            var pool = adventurerPools.Find(p => p.EntityDef.name == f.def) ?? NovicePool();
            if (pool == null)
            {
                Debug.LogError($"[HirePanel] No pool for saved favor '{f.identity?.DisplayName}' ({f.def}, layer {f.layer}) — dropped");
                continue;
            }
            pool.AddFavored(new HiringCandidate
            {
                entityDef = pool.EntityDef, identity = f.identity, traits = f.traits,
                appearanceIndices = f.appearance, startRank = f.startRank, hireCost = f.hireCost,
                cursedCombo = f.cursedCombo != null ? CursedComboDatabase.GetAllCombos().Find(x => x.name == f.cursedCombo) : null,
            });
        }
        if (favors.Count > 0) OnPoolsChanged();
    }

    private CandidatePool NovicePool() =>
        adventurerPools.Find(p => p.EntityDef is AdventurerDef ad && ad.classLine == ClassLine.Novice);

    /// <summary>Rush Order: every candidate pool restocks now (timers restart).</summary>
    public void RefreshAllPools()
    {
        foreach (var pool in candidatePools.Values) pool.ForceRefresh();
        OnPoolsChanged();
    }

    // Stock changed: redeal the board (Update flushes it while open; Open does it otherwise)
    private void OnPoolsChanged()
    {
        affordPending = true;
        rosterDirty = true;
        if (State != PanelState.Open)
            SetHiringBadge(true);
    }

    // ═════════════════════════════════════════════
    // ROSTER & STACK
    // ═════════════════════════════════════════════

    private void RebuildRosters()
    {
        candidateToPool.Clear();

        adventurerRoster = HireRoster.BuildRoster(adventurerPools, AdventurerTierWeights(), maxRosterSize);
        porterRoster = HireRoster.BuildRoster(porterPools, rankWeights, maxRosterSize);

        // Recruitment Favor candidates are guaranteed: pinned to the top of the stack, never left to the weighted draw
        foreach (var pool in adventurerPools)
            foreach (var c in pool.Favored)
            {
                adventurerRoster.Remove(c);
                adventurerRoster.Insert(0, c);
            }

        // Map candidates back to their pools for hire tracking
        foreach (var pool in adventurerPools)
            if (pool.CandidateCount > 0)
                foreach (var c in pool.GetCandidates())
                    candidateToPool.TryAdd(c, pool);

        foreach (var pool in porterPools)
            if (pool.CandidateCount > 0)
                foreach (var c in pool.GetCandidates())
                    candidateToPool.TryAdd(c, pool);
    }

    private void BuildStack()
    {
        stackContainer.Clear();
        filmstrip.Clear();
        tabByCard.Clear();
        rotationByCard.Clear();
        CurrentCards.Clear();

        // Back to front, so the front poster is the last sibling (drawn on top)
        for (int i = CurrentRoster.Count - 1; i >= 0; i--)
        {
            var card = candidateSlotAsset.CloneTree();
            card.AddToClassList("poster-card");
            rotationByCard[card] = UnityEngine.Random.Range(-PosterTiltMax, PosterTiltMax);

            CandidateUIMapper.PopulateUI(card, Priced(CurrentRoster[i]));

            card.Q<Button>("hire-button").clicked += () => TryHire(card);
            card.Q<Button>("tack").clicked += OnNextPoster;

            stackContainer.Add(card);
            CurrentCards.Insert(0, card);
        }

        // Filmstrip in dealt order; it never reorders (next / prev rotate the pile, which keeps the cycle)
        for (int i = 0; i < CurrentCards.Count; i++)
            filmstrip.Add(tabByCard[CurrentCards[i]] = BuildStripTab(CurrentCards[i]));

        UpdateStackVisuals();
    }

    // One filmstrip tab: rank badge, portrait, name, cost (+ fit bubble) copied off its built poster; click = show it
    private VisualElement BuildStripTab(VisualElement card)
    {
        var tab = new VisualElement { userData = card };
        tab.AddToClassList("hb-tab");

        var portrait = new VisualElement { pickingMode = PickingMode.Ignore };
        portrait.AddToClassList("hb-tab-portrait");
        portrait.style.backgroundImage = card.Q("unit-icon").style.backgroundImage;
        tab.Add(portrait);

        var name = new Label(card.Q<Label>("first-name").text) { pickingMode = PickingMode.Ignore };
        name.AddToClassList("hb-tab-name");
        tab.Add(name);

        var costRow = new VisualElement { pickingMode = PickingMode.Ignore };
        costRow.AddToClassList("hb-tab-cost-row");
        var cost = new Label { name = "tab-cost", pickingMode = PickingMode.Ignore };
        cost.AddToClassList("hb-tab-cost");
        var coin = new VisualElement { pickingMode = PickingMode.Ignore };
        coin.AddToClassList("coin");
        costRow.Add(cost);
        costRow.Add(coin);
        tab.Add(costRow);

        var rank = new VisualElement { pickingMode = PickingMode.Ignore };
        rank.AddToClassList("hb-tab-rank");
        rank.style.backgroundImage = card.Q("rank-gem").style.backgroundImage;
        tab.Add(rank);

        var fit = new VisualElement { name = "tab-fit", pickingMode = PickingMode.Ignore };
        fit.AddToClassList("hb-tab-fit");
        var face = new VisualElement { name = "tab-fit-face", pickingMode = PickingMode.Ignore };
        face.AddToClassList("hb-tab-fit-face");
        fit.Add(face);
        tab.Add(fit);

        var tack = new VisualElement { name = "tab-tack", pickingMode = PickingMode.Ignore };
        tack.AddToClassList("tack");
        tab.Add(tack);

        tab.RegisterCallback<ClickEvent>(_ => ShowCard(card));
        return tab;
    }

    // Front + the one under it show (a slide reveals it), plus `alsoShow` (the poster an arriving one slides over);
    // sibling order follows the pile so the visible ones stack right whatever order the pile was rotated in
    private void UpdateStackVisuals(VisualElement alsoShow = null)
    {
        for (int i = CurrentCards.Count - 1; i >= 0; i--)
        {
            var card = CurrentCards[i];
            bool front = i == 0;
            bool shown = i < 2 || card == alsoShow;
            card.BringToFront();
            card.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            card.style.rotate = new Rotate(new Angle(rotationByCard[card], AngleUnit.Degree));

            // Only the front poster is pickable
            var pick = front ? PickingMode.Position : PickingMode.Ignore;
            card.pickingMode = pick;
            card.Q("poster").pickingMode = pick;
            card.Q("tack").pickingMode = pick;
        }
        if (alsoShow != null && CurrentCards.Count > 0)
        {
            alsoShow.BringToFront();
            CurrentCards[0].BringToFront();
        }

        for (int i = 0; i < filmstrip.childCount; i++)
        {
            var tab = filmstrip[i];
            bool sel = CurrentCards.Count > 0 && CurrentCards[0] == tab.userData;
            tab.EnableInClassList("hb-tab--selected", sel);
            tab.Q("tab-tack").style.display = sel ? DisplayStyle.Flex : DisplayStyle.None;
            tab.EnableInClassList("hb-tab--last", i == filmstrip.childCount - 1);
        }

        UpdateHireButtonState();
    }

    // ═════════════════════════════════════════════
    // NAVIGATION
    // ═════════════════════════════════════════════

    // ▶ / tack = slide the front poster off (.poster--pulled), then it goes to the back of the pile
    private void OnNextPoster()
    {
        if (isHireAnimating || isSliding || CurrentCards.Count < 2) return;
        StartCoroutine(PullFront(CurrentCards[0]));
    }

    private IEnumerator PullFront(VisualElement card)
    {
        isSliding = true;
        SfxManager.Instance?.Play(SfxId.PaperSlide);
        card.AddToClassList("poster--pulled");
        card.style.rotate = new Rotate(new Angle(rotationByCard[card] + 12f, AngleUnit.Degree));
        yield return new WaitForSecondsRealtime(SlideSeconds);

        card.RemoveFromClassList("poster--pulled");
        if (CurrentCards.Count > 0 && CurrentCards[0] == card) // not rebuilt mid-slide
        {
            card.AddToClassList("poster--snap"); // back into the pile without flying back
            RotateTopToBottom();
            SfxManager.Instance?.Play(SfxId.Pin);
            for (int f = 0; f < 10 && card.resolvedStyle.opacity < 0.99f; f++) yield return null; // reset resolved
            card.RemoveFromClassList("poster--snap");
        }
        isSliding = false;
    }

    // ◀ = the back poster comes to the front, sliding in from the pulled-off offset (.poster--arriving)
    private void OnPrevPoster()
    {
        if (isHireAnimating || isSliding || CurrentCards.Count < 2) return;
        StartCoroutine(SlideInFront(CurrentCards.Count - 1));
    }

    // Filmstrip tab: that poster slides in the same way
    private void ShowCard(VisualElement card)
    {
        if (isHireAnimating || isSliding || State != PanelState.Open) return;
        int k = CurrentCards.IndexOf(card);
        if (k > 0) StartCoroutine(SlideInFront(k));
    }

    // Rotates the pile so poster k is in front (keeps the cycle, so ▶ from it goes on to the next tab) and slides it in
    // over the old front
    private IEnumerator SlideInFront(int k)
    {
        isSliding = true;
        var leaving = CurrentCards[0];
        for (int i = 0; i < k; i++) RotateLists();
        var card = CurrentCards[0];

        card.AddToClassList("poster--arriving");
        SfxManager.Instance?.Play(SfxId.PaperSlide);
        UpdateStackVisuals(leaving);
        float tilt = rotationByCard[card];
        card.style.rotate = new Rotate(new Angle(tilt + 12f, AngleUnit.Degree));
        for (int f = 0; f < 10 && card.resolvedStyle.opacity > 0.01f; f++) yield return null; // offset resolved

        card.RemoveFromClassList("poster--arriving");
        card.style.rotate = new Rotate(new Angle(tilt, AngleUnit.Degree));
        yield return new WaitForSecondsRealtime(SlideSeconds);
        SfxManager.Instance?.Play(SfxId.Pin); // settles on its tack
        if (CurrentCards.Contains(card)) UpdateStackVisuals(); // the old front drops out unless it's next
        isSliding = false;
    }

    private void RotateTopToBottom()
    {
        RotateLists();
        UpdateStackVisuals();
    }

    // Front to the back of the pile (roster and posters in step)
    private void RotateLists()
    {
        var firstC = CurrentRoster[0];
        var firstCard = CurrentCards[0];
        CurrentRoster.RemoveAt(0);
        CurrentCards.RemoveAt(0);
        CurrentRoster.Add(firstC);
        CurrentCards.Add(firstCard);
    }

    // ═════════════════════════════════════════════
    // HIRING
    // ═════════════════════════════════════════════

    private void TryHire(VisualElement card)
    {
        if (isHireAnimating || isSliding || State != PanelState.Open)
            return;

        if (CurrentCards.Count == 0 || CurrentCards[0] != card)
            return;

        var candidate = CurrentRoster[0];
        if (!HireCandidate(candidate))
            return;

        StartCoroutine(AnimateHire(card, candidate));
    }

    // Route hire to the manager matching selectedLayer, not the candidate's rank
    private bool HireCandidate(HiringCandidate c)
    {
        if (!candidateToPool.TryGetValue(c, out var pool) || pool == null)
            return false;

        c.hireCost = pool.Price(c); // managers charge candidate.hireCost
        if (pool.Role == HireRole.Adventurer)
        {
            foreach (var m in adventurerManagers)
            {
                if (m != null && m.LayerIndex == selectedLayer)
                    return m.HireUnit(c);
            }
        }
        else
        {
            foreach (var m in porterManagers)
            {
                if (m != null && m.LayerIndex == selectedLayer)
                    return m.HireUnit(c);
            }
        }

        if (showDebugLogs)
            Debug.LogWarning($"[HirePanel] No manager found for layer {selectedLayer}, role {pool.Role}");

        return false;
    }

    // Stamp HIRED across the poster (BookStamp slam, badge on impact), hold, tear it off the board (USS
    // transition), and drop its filmstrip tab
    private IEnumerator AnimateHire(VisualElement card, HiringCandidate c)
    {
        isHireAnimating = true;

        bool landed = false;
        var poster = card.Q("poster") ?? card;
        BookStamp.AimAt(slamOverlay, poster, poster.worldBound.width * SlamPerPosterWidth);
        BookStamp.SlamIn(stampSlamAnim, slamOverlay, onImpact: () =>
        {
            landed = true;
            SfxManager.Instance?.Play(SfxId.Stamp);
            card.Q("hired-badge")?.AddToClassList("poster-hired--on");
            card.AddToClassList("poster-card--punch");
            card.schedule.Execute(() => card.RemoveFromClassList("poster-card--punch")).ExecuteLater(90);
        });
        // The unit is already hired and paid for: a stamp that never lands must not hold the board shut
        float giveUp = Time.realtimeSinceStartup + 2f;
        while (!landed && Time.realtimeSinceStartup < giveUp) yield return null;
        yield return new WaitForSecondsRealtime(StampHoldSeconds);

        SfxManager.Instance?.Play(SfxId.PaperTear);
        card.AddToClassList("poster-card--torn");
        card.style.rotate = new Rotate(new Angle(rotationByCard[card] - 12f, AngleUnit.Degree));

        yield return new WaitForSecondsRealtime(TearSeconds);

        if (showDebugLogs)
            Debug.Log($"[HirePanel] Hired {c.DisplayName} → Layer {selectedLayer}");

        if (candidateToPool.TryGetValue(c, out var pool) && pool != null)
        {
            pool.ConsumeCandidate(c);
            candidateToPool.Remove(c);
            affordPending = true;
        }

        CurrentRoster.RemoveAt(0);
        CurrentCards.RemoveAt(0);
        rotationByCard.Remove(card);
        card.RemoveFromHierarchy();
        if (tabByCard.Remove(card, out var tab))
            tab.RemoveFromHierarchy();

        isHireAnimating = false;
        UpdateStackVisuals();
    }

    // ═════════════════════════════════════════════
    // UI UPDATES
    // ═════════════════════════════════════════════

    // Filmstrip costs go red when unaffordable and each tab wears its fit vs the selected depth; the front poster's Hire
    // button is btn-success, or btn-disabled "Hire for N" with a NEED N MORE / DEPTH FULL tag when gold or the depth blocks it.
    private void UpdateHireButtonState()
    {
        RefreshDepthCount();
        if (CurrentCards.Count == 0 || CurrentRoster.Count == 0)
            return;

        int gold = Inventory.Instance != null ? Inventory.Instance.Gold : 0;
        for (int i = 0; i < CurrentCards.Count; i++)
        {
            if (!tabByCard.TryGetValue(CurrentCards[i], out var tab)) continue;
            int p = Price(CurrentRoster[i]);
            var costLabel = tab.Q<Label>("tab-cost");
            costLabel.text = p.ToString("N0");
            costLabel.EnableInClassList("hb-tab-cost--short", p > gold);
            ApplyFit(tab.Q("tab-fit"), tab.Q("tab-fit-face"), CurrentRoster[i], null);
        }

        var card = CurrentCards[0];
        var candidate = Priced(CurrentRoster[0]);
        var hireButton = card.Q<Button>("hire-button");

        // Resolve manager via the selected layer in the UI
        IUnitManager manager = currentTab == TabType.Adventurers
            ? adventurerManagers.Find(m => m != null && m.LayerIndex == selectedLayer)
            : porterManagers.Find(m => m != null && m.LayerIndex == selectedLayer);

        bool canAfford = Inventory.Instance != null && Inventory.Instance.CanAfford(candidate.hireCost);

        // Total layer capacity, then the optional per-type limit
        int typeLimit = manager != null ? manager.GetUnitLimit(candidate.entityDef) : -1;
        bool full = manager == null
            || manager.GetTotalCount() >= manager.MaxUnits
            || (typeLimit >= 0 && manager.GetUnitCount(candidate.entityDef) >= typeLimit);

        bool canHire = canAfford && !full;

        // Rank vs the destination depth (allowed either way — too deep struggles, too shallow learns little)
        ApplyFit(card.Q("fit"), card.Q("fit-face"), candidate, card.Q<Label>("fit-tip"));

        hireButton.SetEnabled(canHire);
        hireButton.EnableInClassList("btn-success", canHire);
        hireButton.EnableInClassList("btn-disabled", !canHire);
        card.Q<Label>("hire-label").text = canHire ? $"Hire {candidate.hireCost:N0}" : $"Hire for {candidate.hireCost:N0}";

        var tag = card.Q<Label>("hire-tag");
        tag.style.display = canHire ? DisplayStyle.None : DisplayStyle.Flex;
        tag.text = full ? "DEPTH FULL" : $"NEED {candidate.hireCost - gold:N0} MORE";
    }

    // Current price (×1.12 per owned unit of the role) — candidate.hireCost holds only the trait-adjusted base
    private int Price(in HiringCandidate c) =>
        candidateToPool.TryGetValue(c, out var pool) && pool != null ? pool.Price(c) : c.hireCost;

    // Copy with hireCost = today's price, for display paths that read candidate.hireCost
    private HiringCandidate Priced(HiringCandidate c)
    {
        c.hireCost = Price(c);
        return c;
    }

    // Fit bubble for an adventurer vs the selected depth (RankFit, the Roster's faces); hidden on a fit and for porters
    private void ApplyFit(VisualElement bubble, VisualElement face, in HiringCandidate c, Label tip)
    {
        var rf = RankFit.Instance;
        Sprite sprite = null;
        var e = RankFit.Effect.Neutral;
        if (currentTab == TabType.Adventurers && rf != null && c.entityDef != null)
        {
            e = rf.Evaluate(Mathf.Max(c.startRank, c.entityDef.rank) - selectedLayer);
            var mood = RankFit.MoodOf(e);
            if (mood != RankFit.Mood.Fit) sprite = rf.Face(mood);
        }
        bubble.style.display = sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (sprite == null) return;
        face.style.backgroundImage = new StyleBackground(sprite);
        if (tip == null) { HoverTip.Set(bubble, RankFit.Describe(e), e.gap > 0); return; }   // filmstrip tab
        tip.text = RankFit.Describe(e);
        bubble.EnableInClassList("poster-fit--easy", e.gap > 0);
    }

    // Depth header count: the selected depth's units of this tab's kind / its room, red when full
    private void RefreshDepthCount()
    {
        if (layerCountLabel == null) return;
        IUnitManager m = currentTab == TabType.Adventurers
            ? adventurerManagers.Find(x => x != null && x.LayerIndex == selectedLayer)
            : porterManagers.Find(x => x != null && x.LayerIndex == selectedLayer);
        layerCountLabel.style.display = m != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (m == null) return;
        int n = m.GetTotalCount();
        layerCountLabel.text = $"{n}/{m.MaxUnits}";
        layerCountLabel.EnableInClassList("hb-depth-count--full", n >= m.MaxUnits);
    }

    private void OnTabChanged(Tab _, Tab newTab)
    {
        // A hire in flight still owns the old tab's lists and its poster: switch once it lands (Update)
        if (isHireAnimating) { tabPending = true; return; }
        currentTab = (TabType)tabView.IndexOf(newTab);
        BuildStack();
    }

    private void OnOpenButtonClicked()
    {
        if (State == PanelState.Closed)
            UIManager.Instance.OpenPanel(this);
        else if (State == PanelState.Open)
            UIManager.Instance.ClosePanel(this);
    }

    // Restock note countdown (every frame while open, text only on a new second). An empty board stays empty
    // until a pool restocks (rosterDirty) — the deeper pool stock is not dealt early.
    private void UpdateEmptyTimer()
    {
        int t = Mathf.Max(0, Mathf.FloorToInt(HireRoster.GetNextRefreshTime(CurrentPools)));
        if (emptyTimerLabel != null && t != shownTimerSeconds)
        {
            shownTimerSeconds = t;
            emptyTimerLabel.text = $"{t / 60}:{t % 60:00}";
            RefreshDepthCount();   // a unit carried in or out while the board is up
        }
    }
}
