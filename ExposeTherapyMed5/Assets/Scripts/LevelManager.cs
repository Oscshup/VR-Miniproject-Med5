using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Runs the session:
///  - Only the current level is shown. The other levels are switched off.
///  - The player starts on the roof just in front of the plank, looking along it.
///  - Falling off the plank pauses the game. The player walks back to their start spot
///    in the real room (a green circle on the floor) and clicks Ready.
///  - Reaching the end of the plank finishes the level. The next level loads and waits
///    until the player is back on their start spot in the room and clicks Ready.
///
/// Click Ready: point a controller at the button and pull the trigger, touch the button,
/// or press A / X. Space or Enter also works when testing without a headset.
///
/// The first Ready decides the start spot and the walking direction in the real room,
/// so the player should stand with free floor in front of them and look that way.
/// Distances are in player meters (the XR Origin's scale is applied).
/// </summary>
public class LevelManager : MonoBehaviour
{
    [System.Serializable]
    public class Level
    {
        public string name = "Level";
        [Tooltip("Everything in this level. It is switched off while another level is played.")]
        public GameObject root;
        [Tooltip("The plank to walk on.")]
        public Transform plank;
        [Tooltip("The player starts at the plank end nearest to this point (for example the level's spawn point). " +
                 "If empty, the end with the highest ground under it is used.")]
        public Transform startSide;
        [Tooltip("Optional. Exact start position. If empty, the player stands just in front of the plank.")]
        public Transform startPoint;
    }

    public struct Layout
    {
        public bool valid;
        public Vector3 start;      // where the head starts (y = floor height there)
        public Vector3 nearEnd;    // plank end on the roof (top of the plank)
        public Vector3 farEnd;     // plank end over the gap
        public Vector3 direction;  // flat, from the near end to the far end
        public float length;       // world units
        public float halfWidth;    // world units
        public float finishAlong;  // the level is done past this distance from the near end (world units)
    }

    enum State { Starting, Waiting, Playing, Busy, Done }
    enum Reason { Start, Fell, NextLevel }

    public Level[] levels;

    [Header("Player (found automatically if empty)")]
    public XROrigin xrOrigin;
    public HeadsetGrounding grounding;
    public Transform leftController;
    public Transform rightController;
    public LayerMask groundLayers = ~0;

    [Header("Start")]
    [Tooltip("How far in front of the plank the player starts (player meters).")]
    public float startDistanceFromPlank = 0.4f;
    [Tooltip("How close to the start spot the player must stand before Ready works (player meters).")]
    public float startTolerance = 0.3f;

    [Header("Falling and finishing")]
    [Tooltip("How far the player falls before the pause screen comes (player meters).")]
    public float fallBeforePause = 1.5f;
    [Tooltip("The level is finished when the player is this far past the gap, on the other roof (player meters).")]
    public float finishPastGap = 0.3f;
    [Tooltip("If the plank ends over the gap: the level is finished this close to the end of the plank (player meters).")]
    public float finishDistanceFromEnd = 0.35f;
    [Tooltip("A drop deeper than this under the plank counts as the gap (player meters).")]
    public float gapDepth = 1f;
    [Tooltip("How long the player must stay at the end of the plank (seconds).")]
    public float finishHoldSeconds = 2f;
    [Tooltip("How long the 'level complete' message shows before the next level (seconds).")]
    public float levelCompleteSeconds = 3f;
    public float fadeSeconds = 0.4f;

    [Header("Pause panel")]
    [Tooltip("Distance from the eyes to the panel (player meters).")]
    public float panelDistance = 1.2f;
    [Tooltip("Panel width (player meters).")]
    public float panelWidth = 0.7f;

