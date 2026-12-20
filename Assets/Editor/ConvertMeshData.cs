#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

public static class MeshDataConverter
{
    private const string MenuRoot = "Assets/Mesh Data/";
    private const string AssetToJsonMenu =MenuRoot + "ScriptableObject to JSON";
    private const string JsonToAssetMenu = MenuRoot + "JSON to ScriptableObject";
    private const string AssetToPlexMenu =MenuRoot + "ScriptableObject to Plex";
    private const string PlexToAssetMenu =MenuRoot + "Plex to ScriptableObject";
    private const string JsonToPlexMenu =MenuRoot + "JSON to Plex";
    private const string PlexToJsonMenu =MenuRoot + "Plex to JSON";

    // =====================================================================
    // ScriptableObject -> JSON
    // =====================================================================

    [MenuItem(AssetToJsonMenu, false, 10)]
    private static void ConvertAssetToJson()
    {
        try
        {
            UnityEngine.Object selectedObject =
                Selection.activeObject;

            PlexData plexData =
                MeshDataPlexConverter.FromAsset(
                    selectedObject
                );

            string json =
                PlexJsonConverter.ToJson(plexData);

            string sourcePath =
                AssetDatabase.GetAssetPath(selectedObject);

            string outputPath =
                EditorUtility.SaveFilePanel(
                    "Save mesh JSON",
                    GetDirectory(sourcePath),
                    selectedObject.name + ".json",
                    "json"
                );

            if (string.IsNullOrEmpty(outputPath))
            {
                return;
            }

            File.WriteAllText(
                outputPath,
                json,
                new UTF8Encoding(false)
            );

            RefreshIfInsideAssets(outputPath);

            Debug.Log(
                $"<color=green>Converted ScriptableObject " +
                $"to JSON:</color>\n{outputPath}"
            );
        }
        catch (Exception exception)
        {
            ShowError(
                "ScriptableObject to JSON",
                exception
            );
        }
    }

    [MenuItem(AssetToJsonMenu, true)]
    private static bool ValidateConvertAssetToJson()
    {
        return IsMeshDataAsset(
            Selection.activeObject
        );
    }

    // =====================================================================
    // JSON -> ScriptableObject
    // =====================================================================

    [MenuItem(JsonToAssetMenu, false, 11)]
    private static void ConvertJsonToAsset()
    {
        ScriptableObject newAsset = null;

        try
        {
            string inputPath =
                GetSelectedPath(".json");

            string json =
                File.ReadAllText(inputPath);

            PlexData plexData =
                PlexJsonConverter.FromJson(json);

            newAsset =
                MeshDataPlexConverter.ToAsset(
                    plexData
                );

            string fileName =
                Path.GetFileNameWithoutExtension(
                    inputPath
                ) + ".asset";

            string assetPath =
                EditorUtility.SaveFilePanelInProject(
                    "Save mesh asset",
                    fileName,
                    "asset",
                    "Select where to save the mesh asset.",
                    GetUnityAssetDirectory(inputPath)
                );

            if (string.IsNullOrEmpty(assetPath))
            {
                UnityEngine.Object.DestroyImmediate(
                    newAsset
                );

                return;
            }

            assetPath =
                AssetDatabase.GenerateUniqueAssetPath(
                    assetPath
                );

            AssetDatabase.CreateAsset(
                newAsset,
                assetPath
            );

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = newAsset;
            EditorGUIUtility.PingObject(newAsset);

            Debug.Log(
                $"<color=green>Converted JSON to " +
                $"{plexData.Dimension}D ScriptableObject:" +
                $"</color>\n{assetPath}",
                newAsset
            );
        }
        catch (Exception exception)
        {
            if (newAsset != null &&
                !AssetDatabase.Contains(newAsset))
            {
                UnityEngine.Object.DestroyImmediate(
                    newAsset
                );
            }

            ShowError(
                "JSON to ScriptableObject",
                exception
            );
        }
    }

    [MenuItem(JsonToAssetMenu, true)]
    private static bool ValidateConvertJsonToAsset()
    {
        return IsSelectedPlexJson();
    }

    // =====================================================================
    // ScriptableObject -> Plex
    // =====================================================================

    [MenuItem(AssetToPlexMenu, false, 12)]
    private static void ConvertAssetToPlex()
    {
        try
        {
            UnityEngine.Object selectedObject =
                Selection.activeObject;

            PlexData plexData =
                MeshDataPlexConverter.FromAsset(
                    selectedObject
                );

            string sourcePath =
                AssetDatabase.GetAssetPath(
                    selectedObject
                );

            string outputPath =
                EditorUtility.SaveFilePanel(
                    "Save Plex file",
                    GetDirectory(sourcePath),
                    selectedObject.name + ".plex",
                    "plex"
                );

            if (string.IsNullOrEmpty(outputPath))
            {
                return;
            }

            WritePlexSafely(
                outputPath,
                plexData
            );

            RefreshIfInsideAssets(outputPath);

            Debug.Log(
                $"<color=green>Converted ScriptableObject " +
                $"to Plex:</color>\n{outputPath}"
            );
        }
        catch (Exception exception)
        {
            ShowError(
                "ScriptableObject to Plex",
                exception
            );
        }
    }

    [MenuItem(AssetToPlexMenu, true)]
    private static bool ValidateConvertAssetToPlex()
    {
        return IsMeshDataAsset(
            Selection.activeObject
        );
    }

    // =====================================================================
    // Plex -> ScriptableObject
    // =====================================================================

