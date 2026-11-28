using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;

// HeightExposureEffects makes the height feel more real.
//
// First we measure how "exposed" the player is: 0 = safe on a roof, 1 = standing over a big drop.
// We shoot 8 rays down in a circle around the player and look at how deep the drop is.
// The exposure then controls:
//  - the wind sound (louder and gusty when exposed, and it moves between the ears),
//  - wind streaks (particles) flying past the player,
//  - a blur when the player looks down over the edge.
//
// Put this script on the XR Origin.
[RequireComponent(typeof(XROrigin))]
public class HeightExposureEffects : MonoBehaviour
{
    [Header("Height feeling")]
    [Tooltip("A drop this deep (m) counts as fully exposed.")]
    public float fullExposureDrop = 20f;
    [Tooltip("How far around the head (m) we look for edges.")]
    public float edgeCheckRadius = 0.8f;
    public LayerMask groundLayers = ~0;
    [Tooltip("How fast the feeling fades in and out.")]
    public float exposureChangeSpeed = 0.6f;

    [Header("Wind sound")]
    public AudioSource windAudio;
    [Range(0f, 1f)] public float windVolumeSafe = 0.08f;
    [Range(0f, 1f)] public float windVolumeExposed = 0.9f;
    [Tooltip("How much the wind goes up and down in gusts (0 = steady).")]
    [Range(0f, 1f)] public float gustStrength = 0.4f;
    [Tooltip("How often the gusts come.")]
    public float gustSpeed = 0.12f;

    [Header("Wind effect")]
    public ParticleSystem windParticles;
    public float maxStreaksPerSecond = 35f;
    [Tooltip("The direction the wind blows.")]
    public Vector3 windDirection = new Vector3(1f, 0f, 0.35f);

    [Header("Look-down blur")]
    public Volume lookDownVolume;
    [Tooltip("Blur starts when looking this many degrees down.")]
    public float blurStartAngle = 20f;
    [Tooltip("Blur is full when looking this many degrees down.")]
    public float blurFullAngle = 60f;
    [Range(0f, 1f)] public float maxBlur = 1f;

    // 0 = safe, 1 = fully exposed
    public float Exposure { get; private set; }

    XROrigin origin;
    float[] drops = new float[8];

    void Awake()
    {
        origin = GetComponent<XROrigin>();

        if (windAudio != null && windAudio.clip != null)
        {
            windAudio.loop = true;
            windAudio.time = Random.value * windAudio.clip.length; // start at a random place in the sound
            windAudio.volume = windVolumeSafe;
            windAudio.Play();
        }
        if (lookDownVolume != null) lookDownVolume.weight = 0f;
    }

    void LateUpdate()
    {
        if (origin.Camera == null) return;
        Transform head = origin.Camera.transform;

        // Move the exposure slowly toward the measured value, so it doesn't jump.
        float target = MeasureExposure(head.position);
        Exposure = Mathf.MoveTowards(Exposure, target, exposureChangeSpeed * Time.deltaTime);

        // Gusts: Perlin noise gives a smooth random value between 0 and 1.
        float noise = Mathf.PerlinNoise(Time.time * gustSpeed, 0.37f);
        float gust = 1f - gustStrength + gustStrength * 2f * noise;

        UpdateWindSound(gust, noise);
        UpdateWindParticles(head, gust);
        UpdateBlur(head);
    }

    void UpdateWindSound(float gust, float noise)
    {
        if (windAudio == null) return;
        windAudio.volume = Mathf.Lerp(windVolumeSafe, windVolumeExposed, Exposure) * gust;
        windAudio.pitch = 0.9f + 0.2f * noise * Exposure;
        // The wind slowly moves between the left and right ear.
        float side = Mathf.PerlinNoise(Time.time * gustSpeed * 0.7f, 5.1f) - 0.5f;
        windAudio.panStereo = side * 1.2f * Exposure;
    }

    void UpdateWindParticles(Transform head, float gust)
    {
        if (windParticles == null) return;
        var emission = windParticles.emission;
        emission.rateOverTime = maxStreaksPerSecond * Exposure * gust;
        windParticles.transform.position = head.position;
        windParticles.transform.rotation = Quaternion.LookRotation(windDirection.normalized);
    }

    void UpdateBlur(Transform head)
    {
        if (lookDownVolume == null) return;
        // How many degrees the player looks down (0 = straight ahead, 90 = straight down).
        float lookDownAngle = -Mathf.Asin(head.forward.y) * Mathf.Rad2Deg;
        float look = Mathf.InverseLerp(blurStartAngle, blurFullAngle, lookDownAngle);
        lookDownVolume.weight = look * Exposure * maxBlur;
    }

    // Shoots 8 rays down in a circle around the head and measures the drops.
    // We use the average of the 4 biggest drops, so standing on a thin plank or next to an
    // edge counts as exposed, even if there is floor right under you.
    float MeasureExposure(Vector3 head)
    {
        float feetY = transform.position.y;
        for (int i = 0; i < 8; i++)
        {
            float angle = i * 45f * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * edgeCheckRadius;
            Vector3 rayStart = new Vector3(head.x + offset.x, feetY + 1f, head.z + offset.z);

            float drop = 1000f; // no floor at all = huge drop
            if (Physics.Raycast(rayStart, Vector3.down, out RaycastHit hit, 1000f, groundLayers, QueryTriggerInteraction.Ignore))
                drop = feetY - hit.point.y;

            drops[i] = Mathf.Clamp01(drop / fullExposureDrop);
        }

        System.Array.Sort(drops); // smallest first, so the 4 biggest are at the end
        return (drops[4] + drops[5] + drops[6] + drops[7]) / 4f;
    }
}