    [Header("Texts")]
    public string startTitle = "Welcome";
    [TextArea] public string startBody = "Stand where you have about {0:0.0} m of free floor in front of you.\nLook toward where you will walk, then click Ready.";
    public string fellTitle = "You fell";
    [TextArea] public string fellBody = "Walk back to the green circle on the floor.\nThat is your start spot in the room.\nThen click Ready to try again.";
    public string nextTitle = "Next level";
    [TextArea] public string nextBody = "Walk back to the green circle on the floor.\nThat is your start spot in the room.\nThen click Ready to start level {0}.";
    public string holdTitle = "You made it!";
    [TextArea] public string holdBody = "Stay here for a moment... {0:0}";
    public string completeTitle = "Level {0} complete!";
    [TextArea] public string completeBody = "Well done.";
    public string doneTitle = "Well done!";
    [TextArea] public string doneBody = "You finished all levels.\nYou can take off the headset.";
    public string statusWalk = "Walk to the green circle ({0:0.0} m away)";
    public string statusReady = "Point at Ready and pull the trigger (or press A / X)";
    public string readyLabel = "Ready";

    State state = State.Starting;
    int levelIndex;
    bool firstStart = true;
    Layout layout;
    Layout[] layouts;
    float holdTimer;
    bool inPosition;

    // Start spot and walking direction in the real room, in XR Origin space.
    Vector3 roomSpot;
    Vector3 roomForward = Vector3.forward;

    // UI
    Material uiOnTop;
    GameObject panel, marker;
    RectTransform buttonRect;
    Image buttonImage, fadeImage;
    Text titleText, bodyText, statusText;
    LineRenderer leftLine, rightLine;
    bool leftPoking, rightPoking;
    InputAction leftTrigger, rightTrigger, faceButton, keyboardReady;

    static readonly Color ReadyColor = new Color(0.20f, 0.65f, 0.32f);
    static readonly Color ReadyHover = new Color(0.30f, 0.85f, 0.42f);
    static readonly Color NotReadyColor = new Color(0.35f, 0.37f, 0.40f);
    static readonly Color MarkerColor = new Color(0.25f, 1f, 0.45f, 0.9f);

    float Scale => xrOrigin != null ? xrOrigin.transform.lossyScale.y : 1f;
    Transform Head => xrOrigin.Camera.transform;
    public int CurrentLevel => levelIndex;

    void Awake()
    {
        if (xrOrigin == null) xrOrigin = FindFirstObjectByType<XROrigin>();
        if (grounding == null && xrOrigin != null) grounding = xrOrigin.GetComponent<HeadsetGrounding>();
        if (xrOrigin != null)
        {
            if (leftController == null) leftController = FindChild(xrOrigin.transform, "LeftHand");
            if (rightController == null) rightController = FindChild(xrOrigin.transform, "RightHand");
        }
        if (grounding != null)
        {
            grounding.placeOnStart = false;     // this manager places the player
            grounding.respawnFallDistance = 0f; // falling shows the pause screen instead
            grounding.Paused = true;
        }
        CreateInput();
    }

    void OnEnable()
    {
        leftTrigger?.Enable(); rightTrigger?.Enable(); faceButton?.Enable(); keyboardReady?.Enable();
    }

    void OnDisable()
    {
        leftTrigger?.Disable(); rightTrigger?.Disable(); faceButton?.Disable(); keyboardReady?.Disable();
    }

    void OnDestroy()
    {
        leftTrigger?.Dispose(); rightTrigger?.Dispose(); faceButton?.Dispose(); keyboardReady?.Dispose();
    }

    IEnumerator Start()
    {
        if (xrOrigin == null || xrOrigin.Camera == null || grounding == null || levels == null || levels.Length == 0)
        {
            Debug.LogError("LevelManager: needs an XR Origin with a camera and HeadsetGrounding, and at least one level.", this);
            enabled = false;
            yield break;
        }

        BuildUI();
        SetFade(1f);
        MeasureLevels();
        ShowLevel(0);

        // Wait until the headset is tracking.
        yield return new WaitForSeconds(0.5f);
        RecordRoomSpot(true);
        PlaceOrigin();
        ShowWaiting(Reason.Start);
        yield return Fade(0f);
    }