    [MenuItem(PlexToAssetMenu, false, 13)]
    private static void ConvertPlexToAsset()
    {
        ScriptableObject newAsset = null;

        try
        {
            string inputPath =
                GetSelectedPath(".plex");

            PlexData plexData =
                PlexParser.Read(inputPath);

            if (plexData == null)
            {
                throw new InvalidDataException(
                    "PlexParser returned null."
                );
            }

            newAsset =
                MeshDataPlexConverter.ToAsset(
                    plexData
                );

            string fileName =
                Path.GetFileNameWithoutExtension(
                    inputPath
                ) + ".asset";

            string assetPath =
                EditorUtility.SaveFilePanelInProject(
                    "Save mesh asset",
                    fileName,
                    "asset",
                    "Select where to save the mesh asset.",
                    GetUnityAssetDirectory(inputPath)
                );

            if (string.IsNullOrEmpty(assetPath))
            {
                UnityEngine.Object.DestroyImmediate(
                    newAsset
                );

                return;
            }

            assetPath =
                AssetDatabase.GenerateUniqueAssetPath(
                    assetPath
                );

            AssetDatabase.CreateAsset(
                newAsset,
                assetPath
            );

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Selection.activeObject = newAsset;
            EditorGUIUtility.PingObject(newAsset);

            Debug.Log(
                $"<color=green>Converted Plex to " +
                $"{plexData.Dimension}D ScriptableObject:" +
                $"</color>\n{assetPath}",
                newAsset
            );
        }
        catch (Exception exception)
        {
            if (newAsset != null &&
                !AssetDatabase.Contains(newAsset))
            {
                UnityEngine.Object.DestroyImmediate(
                    newAsset
                );
            }

            ShowError(
                "Plex to ScriptableObject",
                exception
            );
        }
    }

    [MenuItem(PlexToAssetMenu, true)]
    private static bool ValidateConvertPlexToAsset()
    {
        return HasSelectedExtension(".plex");
    }

    // =====================================================================
    // JSON -> Plex
    // =====================================================================

    [MenuItem(JsonToPlexMenu, false, 14)]
    private static void ConvertJsonToPlex()
    {
        try
        {
            string inputPath =
                GetSelectedPath(".json");

            string json =
                File.ReadAllText(inputPath);

            PlexData plexData =
                PlexJsonConverter.FromJson(json);

            string outputPath =
                EditorUtility.SaveFilePanel(
                    "Save Plex file",
                    GetDirectory(inputPath),
                    Path.GetFileNameWithoutExtension(
                        inputPath
                    ) + ".plex",
                    "plex"
                );

            if (string.IsNullOrEmpty(outputPath))
            {
                return;
            }

            WritePlexSafely(
                outputPath,
                plexData
            );

            RefreshIfInsideAssets(outputPath);

            Debug.Log(
                $"<color=green>Converted JSON to " +
                $"{plexData.Dimension}D Plex:</color>\n" +
                outputPath
            );
        }
        catch (Exception exception)
        {
            ShowError(
                "JSON to Plex",
                exception
            );
        }
    }

    [MenuItem(JsonToPlexMenu, true)]
    private static bool ValidateConvertJsonToPlex()
    {
        return IsSelectedPlexJson();
    }

    // =====================================================================
    // Plex -> JSON
    // =====================================================================

    [MenuItem(PlexToJsonMenu, false, 15)]
    private static void ConvertPlexToJson()
    {
        try
        {
            string inputPath =
                GetSelectedPath(".plex");

            PlexData plexData =
                PlexParser.Read(inputPath);

            if (plexData == null)
            {
                throw new InvalidDataException(
                    "PlexParser returned null."
                );
            }

            string json =
                PlexJsonConverter.ToJson(plexData);

            string outputPath =
                EditorUtility.SaveFilePanel(
                    "Save mesh JSON",
                    GetDirectory(inputPath),
                    Path.GetFileNameWithoutExtension(
                        inputPath
                    ) + ".json",
                    "json"
                );

            if (string.IsNullOrEmpty(outputPath))
            {
                return;
            }

            File.WriteAllText(
                outputPath,
                json,
                new UTF8Encoding(false)
            );

            RefreshIfInsideAssets(outputPath);

            Debug.Log(
                $"<color=green>Converted Plex to " +
                $"{plexData.Dimension}D JSON:</color>\n" +
                outputPath
            );
        }
        catch (Exception exception)
        {
            ShowError(
                "Plex to JSON",
                exception
            );
        }
    }

    [MenuItem(PlexToJsonMenu, true)]
    private static bool ValidateConvertPlexToJson()
    {
        return HasSelectedExtension(".plex");
    }

    // =====================================================================
    // Menu utilities
    // =====================================================================

    private static bool IsMeshDataAsset(
        UnityEngine.Object selectedObject
    )
    {
        return
            selectedObject is MeshData3D ||
            selectedObject is MeshData4D;
    }

    private static bool IsSelectedPlexJson()
    {
        if (!HasSelectedExtension(".json"))
        {
            return false;
        }

        try
        {
            string path =
                GetSelectedPath(".json");

            string json =
                File.ReadAllText(path);

            return PlexJsonConverter.IsPlexJson(
                json
            );
        }
        catch
        {
            return false;
        }
    }

    private static bool HasSelectedExtension(
        string extension
    )
    {
        UnityEngine.Object selectedObject =
            Selection.activeObject;

        if (selectedObject == null)
        {
            return false;
        }

        string path =
            AssetDatabase.GetAssetPath(
                selectedObject
            );

        return
            !string.IsNullOrEmpty(path) &&
            string.Equals(
                Path.GetExtension(path),
                extension,
                StringComparison.OrdinalIgnoreCase
            );
    }

    private static string GetSelectedPath(
        string requiredExtension
    )
    {
        UnityEngine.Object selectedObject =
            Selection.activeObject;

        if (selectedObject == null)
        {
            throw new InvalidOperationException(
                "No file is selected."
            );
        }

        string assetPath =
            AssetDatabase.GetAssetPath(
                selectedObject
            );

        if (string.IsNullOrEmpty(assetPath))
        {
            throw new InvalidOperationException(
                "Could not get the selected file path."
            );
        }

        if (!string.Equals(
                Path.GetExtension(assetPath),
                requiredExtension,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Selected file is not a " +
                $"{requiredExtension} file."
            );
        }

        return Path.GetFullPath(assetPath);
    }

