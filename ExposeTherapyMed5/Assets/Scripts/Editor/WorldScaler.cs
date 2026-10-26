using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Brings the scene to real-world size: the XR Origin goes back to scale 1 (1 unit = 1 meter)
/// and the world is scaled down by the same factor, so nothing changes visually.
/// Then each level's plank is set to a real plank size (2-3 m), and the buildings are moved
/// together so the plank still rests on both roofs.
///
/// Levels are root objects named "Lvl1", "Lvl2", ... with a child whose name contains "plank",
/// building children whose names contain "apartment", and a child whose name contains "spawn".
/// </summary>
public static class WorldScaler
{
    // Plank length per level (meters). Levels not listed use DefaultPlankLength.
    static readonly Dictionary<int, float> PlankLength = new Dictionary<int, float> { { 1, 2f }, { 2, 3f } };
    const float DefaultPlankLength = 2.5f;
    const float PlankWidth = 0.3f;
    const float PlankThickness = 0.05f;
    // How far each end of the plank rests on a roof.
    const float RoofOverlap = 0.25f;
    // Spawn distance from the start of the plank, on the roof.
    const float SpawnBehindPlank = 0.75f;

    const string ScenePath = "Assets/Scenes/SampleScene.unity";

    [MenuItem("Tools/Height Therapy/Report Scene Sizes")]
    public static void Report() => Debug.Log(BuildReport());

    [MenuItem("Tools/Height Therapy/Rescale World To Real Size")]
    public static void Rescale()
    {
        XROrigin origin = Object.FindFirstObjectByType<XROrigin>();
        if (origin == null) { Debug.LogError("WorldScaler: no XR Origin in the scene."); return; }

        float playerScale = origin.transform.localScale.y;
        if (Mathf.Approximately(playerScale, 1f))
        {
            Debug.LogWarning("WorldScaler: the XR Origin is already scale 1, nothing to do.");
            return;
        }

        Undo.SetCurrentGroupName("Rescale World To Real Size");
        int undoGroup = Undo.GetCurrentGroup();

        ScaleWorld(origin, 1f / playerScale);
        foreach (GameObject level in Levels())
            FitLevel(level);
        PlacePlayer(origin);

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(origin.gameObject.scene);
        Debug.Log("WorldScaler: done.\n" + BuildReport());
    }

