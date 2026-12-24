using UnityEngine;
using System.Collections.Generic;
/// <summary>
/// Manages porters for a single dungeon layer.
/// Inherits from UnitManager to get spawning, tracking, and limit logic.
/// Only implements porter-specific spawn initialization and transport setup.
/// </summary>
public class PorterManager : UnitManager<PorterAgent>
{
    [Header("Porter-Specific Config")]
    [Tooltip("Transport point porters use to reach shop (Ladder/Elevator/Teleporter)")]
    public TransportPoint transport;
    
    [Tooltip("Where porters deposit loot at shop")]
    public Transform depositPoint;

    [Header("Porter Lodging")]
    [Tooltip("Extra maxUnits per owned Porter Lodging rank (UpgradeType.PorterLodging), on every PorterManager")]
    [SerializeField] private int capacityPerLodging = 2;

    private int baseMaxUnits;
    private TransportPoint[] route;   // ladder chain up to the hall, built on first spawn

    // This depth's ladder, then each depth above's, ending with depth 1's (which lets out in the hall).
    // A missing depth ends the chain early; porters then bank at that ladder's top.
    private TransportPoint[] Route()
    {
        if (route != null) return route;
        var managers = FindObjectsByType<PorterManager>(FindObjectsInactive.Include);
        var chain = new List<TransportPoint>();
        for (int depth = LayerIndex; depth >= 1; depth--)
        {
            var m = System.Array.Find(managers, x => x.LayerIndex == depth);
            if (m == null || m.transport == null) break;
            chain.Add(m.transport);
        }
        return route = chain.ToArray();
    }

    protected override void Awake()
    {
        base.Awake();
        baseMaxUnits = MaxUnits;
        // Depths 1-3 carry a scene per-type cap of 5 on the (only) porter def, which Porter Lodging never raised:
        // the board said 5/7 but hiring stopped at 5 (Discord #bugs 0007). MaxUnits is the one porter cap.
        unitLimits.Clear();
        ProgressionManager.OnUpgradePurchased += OnUpgradePurchased;
    }

    // SaveManager restores owned upgrades before other Starts; purchases arrive through the signal
    protected override void Start()
    {
        base.Start();
        ApplyLodging();
        ApplyTransport();
    }

    void OnDestroy() => ProgressionManager.OnUpgradePurchased -= OnUpgradePurchased;

    private void OnUpgradePurchased(GuildUpgradeDef upgrade)
    {
        if (upgrade == null) return;
        if (upgrade.upgradeType == UpgradeType.PorterLodging) ApplyLodging();
        if (upgrade.upgradeType is UpgradeType.Elevator or UpgradeType.Teleporter) ApplyTransport();
    }

    // Per depth: this depth's ladder → Depth N Elevator → Depth N Teleporter (layerSpecific, targetLayer = N; the teleporter
    // needs the elevator). A teleporter hops porters from this ladder's base to its top — the floor above, or the hall for
    // depth 1 — and the rest of the chain is walked as usual (PorterAgent reads the mode as each leg starts, so the
    // chain set at spawn never needs re-sending).
    // Pads: each Ladder's "Teleport Pad" child + its "Teleport Exit" and Guild/Shop/Decor/"Teleport Exit (hall)" (Depth 1) are ProgressionActivators.
    private void ApplyTransport()
    {
        var pm = ProgressionManager.Instance;
        if (pm == null || transport == null) return;
        transport.SetMode(pm.IsUpgradeOwned(UpgradeType.Teleporter, LayerIndex) ? TransportType.Teleporter
                        : pm.IsUpgradeOwned(UpgradeType.Elevator, LayerIndex) ? TransportType.Elevator
                        : TransportType.Ladder);
    }

    private void ApplyLodging()
    {
        if (ProgressionManager.Instance != null)
            MaxUnits = baseMaxUnits + capacityPerLodging * ProgressionManager.Instance.CountUpgrades(UpgradeType.PorterLodging);
    }

    // ===== VALIDATION =====

    protected override void ValidateSetup()
    {
        // Don't call base - porters work on any layer, skip layer validation
        if (operationArea == null)
        {
            if (showDebugLogs)
                Debug.LogError($"[PorterManager Layer {LayerIndex}] operationArea is not assigned!");
        }

        if (transport == null)
        {
            if (showDebugLogs)
                Debug.LogError($"[PorterManager Layer {LayerIndex}] transport is not assigned!");
        }
        
        if (depositPoint == null)
        {
            if (showDebugLogs)
                Debug.LogError($"[PorterManager Layer {LayerIndex}] depositPoint is not assigned!");
        }
    }

