using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

// The LevelManager controls the game flow:
//
// 1. Only the level we play is turned on. The other levels are hidden.
// 2. The player starts at the level's Start Point (in front of the plank, looking along it).
// 3. If the player falls, the screen fades to black and a pause screen comes up.
//    The player walks back to the green circle on the floor (their start spot in the real room)
//    and clicks Ready to try again.
// 4. When the player walks into the level's Finish Trigger (the NextLVL box on the other side
//    of the plank), the level is complete and the next level starts. The player again walks
//    back to the green circle and clicks Ready.
//
// How to click Ready: point a controller at the button and pull the trigger, or press A / X.
// When testing in the editor without a headset you can press Space.
public class LevelManager : MonoBehaviour
{
    [System.Serializable]
    public class Level
    {
        public string name = "Level";
        [Tooltip("The parent object of the whole level. It is hidden when we play another level.")]
        public GameObject root;
        [Tooltip("Where the player starts. The blue arrow (forward) must point along the plank.")]
        public Transform startPoint;
        [Tooltip("Trigger box on the other side of the plank. Walking into it completes the level.")]
        public Collider finishTrigger;
    }

    enum State { Waiting, Playing, Busy, Done }

    public Level[] levels;

    [Header("Player (found automatically if empty)")]
    public XROrigin xrOrigin;
    public HeadsetGrounding grounding;
    [Tooltip("Joystick movement. It is turned off while the game is paused.")]
    public ContinuousMoveProvider joystickMove;
    public Transform leftController;
    public Transform rightController;

    [Header("Settings")]
    [Tooltip("How far the player can fall (m) before the game pauses.")]
    public float fallDistance = 1.5f;
    [Tooltip("How close (m) the player must stand to the green circle before Ready works.")]
    public float startSpotSize = 0.3f;
    [Tooltip("How long (s) the 'level complete' message is shown.")]
    public float levelCompleteTime = 3f;
    public float fadeTime = 0.4f;
    [Tooltip("Distance (m) from the eyes to the pause panel.")]
    public float panelDistance = 1.2f;

    [Header("Texts")]
    public string startTitle = "Welcome";
    [TextArea] public string startText = "Stand where you have free floor in front of you.\nLook the way you want to walk, then click Ready.";
    public string fellTitle = "You fell";
    [TextArea] public string fellText = "Walk back to the green circle on the floor.\nThen click Ready to try again.";
    public string nextTitle = "Next level";
    [TextArea] public string nextText = "Walk back to the green circle on the floor.\nThen click Ready to start level {0}.";
    public string completeTitle = "Level {0} complete!";
    [TextArea] public string completeText = "Well done.";
    public string doneTitle = "Well done!";
    [TextArea] public string doneText = "You finished all levels.\nYou can take off the headset.";
    public string walkToCircleText = "Walk to the green circle ({0:0.0} m away)";
    public string clickReadyText = "Point at Ready and pull the trigger (or press A / X)";

    static readonly Color Green = new Color(0.2f, 0.65f, 0.3f);
    static readonly Color LightGreen = new Color(0.3f, 0.9f, 0.45f);
    static readonly Color Grey = new Color(0.35f, 0.37f, 0.4f);

    State state = State.Busy;
    int currentLevel = 0;
    bool firstReady = true;
    float startFloorY;

    // Where the player stood in the real room when they clicked Ready, and which way they looked.
    // It is saved relative to the XR Origin, because the XR Origin is "the real room" in the game.
    Vector3 roomSpot;
    Vector3 roomForward = Vector3.forward;

    // UI that we make in code
    Material uiMaterial;
    Material colorMaterial;
    GameObject panel;
    Text titleText, bodyText, statusText;
    Image readyButton;
    GameObject startCircle;
    LineRenderer leftLaser, rightLaser;
    Canvas fadeCanvas;
    Image fadeImage;

    // Buttons
    InputAction leftTrigger, rightTrigger, buttonAX, spaceKey;

    Transform Head => xrOrigin.Camera.transform;
    Level Current => levels[currentLevel];

    IEnumerator Start()
    {
        FindPlayerParts();
        if (xrOrigin == null || grounding == null || levels.Length == 0)
        {
            Debug.LogError("LevelManager: needs an XR Origin with HeadsetGrounding and at least one level.");
            enabled = false;
            yield break;
        }

        SetupButtons();
        MakeUI();
        SetFade(1f);

        ShowOnlyLevel(0);
        grounding.paused = true;
        SetJoystick(false);

        // Wait a moment so the headset has started tracking.
        yield return new WaitForSeconds(0.5f);

        SaveRoomSpot(true);
        MovePlayerToStart();
        ShowPause(startTitle, startText);
        yield return Fade(0f);
    }