    void Update()
    {
        if (state != State.Playing) return;

        if (grounding != null && grounding.IsFalling && grounding.FallDistance > fallBeforePause)
        {
            StartCoroutine(FellRoutine());
            return;
        }

        if (IsAtEndOfPlank())
        {
            holdTimer += Time.deltaTime;
            ShowMessage(holdTitle, string.Format(holdBody, Mathf.Ceil(finishHoldSeconds - holdTimer)), false);
            if (holdTimer >= finishHoldSeconds)
                StartCoroutine(LevelCompleteRoutine());
        }
        else if (holdTimer > 0f)
        {
            holdTimer = 0f;
            panel.SetActive(false);
        }
    }

    void LateUpdate()
    {
        if (panel == null) return;
        if (panel.activeSelf) FollowHead(false);

        bool showPointers = state == State.Waiting;
        leftLine.enabled = rightLine.enabled = false;
        if (!showPointers) return;

        float s = Scale;
        Vector3 head = Head.position;
        float distance = Vector2.Distance(new Vector2(head.x, head.z), new Vector2(layout.start.x, layout.start.z)) / s;
        inPosition = firstStart || distance <= startTolerance;

        statusText.text = inPosition ? statusReady : string.Format(statusWalk, distance);
        statusText.color = inPosition ? ReadyHover : new Color(1f, 0.85f, 0.35f);

        bool hover = false, clicked = false;
        clicked |= UpdatePointer(leftController, leftLine, leftTrigger, ref leftPoking, ref hover);
        clicked |= UpdatePointer(rightController, rightLine, rightTrigger, ref rightPoking, ref hover);
        clicked |= faceButton.WasPressedThisFrame() || keyboardReady.WasPressedThisFrame();

        buttonImage.color = !inPosition ? NotReadyColor : hover ? ReadyHover : ReadyColor;
        if (clicked && inPosition) StartCoroutine(ReadyRoutine());
    }

    // ---------------------------------------------------------------- flow

    IEnumerator ReadyRoutine()
    {
        state = State.Busy;
        HideWaitingUI();
        yield return Fade(1f);

        // The first time, the player's spot and looking direction become the start spot
        // and walking direction in the room. After that only small position errors are corrected.
        RecordRoomSpot(firstStart);
        firstStart = false;
        PlaceOrigin();

        holdTimer = 0f;
        grounding.Land();
        grounding.Paused = false;
        state = State.Playing;
        yield return Fade(0f);
    }

    IEnumerator FellRoutine()
    {
        state = State.Busy;
        panel.SetActive(false);
        yield return Fade(1f);

        grounding.Paused = true;
        grounding.Land();
        PlaceOrigin();
        ShowWaiting(Reason.Fell);
        yield return Fade(0f);
    }

    IEnumerator LevelCompleteRoutine()
    {
        state = State.Busy;
        ShowMessage(string.Format(completeTitle, levelIndex + 1), completeBody, false);
        yield return new WaitForSeconds(levelCompleteSeconds);

        if (levelIndex >= levels.Length - 1)
        {
            grounding.Paused = true;
            ShowMessage(doneTitle, doneBody, false);
            state = State.Done;
            yield break;
        }

        yield return Fade(1f);
        panel.SetActive(false);
        grounding.Paused = true;
        grounding.Land();
        levelIndex++;
        ShowLevel(levelIndex);
        PlaceOrigin();
        ShowWaiting(Reason.NextLevel);
        yield return Fade(0f);
    }

    void ShowWaiting(Reason reason)
    {
        switch (reason)
        {
            case Reason.Start:
                float freeFloor = 0f;
                foreach (Layout l in layouts) freeFloor = Mathf.Max(freeFloor, FreeFloorNeeded(l, Scale));
                ShowMessage(startTitle, string.Format(startBody, freeFloor), true);
                break;
            case Reason.Fell:
                ShowMessage(fellTitle, fellBody, true);
                break;
            default:
                ShowMessage(nextTitle, string.Format(nextBody, levelIndex + 1), true);
                break;
        }

        float s = Scale;
        marker.transform.SetPositionAndRotation(
            new Vector3(layout.start.x, layout.start.y + 0.02f * s, layout.start.z),
            Quaternion.LookRotation(Vector3.down, layout.direction));
        marker.SetActive(true);
        state = State.Waiting;
    }