    private static string GetDirectory(
        string path
    )
    {
        string absolutePath =
            Path.GetFullPath(path);

        string directory =
            Path.GetDirectoryName(absolutePath);

        return string.IsNullOrEmpty(directory)
            ? Application.dataPath
            : directory;
    }

    private static string GetUnityAssetDirectory(
        string inputPath
    )
    {
        string assetsPath =
            NormalizePath(Application.dataPath);

        string inputDirectory =
            NormalizePath(
                Path.GetDirectoryName(
                    Path.GetFullPath(inputPath)
                )
            );

        if (!inputDirectory.StartsWith(
                assetsPath,
                StringComparison.OrdinalIgnoreCase))
        {
            return "Assets";
        }

        string relativePath =
            inputDirectory
                .Substring(assetsPath.Length)
                .TrimStart('/');

        return string.IsNullOrEmpty(relativePath)
            ? "Assets"
            : "Assets/" + relativePath;
    }

    private static void RefreshIfInsideAssets(
        string path
    )
    {
        string assetsPath =
            NormalizePath(Application.dataPath);

        string targetPath =
            NormalizePath(path);

        if (targetPath == assetsPath ||
            targetPath.StartsWith(
                assetsPath + "/",
                StringComparison.OrdinalIgnoreCase))
        {
            AssetDatabase.Refresh();
        }
    }

    private static string NormalizePath(
        string path
    )
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        return Path.GetFullPath(path)
            .Replace('\\', '/')
            .TrimEnd('/');
    }

    private static void WritePlexSafely(
        string outputPath,
        PlexData plexData
    )
    {
        PlexDataValidator.Validate(plexData);

        string temporaryPath =
            outputPath + ".tmp";

        try
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            PlexParser.Write(
                temporaryPath,
                plexData
            );

            FileInfo temporaryFile =
                new FileInfo(temporaryPath);

            if (!temporaryFile.Exists ||
                temporaryFile.Length == 0)
            {
                throw new IOException(
                    "PlexParser created an empty file."
                );
            }

            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            File.Move(
                temporaryPath,
                outputPath
            );
        }
        catch
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }

    private static void ShowError(
        string operationName,
        Exception exception
    )
    {
        Debug.LogError(
            $"{operationName} failed:\n" +
            $"{exception.Message}\n" +
            exception.StackTrace
        );

        EditorUtility.DisplayDialog(
            operationName + " Error",
            exception.Message,
            "OK"
        );
    }
}

// ============================================================================
// MeshData ScriptableObject <-> PlexData
// ============================================================================

public static class MeshDataPlexConverter
{
    public static PlexData FromAsset(
        UnityEngine.Object source
    )
    {
        MeshData3D mesh3D =
            source as MeshData3D;

        if (mesh3D != null)
        {
            return FromMeshData3D(mesh3D);
        }

        MeshData4D mesh4D =
            source as MeshData4D;

        if (mesh4D != null)
        {
            return FromMeshData4D(mesh4D);
        }

        throw new InvalidDataException(
            "The selected asset is not " +
            "MeshData3D or MeshData4D."
        );
    }

    public static ScriptableObject ToAsset(
        PlexData data
    )
    {
        PlexDataValidator.Validate(data);
        ValidateFloatRange(data);

        switch (data.Dimension)
        {
            case 3:
                return ToMeshData3D(data);

            case 4:
                return ToMeshData4D(data);

            default:
                throw new InvalidDataException(
                    "Unsupported dimension: " +
                    data.Dimension +
                    ". This Unity converter supports only " +
                    "dimensions 3 and 4 (implementation " +
                    "limitation)."
                );
        }
    }

    // =====================================================================
    // MeshData3D -> PlexData
    // =====================================================================

    private static PlexData FromMeshData3D(
        MeshData3D source
    )
    {
        Vector3[] sourceVertices =
            source.Vertices ?? new Vector3[0];

        FacetInfo3D[] sourceFaces =
            source.SurfaceFaces ?? new FacetInfo3D[0];

        PlexData data =
            CreatePlexData(3);

        foreach (Vector3 sourceVertex in sourceVertices)
        {
            PlexVector vertex =
                new PlexVector(3);

            vertex.Coordinates[0] =
                sourceVertex.x;

            vertex.Coordinates[1] =
                sourceVertex.y;

            vertex.Coordinates[2] =
                sourceVertex.z;

            data.Vertices.Add(vertex);
        }

        foreach (FacetInfo3D sourceFace in sourceFaces)
        {
            ValidateIndex(
                sourceFace.V0,
                sourceVertices.Length
            );

            ValidateIndex(
                sourceFace.V1,
                sourceVertices.Length
            );

            ValidateIndex(
                sourceFace.V2,
                sourceVertices.Length
            );

            PlexFacet facet =
                new PlexFacet(3);

            facet.Indices[0] =
                (uint)sourceFace.V0;

            facet.Indices[1] =
                (uint)sourceFace.V1;

            facet.Indices[2] =
                (uint)sourceFace.V2;

            facet.Normal =
                new PlexVector(3);

            facet.Normal.Coordinates[0] =
                sourceFace.Normal.x;

            facet.Normal.Coordinates[1] =
                sourceFace.Normal.y;

            facet.Normal.Coordinates[2] =
                sourceFace.Normal.z;

            Vector3 center =
                (
                    sourceVertices[sourceFace.V0] +
                    sourceVertices[sourceFace.V1] +
                    sourceVertices[sourceFace.V2]
                ) / 3f;

            facet.Center =
                new PlexVector(3);

            facet.Center.Coordinates[0] =
                center.x;

            facet.Center.Coordinates[1] =
                center.y;

            facet.Center.Coordinates[2] =
                center.z;

            data.Facets.Add(facet);
        }

        data.VertexCount =
            (ulong)data.Vertices.Count;

        PlexDataValidator.Validate(data);

        return data;
    }

