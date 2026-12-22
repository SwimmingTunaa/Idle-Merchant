using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Tracks the screen position of a UI Toolkit element.
/// Used for VFX that need to fly toward UI (coins → gold counter).
/// Updates every frame to handle UI layout changes and resolution scaling.
/// </summary>
public class UITargetMarker : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private UIDocument uiDocument;
    [SerializeField] private string elementName = "CoinLabel";
    
    public static Vector2 ScreenPosition { get; private set; }

    private VisualElement trackedElement;
    private bool isInitialized = false;

    void Awake()
    {
        if (uiDocument == null)
        {
            uiDocument = GetComponent<UIDocument>();
        }
    }

    void Start()
    {
        InitializeTracking();
    }

    private void InitializeTracking()
    {
        if (uiDocument == null || uiDocument.rootVisualElement == null)
        {
            Debug.LogError("[UITargetMarker] UIDocument or root element is null!");
            return;
        }

        trackedElement = uiDocument.rootVisualElement.Q<VisualElement>(elementName);

        if (trackedElement == null)
        {
            Debug.LogError($"[UITargetMarker] Element '{elementName}' not found in UI Document!");
            return;
        }

        isInitialized = true;
    }

    void LateUpdate()
    {
        UpdateScreenPosition();
    }

    private void UpdateScreenPosition()
    {
        if (!isInitialized || trackedElement == null)
        {
            return;
        }

        Rect worldBound = trackedElement.worldBound;
        
        if (worldBound.width <= 0 || worldBound.height <= 0)
        {
            return;
        }

        Vector2 panelCenter = new Vector2(
            worldBound.x + worldBound.width * 0.5f,
            worldBound.y + worldBound.height * 0.5f
        );
        
        IPanel panel = trackedElement.panel;
        
        if (panel == null)
        {
            return;
        }
        
        // scale by the panel's actual size, not the reference resolution: PanelSettings is Expand, so on an
        // ultrawide the panel is wider than 1920 and a fixed 1920 sent the coins off the right of the screen
        Rect root = panel.visualTree.layout;
        if (root.width <= 0 || root.height <= 0) return;
        Vector2 screenPosition = new Vector2(
            panelCenter.x / root.width * Screen.width,
            panelCenter.y / root.height * Screen.height
        );
        
        screenPosition.y = Screen.height - screenPosition.y;

        ScreenPosition = screenPosition;
    }
}