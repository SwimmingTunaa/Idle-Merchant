using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Defines a purchasable guild upgrade (Forging Station, Research Station, Elevator, etc.).
/// Created as ScriptableObject asset for designer configuration.
/// </summary>
[CreateAssetMenu(fileName = "GuildUpgrade_", menuName = "Guild/Guild Upgrade", order = 0)]
public class GuildUpgradeDef : ScriptableObject
{
    [Header("Basic Info")]
    [Tooltip("Display name shown in UI")]
    public string upgradeName = "Forging Station";
    
    [Tooltip("Description shown in upgrade card")]
    [TextArea(2, 4)]
    public string description = "Unlock the crafting system to turn raw materials into valuable goods.";
    
    [Tooltip("Icon shown on upgrade card")]
    public Sprite icon;

    [Header("Requirements")]
    [Tooltip("Gold cost to purchase this upgrade")]
    public int goldCost = 5000;

    [Tooltip("Raw materials consumed on purchase, on top of the gold (stock floors ignored, like contract hand-ins). Empty = gold only")]
    public List<RecipeDef.Ingredient> materials = new();
    
    [Tooltip("Minimum stars required to see/purchase this upgrade (0 = always available)")]
    [Range(0, 5)]
    public int starRequirement = 1;

    [Tooltip("Upgrade that must be owned first (ranked upgrades: Porter Lodging II needs I). Empty = none")]
    public GuildUpgradeDef requiredUpgrade;

    [Header("Upgrade Type")]
    [Tooltip("What type of upgrade is this?")]
    public UpgradeType upgradeType = UpgradeType.ForgingStation;
    
    [Tooltip("Is this upgrade per-layer (Elevator) or global (Forging Station)?")]
    public bool layerSpecific = false;
    
    [Tooltip("If layer-specific, which layer does this affect? (1-10)")]
    [Range(1, 10)]
    public int targetLayer = 1;

    [Header("Research Unlock (Optional)")]
    [Tooltip("Does this upgrade require a research node to be unlocked first? (for Elevator/Teleporter)")]
    public bool requiresResearch = false;
    
    [Tooltip("If requiresResearch is true, which research node unlocks this? (optional for Phase 1)")]
    public string requiredResearchNodeID = "";
}

/// <summary>
/// Types of guild upgrades available.
/// Add new types here as systems are implemented.
/// </summary>
public enum UpgradeType
{
    ForgingStation,   // Crafting station: blades
    ResearchStation,  // Unlocks research tree
    Elevator,         // Faster porter transport (per layer)
    Teleporter,       // Instant porter transport (per layer)
    PorterLodging,    // Increases porter capacity
    StorageExpansion, // Increases inventory size
    GuildHall,        // Visual upgrade
    Smithy,           // Crafting station: armor (appended — values are serialized as ints)
    ArcaneWorkshop,   // Crafting station: charms/jewelry
    QueueRoom,        // +queue slots at the counter (ranked, global)
    QuickCounter,     // unused since the levelled ladder (ShopLevels); kept: values are serialized ints
    Shelves,          // unused since the levelled ladder (ShopLevels); kept: values are serialized ints
    PorterPacks,      // +1 porter carry per owned rank (ranked, global)
}