    void HideWaitingUI()
    {
        panel.SetActive(false);
        marker.SetActive(false);
        leftLine.enabled = rightLine.enabled = false;
    }

    void ShowMessage(string title, string body, bool withButton)
    {
        bool wasHidden = !panel.activeSelf;
        titleText.text = title;
        bodyText.text = body;
        statusText.gameObject.SetActive(withButton);
        buttonRect.gameObject.SetActive(withButton);
        panel.SetActive(true);
        if (wasHidden) FollowHead(true);
    }

    // ---------------------------------------------------------------- levels and placement

    /// <summary>Measures every level once (each level is shown on its own while it is measured).</summary>
    void MeasureLevels()
    {
        layouts = new Layout[levels.Length];
        for (int i = 0; i < levels.Length; i++)
        {
            for (int j = 0; j < levels.Length; j++)
                if (levels[j].root != null) levels[j].root.SetActive(j == i);
            Physics.SyncTransforms();
            layouts[i] = ComputeLayout(levels[i], Scale);
            if (!layouts[i].valid)
                Debug.LogError($"LevelManager: level '{levels[i].name}' has no plank with a collider or renderer.", this);
        }
    }

    void ShowLevel(int index)
    {
        for (int i = 0; i < levels.Length; i++)
            if (levels[i].root != null) levels[i].root.SetActive(i == index);
        Physics.SyncTransforms();
        layout = layouts[index];
    }

    /// <summary>Real floor space needed to walk from the start to the finish (player meters).</summary>
    public float FreeFloorNeeded(Layout l, float scale) =>
        (startDistanceFromPlank * scale + l.finishAlong) / scale + 0.5f;

    /// <summary>
    /// Works out where the plank is, which end lies on the roof, and where the player should stand.
    /// The plank should lie along the world X or Z axis.
    /// </summary>
    public Layout ComputeLayout(Level level, float scale)
    {
        var result = new Layout();
        if (level == null || level.plank == null) return result;

        Collider[] plankColliders = level.plank.GetComponentsInChildren<Collider>();
        Bounds b = default;
        bool has = false;
        foreach (Collider c in plankColliders)
        {
            if (!c.enabled || c.isTrigger) continue;
            if (has) b.Encapsulate(c.bounds); else { b = c.bounds; has = true; }
        }
        if (!has)
        {
            foreach (Renderer r in level.plank.GetComponentsInChildren<Renderer>())
            {
                if (has) b.Encapsulate(r.bounds); else { b = r.bounds; has = true; }
            }
        }
        if (!has) return result;

        bool alongX = b.size.x >= b.size.z;
        Vector3 axis = alongX ? Vector3.right : Vector3.forward;
        float half = alongX ? b.extents.x : b.extents.z;
        Vector3 top = new Vector3(b.center.x, b.max.y, b.center.z);
        Vector3 endA = top - axis * half;
        Vector3 endB = top + axis * half;

        // Pick the start end: the one nearest the start side, or else the one with the highest ground under it.
        bool swap;
        if (level.startSide != null)
        {
            Vector3 hint = Flat(level.startSide.position);
            swap = Vector3.Distance(hint, Flat(endB)) < Vector3.Distance(hint, Flat(endA));
        }
        else
        {
            float probe = 0.1f * scale;
            float groundA = GroundBelow(endA - axis * probe, b.max.y + scale, plankColliders);
            float groundB = GroundBelow(endB + axis * probe, b.max.y + scale, plankColliders);
            swap = groundB > groundA;
        }
        if (swap)
        {
            (endA, endB) = (endB, endA);
            axis = -axis;
        }

        // Find where the gap ends along the plank.
        float length = half * 2f;
        float step = 0.1f * scale;
        float gapEnd = -1f;
        for (float d = 0f; d <= length; d += step)
        {
            float ground = GroundBelow(endA + axis * d, b.max.y + scale, plankColliders);
            if (b.max.y - ground > gapDepth * scale) gapEnd = d;
        }
        float finishAlong = gapEnd < 0f || gapEnd >= length - 0.15f * scale
            ? length - finishDistanceFromEnd * scale              // plank ends over the gap: walk to its end
            : Mathf.Min(gapEnd + finishPastGap * scale, length);  // plank reaches another roof: cross over

        Vector3 start = level.startPoint != null
            ? level.startPoint.position
            : endA - axis * (startDistanceFromPlank * scale);
        float floor = GroundBelow(start, b.max.y + 2f * scale, null);

        result.valid = true;
        result.nearEnd = endA;
        result.farEnd = endB;
        result.direction = axis;
        result.length = length;
        result.halfWidth = alongX ? b.extents.z : b.extents.x;
        result.finishAlong = finishAlong;
        result.start = new Vector3(start.x, float.IsNegativeInfinity(floor) ? b.max.y : floor, start.z);
        return result;
    }

