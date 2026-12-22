using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Manages guild progression: stars, milestones, upgrades, and layer unlocks.
/// Uses registration instead of scene scanning for performance.
/// Single source of truth for all progression state.
/// </summary>
public class ProgressionManager : PersistentSingleton<ProgressionManager>
{
    [Header("Layer Progression")]
    [Tooltip("Maximum dungeon layer currently unlocked (1-10)")]
    public int maxUnlockedLayer = 1;

    [Header("Star Progression")]
    [Tooltip("Current guild star rating (1-5)")]
    [SerializeField] private int currentStars = 1;


    [Header("Star Rewards")]
    [Tooltip("Rewards granted when each star is earned")]
    [SerializeField] private List<StarRewardDef> starRewards = new List<StarRewardDef>();

    
    [Tooltip("All milestone definitions (loaded from Resources)")]
    [SerializeField] private List<StarMilestoneDef> allMilestones = new();

    [Header("Debug")]
    [SerializeField] private bool showDebugLogs = false;

    // Cache for performance
    private Dictionary<ItemCategory, List<ItemDef>> availableItemsCache = new Dictionary<ItemCategory, List<ItemDef>>();
    private int cachedForLayer = -1;

    // Spawner registration system (replaces FindObjectsByType)
    private static List<Spawner> registeredSpawners = new List<Spawner>();

    // Owned upgrades tracking
    private HashSet<GuildUpgradeDef> ownedUpgrades = new HashSet<GuildUpgradeDef>();
    // Guild page "Save up": the shop, crafting and the caravan hold these upgrades' materials back (Inventory.Held)
    private readonly HashSet<GuildUpgradeDef> savingFor = new HashSet<GuildUpgradeDef>();
    private readonly HashSet<ShopUpgrade> savingLevels = new HashSet<ShopUpgrade>();   // levelled cards: holds the next level's band material, stays on level to level
    private readonly HashSet<CraftingStation> savingSlots = new HashSet<CraftingStation>();   // Workshop "+ Slot": the next slot's raw, dropped once bought
    // Track which upgrades are available for purchase (not yet owned)
    private HashSet<GuildUpgradeDef> availableUpgrades = new HashSet<GuildUpgradeDef>();
    // Reached = target hit (claimable); claimed ⊆ reached. Persisted by SaveManager (ToSave/LoadFrom).
    private HashSet<StarMilestoneDef> reachedMilestones = new HashSet<StarMilestoneDef>();
    private HashSet<StarMilestoneDef> claimedMilestones = new HashSet<StarMilestoneDef>();


    // Milestone counters (accumulative from game start)
    private int totalGoldEarned = 0;
    private int totalMobsKilled = 0;
    private int totalUnitsHired = 0;
    private int totalAdventurersHired = 0;
    private int totalPortersHired = 0;
    private int totalLootCollected = 0;
    private int totalItemsCrafted = 0;
    private int totalCraftedItemsSold = 0;
    private int totalCustomersServed = 0;
    private int totalHandServes = 0;   // click-to-serve only (CustomersServedByHand milestones)
    private int totalContractsCompleted = 0;
    private int totalAdventurersRankedUp = 0;
    // Running counts restart at each star: the lifetime totals when the current star was earned. Missing (a new guild,
    // or an older save's current star) = 0, i.e. lifetime — so nobody's open cards jump back to zero on update.
    private readonly Dictionary<MilestoneType, int> starBaseline = new Dictionary<MilestoneType, int>();
    // Item types the player has crafted — a sale of one counts toward CraftedItemsSold
    private readonly HashSet<ItemDef> craftedItemDefs = new HashSet<ItemDef>();

    // Dirty flag — set when any counter changes, checked once per frame
    private bool milestoneCheckPending = false;
    

    // Guild Seals granted per star earned (1★–5★) — a fixed lifetime supply, see CONTRACTS_DESIGN.md
    public static readonly int[] StarSeals = { 30, 50, 80, 120, 200 };

    // Events for decoupling
    public static event Action<int> OnStarEarned;
    public static event Action<GuildUpgradeDef> OnUpgradePurchased;
    public static event Action<ShopUpgrade> OnShopLevelChanged;   // Quick Counter / Shelves level bought (ShopLevels)
    // Layer unlock is routed through GameSignals.OnLayerUnlocked

    // Quick Counter / Shelves levels (levelled, not ranked GuildUpgradeDefs — formulas in ShopLevels)
    private readonly int[] shopLevels = new int[3];   // by ShopUpgrade

    public int GetShopLevel(ShopUpgrade u) => shopLevels[(int)u];

    public int ShopLevelCost(ShopUpgrade u) => ShopLevels.Cost(u, GetShopLevel(u));

    /// <summary>Buy one level (the Guild page's hold-to-repeat button calls this each tick).</summary>
    /// <summary>Gold, plus the level's band material from Lv 25 (ShopLevels.Material; floors ignored, like guild upgrades).</summary>
    public bool CanBuyShopLevel(ShopUpgrade u)
    {
        var inv = Inventory.Instance;
        if (inv == null || !inv.CanAfford(ShopLevelCost(u))) return false;
        int lv = GetShopLevel(u);
        var m = ShopLevels.Material(u, lv);
        return m == null || inv.Get(m.itemCategory, m) >= ShopLevels.MaterialQty(u, lv);
    }

    public bool TryBuyShopLevel(ShopUpgrade u)
    {
        if (!CanBuyShopLevel(u)) return false;
        var inv = Inventory.Instance;
        int lv = GetShopLevel(u);
        var m = ShopLevels.Material(u, lv);
        if (!inv.TrySpendGold(ShopLevelCost(u))) return false;
        if (m != null) inv.TryRemove(inv.GetInventoryType(m.itemCategory), m, ShopLevels.MaterialQty(u, lv));   // checked above
        shopLevels[(int)u]++;
        OnShopLevelChanged?.Invoke(u);
        return true;
    }
    