    // =====================================================================
    // MeshData4D -> PlexData
    // =====================================================================

    private static PlexData FromMeshData4D(
        MeshData4D source
    )
    {
        Vector4[] sourceVertices =
            source.Vertices ?? new Vector4[0];

        FacetInfo4D[] sourceFaces =
            source.SurfaceFaces ?? new FacetInfo4D[0];

        PlexData data =
            CreatePlexData(4);

        foreach (Vector4 sourceVertex in sourceVertices)
        {
            PlexVector vertex =
                new PlexVector(4);

            vertex.Coordinates[0] =
                sourceVertex.x;

            vertex.Coordinates[1] =
                sourceVertex.y;

            vertex.Coordinates[2] =
                sourceVertex.z;

            vertex.Coordinates[3] =
                sourceVertex.w;

            data.Vertices.Add(vertex);
        }

        foreach (FacetInfo4D sourceFace in sourceFaces)
        {
            ValidateIndex(
                sourceFace.V0,
                sourceVertices.Length
            );

            ValidateIndex(
                sourceFace.V1,
                sourceVertices.Length
            );

            ValidateIndex(
                sourceFace.V2,
                sourceVertices.Length
            );

            ValidateIndex(
                sourceFace.V3,
                sourceVertices.Length
            );

            PlexFacet facet =
                new PlexFacet(4);

            facet.Indices[0] =
                (uint)sourceFace.V0;

            facet.Indices[1] =
                (uint)sourceFace.V1;

            facet.Indices[2] =
                (uint)sourceFace.V2;

            facet.Indices[3] =
                (uint)sourceFace.V3;

            facet.Normal =
                new PlexVector(4);

            facet.Normal.Coordinates[0] =
                sourceFace.Normal.x;

            facet.Normal.Coordinates[1] =
                sourceFace.Normal.y;

            facet.Normal.Coordinates[2] =
                sourceFace.Normal.z;

            facet.Normal.Coordinates[3] =
                sourceFace.Normal.w;

            Vector4 center =
                (
                    sourceVertices[sourceFace.V0] +
                    sourceVertices[sourceFace.V1] +
                    sourceVertices[sourceFace.V2] +
                    sourceVertices[sourceFace.V3]
                ) / 4f;

            facet.Center =
                new PlexVector(4);

            facet.Center.Coordinates[0] =
                center.x;

            facet.Center.Coordinates[1] =
                center.y;

            facet.Center.Coordinates[2] =
                center.z;

            facet.Center.Coordinates[3] =
                center.w;

            data.Facets.Add(facet);
        }

        data.VertexCount =
            (ulong)data.Vertices.Count;

        PlexDataValidator.Validate(data);

        return data;
    }

    // =====================================================================
    // PlexData -> MeshData3D
    // =====================================================================

    private static MeshData3D ToMeshData3D(
        PlexData data
    )
    {
        MeshData3D asset =
            ScriptableObject.CreateInstance<MeshData3D>();

        asset.Vertices =
            new Vector3[data.Vertices.Count];

        for (int i = 0;
             i < data.Vertices.Count;
             i++)
        {
            double[] coordinates =
                data.Vertices[i].Coordinates;

            asset.Vertices[i] =
                new Vector3(
                    (float)coordinates[0],
                    (float)coordinates[1],
                    (float)coordinates[2]
                );
        }

        asset.SurfaceFaces =
            new FacetInfo3D[data.Facets.Count];

        for (int i = 0;
             i < data.Facets.Count;
             i++)
        {
            PlexFacet facet =
                data.Facets[i];

            Vector3 normal =
                new Vector3(
                    (float)facet.Normal.Coordinates[0],
                    (float)facet.Normal.Coordinates[1],
                    (float)facet.Normal.Coordinates[2]
                );

            // Ordered, not the sorting constructor: the stored
            // facet keeps the file's vertex order. Sorting is only
            // for set-comparison keys (FacetInfo3D.SortedKey).
            asset.SurfaceFaces[i] =
                FacetInfo3D.Ordered(
                    (int)facet.Indices[0],
                    (int)facet.Indices[1],
                    (int)facet.Indices[2],
                    normal
                );
        }

        return asset;
    }

    // =====================================================================
    // PlexData -> MeshData4D
    // =====================================================================

    private static MeshData4D ToMeshData4D(
        PlexData data
    )
    {
        MeshData4D asset =
            ScriptableObject.CreateInstance<MeshData4D>();

        asset.Vertices =
            new Vector4[data.Vertices.Count];

        for (int i = 0;
             i < data.Vertices.Count;
             i++)
        {
            double[] coordinates =
                data.Vertices[i].Coordinates;

            asset.Vertices[i] =
                new Vector4(
                    (float)coordinates[0],
                    (float)coordinates[1],
                    (float)coordinates[2],
                    (float)coordinates[3]
                );
        }

        asset.SurfaceFaces =
            new FacetInfo4D[data.Facets.Count];

        for (int i = 0;
             i < data.Facets.Count;
             i++)
        {
            PlexFacet facet =
                data.Facets[i];

            Vector4 normal =
                new Vector4(
                    (float)facet.Normal.Coordinates[0],
                    (float)facet.Normal.Coordinates[1],
                    (float)facet.Normal.Coordinates[2],
                    (float)facet.Normal.Coordinates[3]
                );

            // Ordered, not the sorting constructor: the stored
            // facet keeps the file's vertex order. Sorting is only
            // for set-comparison keys (FacetInfo4D.SortedKey).
            asset.SurfaceFaces[i] =
                FacetInfo4D.Ordered(
                    (int)facet.Indices[0],
                    (int)facet.Indices[1],
                    (int)facet.Indices[2],
                    (int)facet.Indices[3],
                    normal
                );
        }

        return asset;
    }

