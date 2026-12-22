using UnityEngine;

// Serialized only through ProgressionSave's named fields, never as ints; Porter Boots is the Porters section's levelled card
public enum ShopUpgrade { Counter, Shelves, PorterBoots }

/// <summary>
/// Quick Counter and Shelves are levelled ladders (no cap; the curves flatten past ~100), not ranked GuildUpgradeDefs.
/// Levels live on ProgressionManager (saved in ProgressionSave); every formula lives here so the shop code and the
/// Guild page's cards read the same numbers. Old saves: owned Quick Counter / Shelves I–III ranks convert in
/// ProgressionManager.LoadFrom (<see cref="CounterLevelForRanks"/> / <see cref="ShelvesLevelForRanks"/>).
/// </summary>
public static class ShopLevels
{
    // Cost: anchored to the old ranks (lv 10 ≈ 6k = rank I, lv 35 ≈ 36k = rank III, lv 100 ≈ 3.7M)
    public const float BaseCost = 2900f, CostGrowth = 1.074f;

    // Counter: serve time eases toward the floor (3 s → 2.3 @10, 1.6 @25, 1.0 @50, 0.6 @100)
    public const float ServeFloor = 0.5f, ServeDecay = 0.968f;

    // Shelves: +1.5% walk-ins per level (linear: demand is the income lever); browse time eases to 0.4×
    public const float WalkInPerLevel = 0.015f, BrowseFloor = 0.4f, BrowseDecay = 0.97f;

    // Shelf props appear at these levels (one per wall panel; ProgressionActivator ShelvesLevel)
    public static readonly int[] ShelfPropLevels = { 1, 25, 50 };

    // Porter Boots: +2% walk speed a level (carry is the ranked Porter Packs I–III upgrade, +1 each)
    public const float BootsPerLevel = 0.02f;

    // gold is an int: clamp so a very high level can't wrap negative (and read as affordable)
    public static int Cost(ShopUpgrade u, int level) => Mathf.RoundToInt(Mathf.Min(2e9f, BaseCost * Mathf.Pow(CostGrowth, level)));
    public static float BootsScale(int level) => 1f + BootsPerLevel * level;

    // From Lv 25 a level also costs one raw customers rarely take (2026-12-10 raw-flow sim: these piled up unsold):
    // depth 3 at 25–49, depth 4 at 50–74, depth 5 from 75 on, worth BandShare of the level's gold. The shares put a
    // band's material time near its gold time at a full guild's surplus; a thinly staffed depth makes it the wall.
    public const int MaterialFromLevel = 25, MaterialBand = 25;
    static readonly float[] BandShare = { 0.05f, 0.05f, 0.15f };
    static readonly string[,] BandItem =   // [band, ShopUpgrade]
        { { "Item_CrystalMote", "Item_CrystalMote", "Item_CrystalMote" },
          { "Item_Ectoplasm", "Item_Ectoplasm", "Item_Ectoplasm" },
          { "Item_InfernalHide", "Item_DemonHorn", "Item_InfernalHide" } };

    static int Band(int level) => level < MaterialFromLevel ? -1 : Mathf.Min((level - MaterialFromLevel) / MaterialBand, 2);

    /// <summary>The raw buying <paramref name="level"/> → level + 1 also costs, or null below Lv 25.</summary>
    public static ItemDef Material(ShopUpgrade u, int level)
    {
        int b = Band(level);
        return b < 0 ? null : Resources.Load<ItemDef>("Items/RawMaterials/" + BandItem[b, (int)u]);
    }

    public static int MaterialQty(ShopUpgrade u, int level)
    {
        var m = Material(u, level);
        return m == null ? 0 : Mathf.Max(1, Mathf.RoundToInt(Cost(u, level) * BandShare[Band(level)] / m.sellPrice));
    }

    public static float ServeTime(float baseServe, int level) => ServeFloor + (baseServe - ServeFloor) * Mathf.Pow(ServeDecay, level);

    public static float WalkInBonus(int level) => WalkInPerLevel * level;

    public static float BrowseScale(int level) => BrowseFloor + (1f - BrowseFloor) * Mathf.Pow(BrowseDecay, level);

    // Old ranked saves → the level whose effect matches the rank (serve 2.4 / 1.8 / 1.2 s; walk-ins +15 / 30 / 45%)
    public static int CounterLevelForRanks(int ranks) => new[] { 0, 8, 20, 39 }[Mathf.Clamp(ranks, 0, 3)];
    public static int ShelvesLevelForRanks(int ranks) => 10 * Mathf.Clamp(ranks, 0, 3);
}