    protected override void Awake()
    {
        base.Awake();
        // Load data in Awake so it's ready before any other Start runs
        LoadMilestones();
        LoadStarRewards();
    }

    void Start()
    {
        RebuildAvailableItemsCache();
    }

    void Update()
    {
        if (milestoneCheckPending)
        {
            milestoneCheckPending = false;
            CheckMilestones();
        }
    }

    void OnEnable()
    {
        // Subscribe to game signals for automatic tracking
        GameSignals.OnGoldEarned += IncrementGoldEarned;
        GameSignals.OnEntityDeath += HandleEntityDeath;
        GameSignals.OnLootCollected += HandleLootCollected;
        GameSignals.OnProductCrafted += HandleProductCrafted;
        GameSignals.OnUnitHired += HandleUnitHired;
        GameSignals.OnCustomerServed += HandleCustomerServed;
        GameSignals.OnCustomerServedByHand += HandleHandServe;
        GameSignals.OnContractCompleted += HandleContractCompleted;
        GameSignals.OnAdventurerPromoted += HandleAdventurerPromoted;
        GameSignals.OnItemSold += HandleItemSold;
    }

    void OnDisable()
    {
        // Unsubscribe to prevent memory leaks
        GameSignals.OnGoldEarned -= IncrementGoldEarned;
        GameSignals.OnEntityDeath -= HandleEntityDeath;
        GameSignals.OnLootCollected -= HandleLootCollected;
        GameSignals.OnProductCrafted -= HandleProductCrafted;
        GameSignals.OnUnitHired -= HandleUnitHired;
        GameSignals.OnCustomerServed -= HandleCustomerServed;
        GameSignals.OnCustomerServedByHand -= HandleHandServe;
        GameSignals.OnContractCompleted -= HandleContractCompleted;
        GameSignals.OnAdventurerPromoted -= HandleAdventurerPromoted;
        GameSignals.OnItemSold -= HandleItemSold;
    }

    // Signal handlers
    private void HandleEntityDeath(GameObject deadEntity)
    {
        // Check if dead entity was a mob
        deadEntity.TryGetComponent<MobAgent>(out var mobAgent);
        if (mobAgent != null)
        {
            IncrementMobsKilled(1);
        }
    }

    private void HandleLootCollected(ResourceStack stack)
    {
        IncrementLootCollected(stack.qty);
    }

    private void HandleProductCrafted(ResourceStack stack)
    {
        craftedItemDefs.Add(stack.itemDef);
        IncrementItemsCrafted(stack.qty);
    }

    private void HandleItemSold(ResourceStack stack)
    {
        if (craftedItemDefs.Contains(stack.itemDef)) IncrementCraftedItemsSold(stack.qty);
    }

    private void HandleUnitHired(EntityDef def, HireRole role)
    {
        IncrementUnitsHired(1);
        if (role == HireRole.Adventurer) IncrementAdventurersHired(1);
        else if (role == HireRole.Porter) IncrementPortersHired(1);
    }

    private void HandleCustomerServed()
    {
        IncrementCustomersServed(1);
    }

    private void HandleHandServe()
    {
        totalHandServes++;
        milestoneCheckPending = true;
    }

    private void HandleContractCompleted(Contract _)
    {
        totalContractsCompleted++;
        milestoneCheckPending = true;
    }

    private void HandleAdventurerPromoted(EntityBase entity, string oldRole, string newRole)
    {
        IncrementAdventurersRankedUp(1);
    }

    // ===== MILESTONE LOADING =====

    private void LoadMilestones()
    {
        // Load all milestone definitions from Resources folder
        var loadedMilestones = Resources.LoadAll<StarMilestoneDef>("Milestones");
        allMilestones = new List<StarMilestoneDef>(loadedMilestones.Where(m => m != null));

        if (showDebugLogs)
        {
            Debug.Log($"[ProgressionManager] Loaded {allMilestones.Count} milestones");
            foreach (var milestone in allMilestones.GroupBy(m => m.starLevel))
            {
                Debug.Log($"  {milestone.Key}★: {milestone.Count()} milestones");
            }
        }
    }

    private void LoadStarRewards()
    {
        var loadedRewards = Resources.LoadAll<StarRewardDef>("Rewards");
        starRewards = new List<StarRewardDef>(loadedRewards);

        if (showDebugLogs)
        {
            Debug.Log($"[ProgressionManager] Loaded {starRewards.Count} star rewards");
            foreach (var reward in starRewards)
            {
                Debug.Log($"  {reward.starLevel}★: {reward.rewardTitle}");
            }
        }
    }