    // ===== SPAWNING (Porter-Specific) =====

    /// <summary>
    /// Spawn and initialize a porter.
    /// Called by base class HireUnit().
    /// </summary>
    protected override PorterAgent SpawnUnit(EntityDef def)
    {
        if (operationArea == null)
        {
            Debug.LogError("[PorterManager] Cannot spawn - operationArea not set!");
            return null;
        }

        if (transport == null || depositPoint == null)
        {
            Debug.LogError("[PorterManager] Cannot spawn - transport or depositPoint not set!");
            return null;
        }

        PorterDef porterDef = def as PorterDef;
        if (porterDef == null)
        {
            Debug.LogError($"[PorterManager] {def.displayName} is not a PorterDef!");
            return null;
        }

        // Spawn using object pool
        PorterAgent porter = ObjectPoolManager.Instance.SpawnObject<PorterAgent>(
            porterDef,
            Spawner.GetRandomPointAboveSurface(operationArea),
            Quaternion.identity
        );

        if (porter == null)
        {
            Debug.LogError($"[PorterManager] ObjectPoolManager failed to spawn {def.displayName}!");
            return null;
        }

        // Initialize porter (spawner is null for hired porters)
        porter.Init(porterDef, LayerIndex, spawner: null, operationArea);
        
        // Set transport and deposit point
        porter.SetTransport(Route(), depositPoint.position);

        return porter;
    }

    public override bool HireUnit(HiringCandidate candidate)
    {
        if (!base.HireUnit(candidate))
            return false;

        GameSignals.RaiseUnitHired(candidate.entityDef, HireRole.Porter);
        return true;
    }

    // ===== LEGACY WRAPPERS (for backward compatibility) =====

    /// <summary>
    /// Wrapper for HireUnit() to maintain old API.
    /// Call HireUnit() directly in new code.
    /// </summary>
    public bool HirePorter(PorterDef def)
    {
        return HireUnit(def);
    }

    /// <summary>
    /// Hire from HiringCandidate.
    /// Applies identity and traits from candidate data.
    /// </summary>
    

    /// <summary>
    /// Spawn unit without applying random traits.
    /// Used by HireUnit(HiringCandidate) to apply candidate's traits instead.
    /// </summary>
    private PorterAgent SpawnUnitWithoutTraits(EntityDef def)
    {
        if (operationArea == null)
        {
            Debug.LogError("[PorterManager] Cannot spawn - operationArea not set!");
            return null;
        }

        PorterDef porterDef = def as PorterDef;
        if (porterDef == null)
        {
            Debug.LogError($"[PorterManager] {def.displayName} is not a PorterDef!");
            return null;
        }

        // Spawn using object pool
        PorterAgent agent = ObjectPoolManager.Instance.SpawnObject<PorterAgent>(
            porterDef,
            Spawner.GetRandomPointAboveSurface(operationArea),
            Quaternion.identity
        );

        if (agent == null)
        {
            Debug.LogError($"[PorterManager] ObjectPoolManager failed to spawn {def.displayName}!");
            return null;
        }

        // Initialize porter (without adding random traits)
        agent.Init(porterDef, LayerIndex, spawner: null, operationArea);
        
        // DON'T call random trait assignment here
        // Candidate will provide traits
        
        return agent;
    }

    /// <summary>
    /// Spawn porter from HiringCandidate with identity and traits.
    /// </summary>
    protected override PorterAgent SpawnUnitWithCandidate(HiringCandidate candidate)
    {
        if (operationArea == null)
        {
            Debug.LogError("[PorterManager] Cannot spawn - operationArea not set!");
            return null;
        }

        PorterDef porterDef = candidate.entityDef as PorterDef;
        if (porterDef == null)
        {
            Debug.LogError($"[PorterManager] {candidate.entityDef.displayName} is not a PorterDef!");
            return null;
        }

        // Spawn using object pool
        PorterAgent agent = ObjectPoolManager.Instance.SpawnObject<PorterAgent>(
            porterDef,
            Spawner.GetRandomPointAboveSurface(operationArea),
            Quaternion.identity
        );

        if (agent == null)
        {
            Debug.LogError($"[PorterManager] ObjectPoolManager failed to spawn {porterDef.displayName}!");
            return null;
        }

        // Initialize porter
        agent.Init(porterDef, LayerIndex, spawner: null, operationArea);
        
        // Apply identity — set on both EntityBase and IdentityComponent so all systems (and the save) agree
        if (candidate.identity != null)
        {
            agent.ApplyIdentity(candidate.identity);

            var identityComponent = agent.GetComponent<IdentityComponent>();
            if (identityComponent != null)
                identityComponent.ApplyIdentity(candidate.identity);
        }
        
        // Apply candidate's traits
        if (agent.traitComponent != null)
        {
            // Clear any default traits that might have been assigned
            agent.traitComponent.ClearTraits();
            
            // Add candidate's specific traits
            if (candidate.traits != null)
            {
                foreach (var trait in candidate.traits)
                {
                    agent.traitComponent.AddTrait(trait);
                }
                
                // Apply trait modifiers to stats
                agent.traitComponent.ApplyTraitsToStats(agent.Stats);
            }
        }
          
        // Set transport and deposit point
        agent.SetTransport(Route(), depositPoint.position);
        return agent;
    }

