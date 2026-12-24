using System;
using UnityEngine;
using UnityEngine.UIElements;
using System.Collections;
using System.Linq;

/// <summary>
/// Base implementation of IPanelController with virtual methods for complex panels.
/// Provides default implementations, registration, state management, and optional overlay.
/// Override Open/Close/animations for custom behavior.
/// </summary>
public abstract class BasePanelController : MonoBehaviour, IPanelController
{
    [Header("UXML References")]
    [SerializeField] protected UIDocument uiDocument;
    [SerializeField] protected VisualTreeAsset panelAsset;


    [Header("Panel Settings")]
    [SerializeField] protected bool blocksWorldInput = true;
    [SerializeField] protected bool isModal = true;
    [SerializeField] protected float openCloseDuration = 0.3f;
    
    [Header("Visual Settings")]
    [SerializeField] protected bool hasOverlay = true;
    [Tooltip("Background overlay color (only if hasOverlay = true)")]
    [SerializeField] protected Color overlayColor = new Color(0, 0, 0, 0.7f);
    
    [Header("Debug")]
    [SerializeField] protected bool showDebugLogs = false;
    
    // Abstract - must implement in subclass
    public virtual string PanelID => panelAsset?.name;
    
    public VisualElement RootElement => panel;
    protected VisualElement panel;
    
    // Managed by base class
    public PanelState State { get; protected set; } = PanelState.Closed;
    public bool BlocksWorldInput => blocksWorldInput;
    public bool IsModal => isModal;
    
    public event Action<IPanelController> OnOpenComplete;
    public event Action<IPanelController> OnCloseComplete;
    
    protected VisualElement overlayElement;
    
    // Protected methods for subclasses to invoke events
    protected void InvokeOnOpenComplete() => OnOpenComplete?.Invoke(this);
    protected void InvokeOnCloseComplete() => OnCloseComplete?.Invoke(this);
    
    // ═════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════
    
    protected virtual void Start()
    {
        SetupOverlay();
        
        if (UIManager.Instance != null)
        {
            UIManager.Instance.RegisterPanel(this);
        }
        else
        {
            Debug.LogError($"[{PanelID}] UIManager.Instance is null!");
        }
    }
    
    protected virtual void OnDestroy()
    {
        if (UIManager.Instance != null)
        {
            UIManager.Instance.UnregisterPanel(this);
        }
    }

    protected virtual void BuildUI()
    {
        var root = uiDocument.rootVisualElement.Q<VisualElement>("body");

        panel = panelAsset.CloneTree().Children().First();

        // Start hidden — OpenAnimation sets display:flex when opened
        panel.style.display = DisplayStyle.None;
        panel.style.opacity = 0f;

        root.Add(panel);
    }
    
    // ═════════════════════════════════════════════
    // IPANELCONTROLLER IMPLEMENTATION (Virtual)
    // ═════════════════════════════════════════════
    
    // A panel opened by a world click (Workshop, Caravan, Audience, Customer …) gets that same press from UI Toolkit a
    // moment later: the Input System fires the world click before UITK picks that frame's pointer-down, so whatever
    // the panel shows under the cursor took the press and its release as a click (Discord #bugs 0004: a station
    // opened straight into slot 3's recipe picker). Swallow a pointer-down landing within a frame of opening, and
    // the click it would complete.
    private int openedFrame = -10;
    private bool swallowClick, pressGuardHooked;

    public void GuardOpeningPress()
    {
        openedFrame = Time.frameCount;
        if (panel == null || pressGuardHooked) return;
        pressGuardHooked = true;
        panel.RegisterCallback<PointerDownEvent>(e =>
        {
            swallowClick = Time.frameCount - openedFrame <= 1;
            if (swallowClick) e.StopImmediatePropagation();
        }, TrickleDown.TrickleDown);
        panel.RegisterCallback<PointerUpEvent>(e => { if (swallowClick) e.StopImmediatePropagation(); }, TrickleDown.TrickleDown);
        panel.RegisterCallback<ClickEvent>(e => { if (swallowClick) { swallowClick = false; e.StopImmediatePropagation(); } }, TrickleDown.TrickleDown);
    }

    /// <summary>
    /// Virtual Open - override for custom logic (e.g., pause game, rebuild data)
    /// </summary>
    public virtual bool Open()
    {
        if (State != PanelState.Closed)
            return false;
        
        State = PanelState.Opening;
        OnOpenStart();
        StartCoroutine(OpenAnimation());
        return true;
    }
    
    /// <summary>
    /// Virtual Close - override for custom logic (e.g., unpause game, cleanup)
    /// </summary>
    public virtual bool Close()
    {
        if (State != PanelState.Open)
            return false;
        
        State = PanelState.Closing;
        OnCloseStart();
        StartCoroutine(CloseAnimation());
        return true;
    }
    
    public virtual void OnFocus()
    {
        if (showDebugLogs)
            Debug.Log($"[{PanelID}] Gained focus");
    }
    
    public virtual void OnLoseFocus()
    {
        if (showDebugLogs)
            Debug.Log($"[{PanelID}] Lost focus");
    }
    
