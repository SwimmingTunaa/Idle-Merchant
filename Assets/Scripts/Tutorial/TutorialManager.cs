using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine.UIElements;
using UnityEngine;

/// <summary>
/// The tutorial (TUTORIAL_DESIGN.md): world pointers on the 1★ milestone chain (click cues over mobs / drops, the
/// LMB glyph by the hiring sign; once a crafting station is owned and nothing is pinned yet, the pointer over the station
/// and a glyph on the Workshop panel's first empty slot). Polled twice a second; counts ride <c>SaveData.tutorial</c>, an older save without the
/// chunk has nothing to learn. Scene singleton under System/.
/// </summary>
public class TutorialManager : MonoBehaviour
{
    public static TutorialManager Instance { get; private set; }

    public const int HintCount = 3;   // kills / pickups the world pointer shows for (same count as the serve / inspect glyphs)
    private const float PollEvery = 0.5f;

    [SerializeField] private bool showDebugLogs;

    /// <summary>Settings toggle: hides every pointer.</summary>
    public bool ShowTips = true;
    public static bool TipsOn => Instance == null || Instance.ShowTips;
    /// <summary>Clicker kills / click pickups so far (saved): the world pointer shows until each reaches HintCount.</summary>
    public int ClickKills, ClickPickups;
    public bool BoardOpened => done.Contains("board");

    private readonly HashSet<string> done = new();   // saved: "board" = the hiring board was opened once, "recipe" = a recipe was pinned
    private WorkshopProp[] stations;
    private float poll;

    private ClickerManager clicker;
    private TextMeshPro pointer;
    private Transform pointerTarget;
    private UnityEngine.UIElements.VisualElement signCue, flagCue, contractCue, wasdCue;
    private bool continued;    // past the boot menu (the WASD cue waits for it)
    private float moveHeld;    // seconds of camera-move input; 0.5 s retires the WASD cue

    // ═════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════

    void Awake() => Instance = this;

