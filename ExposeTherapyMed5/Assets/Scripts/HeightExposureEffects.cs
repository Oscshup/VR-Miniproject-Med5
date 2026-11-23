using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Makes heights feel real. Measures how exposed the player is (how far it is down
/// to the ground right around them) and uses that to drive:
///  - wind sound (louder, gusty and moving around you when exposed),
///  - wind streaks flying past you,
///  - a blur when you look down over an edge.
/// Put this on the XR Origin. Distances are in player meters (the XR Origin's scale is applied).
/// </summary>
[RequireComponent(typeof(XROrigin))]
public class HeightExposureEffects : MonoBehaviour
{
    [Header("Height feeling")]
    [Tooltip("Drop below you (player meters) that counts as fully exposed.")]
    public float fullExposureDrop = 20f;

    [Tooltip("How far around the head to look for edges (player meters).")]
    public float edgeCheckRadius = 0.8f;

    public LayerMask groundLayers = ~0;

    [Tooltip("How fast the feeling fades in and out (per second).")]
    public float exposureChangeSpeed = 0.6f;

    [Header("Wind sound")]
    public AudioSource windAudio;
    [Range(0f, 1f)] public float windVolumeSafe = 0.08f;
    [Range(0f, 1f)] public float windVolumeExposed = 0.9f;
    [Tooltip("How much the wind rises and falls in gusts (0 = steady).")]
    [Range(0f, 1f)] public float gustStrength = 0.4f;
    [Tooltip("How often gusts come (higher = more often).")]
    public float gustSpeed = 0.12f;

    [Header("Wind effect")]
    public ParticleSystem windParticles;
    public float maxStreaksPerSecond = 35f;
    [Tooltip("Direction the wind blows toward (world).")]
    public Vector3 windDirection = new Vector3(1f, 0f, 0.35f);

    [Header("Look-down blur")]
    public Volume lookDownVolume;
    [Tooltip("Blur starts when looking this many degrees down.")]
    public float blurStartAngle = 20f;
    [Tooltip("Blur is full when looking this many degrees down.")]
    public float blurFullAngle = 60f;
    [Range(0f, 1f)] public float maxBlur = 1f;

    /// <summary>0 = safe on solid ground, 1 = fully exposed over a big drop.</summary>
    public float Exposure { get; private set; }

    static readonly Vector3[] Ring = BuildRing(8);
    readonly float[] drops = new float[8];
    XROrigin origin;

    void Awake()
    {
        origin = GetComponent<XROrigin>();
        if (windAudio != null && windAudio.clip != null)
        {
            windAudio.loop = true;
            windAudio.time = Random.value * windAudio.clip.length;
            windAudio.volume = windVolumeSafe;
            if (!windAudio.isPlaying) windAudio.Play();
        }
        if (lookDownVolume != null) lookDownVolume.weight = 0f;
    }

    void LateUpdate()
    {
        if (origin.Camera == null) return;
        Transform head = origin.Camera.transform;
        float scale = transform.localScale.y;

        float target = MeasureExposure(head.position, scale);
        Exposure = Mathf.MoveTowards(Exposure, target, exposureChangeSpeed * Time.deltaTime);

        // Gusts: slow noise around 1.
        float t = Time.time * gustSpeed;
        float gustNoise = Mathf.PerlinNoise(t, 0.37f);
        float gust = 1f - gustStrength + gustStrength * 2f * gustNoise;

        if (windAudio != null)
        {
            windAudio.volume = Mathf.Clamp01(Mathf.Lerp(windVolumeSafe, windVolumeExposed, Exposure) * gust);
            windAudio.pitch = 0.9f + 0.2f * gustNoise * Exposure;
            // Wind slowly shifts between the ears when exposed.
            windAudio.panStereo = (Mathf.PerlinNoise(t * 0.7f, 5.1f) - 0.5f) * 1.2f * Exposure;
        }

        if (windParticles != null)
        {
            var emission = windParticles.emission;
            emission.rateOverTime = maxStreaksPerSecond * Exposure * gust;
            Vector3 dir = windDirection.sqrMagnitude > 0f ? windDirection.normalized : Vector3.right;
            windParticles.transform.SetPositionAndRotation(head.position, Quaternion.LookRotation(dir));
        }

        if (lookDownVolume != null)
        {
            float lookingDown = -Mathf.Asin(Mathf.Clamp(head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float look = Mathf.InverseLerp(blurStartAngle, blurFullAngle, lookingDown);
            lookDownVolume.weight = look * Exposure * maxBlur;
        }
    }

    /// <summary>
    /// Looks at the ground in a ring around the head. Uses the 4 biggest drops,
    /// so standing on a narrow plank or at an edge counts as exposed.
    /// </summary>
    float MeasureExposure(Vector3 head, float scale)
    {
        float feetY = transform.position.y;
        float radius = edgeCheckRadius * scale;
        for (int i = 0; i < Ring.Length; i++)
        {
            Vector3 p = head + Ring[i] * radius;
            Vector3 from = new Vector3(p.x, feetY + scale, p.z);
            float drop = Physics.Raycast(from, Vector3.down, out RaycastHit hit, 100000f, groundLayers, QueryTriggerInteraction.Ignore)
                ? feetY - hit.point.y
                : 100000f;
            drops[i] = Mathf.Clamp01(drop / scale / fullExposureDrop);
        }
        System.Array.Sort(drops);
        return (drops[4] + drops[5] + drops[6] + drops[7]) / 4f;
    }

    static Vector3[] BuildRing(int count)
    {
        var ring = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            float a = i * Mathf.PI * 2f / count;
            ring[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        }
        return ring;
    }
}