    // Command line: Unity -batchmode -projectPath . -executeMethod WorldScaler.ReportBatch -quit
    public static void ReportBatch()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Report();
    }

    // Command line: Unity -batchmode -projectPath . -executeMethod WorldScaler.RescaleBatch -quit
    public static void RescaleBatch()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath);
        Rescale();
        EditorSceneManager.SaveScene(scene);
    }

    /// <summary>Scales everything except the XR Origin around the world origin.</summary>
    static void ScaleWorld(XROrigin origin, float s)
    {
        foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            Transform t = root.transform;
            if (root == origin.gameObject) continue;

            Undo.RecordObject(t, "Scale world");
            t.position *= s;

            // Group objects (like Lvl1) keep scale 1: the scale goes into their children instead.
            bool isGroup = t.childCount > 0 && root.GetComponent<Renderer>() == null && root.GetComponent<Animation>() == null;
            if (!isGroup)
            {
                t.localScale *= s;
                continue;
            }
            foreach (Transform child in t)
            {
                Undo.RecordObject(child, "Scale world");
                child.localPosition *= s;
                child.localScale *= s;
            }
        }

        Undo.RecordObject(origin.transform, "Scale player");
        origin.transform.position *= s;
        origin.transform.localScale = Vector3.one;
    }

    static void FitLevel(GameObject level)
    {
        Transform plank = FindChild(level, "plank");
        Transform spawn = FindChild(level, "spawn");
        List<Transform> buildings = level.transform.Cast<Transform>()
            .Where(c => c.name.ToLower().Contains("apartment")).ToList();
        if (plank == null || buildings.Count == 0)
        {
            Debug.LogWarning($"WorldScaler: {level.name} needs a plank and buildings, skipped.");
            return;
        }

        float length = PlankLength.TryGetValue(LevelNumber(level), out float l) ? l : DefaultPlankLength;

        // The long horizontal side of the plank is the walking direction.
        Bounds before = RendererBounds(plank);
        int axis = before.size.x >= before.size.z ? 0 : 2;
        int side = 2 - axis;

        Vector3 target = Vector3.zero;
        target[axis] = length;
        target[side] = PlankWidth;
        target[1] = PlankThickness;
        ResizeTo(plank, before, target);

        // Keep the plank where it was (the height is fixed below, once the buildings are in place).
        Bounds after = RendererBounds(plank);
        Vector3 shift = before.center - after.center;
        plank.position += shift;
        after.center += shift;

        float center = after.center[axis];
        float startEnd = center - length / 2f;
        float endEnd = center + length / 2f;

        // Move each building along the walking direction so the plank rests RoofOverlap on its roof.
        foreach (Transform building in buildings)
        {
            Bounds b = RendererBounds(building);
            bool beforePlank = b.center[axis] < center;
            float delta = beforePlank
                ? (startEnd + RoofOverlap) - b.max[axis]
                : (endEnd - RoofOverlap) - b.min[axis];
            Vector3 move = Vector3.zero;
            move[axis] = delta;
            Undo.RecordObject(building, "Move building");
            building.position += move;
        }

        // Lay the plank flat on the roofs (the highest roof under its two ends).
        Physics.SyncTransforms();
        float roofY = float.MinValue;
        foreach (float end in new[] { startEnd + RoofOverlap / 2f, endEnd - RoofOverlap / 2f })
        {
            Vector3 from = after.center;
            from[axis] = end;
            from.y = after.max.y + 2f;
            foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, 10f))
                if (!hit.transform.IsChildOf(plank))
                    roofY = Mathf.Max(roofY, hit.point.y);
        }
        if (roofY == float.MinValue)
        {
            Debug.LogWarning($"WorldScaler: no roof found under the plank in {level.name}, using its old center height.");
            roofY = before.center.y;
        }
        plank.position += Vector3.up * (roofY - after.min.y);
        after.center += Vector3.up * (roofY - after.min.y);

        // Spawn on the roof just behind the end of the plank closest to the old spawn point.
        if (spawn != null)
        {
            bool spawnAtStart = Mathf.Abs(spawn.position[axis] - startEnd) <= Mathf.Abs(spawn.position[axis] - endEnd);
            Vector3 p = after.center;
            p[axis] = spawnAtStart
                ? startEnd - SpawnBehindPlank
                : endEnd + SpawnBehindPlank;
            p.y = Mathf.Max(spawn.position.y, after.max.y + 0.5f);
            Undo.RecordObject(spawn, "Move spawn");
            spawn.position = p;
        }
    }

    /// <summary>Scales t so its world bounds get the given size (t must be axis aligned).</summary>
    static void ResizeTo(Transform t, Bounds current, Vector3 size)
    {
        Undo.RecordObject(t, "Resize plank");
        Vector3 scale = t.localScale;
        for (int i = 0; i < 3; i++)
        {
            Vector3 dir = t.rotation * UnitAxis(i);
            int worldAxis = DominantAxis(dir);
            if (current.size[worldAxis] > 0f)
                scale[i] *= size[worldAxis] / current.size[worldAxis];
        }
        t.localScale = scale;
    }

    static void PlacePlayer(XROrigin origin)
    {
        HeadsetGrounding grounding = origin.GetComponent<HeadsetGrounding>();
        if (grounding == null || grounding.spawnPoint == null) return;
        Undo.RecordObject(origin.transform, "Move player");
        origin.transform.position = grounding.spawnPoint.position;
    }

    static string BuildReport()
    {
        var lines = new List<string> { "=== Scene sizes (units; 1 unit = 1 m at player scale 1) ===" };
        XROrigin origin = Object.FindFirstObjectByType<XROrigin>();
        float playerScale = origin != null ? origin.transform.localScale.y : 1f;
        lines.Add($"Player scale: {playerScale}");

        foreach (GameObject level in Levels())
        {
            lines.Add($"-- {level.name}");
            foreach (Transform child in level.transform)
            {
                Bounds b = RendererBounds(child);
                lines.Add($"  {child.name}: pos {Fmt(child.position)}, bounds min {Fmt(b.min)} max {Fmt(b.max)} size {Fmt(b.size)}" +
                          $"  -> as seen by player: {Fmt(b.size / playerScale)} m");
            }
        }
        return string.Join("\n", lines);
    }

    static IEnumerable<GameObject> Levels() =>
        SceneManager.GetActiveScene().GetRootGameObjects()
            .Where(g => LevelNumber(g) > 0)
            .OrderBy(LevelNumber);

    static int LevelNumber(GameObject g)
    {
        Match m = Regex.Match(g.name, @"^Lvl\s*(\d+)", RegexOptions.IgnoreCase);
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    static Transform FindChild(GameObject parent, string namePart) =>
        parent.transform.Cast<Transform>().FirstOrDefault(c => c.name.ToLower().Contains(namePart));

    /// <summary>World bounds of all renderers under t, ignoring flat ground planes.</summary>
    static Bounds RendererBounds(Transform t)
    {
        Bounds? total = null;
        foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
        {
            Bounds b = r.bounds;
            bool flatGround = b.size.y < 0.001f * Mathf.Max(b.size.x, b.size.z);
            if (flatGround) continue;
            if (total == null) total = b;
            else { Bounds tb = total.Value; tb.Encapsulate(b); total = tb; }
        }
        return total ?? new Bounds(t.position, Vector3.zero);
    }

    static Vector3 UnitAxis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

    static int DominantAxis(Vector3 v)
    {
        v = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        return v.x >= v.y && v.x >= v.z ? 0 : v.y >= v.z ? 1 : 2;
    }

    static string Fmt(Vector3 v) => $"({v.x:0.##}, {v.y:0.##}, {v.z:0.##})";
}