    float GroundBelow(Vector3 point, float fromY, Collider[] ignore)
    {
        RaycastHit[] hits = Physics.RaycastAll(new Vector3(point.x, fromY, point.z), Vector3.down,
            100000f, groundLayers, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.attachedRigidbody != null) continue;
            if (ignore != null && System.Array.IndexOf(ignore, h.collider) >= 0) continue;
            if (h.point.y > best) best = h.point.y;
        }
        return best;
    }

    bool IsAtEndOfPlank()
    {
        if (!layout.valid || grounding.IsFalling) return false;
        float s = Scale;
        Vector3 fromNear = Flat(Head.position) - Flat(layout.nearEnd);
        float along = Vector3.Dot(fromNear, layout.direction);
        float side = Mathf.Abs(Vector3.Dot(fromNear, Vector3.Cross(Vector3.up, layout.direction)));
        return along >= layout.finishAlong && along <= layout.length + 1f * s && side <= layout.halfWidth + 0.5f * s;
    }

    /// <summary>Remembers where the player stands in the room (and which way they look).</summary>
    void RecordRoomSpot(bool includeDirection)
    {
        Transform origin = xrOrigin.transform;
        roomSpot = origin.InverseTransformPoint(Head.position);
        if (!includeDirection) return;

        Vector3 forward = origin.InverseTransformDirection(Head.forward);
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            forward = origin.InverseTransformDirection(Head.up);
            forward.y = 0f;
        }
        roomForward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
    }

    /// <summary>
    /// Moves and turns the XR Origin so the start spot in the room is the level's start,
    /// and walking forward in the room is walking along the plank.
    /// </summary>
    void PlaceOrigin()
    {
        Transform origin = xrOrigin.transform;
        float yaw = Mathf.Atan2(layout.direction.x, layout.direction.z) * Mathf.Rad2Deg
                  - Mathf.Atan2(roomForward.x, roomForward.z) * Mathf.Rad2Deg;
        Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 offset = rotation * Vector3.Scale(roomSpot, origin.lossyScale);
        origin.SetPositionAndRotation(
            new Vector3(layout.start.x - offset.x, layout.start.y, layout.start.z - offset.z),
            rotation);
    }

    // ---------------------------------------------------------------- pointing and clicking

    bool UpdatePointer(Transform controller, LineRenderer line, InputAction trigger, ref bool wasPoking, ref bool hover)
    {
        if (controller == null || !controller.gameObject.activeInHierarchy || !buttonRect.gameObject.activeInHierarchy)
            return false;

        float s = Scale;
        Plane plane = new Plane(-buttonRect.forward, buttonRect.position);

        // Touching the button with the controller.
        Vector3 local = buttonRect.InverseTransformPoint(controller.position);
        bool poking = Mathf.Abs(plane.GetDistanceToPoint(controller.position)) < 0.04f * s
                      && buttonRect.rect.Contains(new Vector2(local.x, local.y));
        bool poked = poking && !wasPoking;
        wasPoking = poking;

        // Pointing at the button.
        Ray ray = new Ray(controller.position, controller.forward);
        Vector3 end = ray.GetPoint(3f * s);
        bool pointing = false;
        if (plane.Raycast(ray, out float distance) && distance < 5f * s)
        {
            Vector3 hit = ray.GetPoint(distance);
            Vector3 onButton = buttonRect.InverseTransformPoint(hit);
            pointing = buttonRect.rect.Contains(new Vector2(onButton.x, onButton.y));
            Vector3 onPanel = ((RectTransform)panel.transform).InverseTransformPoint(hit);
            if (((RectTransform)panel.transform).rect.Contains(new Vector2(onPanel.x, onPanel.y)))
                end = hit;
        }

        line.enabled = true;
        line.widthMultiplier = 0.004f * s;
        line.SetPosition(0, controller.position);
        line.SetPosition(1, end);
        Color c = pointing ? ReadyHover : new Color(1f, 1f, 1f, 0.6f);
        line.startColor = c;
        line.endColor = new Color(c.r, c.g, c.b, 0.1f);

        hover |= pointing || poking;
        return poked || (pointing && trigger.WasPressedThisFrame());
    }

    void CreateInput()
    {
        leftTrigger = new InputAction("Ready Left Trigger", InputActionType.Button);
        leftTrigger.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
        rightTrigger = new InputAction("Ready Right Trigger", InputActionType.Button);
        rightTrigger.AddBinding("<XRController>{RightHand}/{TriggerButton}");
        faceButton = new InputAction("Ready Face Button", InputActionType.Button);
        faceButton.AddBinding("<XRController>/{PrimaryButton}");
        keyboardReady = new InputAction("Ready Keyboard", InputActionType.Button);
        keyboardReady.AddBinding("<Keyboard>/space");
        keyboardReady.AddBinding("<Keyboard>/enter");
    }

    // ---------------------------------------------------------------- UI

    void FollowHead(bool snap)
    {
        float s = Scale;
        Transform head = Head;
        Vector3 forward = head.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = head.up;
        forward.y = 0f;
        forward.Normalize();

        Vector3 targetPos = head.position + forward * (panelDistance * s) + Vector3.down * (0.1f * s);
        Quaternion targetRot = Quaternion.LookRotation(forward);
        Transform t = panel.transform;
        if (snap)
        {
            t.SetPositionAndRotation(targetPos, targetRot);
            return;
        }
        float k = 1f - Mathf.Exp(-3f * Time.deltaTime);
        t.SetPositionAndRotation(Vector3.Lerp(t.position, targetPos, k), Quaternion.Slerp(t.rotation, targetRot, k));
    }

    void BuildUI()
    {
        float s = Scale;
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        uiOnTop = new Material(Canvas.GetDefaultCanvasMaterial());
        uiOnTop.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);

        // Pause panel: 1000 x 560 canvas units, panelWidth meters wide.
        panel = CreateCanvas("Pause Panel", new Vector2(1000f, 560f), panelWidth * s / 1000f, 100);
        CreateImage(panel.transform, "Background", Vector2.zero, new Vector2(1000f, 560f), new Color(0.07f, 0.09f, 0.12f, 0.92f), null);
        titleText = CreateText(panel.transform, "Title", new Vector2(0f, 205f), new Vector2(940f, 90f), 64, FontStyle.Bold, Color.white, font);
        bodyText = CreateText(panel.transform, "Body", new Vector2(0f, 45f), new Vector2(940f, 220f), 38, FontStyle.Normal, new Color(0.85f, 0.88f, 0.92f), font);
        statusText = CreateText(panel.transform, "Status", new Vector2(0f, -110f), new Vector2(940f, 60f), 32, FontStyle.Italic, Color.white, font);
        buttonImage = CreateImage(panel.transform, "Ready Button", new Vector2(0f, -205f), new Vector2(380f, 110f), ReadyColor, null);
        buttonRect = buttonImage.rectTransform;
        CreateText(buttonRect, "Label", Vector2.zero, new Vector2(380f, 110f), 54, FontStyle.Bold, Color.white, font).text = readyLabel;
        panel.SetActive(false);

        // Start spot marker on the floor: a ring with an arrow pointing along the plank.
        marker = CreateCanvas("Start Spot Marker", new Vector2(200f, 200f), 0.6f * s / 200f, 50);
        Image ring = CreateImage(marker.transform, "Ring", Vector2.zero, new Vector2(200f, 200f), MarkerColor, MakeRingSprite());
        ring.material = null; // normal depth test, so it sits on the roof
        Image arrow = CreateImage(marker.transform, "Arrow", new Vector2(0f, 150f), new Vector2(80f, 80f), MarkerColor, MakeArrowSprite());
        arrow.material = null;
        marker.SetActive(false);

        // Pointer lines from the controllers.
        Shader lineShader = Shader.Find("Sprites/Default");
        Material lineMaterial = lineShader != null ? new Material(lineShader) : uiOnTop;
        leftLine = CreateLine("Left Ready Pointer", lineMaterial);
        rightLine = CreateLine("Right Ready Pointer", lineMaterial);

        // Black fade in front of the eyes.
        GameObject fade = CreateCanvas("Fade", new Vector2(1f, 1f), 1f, 32000);
        fade.transform.SetParent(Head, false);
        fade.transform.localPosition = new Vector3(0f, 0f, 0.05f);
        fade.transform.localRotation = Quaternion.identity;
        fade.transform.localScale = Vector3.one;
        fadeImage = CreateImage(fade.transform, "Black", Vector2.zero, new Vector2(1f, 1f), Color.black, null);
    }

    GameObject CreateCanvas(string objectName, Vector2 size, float unitSize, int sortingOrder)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(transform, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = xrOrigin.Camera;
        canvas.sortingOrder = sortingOrder;
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one * unitSize;
        return go;
    }

    Image CreateImage(Transform parent, string objectName, Vector2 position, Vector2 size, Color color, Sprite sprite)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.material = uiOnTop;
        image.raycastTarget = false;
        return image;
    }

    Text CreateText(Transform parent, string objectName, Vector2 position, Vector2 size, int fontSize, FontStyle style, Color color, Font font)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        var text = go.GetComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.material = uiOnTop;
        text.raycastTarget = false;
        return text;
    }

    LineRenderer CreateLine(string objectName, Material material)
    {
        var go = new GameObject(objectName);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.useWorldSpace = true;
        line.sharedMaterial = material;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.enabled = false;
        return line;
    }

    void SetFade(float alpha)
    {
        if (fadeImage == null) return;
        fadeImage.color = new Color(0f, 0f, 0f, alpha);
        fadeImage.canvas.enabled = alpha > 0.001f;
    }

    IEnumerator Fade(float to)
    {
        float from = fadeImage.color.a;
        for (float t = 0f; t < fadeSeconds; t += Time.deltaTime)
        {
            SetFade(Mathf.Lerp(from, to, t / fadeSeconds));
            yield return null;
        }
        SetFade(to);
    }

    static Sprite MakeRingSprite()
    {
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float edge = n * 0.5f;
            float ring = Mathf.Clamp01((1f - r) * edge) * Mathf.Clamp01((r - 0.78f) * edge);
            float fill = Mathf.Clamp01((0.78f - r) * edge) * 0.25f;
            pixels[y * n + x] = new Color(1f, 1f, 1f, Mathf.Max(ring, fill));
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
    }

    static Sprite MakeArrowSprite()
    {
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float v = (y + 0.5f) / n;                     // 0 bottom, 1 tip
            float halfWidth = (1f - v) * 0.5f;
            float u = Mathf.Abs((x + 0.5f) / n - 0.5f);
            float a = Mathf.Clamp01((halfWidth - u) * n);
            pixels[y * n + x] = new Color(1f, 1f, 1f, a);
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
    }

    static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    static Transform FindChild(Transform parent, string childName)
    {
        foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
            if (t.name == childName) return t;
        return null;
    }
}