    // =====================================================================
    // Utilities
    // =====================================================================

    // MeshData assets store single-precision coordinates, so a
    // finite double outside the float range must be rejected
    // instead of silently becoming Infinity in the asset.
    private static void ValidateFloatRange(PlexData data)
    {
        for (int i = 0; i < data.Vertices.Count; i++)
        {
            ValidateFloatVector(
                data.Vertices[i], data.Dimension,
                "Vertex " + i);
        }
        for (int i = 0; i < data.Facets.Count; i++)
        {
            ValidateFloatVector(
                data.Facets[i].Normal, data.Dimension,
                "Facet " + i + " normal");
        }
    }

    private static void ValidateFloatVector(
        PlexVector vector, int dimension, string what)
    {
        bool allZeroInFloat = true;
        for (int i = 0; i < dimension; i++)
        {
            double value = vector.Coordinates[i];
            if (value > float.MaxValue ||
                value < -float.MaxValue)
            {
                throw new InvalidDataException(
                    what + " coordinate " + i + " (" + value +
                    ") does not fit in the single-precision " +
                    "MeshData asset.");
            }
            if ((float)value != 0f)
                allZeroInFloat = false;
        }
        // A facet normal is non-zero in double (validated), but a
        // tiny one would become the zero vector in the float asset
        // and silently lose the facet orientation.
        if (allZeroInFloat &&
            what.EndsWith(" normal", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                what + " becomes the zero vector in the " +
                "single-precision MeshData asset.");
        }
    }

    private static PlexData CreatePlexData(
        int dimension
    )
    {
        return new PlexData
        {
            Dimension = dimension,
            Precision = PlexPrecision.Single,
            // Plain transfer: no fixed software name and no
            // conversion-time stamp (defaults are "" and 0).
            SoftwareName = "",
            Vertices = new List<PlexVector>(),
            Facets = new List<PlexFacet>()
        };
    }

    private static void ValidateIndex(
        int index,
        int vertexCount
    )
    {
        if (index < 0 ||
            index >= vertexCount)
        {
            throw new InvalidDataException(
                $"Vertex index {index} is outside " +
                $"the valid range 0 to {vertexCount - 1}."
            );
        }
    }
}

// ============================================================================
// PlexData <-> JSON
// ============================================================================

public static class PlexJsonConverter
{
    public static string ToJson(
        PlexData data
    )
    {
        PlexDataValidator.Validate(data);

        // Plain transfer of the values as they are: times and
        // software name are written as stored (defaults 0 and
        // empty), never replaced by the conversion time or a
        // fixed name. Unknown chunks have no place in the JSON
        // form and are dropped here.
        var jsonVertices = new JArray();
        foreach (PlexVector vertex in data.Vertices)
        {
            jsonVertices.Add(new JArray(
                ToList(vertex, data.Dimension)));
        }

        var jsonFacets = new JArray();
        foreach (PlexFacet facet in data.Facets)
        {
            var jsonIndices = new JArray();
            for (int i = 0; i < data.Dimension; i++)
                jsonIndices.Add(facet.Indices[i]);

            var jsonFacet = new JObject
            {
                ["indices"] = jsonIndices,
                ["normal"] = new JArray(
                    ToList(facet.Normal, data.Dimension))
            };
            // Omitted when the data has no CENT/CNTD chunk, so a
            // round trip through JSON does not add one.
            if (data.HasCenterChunk && facet.Center != null)
            {
                jsonFacet["center"] = new JArray(
                    ToList(facet.Center, data.Dimension));
            }
            jsonFacets.Add(jsonFacet);
        }

        var root = new JObject
        {
            ["dimension"] = data.Dimension,
            ["softwarename"] = data.SoftwareName ?? "",
            ["creationtime"] = data.CreationTime,
            ["modifiedtime"] = data.ModifiedTime,
            ["vertexprecision"] =
                PrecisionName(data.VertexPrecision),
            ["normalprecision"] =
                PrecisionName(data.NormalPrecision),
            ["centerprecision"] =
                PrecisionName(data.CenterPrecision),
            ["vertices"] = jsonVertices,
            ["facets"] = jsonFacets
        };

        return root.ToString(Formatting.Indented);
    }

    // The JSON form is checked strictly by token type and length:
    // numbers that must be integers (dimension, times, indices)
    // must be JSON integers, so a fractional index such as 1.5 (or
    // 1.0) is rejected instead of being truncated, and strings,
    // booleans and nulls are not coerced into numbers. Coordinate
    // arrays must have exactly dimension finite numbers. Unknown
    // properties and duplicate properties are rejected. Absent
    // optional fields take the unified defaults: creation/modified
    // time 0, software name empty, single precision. Conversion
    // never stamps the conversion time or a fixed software name;
    // present values are transferred as-is. Unknown chunks have no
    // place in the JSON form and are dropped by ToJson.
    public static PlexData FromJson(
        string json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException(
                "JSON is empty."
            );
        }

        JObject root = ParseJsonObject(json);
        RejectUnknownProperties(
            root,
            "JSON",
            "dimension", "softwarename", "creationtime",
            "modifiedtime", "vertexprecision", "normalprecision",
            "centerprecision", "vertices", "facets");

        int dimension = ReadDimension(root);
        JArray jsonVertices =
            RequiredArray(root, "vertices");
        JArray jsonFacets =
            RequiredArray(root, "facets");

