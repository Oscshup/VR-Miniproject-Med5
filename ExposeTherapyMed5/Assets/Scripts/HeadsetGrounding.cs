using Unity.XR.CoreUtils;
using UnityEngine;

/// <summary>
/// Room-scale walking: the player walks physically with the headset, and the body
/// follows the head. The floor under the headset decides the height, so you can
/// stand on roofs and walk on the plank. Step out over an edge and you fall.
/// Put this on the XR Origin.
///
/// The XR Origin may be scaled up to make the player bigger. All distances below
/// are in "player meters" and are multiplied by that scale automatically.
/// </summary>
[RequireComponent(typeof(XROrigin))]
public class HeadsetGrounding : MonoBehaviour
{
    [Tooltip("Where the player starts and respawns. If empty, the XR Origin's start position is used.")]
    public Transform spawnPoint;

    [Tooltip("Layers you can stand on.")]
    public LayerMask groundLayers = ~0;

    [Tooltip("How high you can step up without falling (meters).")]
    public float maxStepHeight = 0.3f;

    [Tooltip("Radius of the 'foot' under the headset. Larger = harder to slip through small gaps.")]
    public float footRadius = 0.1f;

    public float gravity = 9.81f;

    [Tooltip("Send the player back to the spawn point after falling this far (meters). 0 = never.")]
    public float respawnFallDistance = 10f;

    [Tooltip("Place the player at the spawn point when the scene starts. A LevelManager turns this off and places the player itself.")]
    public bool placeOnStart = true;

    /// <summary>While paused the player's height is left alone (used by the pause screen).</summary>
    public bool Paused { get; set; }

    /// <summary>True while the player is falling.</summary>
    public bool IsFalling => falling;

    /// <summary>How far the player has fallen so far (player meters).</summary>
    public float FallDistance => falling ? (fallStartY - transform.position.y) / Scale : 0f;

    XROrigin origin;
    Vector3 startPosition;
    float verticalSpeed;
    bool falling;
    float fallStartY;
    bool placed;

    // Player size: 1 = normal, 10 = ten times bigger.
    float Scale => transform.localScale.y;

    void Awake()
    {
        origin = GetComponent<XROrigin>();
        startPosition = transform.position;
    }

    void LateUpdate()
    {
        if (origin.Camera == null || Paused) return;

        // Wait until the headset is tracking before placing the player.
        if (!placed)
        {
            if (!placeOnStart) { placed = true; return; }
            if (Time.timeSinceLevelLoad < 0.5f) return;
            Respawn();
            placed = true;
            return;
        }

        Vector3 head = origin.Camera.transform.position;
        float feetY = transform.position.y;
        bool hasGround = FindGround(head, feetY + maxStepHeight * Scale, out float groundY);

        // Ground within step height (or just below): stand on it.
        if (hasGround && groundY >= feetY - 0.05f * Scale)
        {
            SetFeetY(groundY);
            Land();
            return;
        }

        // Nothing under the headset: fall.
        if (!falling)
        {
            falling = true;
            fallStartY = feetY;
        }
        verticalSpeed += gravity * Scale * Time.deltaTime;
        float newY = feetY - verticalSpeed * Time.deltaTime;

        if (hasGround && newY <= groundY)
        {
            SetFeetY(groundY);
            Land();
            return;
        }

        SetFeetY(newY);
        if (respawnFallDistance > 0f && fallStartY - newY > respawnFallDistance * Scale)
            Respawn();
    }

    /// <summary>Stops any fall in progress.</summary>
    public void Land()
    {
        verticalSpeed = 0f;
        falling = false;
    }

    /// <summary>Moves the player so the headset is above the spawn point, standing on the floor there.</summary>
    public void Respawn()
    {
        Vector3 target = spawnPoint != null ? spawnPoint.position : startPosition;
        Vector3 head = origin.Camera.transform.position;
        transform.position += new Vector3(target.x - head.x, 0f, target.z - head.z);

        // Stand on the highest surface below the spawn point.
        Vector3 from = new Vector3(target.x, target.y, target.z);
        SetFeetY(FindGround(from, target.y, out float groundY) ? groundY : target.y);
        Land();
    }

    void SetFeetY(float y)
    {
        Vector3 p = transform.position;
        transform.position = new Vector3(p.x, y, p.z);
    }

    /// <summary>Finds the highest standable surface under a point, starting at height topY.</summary>
    public bool FindGround(Vector3 head, float topY, out float groundY)
    {
        groundY = 0f;
        float radius = footRadius * Scale;
        Vector3 start = new Vector3(head.x, topY + radius, head.z);
        RaycastHit[] hits = Physics.SphereCastAll(start, radius, Vector3.down, 5000f,
            groundLayers, QueryTriggerInteraction.Ignore);

        float best = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            // Skip things that move (grabbable objects, the player itself) and overlaps at the start.
            if (h.collider.attachedRigidbody != null || h.distance <= 0f) continue;
            if (h.distance < best)
            {
                best = h.distance;
                groundY = h.point.y;
            }
        }
        return best < float.MaxValue;
    }
}
