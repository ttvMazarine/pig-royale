using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>A display-only copy of Cloud Temple, captured before the island's static batching.</summary>
public class PigLobbyBackdrop : MonoBehaviour
{
    private static PigLobbyBackdrop cached;
    [SerializeField] private List<Mesh> ownedMeshes = new List<Mesh>();
    private const float DisplayScale = 0.16f;

    public static GameObject SetVisible(bool visible)
    {
        if (cached == null) cached = FindAnyObjectByType<PigLobbyBackdrop>(FindObjectsInactive.Include);
        if (visible && cached == null)
        {
            var island = BlitzIslandGenerator.EnsureIslandExists();
            // An island loaded before this menu update has already discarded its source renderers.
            if (cached == null && island != null) island.GenerateMap();
        }
        if (cached == null) return null;
        cached.gameObject.SetActive(visible);
        return cached.gameObject;
    }

    public static void Capture(Transform mapRoot, Vector3 templeCenter)
    {
        // Keep the lobby copy through match restarts; it shares the island's source materials.
        if (cached == null) cached = FindAnyObjectByType<PigLobbyBackdrop>(FindObjectsInactive.Include);
        if (cached != null) return;
        var root = new GameObject("LobbyCloudTempleEnvironment");
        root.SetActive(false);
        cached = root.AddComponent<PigLobbyBackdrop>();
        if (Application.isPlaying) DontDestroyOnLoad(root);

        // The party stands in the open southern courtyard, facing the temple and halo.
        Vector3 stageOrigin = templeCenter + new Vector3(16f, 0f, -62f);
        Matrix4x4 toStage = Matrix4x4.Scale(Vector3.one * DisplayScale) * Matrix4x4.Translate(-stageOrigin);
        var batches = new Dictionary<Material, List<CombineInstance>>();
        foreach (Transform district in mapRoot)
        {
            if (district.name != "CloudTemple" && !district.name.StartsWith("CloudTemple_")) continue;
            foreach (MeshRenderer renderer in district.GetComponentsInChildren<MeshRenderer>(false))
            {
                // Copy geometry only: no loot, colliders, navigation, water scripts or floating labels.
                if (!renderer.enabled || renderer.GetComponentInParent<PigLootChest>() != null ||
                    renderer.GetComponent<TextMesh>() != null) continue;
                // The miniature courtyard's combat cover would cut through full-size lobby characters.
                if (renderer.name.StartsWith("Cloud_Courtyard") || renderer.name.StartsWith("Cloud_Gallery")) continue;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Material[] materials = renderer.sharedMaterials;
                if (materials.Length == 0) continue;
                for (int sub = 0; sub < filter.sharedMesh.subMeshCount; sub++)
                {
                    Material material = materials[Mathf.Min(sub, materials.Length - 1)];
                    if (material == null) continue;
                    if (!batches.TryGetValue(material, out var parts))
                        batches[material] = parts = new List<CombineInstance>();
                    parts.Add(new CombineInstance { mesh = filter.sharedMesh, subMeshIndex = sub,
                        transform = toStage * filter.transform.localToWorldMatrix });
                }
            }
        }

        foreach (var batch in batches)
        {
            var mesh = new Mesh { name = "LobbyCloudTemple_" + batch.Key.name, indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(batch.Value.ToArray(), true, true);
            mesh.RecalculateBounds();
            cached.ownedMeshes.Add(mesh);
            var part = new GameObject(mesh.name);
            part.transform.SetParent(root.transform, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = batch.Key;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    private void OnDestroy()
    {
        foreach (Mesh mesh in ownedMeshes)
        {
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }
        if (cached == this) cached = null;
    }
}