    /// <summary>
    /// Flag next-star milestones that just hit their target as reached (claimable).
    /// Rewards and the star itself are granted by TryClaimMilestone.
    /// </summary>
    private void CheckMilestones()
    {
        if (currentStars >= 5) return; // Already max stars

        int targetStar = currentStars + 1;
        var milestones = GetMilestonesForStar(targetStar);

        if (milestones.Count == 0)
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] No milestones defined for {targetStar}★");
            return;
        }

        foreach (var milestone in milestones)
        {
            if (!reachedMilestones.Contains(milestone) && IsMilestoneComplete(milestone))
                MarkReached(milestone);
        }
    }

    private void MarkReached(StarMilestoneDef milestone)
    {
        if (!reachedMilestones.Add(milestone)) return;
        GameSignals.RaiseMilestoneReached(milestone);
    }

    public bool IsMilestoneReached(StarMilestoneDef milestone) => milestone != null && reachedMilestones.Contains(milestone);
    public bool IsMilestoneClaimed(StarMilestoneDef milestone) => milestone != null && claimedMilestones.Contains(milestone);

    /// <summary>Reached but not yet claimed (claimed ⊆ reached, so a count difference).</summary>
    public int ClaimableCount => reachedMilestones.Count - claimedMilestones.Count;

    /// <summary>
    /// Claim a reached milestone: pays goldReward as a coin flight to the gold counter, grants its unlock
    /// reward, then awards the star once every milestone of the tier is claimed.
    /// uiCoinFlight(coins, onEachArrival) runs the UI-layer shower; it returns false (having called nothing)
    /// when it can't, and the world burst from coinOrigin takes over.
    /// </summary>
    public bool TryClaimMilestone(StarMilestoneDef milestone, Vector3 coinOrigin,
        System.Func<int, System.Action, bool> uiCoinFlight = null)
    {
        if (!IsMilestoneReached(milestone) || !claimedMilestones.Add(milestone))
            return false;

        PayMilestoneGold(milestone.goldReward, coinOrigin, uiCoinFlight);
        // Claim payouts are granted, not earned — keep them out of the GoldEarned milestone counter
        // (the banking path increments it on arrival; this nets it to zero).
        totalGoldEarned -= milestone.goldReward;
        ContractManager.Instance?.GrantSeals(milestone.sealReward);
        GrantMilestoneReward(milestone);
        GameSignals.RaiseMilestoneClaimed(milestone);

        int targetStar = currentStars + 1;
        var tier = GetMilestonesForStar(targetStar);
        if (tier.Count > 0 && tier.All(claimedMilestones.Contains))
        {
            AwardStar(targetStar);
            milestoneCheckPending = true; // next tier may already be met
        }
        return true;
    }

    // Gold banks as the coins land (house rule): UI shower → world burst → direct, every path banks in full.
    // Public: offline earnings (SaveManager) pay out through the same chain. bank defaults to Inventory.AddGold.
    public static void PayMilestoneGold(int amount, Vector3 from, System.Func<int, System.Action, bool> uiCoinFlight,
        System.Action<int> bank = null)
    {
        if (amount <= 0) return;
        bank ??= Inventory.Instance.AddGold;

        int coins = Mathf.Clamp(amount / 25, 14, 36);
        int share = amount / coins;
        int left = coins;
        // Last coin to land carries the remainder, so the total is exact whatever the arrival order
        System.Action land = () => bank(--left == 0 ? amount - share * (coins - 1) : share);

        if (uiCoinFlight != null && uiCoinFlight(coins, land)) return;
        if (ItemExplosionVFX.Instance != null)
            ItemExplosionVFX.Instance.SpawnExplosion(null, from, coins, coins, onEachArrival: land);
        else
            bank(amount);
    }

    /// <summary>Debug: flag a milestone reached without grinding its counter.</summary>
    public void ForceReachMilestone(StarMilestoneDef milestone)
    {
        if (milestone != null) MarkReached(milestone);
    }