        PlexData data = new PlexData
        {
            Dimension = dimension,
            SoftwareName =
                ReadOptionalString(root, "softwarename"),
            CreationTime =
                ReadOptionalUInt64(root, "creationtime"),
            ModifiedTime =
                ReadOptionalUInt64(root, "modifiedtime"),
            VertexPrecision = ReadPrecision(
                root, "vertexprecision"),
            NormalPrecision = ReadPrecision(
                root, "normalprecision"),
            CenterPrecision = ReadPrecision(
                root, "centerprecision"),
            Vertices = new List<PlexVector>(),
            Facets = new List<PlexFacet>(),
            // Unknown chunks are not restored from JSON.
            UnknownChunks = new List<PlexUnknownChunk>()
        };

        for (int i = 0; i < jsonVertices.Count; i++)
        {
            data.Vertices.Add(ToPlexVector(
                ReadCoordinates(
                    jsonVertices[i], dimension,
                    "Vertex " + i),
                dimension));
        }

        // Centers are either present on every facet or on none.
        bool? hasCenters = null;
        for (int facetIndex = 0;
             facetIndex < jsonFacets.Count;
             facetIndex++)
        {
            JObject jsonFacet =
                jsonFacets[facetIndex] as JObject;
            if (jsonFacet == null)
            {
                throw new InvalidDataException(
                    "Facet " + facetIndex +
                    " must be a JSON object.");
            }
            RejectUnknownProperties(
                jsonFacet,
                "Facet " + facetIndex,
                "indices", "normal", "center");

            List<uint> indices = ReadIndices(
                RequiredProperty(jsonFacet, "indices",
                                 "Facet " + facetIndex),
                dimension,
                data.Vertices.Count,
                facetIndex);
            List<double> normal = ReadCoordinates(
                RequiredProperty(jsonFacet, "normal",
                                 "Facet " + facetIndex),
                dimension,
                "Facet " + facetIndex + " normal");

            JToken centerToken = jsonFacet["center"];
            bool facetHasCenter =
                centerToken != null &&
                centerToken.Type != JTokenType.Null;
            if (hasCenters == null)
            {
                hasCenters = facetHasCenter;
            }
            else if (hasCenters.Value != facetHasCenter)
            {
                throw new InvalidDataException(
                    "Facet center must be present for all " +
                    "facets or for none.");
            }

            PlexFacet facet = new PlexFacet(dimension);
            for (int i = 0; i < dimension; i++)
                facet.Indices[i] = indices[i];
            facet.Normal =
                ToPlexVector(normal, dimension);
            facet.Center = facetHasCenter
                ? ToPlexVector(
                    ReadCoordinates(
                        centerToken, dimension,
                        "Facet " + facetIndex + " center"),
                    dimension)
                : CalculateCenter(
                    data.Vertices, indices, dimension);
            data.Facets.Add(facet);
        }

        data.HasCenterChunk =
            hasCenters.HasValue && hasCenters.Value;
        data.VertexCount =
            (ulong)data.Vertices.Count;

