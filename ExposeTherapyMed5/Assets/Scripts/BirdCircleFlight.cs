using UnityEngine;

/// <summary>
/// Makes a bird (or flock) fly in a circle, banking into the turn.
/// The bird's position in the scene is the center of the circle,
/// unless a Center transform is set. Select the bird to see its circle in the Scene view.
/// </summary>
public class BirdCircleFlight : MonoBehaviour
{
    [Tooltip("Center of the circle. If empty, the bird's start position is used.")]
    public Transform center;

    [Tooltip("Circle radius (world meters).")]
    public float radius = 80f;

    [Tooltip("Flying speed along the circle (world meters per second).")]
    public float speed = 50f;

    [Tooltip("Fly clockwise (seen from above).")]
    public bool clockwise;

    [Tooltip("Where on the circle the bird starts (degrees).")]
    [Range(0f, 360f)] public float startAngle;

    [Tooltip("How far the bird drifts up and down while flying (world meters).")]
    public float bobHeight = 4f;

    [Tooltip("Up-and-down cycles per second.")]
    public float bobSpeed = 0.2f;

    [Tooltip("How much the bird tilts into the turn (degrees).")]
    public float bankAngle = 15f;

    [Tooltip("Turn the model if it flies sideways or backwards (degrees). The bird model faces -Z, so 180.")]
    public float modelYawOffset = 180f;

    [Tooltip("Start the wing animation at a random point so birds don't flap in sync.")]
    public bool randomizeWingFlap = true;

    Vector3 centerPos;
    float angle;

    void Start()
    {
        centerPos = center != null ? center.position : transform.position;
        angle = startAngle;

        Animator animator = GetComponent<Animator>();
        if (animator != null && randomizeWingFlap)
            animator.Play(0, 0, Random.value);

        // Birdsong (if any) starts at a random point with a slightly different pitch per flock.
        AudioSource song = GetComponent<AudioSource>();
        if (song != null && song.clip != null)
        {
            song.time = Random.value * song.clip.length;
            song.pitch = Random.Range(0.92f, 1.08f);
            if (!song.isPlaying) song.Play();
        }

        Move(0f);
    }

    void Update() => Move(Time.deltaTime);

    void Move(float deltaTime)
    {
        float direction = clockwise ? -1f : 1f;
        angle += direction * speed / Mathf.Max(radius, 0.01f) * Mathf.Rad2Deg * deltaTime;
        float a = angle * Mathf.Deg2Rad;

        Vector3 fromCenter = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        float bob = Mathf.Sin((Time.time * bobSpeed + startAngle / 360f) * Mathf.PI * 2f) * bobHeight;
        transform.position = centerPos + fromCenter * radius + Vector3.up * bob;

        // Face along the circle, and tilt the "up" toward the center to bank into the turn.
        Vector3 forward = direction * new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
        Vector3 up = Vector3.up - fromCenter * Mathf.Tan(bankAngle * Mathf.Deg2Rad);
        transform.rotation = Quaternion.LookRotation(forward, up) * Quaternion.Euler(0f, modelYawOffset, 0f);
    }

    void OnDrawGizmosSelected()
    {
        Vector3 c = Application.isPlaying ? centerPos : (center != null ? center.position : transform.position);
        Gizmos.color = Color.cyan;
        Vector3 prev = c + Vector3.right * radius;
        for (int i = 1; i <= 64; i++)
        {
            float a = i / 64f * Mathf.PI * 2f;
            Vector3 next = c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }
}
