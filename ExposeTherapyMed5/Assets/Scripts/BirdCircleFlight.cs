using UnityEngine;

// BirdCircleFlight makes a bird (or a flock) fly around in a circle.
// The bird's start position is the middle of the circle.
// It also tilts into the turn and goes a little up and down, so it looks more natural.
// Select the bird in the Scene view to see its circle.
public class BirdCircleFlight : MonoBehaviour
{
    [Tooltip("Middle of the circle. If empty, the bird's start position is used.")]
    public Transform center;

    [Tooltip("Size of the circle (m).")]
    public float radius = 80f;

    [Tooltip("Flying speed (m per second).")]
    public float speed = 50f;

    [Tooltip("Fly clockwise (seen from above).")]
    public bool clockwise;

    [Tooltip("Where on the circle the bird starts (degrees).")]
    [Range(0f, 360f)] public float startAngle;

    [Tooltip("How much the bird goes up and down (m).")]
    public float bobHeight = 4f;

    [Tooltip("How fast it goes up and down.")]
    public float bobSpeed = 0.2f;

    [Tooltip("How much the bird tilts into the turn (degrees).")]
    public float bankAngle = 15f;

    [Tooltip("Turns the model if it flies sideways or backwards. Our bird model faces backwards, so 180.")]
    public float modelYawOffset = 180f;

    Vector3 centerPosition;
    float angle;

    void Start()
    {
        centerPosition = center != null ? center.position : transform.position;
        angle = startAngle;

        // Start the wing animation at a random time, so the birds don't flap at the same time.
        Animator animator = GetComponent<Animator>();
        if (animator != null)
            animator.Play(0, 0, Random.value);

        // Start the bird song at a random time with a slightly different pitch.
        AudioSource song = GetComponent<AudioSource>();
        if (song != null && song.clip != null)
        {
            song.time = Random.value * song.clip.length;
            song.pitch = Random.Range(0.92f, 1.08f);
            if (!song.isPlaying) song.Play();
        }
    }

    void Update()
    {
        // How many degrees we move this frame: speed / radius gives radians per second.
        float direction = clockwise ? -1f : 1f;
        angle += direction * speed / radius * Mathf.Rad2Deg * Time.deltaTime;
        float a = angle * Mathf.Deg2Rad;

        // Position on the circle, plus a little up and down.
        Vector3 outFromCenter = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        float bob = Mathf.Sin(Time.time * bobSpeed * 2f * Mathf.PI + a) * bobHeight;
        transform.position = centerPosition + outFromCenter * radius + Vector3.up * bob;

        // Look along the circle and tilt toward the middle.
        Vector3 forward = direction * new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
        Vector3 up = Vector3.up - outFromCenter * Mathf.Tan(bankAngle * Mathf.Deg2Rad);
        transform.rotation = Quaternion.LookRotation(forward, up) * Quaternion.Euler(0f, modelYawOffset, 0f);
    }

    // Draws the circle in the Scene view.
    void OnDrawGizmosSelected()
    {
        Vector3 c = Application.isPlaying ? centerPosition : (center != null ? center.position : transform.position);
        Gizmos.color = Color.cyan;
        for (int i = 0; i < 64; i++)
        {
            float a1 = i / 64f * Mathf.PI * 2f;
            float a2 = (i + 1) / 64f * Mathf.PI * 2f;
            Gizmos.DrawLine(c + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * radius,
                            c + new Vector3(Mathf.Cos(a2), 0f, Mathf.Sin(a2)) * radius);
        }
    }
}