    // ===== MOVING BETWEEN DEPTHS (AdventurerCarry) — the adventurer pattern: respawn on the target depth from the
    // same def / identity / traits / looks, new instance before the old one goes. Loot in its arms banks into stock
    // (the save does the same); the move is the player's, so it isn't counted as a delivery.

    public static string MoveBlocker(PorterAgent agent, PorterManager to)
    {
        if (agent == null || to == null) return "—";
        if (to.LayerIndex == agent.layerIndex) return "Here";
        if (ProgressionManager.Instance != null && to.LayerIndex > ProgressionManager.Instance.maxUnlockedLayer) return "Locked";
        if (to.GetTotalCount() >= to.MaxUnits) return "Full";
        return null;
    }

    public static PorterAgent Move(PorterAgent agent, PorterManager to)
    {
        var from = ManagerFor(agent);
        if (from == null || MoveBlocker(agent, to) != null) return null;
        var moved = Respawn(agent, to);
        if (moved != null) from.RemoveUnit(agent);
        return moved;
    }

    public static string SwapBlocker(PorterAgent a, PorterAgent b) =>
        a == null || b == null || a == b || a.layerIndex == b.layerIndex ? "—" : null;

    public static bool Swap(PorterAgent a, PorterAgent b, out PorterAgent newA, out PorterAgent newB)
    {
        newA = newB = null;
        var ma = ManagerFor(a); var mb = ManagerFor(b);
        if (ma == null || mb == null || SwapBlocker(a, b) != null) return false;
        newA = Respawn(a, mb);
        newB = Respawn(b, ma);
        if (newA != null) ma.RemoveUnit(a);
        if (newB != null) mb.RemoveUnit(b);
        return newA != null && newB != null;
    }

    public static PorterManager ManagerFor(PorterAgent agent) => agent == null ? null : ManagerForLayer(agent.layerIndex);

    public static PorterManager ManagerForLayer(int layer)
    {
        foreach (var m in FindObjectsByType<PorterManager>())
            if (m.LayerIndex == layer) return m;
        return null;
    }

    private static PorterAgent Respawn(PorterAgent a, PorterManager to)
    {
        var inv = Inventory.Instance;
        if (inv != null)
            foreach (var s in a.CarriedLoot)
                if (s.itemDef != null && s.qty > 0) inv.Add(inv.GetInventoryType(s.itemDef.itemCategory), new ResourceStack(s.itemDef, s.qty, 0));
        var ic = a.GetComponent<IdentityComponent>();
        var candidate = new HiringCandidate
        {
            entityDef = a.def,
            identity = ic != null && ic.Identity != null ? ic.Identity : a.Identity,
            traits = a.traitComponent != null ? a.traitComponent.GetTraitsForSave() : System.Array.Empty<TraitInstance>(),
            appearanceIndices = a.appearanceManager != null ? a.appearanceManager.GetCurrentIndices() : default,
        };
        var moved = to.SpawnFromData(candidate);
        if (moved != null) a.despawnQuietly = true;   // it left, it didn't die
        return moved;
    }

    /// <summary>
    /// Wrapper for RemoveUnit() to maintain old API.
    /// Call RemoveUnit() directly in new code.
    /// </summary>
    public void RemovePorter(PorterAgent agent)
    {
        RemoveUnit(agent);
    }

    /// <summary>
    /// Get all active porters (wrapper for GetAllUnits).
    /// </summary>
    public System.Collections.Generic.List<PorterAgent> GetActivePorters()
    {
        return GetAllUnits();
    }

    /// <summary>
    /// Get available slots (legacy - kept for compatibility).
    /// </summary>
    public int GetAvailableSlots()
    {
        return GetTotalCapacity() - GetTotalCount();
    }
}