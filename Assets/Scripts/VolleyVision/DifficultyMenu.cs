using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class DifficultyMenu : MonoBehaviour
{
    public static DifficultyMenu Instance { get; private set; }

    [Header("Placement")]
    [Tooltip("Distance (m) in front of the head.")]
    [SerializeField] float distance = 1.0f;
    [Tooltip("How far (m) below eye level the menu sits.")]
    [SerializeField] float belowEyes = 0.15f;
    [Tooltip("If the menu is more than this many degrees from where you look, it glides back in front of you.")]
    [SerializeField] float refollowAngle = 35f;
    [Tooltip("How quickly it glides back (higher = faster).")]
    [SerializeField] float followSpeed = 4f;

    [Header("Look")]
    [SerializeField] Color easyColor = new Color(0.2f, 0.65f, 0.35f, 1f);
    [SerializeField] Color hardColor = new Color(0.75f, 0.25f, 0.2f, 1f);

    public bool IsOpen => canvasRoot != null && canvasRoot.activeSelf;

    GameObject canvasRoot;
    Transform head;
    bool chosen;
    bool following;

    void Awake()
    {
        Instance = this;
        EnsureEventSystem();
        Build();
        canvasRoot.SetActive(false);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public IEnumerator Ask()
    {
        chosen = false;
        Open();
        while (!chosen) yield return null;
    }

    public void Open()
    {
        if (!FindHead()) return;
        canvasRoot.SetActive(true);
        PlaceInFront(true);
        Debug.Log("[DifficultyMenu] Open");
    }

    public void Choose(Difficulty d)
    {
        GameDifficulty.Set(d);
        chosen = true;
        canvasRoot.SetActive(false);
        Debug.Log($"[DifficultyMenu] Chose {d}");
    }

    void Update()
    {
        if (!IsOpen) return;

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.eKey.wasPressedThisFrame) { Choose(Difficulty.Easy); return; }
            if (kb.hKey.wasPressedThisFrame) { Choose(Difficulty.Hard); return; }
        }

        if (!FindHead()) return;
        Vector3 toMenu = canvasRoot.transform.position - head.position;
        float angle = Vector3.Angle(Flat(head.forward), Flat(toMenu));
        if (angle > refollowAngle) following = true;
        if (following)
        {
            PlaceInFront(false);
            if (angle < 3f) following = false;
        }
    }

    void PlaceInFront(bool snap)
    {
        Vector3 fwd = Flat(head.forward);
        if (fwd == Vector3.zero) fwd = Vector3.forward;
        Vector3 target = head.position + fwd * distance + Vector3.down * belowEyes;
        Quaternion rot = Quaternion.LookRotation(target - head.position, Vector3.up);

        var t = canvasRoot.transform;
        if (snap)
        {
            t.SetPositionAndRotation(target, rot);
            return;
        }
        float k = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
        t.SetPositionAndRotation(Vector3.Lerp(t.position, target, k), Quaternion.Slerp(t.rotation, rot, k));
    }

    bool FindHead()
    {
        if (head == null && Camera.main != null) head = Camera.main.transform;
        if (head != null)
        {
            var canvas = canvasRoot != null ? canvasRoot.GetComponent<Canvas>() : null;
            if (canvas != null && canvas.worldCamera == null) canvas.worldCamera = head.GetComponent<Camera>();
        }
        return head != null;
    }

    // ------------------------------------------------------------------ building the UI

    static void EnsureEventSystem()
    {
        var es = FindAnyObjectByType<EventSystem>();
        if (es == null)
        {
            new GameObject("EventSystem (runtime)", typeof(EventSystem), typeof(XRUIInputModule));
            Debug.Log("[DifficultyMenu] Created an EventSystem with XRUIInputModule.");
            return;
        }
        if (es.GetComponent<XRUIInputModule>() == null)
        {
            foreach (var m in es.GetComponents<BaseInputModule>()) m.enabled = false;
            es.gameObject.AddComponent<XRUIInputModule>();
            Debug.Log("[DifficultyMenu] Added XRUIInputModule to the existing EventSystem.");
        }
    }

    void Build()
    {
        canvasRoot = new GameObject("Difficulty Menu (runtime)", typeof(RectTransform));
        var canvas = canvasRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvasRoot.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
        canvasRoot.AddComponent<TrackedDeviceGraphicRaycaster>();
        var root = (RectTransform)canvasRoot.transform;
        root.sizeDelta = new Vector2(560f, 180f);
        root.localScale = Vector3.one * 0.001f;

        MakeButton(root, "Easy", easyColor, new Vector2(0f, 0f), new Vector2(0.47f, 1f), () => Choose(Difficulty.Easy));
        MakeButton(root, "Hard", hardColor, new Vector2(0.53f, 0f), new Vector2(1f, 1f), () => Choose(Difficulty.Hard));
    }

    RectTransform Panel(Transform parent, string name, Color color, Vector2 anchorMin, Vector2 anchorMax)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        go.GetComponent<Image>().color = color;
        return rt;
    }

    TMP_Text Label(Transform parent, string name, string text, float size, FontStyles style, Vector2 anchorMin, Vector2 anchorMax)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = size;
        tmp.fontStyle = style;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        return tmp;
    }

    void MakeButton(Transform parent, string title, Color color,
                    Vector2 anchorMin, Vector2 anchorMax, UnityEngine.Events.UnityAction onClick)
    {
        var rt = Panel(parent, title + " Button", Color.white, anchorMin, anchorMax);
        var button = rt.gameObject.AddComponent<Button>();
        var colors = button.colors;
        colors.normalColor = color;
        colors.highlightedColor = Color.Lerp(color, Color.white, 0.35f);
        colors.pressedColor = Color.Lerp(color, Color.black, 0.25f);
        colors.selectedColor = color;
        button.colors = colors;
        button.targetGraphic = rt.GetComponent<Image>();
        button.onClick.AddListener(onClick);

        Label(rt, "Label", title, 64, FontStyles.Bold, Vector2.zero, Vector2.one);
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.zero;
    }
}