        PlexDataValidator.Validate(data);
        return data;
    }

    public static bool IsPlexJson(
        string json
    )
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json))
                return false;
            JObject root = ParseJsonObject(json);
            JToken dimension = root["dimension"];
            return
                dimension != null &&
                dimension.Type == JTokenType.Integer &&
                dimension.Value<long>() >= 1 &&
                root["vertices"] is JArray &&
                root["facets"] is JArray;
        }
        catch
        {
            return false;
        }
    }

    private static JObject ParseJsonObject(string json)
    {
        try
        {
            using (var reader = new JsonTextReader(
                       new StringReader(json)))
            {
                // Keep strings as strings (no date conversion)
                // and numbers as double/long, so the token-type
                // checks below see what was actually written.
                reader.DateParseHandling =
                    DateParseHandling.None;
                reader.FloatParseHandling =
                    FloatParseHandling.Double;
                JObject root = JObject.Load(
                    reader,
                    new JsonLoadSettings
                    {
                        DuplicatePropertyNameHandling =
                            DuplicatePropertyNameHandling.Error,
                        CommentHandling =
                            CommentHandling.Ignore
                    });
                if (reader.Read())
                {
                    throw new InvalidDataException(
                        "Trailing content after the JSON object.");
                }
                return root;
            }
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "Invalid Plex JSON: " + exception.Message,
                exception);
        }
    }

    private static void RejectUnknownProperties(
        JObject obj, string what, params string[] allowed)
    {
        foreach (JProperty property in obj.Properties())
        {
            bool known = false;
            foreach (string name in allowed)
            {
                if (property.Name == name)
                {
                    known = true;
                    break;
                }
            }
            if (!known)
            {
                throw new InvalidDataException(
                    what + " contains unknown property \"" +
                    property.Name + "\".");
            }
        }
    }

    private static JToken RequiredProperty(
        JObject obj, string name, string what)
    {
        JToken token = obj[name];
        if (token == null)
        {
            throw new InvalidDataException(
                what + " does not contain \"" + name + "\".");
        }
        return token;
    }

    private static JArray RequiredArray(
        JObject root, string name)
    {
        JToken token = RequiredProperty(root, name, "JSON");
        JArray array = token as JArray;
        if (array == null)
        {
            throw new InvalidDataException(
                "\"" + name + "\" must be a JSON array.");
        }
        return array;
    }

    private static int ReadDimension(JObject root)
    {
        JToken token =
            RequiredProperty(root, "dimension", "JSON");
        long dimension = ReadInteger(token, "dimension");
        // The JSON form is N-dimensional: any positive dimension
        // is accepted here, as in PlexParser. Only conversion to
        // a Unity MeshData asset is limited to dimensions 3 and
        // 4 (see MeshDataPlexConverter.ToAsset).
        if (dimension < 1 || dimension > int.MaxValue)
        {
            throw new InvalidDataException(
                "Dimension must be a positive integer: " +
                dimension + ".");
        }
        return (int)dimension;
    }

    private static long ReadInteger(JToken token, string what)
    {
        if (token.Type != JTokenType.Integer)
        {
            throw new InvalidDataException(
                what + " must be a JSON integer, not " +
                token.Type + ": " + token + ".");
        }
        try
        {
            return token.Value<long>();
        }
        catch (Exception exception)
            when (exception is OverflowException ||
                  exception is FormatException ||
                  exception is InvalidCastException ||
                  exception is InvalidOperationException)
        {
            throw new InvalidDataException(
                what + " is out of range: " + token + ".",
                exception);
        }
    }

    private static ulong ReadOptionalUInt64(
        JObject root, string name)
    {
        JToken token = root[name];
        if (token == null || token.Type == JTokenType.Null)
            return 0;
        if (token.Type != JTokenType.Integer)
        {
            throw new InvalidDataException(
                name + " must be a JSON integer, not " +
                token.Type + ": " + token + ".");
        }
        object value = ((JValue)token).Value;
        if (value is ulong)
            return (ulong)value;
        if (!(value is long))
        {
            // Integers above long.MaxValue are not stored as
            // long; parse the written digits directly so the
            // full uint64 range is accepted and anything above
            // it is rejected.
            ulong parsed;
            if (!ulong.TryParse(
                    token.ToString(),
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo
                        .InvariantCulture,
                    out parsed))
            {
                throw new InvalidDataException(
                    name + " is out of range: " + token + ".");
            }
            return parsed;
        }
        long signed = (long)value;
        if (signed < 0)
        {
            throw new InvalidDataException(
                name + " must not be negative: " + signed + ".");
        }
        return (ulong)signed;
    }

    private static string ReadOptionalString(
        JObject root, string name)
    {
        JToken token = root[name];
        if (token == null || token.Type == JTokenType.Null)
            return "";
        if (token.Type != JTokenType.String)
        {
            throw new InvalidDataException(
                name + " must be a JSON string, not " +
                token.Type + ".");
        }
        return token.Value<string>() ?? "";
    }

    private static PlexPrecision ReadPrecision(
        JObject root, string name)
    {
        JToken token = root[name];
        if (token == null || token.Type == JTokenType.Null)
            return PlexPrecision.Single;
        if (token.Type != JTokenType.String)
        {
            throw new InvalidDataException(
                name + " must be a JSON string, not " +
                token.Type + ".");
        }
        return ParsePrecision(token.Value<string>(), name);
    }

    private static List<double> ReadCoordinates(
        JToken token, int dimension, string what)
    {
        JArray array = token as JArray;
        if (array == null || array.Count != dimension)
        {
            throw new InvalidDataException(
                what + " must be an array of exactly " +
                dimension + " numbers.");
        }
        var values = new List<double>(dimension);
        for (int i = 0; i < dimension; i++)
        {
            JToken element = array[i];
            if (element.Type != JTokenType.Integer &&
                element.Type != JTokenType.Float)
            {
                throw new InvalidDataException(
                    what + "[" + i + "] must be a JSON " +
                    "number, not " + element.Type + ".");
            }
            double value;
            try
            {
                value = element.Value<double>();
            }
            catch (Exception exception)
                when (exception is OverflowException ||
                      exception is FormatException ||
                      exception is InvalidCastException ||
                      exception is InvalidOperationException)
            {
                throw new InvalidDataException(
                    what + "[" + i + "] is out of range: " +
                    element + ".",
                    exception);
            }
            if (double.IsNaN(value) ||
                double.IsInfinity(value))
            {
                throw new InvalidDataException(
                    what + "[" + i + "] is not finite: " +
                    value + ".");
            }
            values.Add(value);
        }
        return values;
    }

    private static List<uint> ReadIndices(
        JToken token, int dimension, int vertexCount,
        int facetIndex)
    {
        JArray array = token as JArray;
        if (array == null || array.Count != dimension)
        {
            throw new InvalidDataException(
                "Facet " + facetIndex +
                " must contain exactly " + dimension +
                " indices.");
        }
        var indices = new List<uint>(dimension);
        for (int i = 0; i < dimension; i++)
        {
            long index = ReadInteger(
                array[i],
                "Facet " + facetIndex + " index " + i);
            if (index < 0 || index >= vertexCount)
            {
                throw new InvalidDataException(
                    "Facet " + facetIndex +
                    " contains vertex index " + index +
                    " outside the vertex count " +
                    vertexCount + ".");
            }
            indices.Add((uint)index);
        }
        return indices;
    }

    private static List<double> ToList(
        PlexVector vector,
        int dimension
    )
    {
        List<double> values =
            new List<double>(dimension);

        for (int i = 0; i < dimension; i++)
        {
            values.Add(
                vector.Coordinates[i]
            );
        }

        return values;
    }

    private static PlexVector ToPlexVector(
        List<double> values,
        int dimension
    )
    {
        if (values == null ||
            values.Count != dimension)
        {
            throw new InvalidDataException(
                $"Expected {dimension} coordinates."
            );
        }

        PlexVector vector =
            new PlexVector(dimension);

        for (int i = 0; i < dimension; i++)
        {
            vector.Coordinates[i] =
                values[i];
        }

        return vector;
    }

    private static PlexVector CalculateCenter(
        List<PlexVector> vertices,
        List<uint> indices,
        int dimension
    )
    {
        PlexVector center =
            new PlexVector(dimension);

        for (int i = 0; i < dimension; i++)
        {
            PlexVector vertex =
                vertices[(int)indices[i]];

            for (int axis = 0;
                 axis < dimension;
                 axis++)
            {
                center.Coordinates[axis] +=
                    vertex.Coordinates[axis];
            }
        }

        for (int axis = 0;
             axis < dimension;
             axis++)
        {
            center.Coordinates[axis] /=
                dimension;
        }

        return center;
    }

    private static string PrecisionName(
        PlexPrecision precision
    )
    {
        return precision == PlexPrecision.Double
            ? "double"
            : "single";
    }

    private static PlexPrecision ParsePrecision(
        string name,
        string field
    )
    {
        if (name == "single")
        {
            return PlexPrecision.Single;
        }

        if (name == "double")
        {
            return PlexPrecision.Double;
        }

        throw new InvalidDataException(
            field + " must be \"single\" or \"double\": " + name
        );
    }

}

