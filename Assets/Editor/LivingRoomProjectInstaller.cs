using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.XR.OpenXR.Features;

[InitializeOnLoad]
public static class LivingRoomProjectInstaller
{
    private const string ScenePath = "Assets/Scenes/LivingRoomTicTacToe.unity";
    private const string LitMaterialPath = "Assets/Resources/GameMaterials/LivingRoomLit.mat";
    private const string BeachSkyMaterialPath = "Assets/Resources/GameMaterials/BeachSkybox.mat";
    private const string HoloLensFeatureSetId = "com.microsoft.openxr.featureset.hololens";
    private const string NetworkManagerObjectName = "Tic-Tac-Toe Network Manager";
    private const string NetworkSessionObjectName = "Tic-Tac-Toe Network Session";
    private const string XROriginObjectName = "Quest XR Origin";

    static LivingRoomProjectInstaller()
    {
        EditorApplication.delayCall += EnsureGameScene;
    }

    [MenuItem("Tools/Living Room Tic-Tac-Toe/Create Game Scene")]
    public static void CreateGameSceneFromMenu()
    {
        SetupProject();
        EditorUtility.DisplayDialog("Living Room Tic-Tac-Toe", "The game scene is ready at " + ScenePath, "OK");
    }

    public static void SetupProject()
    {
        InitializeProjectAssets();
        if (File.Exists(ScenePath))
        {
            EnsureSceneComponents();
            RegisterGameScene();
            return;
        }

        CreateGameScene();
    }

    public static void InitializeProjectAssets()
    {
        EnsureOpenXRSettings();
        EnsureLitMaterial();
        EnsureBeachSkyMaterial();
        PlayerSettings.WSA.SetCapability(PlayerSettings.WSACapability.PrivateNetworkClientServer, false);
        PlayerSettings.WSA.transparentSwapchain = true;
    }

    private static void EnsureGameScene()
    {
        InitializeProjectAssets();

        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        if (File.Exists(ScenePath))
        {
            EnsureSceneComponents();
            RegisterGameScene();
            return;
        }

        if (EditorSceneManager.GetActiveScene().isDirty && EditorSceneManager.GetActiveScene().rootCount > 0)
            return;

        CreateGameScene();
    }

    private static void EnsureSceneComponents()
    {
        var activeScene = EditorSceneManager.GetActiveScene();
        bool alreadyOpen = activeScene.path == ScenePath;
        var scene = alreadyOpen
            ? activeScene
            : EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);

        GameObject controller = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.GetComponent<LivingRoomTicTacToe>() != null)
            {
                controller = root;
                break;
            }
        }

        if (controller == null)
            throw new System.InvalidOperationException("The generated tic-tac-toe scene is missing its game controller.");

        RemoveLegacySceneObjects(scene, controller);
        EditorSceneManager.SaveScene(scene);
        if (!alreadyOpen)
            EditorSceneManager.CloseScene(scene, true);
    }

    private static void RemoveLegacySceneObjects(Scene scene, GameObject controller)
    {
        Transform sessionTransform = controller.transform.Find(NetworkSessionObjectName);
        if (sessionTransform != null)
            Object.DestroyImmediate(sessionTransform.gameObject);

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root != controller
                && (root.name == NetworkManagerObjectName || root.name == XROriginObjectName))
                Object.DestroyImmediate(root);
        }
    }

    private static void EnsureOpenXRSettings()
    {
        FeatureHelpers.RefreshFeatures(BuildTargetGroup.WSA);

        OpenXRFeatureSetManager.FeatureSet hololensFeatureSet =
            OpenXRFeatureSetManager.GetFeatureSetWithId(BuildTargetGroup.WSA, HoloLensFeatureSetId);
        if (hololensFeatureSet != null)
        {
            hololensFeatureSet.isEnabled = true;
            OpenXRFeatureSetManager.SetFeaturesFromEnabledFeatureSets(BuildTargetGroup.WSA);
        }
    }

    private static void EnsureLitMaterial()
    {
        if (AssetDatabase.LoadAssetAtPath<Material>(LitMaterialPath) != null)
            return;

        Directory.CreateDirectory("Assets/Resources/GameMaterials");
        Shader shader = Shader.Find("Standard");
        if (shader == null)
            throw new System.InvalidOperationException("Unity's Standard shader is unavailable.");

        Material material = new Material(shader)
        {
            name = "Living Room Lit"
        };
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", Color.white);
        AssetDatabase.CreateAsset(material, LitMaterialPath);
        AssetDatabase.SaveAssets();
    }

    private static void EnsureBeachSkyMaterial()
    {
        if (AssetDatabase.LoadAssetAtPath<Material>(BeachSkyMaterialPath) != null)
            return;

        Shader shader = Shader.Find("Skybox/Panoramic");
        if (shader == null)
            throw new System.InvalidOperationException("Unity's Skybox/Panoramic shader is unavailable.");

        Material material = new Material(shader)
        {
            name = "Beach Skybox"
        };
        material.SetFloat("_Mapping", 1f);
        material.SetFloat("_ImageType", 0f);
        material.SetFloat("_Exposure", 1f);
        material.SetFloat("_Rotation", 0f);
        AssetDatabase.CreateAsset(material, BeachSkyMaterialPath);
        AssetDatabase.SaveAssets();
    }

    private static void CreateGameScene()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject controller = new GameObject("Living Room Tic-Tac-Toe");
        controller.AddComponent<LivingRoomTicTacToe>();
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.Refresh();

        RegisterGameScene();
    }

    private static void RegisterGameScene()
    {
        EditorBuildSettingsScene[] existingScenes = EditorBuildSettings.scenes;
        foreach (EditorBuildSettingsScene existingScene in existingScenes)
        {
            if (existingScene.path == ScenePath)
                return;
        }

        var buildScenes = new EditorBuildSettingsScene[existingScenes.Length + 1];
        existingScenes.CopyTo(buildScenes, 0);
        buildScenes[buildScenes.Length - 1] = new EditorBuildSettingsScene(ScenePath, true);
        EditorBuildSettings.scenes = buildScenes;
    }
}
