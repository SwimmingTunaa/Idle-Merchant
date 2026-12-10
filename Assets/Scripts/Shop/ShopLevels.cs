using UnityEngine;

public enum ShopUpgrade { Counter, Shelves }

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

    public static int Cost(int level) => Mathf.RoundToInt(BaseCost * Mathf.Pow(CostGrowth, level));

    public static float ServeTime(float baseServe, int level) => ServeFloor + (baseServe - ServeFloor) * Mathf.Pow(ServeDecay, level);

    public static float WalkInBonus(int level) => WalkInPerLevel * level;

    public static float BrowseScale(int level) => BrowseFloor + (1f - BrowseFloor) * Mathf.Pow(BrowseDecay, level);

    // Old ranked saves → the level whose effect matches the rank (serve 2.4 / 1.8 / 1.2 s; walk-ins +15 / 30 / 45%)
    public static int CounterLevelForRanks(int ranks) => new[] { 0, 8, 20, 39 }[Mathf.Clamp(ranks, 0, 3)];
    public static int ShelvesLevelForRanks(int ranks) => 10 * Mathf.Clamp(ranks, 0, 3);
}