    void Update()
    {
        if (panel == null) return;
        if (panel.activeSelf) PanelFollowHead(false);

        if (state == State.Playing) CheckFallOrFinish();
        else if (state == State.Waiting) CheckReady();
    }

    void OnDestroy()
    {
        leftTrigger?.Dispose();
        rightTrigger?.Dispose();
        buttonAX?.Dispose();
        spaceKey?.Dispose();
    }

    // ------------------------------------------------------------------ game flow

    void CheckFallOrFinish()
    {
        // Fell: the feet are much lower than the floor at the start point.
        float feetY = xrOrigin.transform.position.y;
        if (feetY < startFloorY - fallDistance)
        {
            StartCoroutine(Fell());
            return;
        }

        // Finished: the player is inside the NextLVL box.
        if (Current.finishTrigger != null && IsInsideBox(Current.finishTrigger, Head.position))
            StartCoroutine(LevelComplete());
    }

    void CheckReady()
    {
        // How far is the player from the green circle?
        float distance = FlatDistance(Head.position, startCircle.transform.position);
        // The first time we don't check, because the start spot is wherever the player stands.
        bool onSpot = firstReady || distance <= startSpotSize;
        statusText.text = onSpot ? clickReadyText : string.Format(walkToCircleText, distance);

        // Use | instead of || so both lasers are always updated.
        bool pointing = false;
        bool clicked = Laser(leftController, leftLaser, leftTrigger, ref pointing)
                     | Laser(rightController, rightLaser, rightTrigger, ref pointing);
        if (buttonAX.WasPressedThisFrame() || spaceKey.WasPressedThisFrame()) clicked = true;

        if (!onSpot) readyButton.color = Grey;
        else if (pointing) readyButton.color = LightGreen;
        else readyButton.color = Green;

        if (clicked && onSpot) StartCoroutine(Ready());
    }

    IEnumerator Ready()
    {
        state = State.Busy;
        HidePause();
        yield return Fade(1f);

        // The first time we also save which way the player looks. That becomes the walking direction.
        SaveRoomSpot(firstReady);
        firstReady = false;
        MovePlayerToStart();

        grounding.paused = false;
        SetJoystick(true);
        state = State.Playing;
        yield return Fade(0f);
    }

    IEnumerator Fell()
    {
        state = State.Busy;
        SetJoystick(false);
        yield return Fade(1f);

        grounding.paused = true;
        grounding.StopFalling();
        MovePlayerToStart();
        ShowPause(fellTitle, fellText);
        yield return Fade(0f);
    }

    IEnumerator LevelComplete()
    {
        state = State.Busy;
        SetJoystick(false);
        ShowMessage(string.Format(completeTitle, currentLevel + 1), completeText, false);
        yield return new WaitForSeconds(levelCompleteTime);

        // Last level: the game is done.
        if (currentLevel == levels.Length - 1)
        {
            grounding.paused = true;
            ShowMessage(doneTitle, doneText, false);
            state = State.Done;
            yield break;
        }

        yield return Fade(1f);
        currentLevel++;
        ShowOnlyLevel(currentLevel);
        grounding.paused = true;
        grounding.StopFalling();
        MovePlayerToStart();
        ShowPause(nextTitle, string.Format(nextText, currentLevel + 1));
        yield return Fade(0f);
    }

    // ------------------------------------------------------------------ levels and player

    void ShowOnlyLevel(int index)
    {
        for (int i = 0; i < levels.Length; i++)
            levels[i].root.SetActive(i == index);
        Physics.SyncTransforms(); // so raycasts see the level we just turned on
    }

    void SaveRoomSpot(bool alsoDirection)
    {
        roomSpot = xrOrigin.transform.InverseTransformPoint(Head.position);
        if (alsoDirection)
        {
            Vector3 look = xrOrigin.transform.InverseTransformDirection(Head.forward);
            look.y = 0f;
            if (look.magnitude > 0.01f) roomForward = look.normalized;
        }
    }

    // Moves and turns the XR Origin (the whole "room") so the saved room spot ends up on the
    // start point, and walking forward in the real room means walking along the plank.
    // The XR Origin must have scale 1.
    void MovePlayerToStart()
    {
        Transform start = Current.startPoint;
        Vector3 startForward = start.forward;
        startForward.y = 0f;

        // Floor height at the start point.
        startFloorY = grounding.FindGround(start.position, start.position.y + 1f, out float floorY)
            ? floorY
            : start.position.y;

        float turn = Vector3.SignedAngle(roomForward, startForward, Vector3.up);
        Quaternion rotation = Quaternion.Euler(0f, turn, 0f);
        Vector3 position = start.position - rotation * roomSpot;
        position.y = startFloorY;

        xrOrigin.transform.SetPositionAndRotation(position, rotation);
        Physics.SyncTransforms(); // so the CharacterController knows we moved it
    }