    public virtual bool CanClose() => true;
    
    // ═════════════════════════════════════════════
    // LIFECYCLE HOOKS
    // ═════════════════════════════════════════════
    
    /// <summary>
    /// Called before open animation starts. Override to populate data, etc.
    /// </summary>
    protected virtual void OnOpenStart()
    {        
        if (showDebugLogs)
            Debug.Log($"[{PanelID}] OnOpenStart");
    }
    
    /// <summary>
    /// Called before close animation starts. Override to cleanup, save data, etc.
    /// </summary>
    protected virtual void OnCloseStart()
    {
        if (showDebugLogs)
            Debug.Log($"[{PanelID}] OnCloseStart");
    }
    
    // ═════════════════════════════════════════════
    // ANIMATIONS (Virtual - override for custom)
    // ═════════════════════════════════════════════
    
    /// <summary>
    /// Default fade-in animation. Override for custom animations.
    /// </summary>
    protected virtual IEnumerator OpenAnimation()
    {
        if (RootElement == null)
        {
            Debug.LogWarning($"[{PanelID}] RootElement is null in OpenAnimation!");
            State = PanelState.Open;
            OnOpenComplete?.Invoke(this);
            yield break;
        }
        
        // Show elements
        RootElement.style.display = DisplayStyle.Flex;
        if (hasOverlay && overlayElement != null)
            overlayElement.style.display = DisplayStyle.Flex;
        
        // Fade in
        float elapsed = 0f;
        while (elapsed < openCloseDuration)
        {
            elapsed += GetDeltaTime();
            float t = Mathf.Clamp01(elapsed / openCloseDuration);
            
            RootElement.style.opacity = t;
            if (hasOverlay && overlayElement != null)
                overlayElement.style.opacity = t * overlayColor.a;
            
            yield return null;
        }
        
        RootElement.style.opacity = 1f;
        if (hasOverlay && overlayElement != null)
            overlayElement.style.opacity = overlayColor.a;
        
        State = PanelState.Open;
        OnOpenComplete?.Invoke(this);
        
        if (showDebugLogs)
            Debug.Log($"[{PanelID}] Open animation complete");
    }
    
    /// <summary>
    /// Default fade-out animation. Override for custom animations.
    /// </summary>
    protected virtual IEnumerator CloseAnimation()
    {
        if (RootElement == null)
        {
            Debug.LogWarning($"[{PanelID}] RootElement is null in CloseAnimation!");
            State = PanelState.Closed;
            OnCloseComplete?.Invoke(this);
            yield break;
        }
        
        // Fade out
        float elapsed = 0f;
        while (elapsed < openCloseDuration)
        {
            elapsed += GetDeltaTime();
            float t = 1f - Mathf.Clamp01(elapsed / openCloseDuration);
            
            RootElement.style.opacity = t;
            if (hasOverlay && overlayElement != null)
                overlayElement.style.opacity = t * overlayColor.a;
            
            yield return null;
        }
        
        // Hide elements
        RootElement.style.opacity = 0f;
        RootElement.style.display = DisplayStyle.None;
        if (hasOverlay && overlayElement != null)
        {
            overlayElement.style.opacity = 0f;
            overlayElement.style.display = DisplayStyle.None;
        }
        
        State = PanelState.Closed;
        OnCloseComplete?.Invoke(this);
        
        if (showDebugLogs)
            Debug.Log($"[{PanelID}] Close animation complete");
    }
    
    /// <summary>
    /// Unscaled: panels animate the same at 3x speed, and the book still opens over the paused main menu.
    /// </summary>
    protected virtual float GetDeltaTime() => Time.unscaledDeltaTime;
    
    // ═════════════════════════════════════════════
    // OVERLAY SETUP
    // ═════════════════════════════════════════════
    
    private void SetupOverlay()
    {
        if (!hasOverlay || RootElement == null)
            return;
        
        // Create overlay element
        overlayElement = new VisualElement();
        overlayElement.name = $"overlay";
        overlayElement.style.position = Position.Absolute;
        overlayElement.style.left = 0;
        overlayElement.style.top = 0;
        overlayElement.style.right = 0;
        overlayElement.style.bottom = 0;
        overlayElement.style.width = Length.Percent(100);
        overlayElement.style.height = Length.Percent(100);
        // Opaque colour; the fade drives opacity up to overlayColor.a. Using the alpha here too squared it
        // (0.7 → 0.49), which in linear colour space barely darkens the world.
        overlayElement.style.backgroundColor = new Color(overlayColor.r, overlayColor.g, overlayColor.b, 1f);
        overlayElement.style.opacity = 0f;
        overlayElement.style.display = DisplayStyle.None;
        
        // Insert overlay behind panel (at same parent level)
        var root = uiDocument.rootVisualElement.Q<VisualElement>("main-root");
        if (root != null)
        {
            root.Insert(0, overlayElement);
            
            if (showDebugLogs)
                Debug.Log($"[{PanelID}] Overlay created");
        }
        else
        {
            Debug.LogWarning($"[{PanelID}] Cannot create overlay - RootElement has no parent!");
        }
    }
}