    void Start()
    {
        clicker = FindAnyObjectByType<ClickerManager>();
        stations = FindObjectsByType<WorkshopProp>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (SaveManager.NewGame) PauseMenuController.AfterContinue(ColdOpen);
        PauseMenuController.AfterContinue(() => continued = true);
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    /// <summary>Marks a step done (saved). "board" = the hiring board was opened once.</summary>
    public void Mark(string id) => done.Add(id);

    /// <summary>Settings → Reset tips: every pointer comes back.</summary>
    public void ResetAll()
    {
        done.Clear();
        ClickKills = ClickPickups = 0;
    }

    /// <summary>Camera opens on the shop; a new guild's first Continue eases it down to depth 1, where the game starts.</summary>
    private void ColdOpen()
    {
        var cam = CameraScrollController.Instance;
        if (cam != null) cam.JumpTo(DepthPoint(1));
    }

    // ═════════════════════════════════════════════
    // SAVE
    // ═════════════════════════════════════════════

    public TutorialSave ToSave() => new TutorialSave { done = new List<string>(done), clickKills = ClickKills, clickPickups = ClickPickups };

    /// <summary>null = a save from before the tutorial: a player who got this far has nothing to learn from it.</summary>
    public void LoadFrom(TutorialSave s)
    {
        done.Clear();
        if (s == null)
        {
            done.Add("board");
            done.Add("guild");
            done.Add("recipe");
            done.Add("contracts");
            done.Add("wasd");
            ClickKills = ClickPickups = HintCount;
            return;
        }
        if (s.done != null) done.UnionWith(s.done);
        ClickKills = s.clickKills;
        ClickPickups = s.clickPickups;
    }

    // ═════════════════════════════════════════════
    // WORLD POINTER
    // ═════════════════════════════════════════════

    public void OnClickKill() { if (ClickKills < HintCount) ClickKills++; }
    public void OnClickPickup() { if (ClickPickups < HintCount) ClickPickups++; }

    private bool PointerWanted => ShowTips && (ClickKills < HintCount || ClickPickups < HintCount);

    /// <summary>Oldest loose drop on depth 1 while pickups are owed, else the mob nearest the camera while kills are.</summary>
    private Transform PickPointerTarget()
    {
        // kills first: the first 1★ card is "Defeat 15", the second "Collect 25"
        if (ClickKills < HintCount && MobManager.Instance != null)
        {
            Transform best = null; float bestD = float.MaxValue;
            Vector3 eye = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            foreach (var m in MobManager.Instance.GetMobsOnLayer(1))
            {
                if (m == null || !m.IsAlive || m.IsDying) continue;
                float d = (m.transform.position - eye).sqrMagnitude;
                if (d < bestD) { bestD = d; best = m.transform; }
            }
            if (best != null) return best;
        }
        if (ClickPickups < HintCount && LootManager.Instance != null)
            foreach (var l in LootManager.Instance.GetLootOnLayer(1))
                if (l != null && l.gameObject.activeInHierarchy && !l.IsReserved) return l.transform;
        return null;
    }

    void LateUpdate()
    {
        bool blocked = UIManager.Instance != null && UIManager.Instance.IsBlockingWorldInput;
        bool show = pointerTarget != null && pointerTarget.gameObject.activeInHierarchy && !blocked;
        if (show && pointer == null && clicker != null) pointer = clicker.MakeHint("TutorialPointer");
        if (pointer == null) return;
        if (pointer.gameObject.activeSelf != show) pointer.gameObject.SetActive(show);
        if (!show) return;
        float top = pointerTarget.TryGetComponent(out BoxCollider2D col) ? col.offset.y + col.size.y * 0.5f : 1f;
        float bob = Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 0.15f;
        pointer.transform.position = pointerTarget.TransformPoint(new Vector3(0f, top + clicker.HintOffset + bob, 0f));
    }

    void Update()
    {
        var cam = CameraScrollController.Instance;
        if (!done.Contains("wasd") && cam != null && cam.KeyboardInput.sqrMagnitude > 0.01f && (moveHeld += Time.unscaledDeltaTime) > 0.5f)
            done.Add("wasd");
        if ((poll += Time.unscaledDeltaTime) < PollEvery) return;
        poll = 0f;
        if (!done.Contains("recipe") && AnyPinned()) done.Add("recipe");
        pointerTarget = PointerWanted ? PickPointerTarget() : RecipeCueWanted ? OwnedStation() : null;
        UpdateSignCue();
        UpdateFlagCue();
        UpdateContractCue();
        UpdateWasdCue();
    }

    // ═════════════════════════════════════════════
    // CRAFTING: click the station, then an empty slot
    // ═════════════════════════════════════════════

    /// <summary>A station is owned and no recipe has ever been pinned: the world pointer goes over the station and the
    /// Workshop panel puts a glyph on its first empty slot (<see cref="AddCue"/>). Ends for good once one is pinned.</summary>
    public bool RecipeCueWanted => ShowTips && !done.Contains("recipe") && OwnedStation() != null && !AnyPinned();

    private static bool AnyPinned()
    {
        var cm = CraftingManager.Instance;
        if (cm == null) return false;
        foreach (CraftingStation s in Enum.GetValues(typeof(CraftingStation)))
            foreach (var r in cm.GetSlots(s)) if (r != null) return true;
        return false;
    }

    // the owned station's click box (the pointer sits on its top edge), else null
    private Transform OwnedStation()
    {
        var cm = CraftingManager.Instance;
        if (cm == null || stations == null) return null;
        foreach (var p in stations)
            if (p != null && cm.IsStationOwned(p.Station))
            {
                var box = p.GetComponentInChildren<BoxCollider2D>(true);
                return box != null ? box.transform : p.transform;
            }
        return null;
    }

    // The LMB glyph beside the guild flag: while a Guild page upgrade is affordable, until the Guild page is opened once.
    private void UpdateFlagCue()
    {
        bool want = ShowTips && !done.Contains("guild") && UIManager.Instance != null && UIManager.Instance.GuildUpgradeAffordable;
        if (flagCue == null)
        {
            if (!want) return;
            flagCue = MakeCue("guild-button", "tut-cue--flag");
            if (flagCue == null) return;
        }
        flagCue.style.display = want ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
    }

    // The LMB glyph beside the hiring sign's badge: from "Earn 2,500 gold" reached until the board is opened once.
    // the HUD contract card, while "Complete a Guild contract" is the open 1★ card, until the Contracts page is opened once
    private void UpdateContractCue()
    {
        var pm = ProgressionManager.Instance;
        bool want = ShowTips && !done.Contains("contracts") && pm != null && pm.GetCurrentStars() == 0
            && Reached(pm, "6_Milestone_1Star_HeavyLifting") && !Reached(pm, "7_Milestone_1Star_SignedAndSealed");
        if (contractCue == null)
        {
            if (!want) return;
            contractCue = MakeCue("contract-tracker", "tut-cue--contract");
            if (contractCue == null) return;
        }
        contractCue.style.display = want ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
    }

    // WASD keycaps bobbing bottom-centre, 1★ only, until the camera has been moved by keyboard for half a second (playtest: panning wasn't found)
    private void UpdateWasdCue()
    {
        var pm = ProgressionManager.Instance;
        bool blocked = UIManager.Instance != null && UIManager.Instance.IsBlockingWorldInput;
        bool want = ShowTips && continued && !done.Contains("wasd") && !blocked && pm != null && pm.GetCurrentStars() == 0;
        if (wasdCue == null)
        {
            if (!want) return;
            var ui = FindAnyObjectByType<UIManager>();
            var root = ui != null ? ui.GetComponent<UnityEngine.UIElements.UIDocument>()?.rootVisualElement : null;
            if (root == null) return;
            wasdCue = new UnityEngine.UIElements.VisualElement { pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            wasdCue.AddToClassList("tut-wasd");
            var art = Resources.Load<Sprite>("Icons/wasd");
            if (art != null) wasdCue.style.backgroundImage = new UnityEngine.UIElements.StyleBackground(art);
            root.Add(wasdCue);
            int step = 0;
            wasdCue.schedule.Execute(() => wasdCue.style.translate = new UnityEngine.UIElements.Translate(Length.Percent(-50), -Mathf.Abs(Mathf.Sin(step++ * 0.25f)) * 6f)).Every(50);
        }
        wasdCue.style.display = want ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
    }

    private void UpdateSignCue()
    {
        var pm = ProgressionManager.Instance;
        bool want = ShowTips && !BoardOpened && pm != null && pm.GetCurrentStars() == 0 && Reached(pm, "4_Milestone_1Star_FirstSteps");
        if (signCue == null)
        {
            if (!want) return;
            signCue = MakeCue("hiring-board-button", null);
            if (signCue == null) return;
        }
        signCue.style.display = want ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
    }

    // ═════════════════════════════════════════════
    // HELPERS
    // ═════════════════════════════════════════════

    /// <summary>A bobbing LMB glyph added to a top-bar button (null if the button isn't there yet).</summary>
    private UnityEngine.UIElements.VisualElement MakeCue(string buttonName, string extraClass)
    {
        var ui = FindAnyObjectByType<UIManager>();
        var button = ui != null ? ui.GetComponent<UnityEngine.UIElements.UIDocument>()?.rootVisualElement?.Q(buttonName) : null;
        return button != null ? AddCue(button, extraClass) : null;
    }

    /// <summary>A bobbing LMB glyph (.tut-cue, MainUI.uss) added to any element; extraClass places it.</summary>
    public static UnityEngine.UIElements.VisualElement AddCue(UnityEngine.UIElements.VisualElement host, string extraClass)
    {
        var cue = new UnityEngine.UIElements.VisualElement { pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
        cue.AddToClassList("tut-cue");
        if (extraClass != null) cue.AddToClassList(extraClass);
        var lmb = Resources.Load<Sprite>("Sprite Assets/LMB");
        if (lmb != null) cue.style.backgroundImage = new UnityEngine.UIElements.StyleBackground(lmb);
        host.Add(cue);
        int step = 0;
        cue.schedule.Execute(() => cue.style.translate = new UnityEngine.UIElements.Translate(0f, -Mathf.Abs(Mathf.Sin(step++ * 0.25f)) * 6f)).Every(50);
        return cue;
    }

    private static bool Reached(ProgressionManager pm, string milestone)
    {
        foreach (var m in pm.GetMilestonesForStar(1)) if (m != null && m.name == milestone) return pm.IsMilestoneReached(m);
        return false;
    }

    private static Vector3 DepthPoint(int depth)
    {
        var m = AdventurerManager.ManagerForLayer(depth);
        return m != null && m.operationArea != null ? m.operationArea.bounds.center : Vector3.zero;
    }
}

public class TutorialSave
{
    public List<string> done = new();
    public int clickKills, clickPickups;
}