    void SetJoystick(bool on)
    {
        if (joystickMove != null) joystickMove.enabled = on;
    }

    // Only x and z count, so it doesn't matter how high the box is.
    static bool IsInsideBox(Collider box, Vector3 point)
    {
        Bounds bounds = box.bounds;
        return bounds.Contains(new Vector3(point.x, bounds.center.y, point.z));
    }

    static float FlatDistance(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    void FindPlayerParts()
    {
        if (xrOrigin == null) xrOrigin = FindFirstObjectByType<XROrigin>();
        if (xrOrigin == null) return;
        if (grounding == null) grounding = xrOrigin.GetComponent<HeadsetGrounding>();
        if (joystickMove == null) joystickMove = xrOrigin.GetComponentInChildren<ContinuousMoveProvider>();
        foreach (Transform t in xrOrigin.GetComponentsInChildren<Transform>(true))
        {
            if (leftController == null && t.name == "LeftHand") leftController = t;
            if (rightController == null && t.name == "RightHand") rightController = t;
        }
    }

    // ------------------------------------------------------------------ pause screen

    void ShowPause(string title, string text)
    {
        ShowMessage(title, text, true);

        // Put the green circle on the floor at the start point.
        Vector3 p = Current.startPoint.position;
        startCircle.transform.position = new Vector3(p.x, startFloorY + 0.01f, p.z);
        startCircle.SetActive(true);
        state = State.Waiting;
    }

    void HidePause()
    {
        panel.SetActive(false);
        startCircle.SetActive(false);
        leftLaser.enabled = false;
        rightLaser.enabled = false;
    }

    void ShowMessage(string title, string text, bool showReadyButton)
    {
        titleText.text = title;
        bodyText.text = text;
        statusText.gameObject.SetActive(showReadyButton);
        readyButton.gameObject.SetActive(showReadyButton);
        leftLaser.enabled = false;
        rightLaser.enabled = false;
        if (!panel.activeSelf)
        {
            panel.SetActive(true);
            PanelFollowHead(true);
        }
    }

    // Keeps the panel in front of the player's face. It moves smoothly so it doesn't shake.
    void PanelFollowHead(bool instantly)
    {
        Vector3 forward = Head.forward;
        forward.y = 0f;
        if (forward.magnitude < 0.01f) return; // looking straight down
        forward.Normalize();

        Vector3 targetPosition = Head.position + forward * panelDistance + Vector3.down * 0.1f;
        Quaternion targetRotation = Quaternion.LookRotation(forward);
        float amount = instantly ? 1f : 3f * Time.deltaTime;
        panel.transform.position = Vector3.Lerp(panel.transform.position, targetPosition, amount);
        panel.transform.rotation = Quaternion.Slerp(panel.transform.rotation, targetRotation, amount);
    }

    // Draws a laser from the controller. Returns true if the player clicks Ready with it.
    bool Laser(Transform controller, LineRenderer laser, InputAction trigger, ref bool pointing)
    {
        if (controller == null) return false;

        Ray ray = new Ray(controller.position, controller.forward);
        Vector3 end = ray.GetPoint(3f);
        bool onButton = false;

        Plane panelPlane = new Plane(panel.transform.forward, panel.transform.position);
        if (panelPlane.Raycast(ray, out float hitDistance) && hitDistance < 5f)
        {
            end = ray.GetPoint(hitDistance);
            Vector3 pointOnButton = readyButton.rectTransform.InverseTransformPoint(end);
            onButton = readyButton.rectTransform.rect.Contains(pointOnButton);
        }

        laser.enabled = true;
        laser.SetPosition(0, controller.position);
        laser.SetPosition(1, end);
        laser.startColor = laser.endColor = onButton ? LightGreen : Color.white;

        if (onButton) pointing = true;
        return onButton && trigger.WasPressedThisFrame();
    }

    void SetupButtons()
    {
        leftTrigger = new InputAction("Left Trigger", InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}");
        rightTrigger = new InputAction("Right Trigger", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        buttonAX = new InputAction("A or X", InputActionType.Button, "<XRController>/{PrimaryButton}");
        spaceKey = new InputAction("Space", InputActionType.Button, "<Keyboard>/space");
        leftTrigger.Enable();
        rightTrigger.Enable();
        buttonAX.Enable();
        spaceKey.Enable();
    }

    // ------------------------------------------------------------------ fade

    IEnumerator Fade(float target)
    {
        fadeCanvas.enabled = true;
        float start = fadeImage.color.a;
        for (float t = 0f; t < fadeTime; t += Time.deltaTime)
        {
            SetFade(Mathf.Lerp(start, target, t / fadeTime));
            yield return null;
        }
        SetFade(target);
        fadeCanvas.enabled = target > 0f; // hide it when it is fully clear
    }

    void SetFade(float alpha)
    {
        fadeImage.color = new Color(0f, 0f, 0f, alpha);
    }

    // ------------------------------------------------------------------ making the UI

    void MakeUI()
    {
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // This material draws the UI on top of everything, so walls can't hide the panel.
        uiMaterial = new Material(Canvas.GetDefaultCanvasMaterial());
        uiMaterial.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        // Simple one-color material for the lasers and the green circle.
        colorMaterial = new Material(Shader.Find("Sprites/Default"));

        // Pause panel: 1000 x 560 pixels, 1 pixel = 0.7 mm, so it is 0.7 m wide.
        panel = MakeCanvas("Pause Panel", new Vector2(1000f, 560f), 0.0007f).gameObject;
        MakeImage(panel.transform, Vector2.zero, new Vector2(1000f, 560f), new Color(0.07f, 0.09f, 0.12f, 0.92f));
        titleText = MakeText(panel.transform, new Vector2(0f, 205f), new Vector2(940f, 90f), 64, font);
        bodyText = MakeText(panel.transform, new Vector2(0f, 45f), new Vector2(940f, 220f), 38, font);
        statusText = MakeText(panel.transform, new Vector2(0f, -110f), new Vector2(940f, 60f), 32, font);
        statusText.color = LightGreen;
        readyButton = MakeImage(panel.transform, new Vector2(0f, -205f), new Vector2(380f, 110f), Green);
        MakeText(readyButton.transform, Vector2.zero, new Vector2(380f, 110f), 54, font).text = "Ready";
        panel.SetActive(false);

        // Green circle on the floor that shows the start spot.
        startCircle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        startCircle.name = "Start Circle";
        Destroy(startCircle.GetComponent<Collider>()); // we don't want to stand on it
        startCircle.transform.localScale = new Vector3(0.6f, 0.005f, 0.6f);
        Renderer circleRenderer = startCircle.GetComponent<Renderer>();
        circleRenderer.material = colorMaterial;
        circleRenderer.material.color = new Color(0.25f, 1f, 0.45f, 0.8f);
        startCircle.SetActive(false);

        leftLaser = MakeLaser("Left Laser");
        rightLaser = MakeLaser("Right Laser");

        // Black image just in front of the eyes, used to fade in and out.
        fadeCanvas = MakeCanvas("Fade", new Vector2(1f, 1f), 1f);
        fadeCanvas.sortingOrder = 1000;
        fadeCanvas.transform.SetParent(Head, false);
        fadeCanvas.transform.localPosition = new Vector3(0f, 0f, 0.05f);
        fadeImage = MakeImage(fadeCanvas.transform, Vector2.zero, new Vector2(1f, 1f), Color.black);
    }

    Canvas MakeCanvas(string objectName, Vector2 size, float pixelSize)
    {
        // No parent, so the scale of the Manager object can't make the UI smaller.
        GameObject go = new GameObject(objectName, typeof(Canvas));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = xrOrigin.Camera;
        canvas.sortingOrder = 100;
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * pixelSize;
        return canvas;
    }

    Image MakeImage(Transform parent, Vector2 position, Vector2 size, Color color)
    {
        GameObject go = new GameObject("Image", typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.rectTransform.anchoredPosition = position;
        image.rectTransform.sizeDelta = size;
        image.color = color;
        image.material = uiMaterial;
        return image;
    }

    Text MakeText(Transform parent, Vector2 position, Vector2 size, int fontSize, Font font)
    {
        GameObject go = new GameObject("Text", typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.rectTransform.anchoredPosition = position;
        text.rectTransform.sizeDelta = size;
        text.font = font;
        text.fontSize = fontSize;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.material = uiMaterial;
        return text;
    }

    LineRenderer MakeLaser(string objectName)
    {
        GameObject go = new GameObject(objectName);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.widthMultiplier = 0.004f;
        line.material = colorMaterial;
        line.enabled = false;
        return line;
    }
}