// ============================================================================
// PlexData validation
// ============================================================================

internal static class PlexDataValidator
{
    private static readonly string[] KnownChunkTypes =
    {
        "META", "FACE", "VERT", "VERD",
        "NORM", "NRMD", "CENT", "CNTD"
    };

    public static void Validate(
        PlexData data
    )
    {
        if (data == null)
        {
            throw new InvalidDataException(
                "PlexData is null."
            );
        }

        // N-dimensional, like PlexParser and the JSON form: any
        // positive dimension is valid PlexData. Only conversion
        // to a Unity MeshData asset is limited to dimensions 3
        // and 4 (see MeshDataPlexConverter.ToAsset).
        if (data.Dimension < 1)
        {
            throw new InvalidDataException(
                "Dimension must be positive: " +
                data.Dimension + "."
            );
        }

        if (data.Vertices == null ||
            data.Facets == null)
        {
            throw new InvalidDataException(
                "Vertices or Facets is null."
            );
        }

        if ((ulong)data.Vertices.Count > 4294967296UL)
        {
            throw new InvalidDataException(
                "Vertex count exceeds 2^32: " +
                data.Vertices.Count + "."
            );
        }

        for (int i = 0;
             i < data.Vertices.Count;
             i++)
        {
            ValidateVector(
                data.Vertices[i],
                data.Dimension,
                "Vertex " + i,
                false
            );
        }

        for (int i = 0;
             i < data.Facets.Count;
             i++)
        {
            PlexFacet facet =
                data.Facets[i];

            if (facet == null)
            {
                throw new InvalidDataException(
                    "Facet " + i + " is null."
                );
            }

            if (facet.Indices == null ||
                facet.Indices.Length !=
                data.Dimension)
            {
                throw new InvalidDataException(
                    "Facet " + i + " must contain exactly " +
                    data.Dimension + " indices."
                );
            }

            // Normals must be finite and non-zero; unit length
            // is not required.
            ValidateVector(
                facet.Normal,
                data.Dimension,
                "Facet " + i + ".Normal",
                true
            );

            ValidateVector(
                facet.Center,
                data.Dimension,
                "Facet " + i + ".Center",
                false
            );

            for (int j = 0;
                 j < data.Dimension;
                 j++)
            {
                if (facet.Indices[j] >=
                    (ulong)data.Vertices.Count)
                {
                    throw new InvalidDataException(
                        "Facet " + i +
                        " contains vertex index " +
                        facet.Indices[j] +
                        " outside the vertex count " +
                        data.Vertices.Count + "."
                    );
                }
            }
        }

        if (data.UnknownChunks != null)
        {
            foreach (PlexUnknownChunk unknown
                     in data.UnknownChunks)
            {
                if (unknown == null ||
                    unknown.Type == null ||
                    unknown.Type.Length != 4 ||
                    unknown.Payload == null)
                {
                    throw new InvalidDataException(
                        "Unknown chunk must have a 4-character " +
                        "type and a non-null payload."
                    );
                }
                for (int i = 0; i < 4; i++)
                {
                    if (unknown.Type[i] < 0x20 ||
                        unknown.Type[i] > 0x7E)
                    {
                        throw new InvalidDataException(
                            "Unknown chunk type must be " +
                            "printable ASCII: '" +
                            unknown.Type + "'."
                        );
                    }
                }
                foreach (string known in KnownChunkTypes)
                {
                    if (unknown.Type == known)
                    {
                        throw new InvalidDataException(
                            "Unknown chunk type '" +
                            unknown.Type +
                            "' is a known chunk type."
                        );
                    }
                }
                // Custom-chunk naming rule, as in PlexParser: a
                // newly created chunk (Position < 0) must contain
                // at least one lowercase letter; identifiers
                // without one are reserved for standard chunks. A
                // chunk retained from a file (Position >= 0) may
                // be a future standard chunk and is exempt.
                if (unknown.Position < 0)
                {
                    bool hasLowercase = false;
                    for (int i = 0; i < 4; i++)
                    {
                        if (unknown.Type[i] >= 'a' &&
                            unknown.Type[i] <= 'z')
                        {
                            hasLowercase = true;
                        }
                    }
                    if (!hasLowercase)
                    {
                        throw new InvalidDataException(
                            "Custom chunk type '" +
                            unknown.Type +
                            "' must contain at least one " +
                            "lowercase letter; identifiers " +
                            "without one are reserved for " +
                            "standard chunks."
                        );
                    }
                }
            }
        }
    }

    private static void ValidateVector(
        PlexVector vector,
        int dimension,
        string name,
        bool rejectZero
    )
    {
        if (vector == null ||
            vector.Coordinates == null ||
            vector.Coordinates.Length != dimension)
        {
            throw new InvalidDataException(
                name + " must contain exactly " +
                dimension + " coordinates."
            );
        }

        bool allZero = true;
        for (int i = 0; i < dimension; i++)
        {
            double value =
                vector.Coordinates[i];

            if (double.IsNaN(value) ||
                double.IsInfinity(value))
            {
                throw new InvalidDataException(
                    name + "[" + i + "] is not finite: " +
                    value + "."
                );
            }
            if (value != 0.0)
                allZero = false;
        }
        if (rejectZero && allZero)
        {
            throw new InvalidDataException(
                name + " is the zero vector."
            );
        }
    }
}

#endif