using Unity.XR.CoreUtils;
using UnityEngine;

// HeadsetGrounding makes the player stand on the roofs and on the plank.
//
// The player walks in real life with the headset on. Every frame we look down under the
// headset to find the floor:
//  - If the floor is a little higher (like a step), we step up onto it.
//  - If there is no floor under the headset, the player falls (with gravity).
//
// Put this script on the XR Origin. The XR Origin should have scale 1 (1 unit = 1 meter).
[RequireComponent(typeof(XROrigin))]
public class HeadsetGrounding : MonoBehaviour
{
    [Tooltip("Layers the player can stand on.")]
    public LayerMask groundLayers = ~0;

    [Tooltip("How high (m) the player can step up without falling.")]
    public float maxStepHeight = 0.3f;

    [Tooltip("Size (m) of the 'foot' under the headset. Bigger = harder to slip off the plank.")]
    public float footRadius = 0.1f;

    public float gravity = 9.81f;

    // The LevelManager sets this to true while the pause screen is open, so the player can't fall.
    [HideInInspector] public bool paused;

    XROrigin origin;
    float fallSpeed;

    void Awake()
    {
        origin = GetComponent<XROrigin>();
    }

    void LateUpdate()
    {
        if (paused || origin.Camera == null) return;

        Vector3 head = origin.Camera.transform.position;
        float feetY = transform.position.y;

        // Look for floor under the head, starting one step above the feet.
        bool foundFloor = FindGround(head, feetY + maxStepHeight, out float floorY);

        // Floor at our feet or a step up: stand on it.
        if (foundFloor && floorY >= feetY - 0.05f)
        {
            SetFeetHeight(floorY);
            fallSpeed = 0f;
            return;
        }

        // No floor right under us: fall.
        fallSpeed += gravity * Time.deltaTime;
        float newFeetY = feetY - fallSpeed * Time.deltaTime;

        // Land when we reach the floor below.
        if (foundFloor && newFeetY <= floorY)
        {
            newFeetY = floorY;
            fallSpeed = 0f;
        }
        SetFeetHeight(newFeetY);
    }

    public void StopFalling()
    {
        fallSpeed = 0f;
    }

    // Finds the highest floor under a point, starting at the height fromHeight.
    // We use a small sphere instead of a thin ray, so the player doesn't fall through tiny gaps.
    public bool FindGround(Vector3 point, float fromHeight, out float floorY)
    {
        floorY = 0f;
        Vector3 start = new Vector3(point.x, fromHeight + footRadius, point.z);
        RaycastHit[] hits = Physics.SphereCastAll(start, footRadius, Vector3.down, 5000f, groundLayers, QueryTriggerInteraction.Ignore);

        float closest = float.MaxValue;
        foreach (RaycastHit hit in hits)
        {
            // Skip the player's own colliders and things that can be picked up (they have a Rigidbody).
            if (hit.collider.transform.IsChildOf(transform)) continue;
            if (hit.collider.attachedRigidbody != null) continue;
            // Skip things the sphere already touches at the start.
            if (hit.distance <= 0f) continue;

            if (hit.distance < closest)
            {
                closest = hit.distance;
                floorY = hit.point.y;
            }
        }
        return closest < float.MaxValue;
    }

    void SetFeetHeight(float y)
    {
        Vector3 position = transform.position;
        if (Mathf.Approximately(position.y, y)) return;

        transform.position = new Vector3(position.x, y, position.z);
        Physics.SyncTransforms(); // so the CharacterController (joystick movement) moves with us
    }
}