/// <summary>
/// Grant reward for completing a milestone (if reward is defined).
/// Handles unlocking upgrades, features, recipes, etc.
/// </summary>
private void GrantMilestoneReward(StarMilestoneDef milestone)
{
    if (milestone.reward == null)
        return; // No reward defined

    var reward = milestone.reward;

    if (showDebugLogs)
        Debug.Log($"[ProgressionManager] Milestone '{milestone.description}' completed! Granting reward: {reward.rewardType}");

    switch (reward.rewardType)
    {
        case RewardType.None:
            // Just milestone completion, no special reward
            break;

        case RewardType.UnlockUpgrade:
            // Makes upgrade available for purchase (doesn't grant it for free)
            // You'd implement this with an "available upgrades" system
            if (showDebugLogs)
                Debug.Log($"[ProgressionManager] {reward.upgradeToUnlock?.name} is now available for purchase!");
            break;

        case RewardType.GrantUpgrade:
            // Gives upgrade for free (tutorial rewards)
            if (reward.upgradeToUnlock != null)
            {
                ownedUpgrades.Add(reward.upgradeToUnlock);
                OnUpgradePurchased?.Invoke(reward.upgradeToUnlock);
                
                if (showDebugLogs)
                    Debug.Log($"[ProgressionManager] Granted {reward.upgradeToUnlock.name} for free!");
            }
            break;

        case RewardType.UnlockFeature:
            // Enable game feature (handled by listeners to OnUpgradePurchased or custom events)
            if (showDebugLogs)
                Debug.Log($"[ProgressionManager] Feature unlocked: {reward.featureToUnlock}");
            break;

        case RewardType.UnlockRecipe:
            // Enable crafting recipe
            if (reward.recipeToUnlock != null && CraftingManager.Instance != null)
            {
                CraftingManager.Instance.EnableRecipe(reward.recipeToUnlock);
                
                if (showDebugLogs)
                    Debug.Log($"[ProgressionManager] Recipe unlocked: {reward.recipeToUnlock.name}");
            }
            break;

        case RewardType.UnlockLayer:
            // Usually handled by star system, but can override
            break;

        case RewardType.SpawnNPC:
            // Future: spawn special NPCs
            if (showDebugLogs)
                Debug.Log($"[ProgressionManager] NPC spawn triggered (not implemented yet)");
            break;
    }

    // Show notification to player (you'd implement UI for this)
    // NotificationManager.Instance?.ShowReward(reward.rewardMessage, reward.rewardIcon);
}

        

    // ===== SPAWNER REGISTRATION (existing system) =====

    public static void RegisterSpawner(Spawner spawner)
    {
        if (spawner != null && !registeredSpawners.Contains(spawner))
        {
            registeredSpawners.Add(spawner);
        }
    }

    public static void UnregisterSpawner(Spawner spawner)
    {
        registeredSpawners.Remove(spawner);
    }

    // ===== STAR SYSTEM =====

    /// <summary>
    /// Get current star rating (1-5).
    /// </summary>
    public int GetCurrentStars()
    {
        return currentStars;
    }

    /// <summary>
    /// Get number of unlocked dungeon layers (equals maxUnlockedLayer).
    /// </summary>
    public int GetUnlockedLayerCount()
    {
        return maxUnlockedLayer;
    }

    /// <summary>
    /// Award a star and unlock corresponding layer.
    /// Also grants any rewards defined for this star.
    /// Fires OnStarEarned and OnLayerUnlocked events.
    /// </summary>
    private void AwardStar(int star)
    {
        if (star <= currentStars)
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] Attempted to award {star}★ but already at {currentStars}★");
            return;
        }

        if (star > 5)
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] Attempted to award {star}★ but max is 5★");
            return;
        }

        currentStars = star;
        foreach (MilestoneType t in System.Enum.GetValues(typeof(MilestoneType)))
            if (CountsFromStar(t)) starBaseline[t] = RawValue(t, null);   // the next star's running counts start here

        // Unlock corresponding layer (0★ = Layer 1, 1★ = Layer 2, etc.)
        int layerToUnlock = star + 1;
        if (layerToUnlock <= 10 && layerToUnlock > maxUnlockedLayer)
        {
            UnlockLayer(layerToUnlock);
        }

        // Grant star rewards (+ the one-time seal injection, granted with the fanfare)
        GrantStarReward(star);
        ContractManager.Instance?.GrantSeals(StarSeals[star - 1]);

        // Fire events
        OnStarEarned?.Invoke(star);
        GameSignals.RaiseStarEarned(star);

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] ★ Earned {star}★! Layer {layerToUnlock} unlocked.");
    }

    /// <summary>The reward def for a star, or null (read by the star fanfare's unlock list).</summary>
    public StarRewardDef GetStarReward(int star) => starRewards.Find(r => r != null && r.starLevel == star);

    private void GrantStarReward(int star)
    {
        var reward = starRewards.Find(r => r.starLevel == star);

        if (reward == null)
        {
            if (showDebugLogs)
                Debug.Log($"[ProgressionManager] No reward defined for {star}★");
            return;
        }

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Granting {star}★ reward: {reward.rewardTitle}");

        // Unlock upgrades for purchase (add to shop)
        if (reward.upgradesAvailableForPurchase != null)
        {
            foreach (var upgrade in reward.upgradesAvailableForPurchase)
            {
                if (upgrade != null && !availableUpgrades.Contains(upgrade))
                {
                    availableUpgrades.Add(upgrade);

                    if (showDebugLogs)
                        Debug.Log($"[ProgressionManager] Available for purchase: {upgrade.upgradeName}");
                }
            }
        }

        // Grant upgrades for free
        if (reward.upgradesGranted != null)
        {
            foreach (var upgrade in reward.upgradesGranted)
            {
                if (upgrade != null && !ownedUpgrades.Contains(upgrade))
                {
                    ownedUpgrades.Add(upgrade);
                    OnUpgradePurchased?.Invoke(upgrade);

                    if (showDebugLogs)
                        Debug.Log($"[ProgressionManager] Granted for free: {upgrade.upgradeName}");
                }
            }
        }

        // Unlock recipes
        if (reward.recipesUnlocked != null && CraftingManager.Instance != null)
        {
            foreach (var recipe in reward.recipesUnlocked)
            {
                if (recipe != null)
                {
                    CraftingManager.Instance.EnableRecipe(recipe);

                    if (showDebugLogs)
                        Debug.Log($"[ProgressionManager] Unlocked recipe: {recipe.name}");
                }
            }
        }

        // Show reward notification
        // NotificationManager.Instance?.ShowStarReward(reward);
    }

    // ===== MILESTONE SYSTEM =====

    /// <summary>
    /// Get all milestones for a specific star tier.
    /// </summary>
    public List<StarMilestoneDef> GetMilestonesForStar(int star)
    {
        return allMilestones.Where(m => m != null && m.starLevel == star).OrderBy(m => m.sortOrder).ThenBy(m => m.name).ToList();
    }

    /// <summary>
    /// Check if a milestone is complete.
    /// </summary>
    public bool IsMilestoneComplete(StarMilestoneDef milestone)
    {
        if (milestone == null) return false;
        if (milestone.milestoneType == MilestoneType.UpgradePurchased)
            return milestone.requiredUpgrade != null && ownedUpgrades.Contains(milestone.requiredUpgrade);
        return GetMilestoneCurrentValue(milestone) >= Mathf.Max(1, milestone.targetValue);
    }

    /// <summary>
    /// Get milestone progress (0.0 to 1.0) for UI display.
    /// </summary>
    public float GetMilestoneProgress(StarMilestoneDef milestone)
    {
        if (milestone == null) return 0f;
        if (milestone.milestoneType == MilestoneType.UpgradePurchased)
            return IsMilestoneComplete(milestone) ? 1f : 0f;
        return Mathf.Clamp01((float)GetMilestoneCurrentValue(milestone) / Mathf.Max(1, milestone.targetValue));
    }

    /// <summary>
    /// Get current counter value for a milestone (for UI display).
    /// </summary>
    public int GetMilestoneCurrentValue(StarMilestoneDef milestone)
    {
        if (milestone == null) return 0;
        var t = milestone.milestoneType;
        int raw = RawValue(t, milestone);
        return CountsFromStar(t) && starBaseline.TryGetValue(t, out int b) ? Mathf.Max(0, raw - b) : raw;
    }

    /// <summary>Running counts (gold, kills, loot, crafting, sales, promotions) count from the star the guild is on; what the
    /// guild owns or has done (upgrades, depths, hires, unique items, contracts) stays absolute — a hire count from the star
    /// could block one behind full depths.</summary>
    private static bool CountsFromStar(MilestoneType t) => t is MilestoneType.GoldEarned or MilestoneType.MobsKilled
        or MilestoneType.LootCollected or MilestoneType.ItemsCrafted or MilestoneType.CraftedItemsSold
        or MilestoneType.CustomersServed or MilestoneType.AdventurerRankedUp or MilestoneType.UnitsPromoted;

    private int RawValue(MilestoneType type, StarMilestoneDef milestone)
    {
        return type switch
        {
            MilestoneType.GoldEarned => totalGoldEarned,
            MilestoneType.MobsKilled => totalMobsKilled,
            MilestoneType.UnitsHired => totalUnitsHired,
            MilestoneType.AdventurersHired => totalAdventurersHired,
            MilestoneType.PortersHired => totalPortersHired,
            MilestoneType.LootCollected => totalLootCollected,
            MilestoneType.ItemsCrafted => totalItemsCrafted,
            MilestoneType.CraftedItemsSold => totalCraftedItemsSold,
            MilestoneType.CustomersServed => totalCustomersServed,
            MilestoneType.CustomersServedByHand => totalHandServes,
            MilestoneType.ContractsCompleted => totalContractsCompleted,
            MilestoneType.UpgradePurchased => milestone != null && ownedUpgrades.Contains(milestone.requiredUpgrade) ? 1 : 0,
            // Only adventurers promote (rank up), so "units promoted" is the same counter
            MilestoneType.AdventurerRankedUp or MilestoneType.UnitsPromoted => totalAdventurersRankedUp,
            MilestoneType.AllLayersActive => CountStaffedLayers(),
            MilestoneType.UniqueItemsOwned => Inventory.Instance != null ? Inventory.Instance.DistinctItemCount : 0,
            _ => 0
        };
    }

    // Per-layer unit managers (deeper layers start inactive, hence Include); re-found after a scene reload destroys them.
    private MonoBehaviour[] layerManagers;

    /// <summary>Pure query: distinct layers with at least one adventurer or porter on them right now.</summary>
    private int CountStaffedLayers()
    {
        if (layerManagers == null || layerManagers.Length == 0 || layerManagers[0] == null)
            layerManagers = FindObjectsByType<AdventurerManager>(FindObjectsInactive.Include)
                .Concat<MonoBehaviour>(FindObjectsByType<PorterManager>(FindObjectsInactive.Include)).ToArray();

        int mask = 0;
        foreach (var m in layerManagers)
            if (m is IUnitManager um && um.GetTotalCount() > 0) mask |= 1 << um.LayerIndex;

        int layers = 0;
        for (; mask != 0; mask &= mask - 1) layers++;
        return layers;
    }

    // ===== MILESTONE INCREMENT METHODS =====

    public void IncrementGoldEarned(int amount)
    {
        totalGoldEarned += amount;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Gold earned: +{amount} (total: {totalGoldEarned})");
    }

    public void IncrementMobsKilled(int count)
    {
        totalMobsKilled += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Mobs killed: +{count} (total: {totalMobsKilled})");
    }

    public void IncrementUnitsHired(int count)
    {
        totalUnitsHired += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Units hired: +{count} (total: {totalUnitsHired})");
    }

    public void IncrementAdventurersHired(int count)
    {
        totalAdventurersHired += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Adventurers hired: +{count} (total: {totalAdventurersHired})");
    }

    public void IncrementPortersHired(int count)
    {
        totalPortersHired += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Porters hired: +{count} (total: {totalPortersHired})");
    }

    public void IncrementLootCollected(int count)
    {
        totalLootCollected += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Loot collected: +{count} (total: {totalLootCollected})");
    }

    public void IncrementItemsCrafted(int count)
    {
        totalItemsCrafted += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Items crafted: +{count} (total: {totalItemsCrafted})");
    }

    public void IncrementCraftedItemsSold(int count)
    {
        totalCraftedItemsSold += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Crafted items sold: +{count} (total: {totalCraftedItemsSold})");
    }

    public void IncrementCustomersServed(int count)
    {
        totalCustomersServed += count;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Customers served: +{count} (total: {totalCustomersServed})");
    }

    private void IncrementAdventurersRankedUp(int amount)
    {
        totalAdventurersRankedUp += amount;
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Adventurers ranked up: +{amount} (total: {totalAdventurersRankedUp})");
    }

    // ===== UPGRADE SYSTEM =====

    /// <summary>
    /// Check if player can purchase an upgrade (gold + materials + stars).
    /// </summary>
    public bool CanPurchaseUpgrade(GuildUpgradeDef upgrade)
    {
        if (upgrade == null) return false;
        if (ownedUpgrades.Contains(upgrade)) return false; // Already owned
        if (currentStars < upgrade.starRequirement) return false; // Insufficient stars
        if (upgrade.requiredUpgrade != null && !ownedUpgrades.Contains(upgrade.requiredUpgrade)) return false; // Previous rank first
        if (!Inventory.Instance.CanAfford(upgrade.goldCost)) return false; // Insufficient gold
        foreach (var m in upgrade.materials)
            if (Inventory.Instance.Get(m.Item.itemCategory, m.Item) < m.Qty) return false; // Short on materials (floors ignored)

        return true;
    }

    public bool IsSavingFor(GuildUpgradeDef upgrade) => savingFor.Contains(upgrade);
    private const string LevelSaveKey = "Lv:", SlotSaveKey = "Slot:";   // levelled cards ride the savingFor list as "Lv:Counter" etc.

    public void SetSavingFor(GuildUpgradeDef upgrade, bool on)
    {
        if (upgrade != null && (on ? savingFor.Add(upgrade) : savingFor.Remove(upgrade)))
            GameSignals.RaiseCraftingConfigChanged();   // crafting / workshop states re-read what's usable
    }

    public bool IsSavingFor(CraftingStation s) => savingSlots.Contains(s);

    public void SetSavingFor(CraftingStation s, bool on)
    {
        if (on ? savingSlots.Add(s) : savingSlots.Remove(s))
            GameSignals.RaiseCraftingConfigChanged();
    }

    public bool IsSavingFor(ShopUpgrade u) => savingLevels.Contains(u);

    public void SetSavingFor(ShopUpgrade u, bool on)
    {
        if (on ? savingLevels.Add(u) : savingLevels.Remove(u))
            GameSignals.RaiseCraftingConfigChanged();
    }

    /// <summary>Units of the item held back for the upgrades being saved up for (on top of the player's KEEP floor).</summary>
    public int SavedFor(ItemDef item)
    {
        int n = 0;
        foreach (var u in savingFor)
            foreach (var m in u.materials)
                if (m.Item == item) n += m.Qty;
        var cm = CraftingManager.Instance;
        if (cm != null)
            foreach (var st in savingSlots)
                if (cm.GetSlotMaterial(st) == item) n += cm.GetSlotMaterialCost(st);
        foreach (var u in savingLevels)
            if (ShopLevels.Material(u, GetShopLevel(u)) == item) n += ShopLevels.MaterialQty(u, GetShopLevel(u));
        return n;
    }

    public bool IsUpgradeAvailable(GuildUpgradeDef upgrade)
    {
        return availableUpgrades.Contains(upgrade) && !ownedUpgrades.Contains(upgrade);
    }

    public List<GuildUpgradeDef> GetAvailableUpgrades()
    {
        return availableUpgrades.Where(u => !ownedUpgrades.Contains(u)).ToList();
    }

    /// <summary>
    /// Purchase an upgrade (deducts gold, adds to owned, checks milestones).
    /// Returns true if successful.
    /// </summary>
    public bool PurchaseUpgrade(GuildUpgradeDef upgrade)
    {
        if (!CanPurchaseUpgrade(upgrade))
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] Cannot purchase {upgrade.upgradeName} - requirements not met");
            return false;
        }

        // Deduct gold via Inventory
        if (!Inventory.Instance.TrySpendGold(upgrade.goldCost))
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] Failed to spend gold for {upgrade.upgradeName}");
            return false;
        }
        var inv = Inventory.Instance;
        foreach (var m in upgrade.materials)
            inv.TryRemove(inv.GetInventoryType(m.Item.itemCategory), m.Item, m.Qty);   // checked in CanPurchaseUpgrade

        // Add to owned
        ownedUpgrades.Add(upgrade);
        savingFor.Remove(upgrade);

        // Fire event (CraftingManager, etc. can listen)
        OnUpgradePurchased?.Invoke(upgrade);

        // Check if this completes any milestones
        milestoneCheckPending = true;

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Purchased: {upgrade.upgradeName} ({upgrade.goldCost}g)");

        return true;
    }

    /// <summary>
    /// Check if an upgrade is owned.
    /// </summary>
    public bool IsUpgradeOwned(GuildUpgradeDef upgrade)
    {
        return upgrade != null && ownedUpgrades.Contains(upgrade);
    }

    /// <summary>Any owned upgrade of this type (global upgrades such as the crafting stations). No-alloc.</summary>
    public bool HasUpgrade(UpgradeType type)
    {
        foreach (var u in ownedUpgrades)
            if (u != null && u.upgradeType == type) return true;
        return false;
    }

    /// <summary>Owned upgrades of this type (ranked upgrades such as Porter Lodging I–III). No-alloc.</summary>
    public int CountUpgrades(UpgradeType type)
    {
        int n = 0;
        foreach (var u in ownedUpgrades)
            if (u != null && u.upgradeType == type) n++;
        return n;
    }

    /// <summary>
    /// Check if a layer-specific upgrade is owned (e.g., Elevator on Layer 2).
    /// </summary>
    public bool IsUpgradeOwned(UpgradeType type, int layer)
    {
        return ownedUpgrades.Any(u => u.upgradeType == type && u.layerSpecific && u.targetLayer == layer);
    }

    // ===== LAYER SYSTEM (existing, preserved) =====

    public List<ItemDef> GetAvailableItems(ItemCategory category, float maxBudget)
    {
        if (cachedForLayer != maxUnlockedLayer)
        {
            RebuildAvailableItemsCache();
        }

        if (!availableItemsCache.ContainsKey(category))
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] No items found for category: {category}");
            return new List<ItemDef>();
        }

        var affordable = availableItemsCache[category]
            .Where(item => item.sellPrice <= maxBudget)
            .ToList();

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Found {affordable.Count} {category} items within budget {maxBudget}g");

        return affordable;
    }

    public ItemDef GetRandomAvailableItem(ItemCategory category, float maxBudget)
    {
        var available = GetAvailableItems(category, maxBudget);
        
        if (available.Count == 0)
        {
            if (showDebugLogs)
                Debug.LogWarning($"[ProgressionManager] No available items for category {category} within budget {maxBudget}g");
            return null;
        }

        return available[UnityEngine.Random.Range(0, available.Count)];
    }

    public void UnlockLayer(int layer)
    {
        if (layer <= maxUnlockedLayer)
        {
            Debug.LogWarning($"[ProgressionManager] Layer {layer} is already unlocked");
            return;
        }

        maxUnlockedLayer = layer;
        RebuildAvailableItemsCache();
        GameSignals.RaiseLayerUnlocked(layer);

        if (showDebugLogs)
            Debug.Log($"[ProgressionManager] Unlocked layer {layer}! Rebuilding available items cache.");
    }

    private void RebuildAvailableItemsCache()
    {
        availableItemsCache.Clear();

        if (registeredSpawners.Count == 0)
        {
            Debug.LogWarning("[ProgressionManager] No spawners registered! Make sure Spawner.Awake() calls RegisterSpawner()");
            return;
        }

        HashSet<ItemDef> collectedItems = new HashSet<ItemDef>();

        foreach (var spawner in registeredSpawners)
        {
            if (spawner == null) continue;

            if (spawner.layerIndex <= maxUnlockedLayer && spawner.layerIndex > 0)
            {
                foreach (var candidate in spawner.candidates)
                {
                    if (candidate == null) continue;

                    MobDef mobDef = candidate as MobDef;
                    if (mobDef != null)
                    {
                        foreach (var itemDef in mobDef.loot)
                        {
                            if (itemDef != null)
                            {
                                collectedItems.Add(itemDef);
                            }
                        }
                    }
                }
            }
        }

        foreach (var item in collectedItems)
        {
            if (!availableItemsCache.ContainsKey(item.itemCategory))
            {
                availableItemsCache[item.itemCategory] = new List<ItemDef>();
            }

            availableItemsCache[item.itemCategory].Add(item);
        }

        cachedForLayer = maxUnlockedLayer;

        if (showDebugLogs)
        {
            Debug.Log($"[ProgressionManager] Cache rebuilt for layers 1-{maxUnlockedLayer}:");
            Debug.Log($"  Found {registeredSpawners.Count} registered spawners");
            foreach (var kvp in availableItemsCache)
            {
                Debug.Log($"  {kvp.Key}: {kvp.Value.Count} items");
            }
        }
    }

    // ===== SAVE / LOAD =====
    // SO references persist as asset names (renaming an asset orphans it in old saves).

    public ProgressionSave ToSave() => new ProgressionSave
    {
        stars = currentStars,
        maxUnlockedLayer = maxUnlockedLayer,
        goldEarned = totalGoldEarned,
        mobsKilled = totalMobsKilled,
        unitsHired = totalUnitsHired,
        adventurersHired = totalAdventurersHired,
        portersHired = totalPortersHired,
        lootCollected = totalLootCollected,
        itemsCrafted = totalItemsCrafted,
        craftedItemsSold = totalCraftedItemsSold,
        customersServed = totalCustomersServed,
        handServes = totalHandServes,
        contractsCompleted = totalContractsCompleted,
        adventurersRankedUp = totalAdventurersRankedUp,
        craftedItemTypes = craftedItemDefs.Where(d => d != null).Select(d => d.name).ToList(),
        reachedMilestones = reachedMilestones.Where(m => m != null).Select(m => m.name).ToList(),
        claimedMilestones = claimedMilestones.Where(m => m != null).Select(m => m.name).ToList(),
        savingFor = savingFor.Where(u => u != null).Select(u => u.name).Concat(savingLevels.Select(u => LevelSaveKey + u)).Concat(savingSlots.Select(st => SlotSaveKey + st)).ToList(),
        counterLevel = shopLevels[(int)ShopUpgrade.Counter],
        shelvesLevel = shopLevels[(int)ShopUpgrade.Shelves],
        porterBootsLevel = shopLevels[(int)ShopUpgrade.PorterBoots],
        starBaseline = starBaseline.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
    };

    private static int RanksOwned(List<string> owned, string ladder) =>
        owned == null ? 0 : new[] { " I", " II", " III" }.Count(r => owned.Contains(ladder + r));

    public List<string> OwnedUpgradeNames() => ownedUpgrades.Where(u => u != null).Select(u => u.name).ToList();

    /// <summary>
    /// Cold-boot restore (SaveManager, before other Starts so activators and UI build from it).
    /// Purchasable upgrades are re-derived from the star rewards already earned; no events fire here.
    /// </summary>
    public void LoadFrom(ProgressionSave p, List<string> ownedUpgradeNames)
    {
        currentStars = p.stars;
        maxUnlockedLayer = p.maxUnlockedLayer;
        totalGoldEarned = p.goldEarned;
        totalMobsKilled = p.mobsKilled;
        totalUnitsHired = p.unitsHired;
        totalAdventurersHired = p.adventurersHired;
        totalPortersHired = p.portersHired;
        totalLootCollected = p.lootCollected;
        totalItemsCrafted = p.itemsCrafted;
        totalCraftedItemsSold = p.craftedItemsSold;
        totalCustomersServed = p.customersServed;
        totalHandServes = p.handServes;
        totalContractsCompleted = p.contractsCompleted;
        starBaseline.Clear();
        if (p.starBaseline != null)
            foreach (var kv in p.starBaseline)
                if (System.Enum.TryParse(kv.Key, out MilestoneType t)) starBaseline[t] = kv.Value;
        totalAdventurersRankedUp = p.adventurersRankedUp;
        // -1 = a save from before the levelled ladders: convert its owned Quick Counter / Shelves I–III ranks
        shopLevels[(int)ShopUpgrade.Counter] = p.counterLevel >= 0 ? p.counterLevel : ShopLevels.CounterLevelForRanks(RanksOwned(ownedUpgradeNames, "Quick Counter"));
        shopLevels[(int)ShopUpgrade.Shelves] = p.shelvesLevel >= 0 ? p.shelvesLevel : ShopLevels.ShelvesLevelForRanks(RanksOwned(ownedUpgradeNames, "Shelves"));
        shopLevels[(int)ShopUpgrade.PorterBoots] = p.porterBootsLevel;

        craftedItemDefs.Clear();
        var items = SaveManager.ItemsByName();
        foreach (var name in p.craftedItemTypes)
            if (items.TryGetValue(name, out var item)) craftedItemDefs.Add(item);
        reachedMilestones = new HashSet<StarMilestoneDef>(allMilestones.Where(m => p.reachedMilestones.Contains(m.name)));
        claimedMilestones = new HashSet<StarMilestoneDef>(allMilestones.Where(m => p.claimedMilestones.Contains(m.name)));
        ownedUpgrades = new HashSet<GuildUpgradeDef>(
            Resources.LoadAll<GuildUpgradeDef>("Guild Upgrades").Where(u => ownedUpgradeNames.Contains(u.name)));
        savingFor.Clear();
        savingLevels.Clear();
        savingSlots.Clear();
        if (p.savingFor != null)
        {
            foreach (var u in Resources.LoadAll<GuildUpgradeDef>("Guild Upgrades"))
                if (p.savingFor.Contains(u.name) && !ownedUpgrades.Contains(u)) savingFor.Add(u);
            foreach (var key in p.savingFor)
                if (key.StartsWith(LevelSaveKey) && System.Enum.TryParse(key.Substring(LevelSaveKey.Length), out ShopUpgrade su)) savingLevels.Add(su);
                else if (key.StartsWith(SlotSaveKey) && System.Enum.TryParse(key.Substring(SlotSaveKey.Length), out CraftingStation st)) savingSlots.Add(st);
        }

        availableUpgrades.Clear();
        foreach (var reward in starRewards)
            if (reward != null && reward.starLevel <= currentStars && reward.upgradesAvailableForPurchase != null)
                availableUpgrades.UnionWith(reward.upgradesAvailableForPurchase.Where(u => u != null));

        RebuildAvailableItemsCache();
        milestoneCheckPending = true;
    }

    /// <summary>Re-enables recipes unlocked by earned stars and claimed milestones.
    /// Runs after CraftingManager.Start (EnableRecipe needs its inventory ref).</summary>
    public void EnableUnlockedRecipes()
    {
        if (CraftingManager.Instance == null) return;
        foreach (var reward in starRewards)
            if (reward != null && reward.starLevel <= currentStars && reward.recipesUnlocked != null)
                foreach (var recipe in reward.recipesUnlocked)
                    if (recipe != null) CraftingManager.Instance.EnableRecipe(recipe);

        foreach (var m in claimedMilestones)
            if (m.reward != null && m.reward.rewardType == RewardType.UnlockRecipe && m.reward.recipeToUnlock != null)
                CraftingManager.Instance.EnableRecipe(m.reward.recipeToUnlock);
    }

    // ===== DEBUG CONTEXT MENU =====

    [ContextMenu("Debug: Award 2★")]
    private void Debug_Award2Star()
    {
        AwardStar(2);
    }

    [ContextMenu("Debug: Grant 10000 Gold Progress")]
    private void Debug_Grant1000Gold()
    {
        IncrementGoldEarned(10000);
    }

    [ContextMenu("Debug: Complete All 2★ Milestones")]
    private void Debug_Complete2StarMilestones()
    {
        var milestones = GetMilestonesForStar(2);
        foreach (var milestone in milestones)
        {
            switch (milestone.milestoneType)
            {
                case MilestoneType.GoldEarned:
                    totalGoldEarned = milestone.targetValue;
                    break;
                case MilestoneType.MobsKilled:
                    totalMobsKilled = milestone.targetValue;
                    break;
                case MilestoneType.UnitsHired:
                    totalUnitsHired = milestone.targetValue;
                    break;
                case MilestoneType.LootCollected:
                    totalLootCollected = milestone.targetValue;
                    break;
                case MilestoneType.ItemsCrafted:
                    totalItemsCrafted = milestone.targetValue;
                    break;
                case MilestoneType.UpgradePurchased:
                    if (milestone.requiredUpgrade != null && !ownedUpgrades.Contains(milestone.requiredUpgrade))
                    {
                        // Force add upgrade without gold cost for debug
                        ownedUpgrades.Add(milestone.requiredUpgrade);
                        OnUpgradePurchased?.Invoke(milestone.requiredUpgrade);
                    }
                    break;
            }
        }
        CheckMilestones();
        Debug.Log("[ProgressionManager] Completed all 2★ milestones");
    }

    [ContextMenu("Debug: Print Milestone Progress")]
    private void Debug_PrintMilestoneProgress()
    {
        int targetStar = currentStars + 1;
        var milestones = GetMilestonesForStar(targetStar);

        Debug.Log($"=== Milestone Progress ({targetStar}★) ===");
        foreach (var milestone in milestones)
        {
            bool complete = IsMilestoneComplete(milestone);
            float progress = GetMilestoneProgress(milestone);
            int current = GetMilestoneCurrentValue(milestone);
            
            string status = complete ? "✓" : "✗";
            Debug.Log($"  {status} {milestone.description}: {current}/{milestone.targetValue} ({progress * 100:F0}%)");
        }
    }

    [ContextMenu("Debug: Print Available Items")]
    private void Debug_PrintAvailableItems()
    {
        Debug.Log($"=== Available Items (Layers 1-{maxUnlockedLayer}) ===");
        
        foreach (var kvp in availableItemsCache)
        {
            Debug.Log($"\n{kvp.Key} ({kvp.Value.Count} items):");
            foreach (var item in kvp.Value)
            {
                Debug.Log($"  - {item.displayName} ({item.sellPrice}g)");
            }
        }
    }

    [ContextMenu("Debug: Unlock Next Layer")]
    private void Debug_UnlockNextLayer()
    {
        if (maxUnlockedLayer < 10)
        {
            UnlockLayer(maxUnlockedLayer + 1);
            Debug.Log($"[ProgressionManager] Unlocked layer {maxUnlockedLayer}");
        }
        else
        {
            Debug.Log("[ProgressionManager] All layers already unlocked!");
        }
    }

    [ContextMenu("Debug: Reset to Layer 1")]
    private void Debug_ResetProgression()
    {
        maxUnlockedLayer = 1;
        currentStars = 1;
        ownedUpgrades.Clear();
        System.Array.Clear(shopLevels, 0, shopLevels.Length);
        savingLevels.Clear();
        savingSlots.Clear();
        starBaseline.Clear();
        reachedMilestones.Clear();
        claimedMilestones.Clear();
        totalGoldEarned = 0;
        totalMobsKilled = 0;
        totalUnitsHired = 0;
        totalAdventurersHired = 0;
        totalPortersHired = 0;
        totalLootCollected = 0;
        totalItemsCrafted = 0;
        totalCraftedItemsSold = 0;
        totalCustomersServed = 0;
        totalHandServes = 0;
        totalContractsCompleted = 0;
        RebuildAvailableItemsCache();
        Debug.Log("[ProgressionManager] Reset to 1★, layer 1");
    }

    [ContextMenu("Debug: Print Registered Spawners")]
    private void Debug_PrintSpawners()
    {
        Debug.Log($"=== Registered Spawners ({registeredSpawners.Count}) ===");
        foreach (var spawner in registeredSpawners)
        {
            if (spawner != null)
                Debug.Log($"  - Layer {spawner.layerIndex}: {spawner.name} ({spawner.candidates.Count} candidates)");
        }
    }
}