using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SpatialTracking;

#if UNITY_WSA && !UNITY_EDITOR
using UnityEngine.XR.WSA.Input;
#endif

public sealed class LivingRoomTicTacToe : MonoBehaviour
{
    private enum PlayMode
    {
        MainMenu,
        Local,
        Bot
    }

    private const float DwellDuration = 0.9f;
    private const float BoardCenterY = 1.18f;
    private const float BoardCenterZ = 1.68f;
    private const float ControlsCenterX = 1.45f;
    private const float CellSpacing = 0.32f;
    private const int SelectableLayer = 8;
    private const float BotSuboptimalMoveChance = 0.15f;
    private static readonly int[][] WinningLines =
    {
        new[] { 0, 1, 2 },
        new[] { 3, 4, 5 },
        new[] { 6, 7, 8 },
        new[] { 0, 3, 6 },
        new[] { 1, 4, 7 },
        new[] { 2, 5, 8 },
        new[] { 0, 4, 8 },
        new[] { 2, 4, 6 }
    };

    private readonly char[] _moves = new char[9];
    private readonly Dictionary<Collider, int> _cellTargets = new Dictionary<Collider, int>();
    private readonly List<Material> _ownedMaterials = new List<Material>();
    private readonly List<Mesh> _ownedMeshes = new List<Mesh>();
    private readonly List<Texture2D> _ownedTextures = new List<Texture2D>();
    private readonly Renderer[] _cellRenderers = new Renderer[9];
    private readonly List<GameObject> _markObjects = new List<GameObject>();
    private readonly Dictionary<Collider, int> _actionTargets = new Dictionary<Collider, int>();
    private readonly Dictionary<GameObject, GameObject> _buttonLabels = new Dictionary<GameObject, GameObject>();
    private readonly List<GameObject> _menuButtons = new List<GameObject>();
    private readonly Vector3[] _dwellVertices = new Vector3[98];
    private readonly int[] _dwellTriangles = new int[288];

    private Camera _camera;
    private Transform _room;
    private Material _materialTemplate;
    private TextMesh _statusText;
    private TextMesh _scoreText;
    private Renderer _gazeReticle;
    private MeshFilter _dwellFilter;
    private GameObject _resetButton;
    private GameObject _backButton;
    private Skybox _cameraSkybox;
    private Material _waterMaterial;
    private Material _foamMaterial;
    private Color _originalAmbientLight;
    private Color _originalCameraBackground;
    private CameraClearFlags _originalCameraClearFlags;
    private Material _originalSkyboxMaterial;
    private bool _originalSkyboxEnabled;
    private bool _addedSkyboxComponent;
    private bool _renderSettingsCaptured;
    private PlayMode _playMode;
    private bool _gameStarted;
    private Material _warmWhite;
    private Material _boardMaterial;
    private Material _tileMaterial;
    private Material _woodMaterial;
    private Material _xMaterial;
    private Material _oMaterial;
    private Material _highlightMaterial;
    private Color _idleTileColor;
    private Color _hoverTileColor;
    private char _currentPlayer = 'X';
    private int _rounds;
    private int _xWins;
    private int _oWins;
    private int _draws;
    private int _hoveredTarget = int.MinValue;
    private float _dwellElapsed;
    private bool _targetConsumed;
    private bool _roundFinished;
    private bool _airTapRequested;
    private bool _missingGazeFeedbackLogged;

#if UNITY_WSA && !UNITY_EDITOR
    private GestureRecognizer _gestureRecognizer;
#endif

    private void Start()
    {
        Application.targetFrameRate = 60;
        _camera = Camera.main;
        if (_camera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            _camera = cameraObject.AddComponent<Camera>();
            _camera.transform.position = new Vector3(0f, 1.55f, 0f);
        }

        _originalCameraClearFlags = _camera.clearFlags;
        _originalCameraBackground = _camera.backgroundColor;
        _cameraSkybox = _camera.GetComponent<Skybox>();
        _originalSkyboxMaterial = _cameraSkybox != null ? _cameraSkybox.material : null;
        _originalSkyboxEnabled = _cameraSkybox != null && _cameraSkybox.enabled;
        _originalAmbientLight = RenderSettings.ambientLight;
        _renderSettingsCaptured = true;
#if UNITY_EDITOR
        _camera.fieldOfView = 75f;
#endif
#if UNITY_WSA && !UNITY_EDITOR
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = Color.clear;
#else
        _camera.clearFlags = CameraClearFlags.Skybox;
#endif
        if (_camera.GetComponent<TrackedPoseDriver>() == null)
        {
            TrackedPoseDriver poseDriver = _camera.gameObject.AddComponent<TrackedPoseDriver>();
            poseDriver.SetPoseSource(TrackedPoseDriver.DeviceType.GenericXRDevice, TrackedPoseDriver.TrackedPose.Center);
            poseDriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            poseDriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        }

        PositionRoomInFrontOfPlayer();
        CreateMaterials();
        BuildBeachEnvironment();
        BuildGameBoard();
        ShowMainMenu("CHOOSE A GAME MODE");
        StartAirTapRecognition();
    }

    private void Update()
    {
        if (_camera == null)
            return;

        if (_waterMaterial != null)
            _waterMaterial.mainTextureOffset = new Vector2(0f, Mathf.Repeat(Time.time * 0.012f, 1f));
        if (_foamMaterial != null)
            _foamMaterial.mainTextureOffset = new Vector2(Mathf.Repeat(Time.time * 0.008f, 1f), 0f);

        Ray gazeRay;
        RaycastHit hit = default(RaycastHit);
        bool hasPointerRay = TryGetPointerRay(out gazeRay);
        int target = hasPointerRay && Physics.Raycast(gazeRay, out hit, 4f, 1 << SelectableLayer)
            ? GetTargetId(hit.collider)
            : int.MinValue;
        if (!_gameStarted && target >= 0 && target <= 8)
            target = int.MinValue;

        UpdateGazeFeedback(target, hit, gazeRay);

        if (Input.GetKeyDown(KeyCode.R) && _playMode != PlayMode.MainMenu)
            ResetRound();

        if (Input.GetMouseButtonDown(0))
            ActivateTarget(target);
        else if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began)
            ActivateTarget(target);

        if (_airTapRequested)
        {
            _airTapRequested = false;
            ActivateTarget(target);
        }
    }

    private void OnDestroy()
    {
#if UNITY_WSA && !UNITY_EDITOR
        if (_gestureRecognizer != null)
        {
            _gestureRecognizer.Tapped -= OnAirTapped;
            _gestureRecognizer.StopCapturingGestures();
            _gestureRecognizer.Dispose();
            _gestureRecognizer = null;
        }
#endif

        foreach (Material material in _ownedMaterials)
        {
            if (material != null)
                Destroy(material);
        }

        foreach (Mesh mesh in _ownedMeshes)
        {
            if (mesh != null)
                Destroy(mesh);
        }

        foreach (Texture2D texture in _ownedTextures)
        {
            if (texture != null)
                Destroy(texture);
        }

        if (_camera != null)
        {
            _camera.clearFlags = _originalCameraClearFlags;
            _camera.backgroundColor = _originalCameraBackground;
            if (_cameraSkybox != null)
            {
                if (_addedSkyboxComponent)
                    Destroy(_cameraSkybox);
                else
                {
                    _cameraSkybox.material = _originalSkyboxMaterial;
                    _cameraSkybox.enabled = _originalSkyboxEnabled;
                }
            }
        }
        if (_renderSettingsCaptured)
            RenderSettings.ambientLight = _originalAmbientLight;
    }

    private void PositionRoomInFrontOfPlayer()
    {
        Vector3 forward = Vector3.ProjectOnPlane(_camera.transform.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f)
            forward = Vector3.forward;

        _room = transform;
        _room.SetPositionAndRotation(
            _camera.transform.position + forward.normalized * 1.45f - Vector3.up * 1.55f,
            Quaternion.LookRotation(forward.normalized, Vector3.up));
    }

    private void CreateMaterials()
    {
        _materialTemplate = Resources.Load<Material>("GameMaterials/LivingRoomLit");
        if (_materialTemplate == null)
            throw new InvalidOperationException("The generated Resources/GameMaterials/LivingRoomLit material is missing.");

        _warmWhite = MakeMaterial("Warm ivory", new Color(0.94f, 0.89f, 0.77f));
        _boardMaterial = MakeMaterial("Deep midnight blue", new Color(0.035f, 0.085f, 0.15f));
        _tileMaterial = MakeMaterial("Soft blue tile", new Color(0.09f, 0.17f, 0.23f));
        _woodMaterial = MakeMaterial("Honey oak", new Color(0.43f, 0.24f, 0.12f));
        _xMaterial = MakeMaterial("Electric aqua", new Color(0.13f, 0.89f, 0.94f), true);
        _oMaterial = MakeMaterial("Sunset coral", new Color(1f, 0.42f, 0.27f), true);
        _highlightMaterial = MakeMaterial("Celebration gold", new Color(1f, 0.76f, 0.23f), true);
        _idleTileColor = new Color(0.09f, 0.17f, 0.23f);
        _hoverTileColor = new Color(0.16f, 0.31f, 0.37f);
    }

    private Material MakeMaterial(string materialName, Color color, bool emissive = false)
    {
        Material material = new Material(_materialTemplate)
        {
            name = materialName,
            color = color
        };
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        if (emissive)
        {
            Color emission = color * 0.55f;
            if (material.HasProperty("_EmissionColor"))
                material.SetColor("_EmissionColor", emission);
            material.EnableKeyword("_EMISSION");
        }
        else
        {
            if (material.HasProperty("_EmissionColor"))
                material.SetColor("_EmissionColor", Color.black);
            material.DisableKeyword("_EMISSION");
        }

        _ownedMaterials.Add(material);
        return material;
    }

    private void BuildBeachEnvironment()
    {
        RenderSettings.ambientLight = new Color(0.68f, 0.74f, 0.79f);

        GameObject lightObject = new GameObject("Warm beach sunlight");
        lightObject.transform.SetParent(_room, false);
        lightObject.transform.localRotation = Quaternion.Euler(34f, -28f, 0f);
        Light sunlight = lightObject.AddComponent<Light>();
        sunlight.type = LightType.Directional;
        sunlight.color = new Color(1f, 0.83f, 0.62f);
        sunlight.intensity = 1.05f;
        sunlight.shadows = LightShadows.None;

        Material sand = MakeMaterial("Sunlit textured beach sand", Color.white);
        sand.mainTexture = CreateSandTexture();
        SetSurfaceFinish(sand, 0f, 0.08f);
        BuildSandSurface(sand);

        _waterMaterial = MakeMaterial("Clear tropical water", Color.white);
        _waterMaterial.mainTexture = CreateWaterTexture();
        SetSurfaceFinish(_waterMaterial, 0.18f, 0.82f);
        BuildWaterSurface(_waterMaterial);

        _foamMaterial = MakeMaterial("Soft rolling shore foam", Color.white);
        _foamMaterial.mainTexture = CreateFoamTexture();
        SetSurfaceFinish(_foamMaterial, 0f, 0.5f);
        BuildFoamBand(_foamMaterial);

        Material palmBark = MakeMaterial("Palm bark", new Color(0.52f, 0.31f, 0.16f));
        palmBark.mainTexture = CreateBarkTexture();
        SetSurfaceFinish(palmBark, 0f, 0.16f);
        Material palmLeaf = MakeMaterial("Palm fronds", new Color(0.17f, 0.39f, 0.22f));
        SetSurfaceFinish(palmLeaf, 0f, 0.14f);
        SetDoubleSided(palmLeaf);
        Material palmLeafLight = MakeMaterial("Sunlit palm fronds", new Color(0.31f, 0.50f, 0.25f));
        SetSurfaceFinish(palmLeafLight, 0f, 0.14f);
        SetDoubleSided(palmLeafLight);

        BuildPalmTree(-7.3f, 8.4f, 4.8f, -0.30f, palmBark, palmLeaf, palmLeafLight);
        BuildPalmTree(7.5f, 9.2f, 5.1f, 0.28f, palmBark, palmLeafLight, palmLeaf);
        BuildPalmTree(-14.2f, 18f, 4.0f, 0.18f, palmBark, palmLeaf, palmLeafLight);
        BuildPalmTree(14.5f, 19.5f, 4.2f, -0.16f, palmBark, palmLeafLight, palmLeaf);

#if !UNITY_WSA || UNITY_EDITOR
        Material skyTemplate = Resources.Load<Material>("GameMaterials/BeachSkybox");
        if (skyTemplate == null)
            throw new InvalidOperationException("The generated Resources/GameMaterials/BeachSkybox material is missing.");
        if (_cameraSkybox == null)
        {
            _cameraSkybox = _camera.gameObject.AddComponent<Skybox>();
            _addedSkyboxComponent = true;
        }

        Material sky = new Material(skyTemplate)
        {
            name = "Procedural tropical beach sky"
        };
        sky.SetTexture("_MainTex", CreateBeachSkyTexture());
        sky.SetFloat("_Mapping", 1f);
        sky.SetFloat("_ImageType", 0f);
        sky.SetFloat("_Exposure", 1f);
        sky.SetFloat("_Rotation", 0f);
        _ownedMaterials.Add(sky);
        _cameraSkybox.material = sky;
        _cameraSkybox.enabled = true;
        _camera.clearFlags = CameraClearFlags.Skybox;
#endif
    }

    private static void SetDoubleSided(Material material)
    {
        if (material.HasProperty("_Cull"))
            material.SetInt("_Cull", 0);
    }

    private void SetSurfaceFinish(Material material, float metallic, float smoothness)
    {
        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Glossiness"))
            material.SetFloat("_Glossiness", smoothness);
    }

    private float ShorelineAt(float x)
    {
        float lowFrequency = Mathf.PerlinNoise((x + 80f) * 0.07f, 0.43f) - 0.5f;
        float highFrequency = Mathf.PerlinNoise((x + 10f) * 0.21f, 0.76f) - 0.5f;
        return 10.5f + Mathf.Sin(x * 0.12f) * 0.8f + lowFrequency * 1.1f + highFrequency * 0.25f;
    }

    private void BuildSandSurface(Material material)
    {
        const int xSegments = 120;
        const int zSegments = 44;
        const float width = 120f;
        const float backZ = -18f;
        Vector3[] vertices = new Vector3[(xSegments + 1) * (zSegments + 1)];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[xSegments * zSegments * 6];
        for (int z = 0; z <= zSegments; z++)
        {
            float row = z / (float)zSegments;
            for (int x = 0; x <= xSegments; x++)
            {
                float localX = (x / (float)xSegments - 0.5f) * width;
                float shoreline = ShorelineAt(localX);
                int index = z * (xSegments + 1) + x;
                float localZ = Mathf.Lerp(backZ, shoreline, row);
                float grain = Mathf.PerlinNoise((localX + 35f) * 0.37f, (localZ + 18f) * 0.37f);
                float dune = Mathf.PerlinNoise((localX + 40f) * 0.08f, (localZ + 20f) * 0.11f);
                vertices[index] = new Vector3(localX, grain * 0.025f + dune * 0.07f, localZ);
                uvs[index] = new Vector2(localX / 5f, localZ / 5f);
            }
        }

        FillGridTriangles(triangles, xSegments, zSegments);
        CreateEnvironmentMesh("Gently rippled beach", vertices, uvs, triangles, material);
    }

    private Renderer BuildWaterSurface(Material material)
    {
        const int xSegments = 120;
        const int zSegments = 180;
        const float width = 120f;
        const float depth = 360f;
        Vector3[] vertices = new Vector3[(xSegments + 1) * (zSegments + 1)];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[xSegments * zSegments * 6];
        for (int z = 0; z <= zSegments; z++)
        {
            float row = z / (float)zSegments;
            for (int x = 0; x <= xSegments; x++)
            {
                float localX = (x / (float)xSegments - 0.5f) * width;
                float localZ = ShorelineAt(localX) + 0.72f + row * depth;
                int index = z * (xSegments + 1) + x;
                float wave = Mathf.Sin(localX * 0.75f + localZ * 1.3f) * 0.024f
                    + Mathf.Sin(localX * 1.6f - localZ * 0.7f) * 0.012f;
                float swell = Mathf.PerlinNoise((localX + 60f) * 0.09f, (localZ + 30f) * 0.08f) * 0.035f;
                vertices[index] = new Vector3(localX, -0.035f + wave + swell, localZ);
                uvs[index] = new Vector2(localX / 7f, localZ / 7f);
            }
        }

        FillGridTriangles(triangles, xSegments, zSegments);
        return CreateEnvironmentMesh("Long rolling tropical water", vertices, uvs, triangles, material);
    }

    private void BuildFoamBand(Material material)
    {
        const int xSegments = 120;
        const int zSegments = 5;
        const float width = 120f;
        Vector3[] vertices = new Vector3[(xSegments + 1) * (zSegments + 1)];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[xSegments * zSegments * 6];
        for (int z = 0; z <= zSegments; z++)
        {
            float row = z / (float)zSegments;
            for (int x = 0; x <= xSegments; x++)
            {
                float localX = (x / (float)xSegments - 0.5f) * width;
                float localZ = ShorelineAt(localX) + 0.08f + row * 0.72f
                    + Mathf.Sin(localX * 0.65f + row * 3f) * 0.13f;
                int index = z * (xSegments + 1) + x;
                vertices[index] = new Vector3(localX, 0.014f, localZ);
                uvs[index] = new Vector2(localX / 3f, row * 1.4f);
            }
        }

        FillGridTriangles(triangles, xSegments, zSegments);
        CreateEnvironmentMesh("Curved shoreline foam", vertices, uvs, triangles, material);
    }

    private void BuildPalmTree(float x, float z, float height, float lean,
        Material bark, Material leaves, Material sunlitLeaves)
    {
        Vector3[] trunkVertices = new Vector3[17 * 10];
        Vector2[] trunkUvs = new Vector2[trunkVertices.Length];
        int[] trunkTriangles = new int[16 * 9 * 6];
        for (int ring = 0; ring <= 16; ring++)
        {
            float t = ring / 16f;
            float radius = Mathf.Lerp(0.17f, 0.055f, t);
            float centerX = lean * t * t;
            float centerZ = Mathf.Sin(t * Mathf.PI) * 0.08f;
            for (int side = 0; side < 10; side++)
            {
                float angle = side / 9f * Mathf.PI * 2f;
                int index = ring * 10 + side;
                trunkVertices[index] = new Vector3(
                    x + centerX + Mathf.Cos(angle) * radius,
                    height * t,
                    z + centerZ + Mathf.Sin(angle) * radius);
                trunkUvs[index] = new Vector2(side / 9f * 3f, t * 2f);
            }
        }
        FillTubeTriangles(trunkTriangles, 16, 9);
        CreateEnvironmentMesh("Curved palm trunk", trunkVertices, trunkUvs, trunkTriangles, bark);

        Vector3 crown = new Vector3(x + lean, height * 0.88f, z + 0.08f);
        for (int frond = 0; frond < 9; frond++)
        {
            float angle = frond * 40f + (x * 7f);
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            float length = 2.5f + (frond % 3) * 0.32f;
            CreatePalmFrond(crown, direction.normalized, length,
                frond % 3 == 0 ? sunlitLeaves : leaves);
        }
    }

    private void CreatePalmFrond(Vector3 start, Vector3 direction, float length, Material material)
    {
        const int segments = 14;
        Vector3 side = new Vector3(-direction.z, 0f, direction.x);
        Vector3[] vertices = new Vector3[(segments + 1) * 2];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[segments * 6];
        for (int i = 0; i <= segments; i++)
        {
            float t = i / (float)segments;
            float width = Mathf.Sin(t * Mathf.PI) * 0.25f * (1f - 0.22f * t);
            float rise = Mathf.Sin(t * Mathf.PI) * 0.34f - t * t * 1.05f;
            Vector3 center = start + direction * (length * t) + Vector3.up * rise;
            int index = i * 2;
            vertices[index] = center - side * width;
            vertices[index + 1] = center + side * width;
            uvs[index] = new Vector2(0f, t);
            uvs[index + 1] = new Vector2(1f, t);
        }

        for (int i = 0; i < segments; i++)
        {
            int vertex = i * 2;
            int triangle = i * 6;
            triangles[triangle] = vertex;
            triangles[triangle + 1] = vertex + 1;
            triangles[triangle + 2] = vertex + 2;
            triangles[triangle + 3] = vertex + 2;
            triangles[triangle + 4] = vertex + 1;
            triangles[triangle + 5] = vertex + 3;
        }
        CreateEnvironmentMesh("Sculpted palm frond", vertices, uvs, triangles, material);
    }

    private Renderer CreateEnvironmentMesh(string name, Vector3[] vertices, Vector2[] uvs,
        int[] triangles, Material material)
    {
        GameObject environmentObject = new GameObject(name);
        environmentObject.transform.SetParent(_room, false);
        Mesh mesh = new Mesh { name = name + " mesh" };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        _ownedMeshes.Add(mesh);
        environmentObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = environmentObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        DisableShadows(renderer);
        return renderer;
    }

    private static void FillGridTriangles(int[] triangles, int xSegments, int zSegments)
    {
        int triangle = 0;
        int rowLength = xSegments + 1;
        for (int z = 0; z < zSegments; z++)
        for (int x = 0; x < xSegments; x++)
        {
            int lowerLeft = z * rowLength + x;
            int upperLeft = lowerLeft + rowLength;
            triangles[triangle++] = lowerLeft;
            triangles[triangle++] = upperLeft;
            triangles[triangle++] = lowerLeft + 1;
            triangles[triangle++] = lowerLeft + 1;
            triangles[triangle++] = upperLeft;
            triangles[triangle++] = upperLeft + 1;
        }
    }

    private static void FillTubeTriangles(int[] triangles, int rings, int sides)
    {
        int triangle = 0;
        for (int ring = 0; ring < rings; ring++)
        for (int side = 0; side < sides; side++)
        {
            int lower = ring * (sides + 1) + side;
            int upper = lower + sides + 1;
            triangles[triangle++] = lower;
            triangles[triangle++] = upper;
            triangles[triangle++] = upper + 1;
            triangles[triangle++] = lower;
            triangles[triangle++] = upper + 1;
            triangles[triangle++] = lower + 1;
        }
    }

    private Texture2D CreateSandTexture()
    {
        Texture2D texture = CreateTexture("Fine wind-brushed sand", 256, 256);
        Color[] pixels = new Color[256 * 256];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            float u = x / 256f;
            float v = y / 256f;
            float broad = Mathf.PerlinNoise(u * 7f, v * 7f);
            float fine = Mathf.PerlinNoise(u * 34f + 2f, v * 34f + 5f);
            float grain = Mathf.PerlinNoise(u * 115f, v * 115f);
            float shade = (broad - 0.5f) * 0.22f + (fine - 0.5f) * 0.12f + (grain - 0.5f) * 0.06f;
            pixels[y * 256 + x] = new Color(0.78f + shade, 0.66f + shade, 0.48f + shade * 0.8f);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private Texture2D CreateWaterTexture()
    {
        Texture2D texture = CreateTexture("Layered turquoise wavelets", 256, 256);
        Color[] pixels = new Color[256 * 256];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            float u = x / 256f;
            float v = y / 256f;
            float broad = Mathf.PerlinNoise(u * 8f, v * 8f);
            float fine = Mathf.PerlinNoise(u * 37f + 4f, v * 37f + 1f);
            float glint = Mathf.Max(0f, Mathf.Sin((u * 9f + fine * 0.6f) * Mathf.PI * 2f) - 0.78f);
            float variation = (broad - 0.5f) * 0.16f + (fine - 0.5f) * 0.14f + glint * 0.12f;
            pixels[y * 256 + x] = new Color(0.035f + variation * 0.35f,
                0.42f + variation, 0.53f + variation * 0.9f);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private Texture2D CreateFoamTexture()
    {
        Texture2D texture = CreateTexture("Broken white sea foam", 256, 128);
        Color[] pixels = new Color[256 * 128];
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 256; x++)
        {
            float u = x / 256f;
            float v = y / 128f;
            float noise = Mathf.PerlinNoise(u * 15f, v * 8f);
            float line = Mathf.Sin((v * 3.4f + noise * 0.35f) * Mathf.PI * 2f);
            float whiteness = Mathf.Clamp01(0.55f + line * 0.22f + (noise - 0.5f) * 0.25f);
            pixels[y * 256 + x] = Color.Lerp(new Color(0.43f, 0.78f, 0.76f), new Color(0.94f, 0.96f, 0.86f), whiteness);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private Texture2D CreateBarkTexture()
    {
        Texture2D texture = CreateTexture("Fibrous palm bark", 128, 256);
        Color[] pixels = new Color[128 * 256];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 128; x++)
        {
            float u = x / 128f;
            float v = y / 256f;
            float fiber = Mathf.PerlinNoise(u * 11f, v * 20f);
            float groove = Mathf.PerlinNoise(u * 42f + 3f, v * 9f);
            float rings = Mathf.Sin((v * 23f + fiber * 0.28f) * Mathf.PI * 2f) * 0.035f;
            float shade = (fiber - 0.5f) * 0.18f + (groove - 0.5f) * 0.1f + rings;
            pixels[y * 128 + x] = new Color(0.46f + shade, 0.27f + shade * 0.75f, 0.13f + shade * 0.48f);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private Texture2D CreateBeachSkyTexture()
    {
        Texture2D texture = CreateTexture("Soft tropical cloudscape", 512, 256);
        Color[] pixels = new Color[512 * 256];
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 512; x++)
        {
            float u = x / 512f;
            float v = y / 256f;
            float horizonBlend = Mathf.SmoothStep(0f, 1f, v);
            Color sky = Color.Lerp(new Color(0.66f, 0.83f, 0.89f), new Color(0.15f, 0.49f, 0.78f), horizonBlend);
            float cloudShape = Mathf.PerlinNoise(u * 7f + 2f, v * 8f + 4f) * 0.68f
                + Mathf.PerlinNoise(u * 19f + 7f, v * 17f + 1f) * 0.32f;
            float cloudBand = Mathf.SmoothStep(0.48f, 0.59f, v) * (1f - Mathf.SmoothStep(0.84f, 0.94f, v));
            float cloud = Mathf.SmoothStep(0.59f, 0.75f, cloudShape) * cloudBand;
            Color cloudColor = Color.Lerp(new Color(0.76f, 0.84f, 0.87f), Color.white,
                Mathf.Clamp01((cloudShape - 0.68f) * 4f));
            pixels[y * 512 + x] = Color.Lerp(sky, cloudColor, cloud);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private Texture2D CreateTexture(string textureName, int width, int height)
    {
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGB24, true)
        {
            name = textureName,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 4
        };
        _ownedTextures.Add(texture);
        return texture;
    }

    private void BuildGameBoard()
    {
        Box("Game board backing", new Vector3(0f, BoardCenterY, BoardCenterZ + 0.075f), new Vector3(1.12f, 1.12f, 0.09f), _boardMaterial);
        Box("Board top trim", new Vector3(0f, BoardCenterY + 0.55f, BoardCenterZ), new Vector3(1.20f, 0.055f, 0.14f), _woodMaterial);
        Box("Board bottom trim", new Vector3(0f, BoardCenterY - 0.55f, BoardCenterZ), new Vector3(1.20f, 0.055f, 0.14f), _woodMaterial);
        Box("Board left trim", new Vector3(-0.57f, BoardCenterY, BoardCenterZ), new Vector3(0.055f, 1.05f, 0.14f), _woodMaterial);
        Box("Board right trim", new Vector3(0.57f, BoardCenterY, BoardCenterZ), new Vector3(0.055f, 1.05f, 0.14f), _woodMaterial);
        Box("Board support left", new Vector3(-0.36f, 0.90f, BoardCenterZ + 0.12f), new Vector3(0.11f, 0.42f, 0.22f), _woodMaterial);
        Box("Board support right", new Vector3(0.36f, 0.90f, BoardCenterZ + 0.12f), new Vector3(0.11f, 0.42f, 0.22f), _woodMaterial);

        for (int i = 1; i <= 2; i++)
        {
            float offset = (i - 1.5f) * CellSpacing;
            Box("Grid vertical", new Vector3(offset, BoardCenterY, BoardCenterZ + 0.019f), new Vector3(0.018f, 0.94f, 0.018f), _xMaterial);
            Box("Grid horizontal", new Vector3(0f, BoardCenterY + offset, BoardCenterZ + 0.019f), new Vector3(0.94f, 0.018f, 0.018f), _xMaterial);
        }

        for (int index = 0; index < 9; index++)
        {
            int row = index / 3;
            int column = index % 3;
            float x = (column - 1) * CellSpacing;
            float y = BoardCenterY + (1 - row) * CellSpacing;
            GameObject tile = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tile.name = "Selectable square " + (index + 1);
            tile.transform.SetParent(_room, false);
            tile.transform.localPosition = new Vector3(x, y, BoardCenterZ - 0.015f);
            tile.transform.localScale = new Vector3(0.285f, 0.285f, 0.04f);
            tile.layer = SelectableLayer;

            Material tileMaterial = new Material(_tileMaterial)
            {
                name = "Tile " + (index + 1) + " surface",
                color = index % 2 == 0 ? _idleTileColor : new Color(0.11f, 0.20f, 0.26f)
            };
            if (tileMaterial.HasProperty("_BaseColor"))
                tileMaterial.SetColor("_BaseColor", tileMaterial.color);
            _ownedMaterials.Add(tileMaterial);
            Renderer tileRenderer = tile.GetComponent<Renderer>();
            tileRenderer.sharedMaterial = tileMaterial;
            DisableShadows(tileRenderer);
            _cellRenderers[index] = tileRenderer;
            _cellTargets.Add(tile.GetComponent<Collider>(), index);
        }

        BuildLabel("TIC-TAC-TOE", new Vector3(0f, 1.95f, BoardCenterZ - 0.03f), 0.075f, 54, _warmWhite, TextAlignment.Center);
        Box("Game controls panel", new Vector3(ControlsCenterX, 1.03f, BoardCenterZ + 0.065f), new Vector3(1.42f, 1.48f, 0.08f), _boardMaterial);
        _statusText = BuildLabel("", new Vector3(ControlsCenterX, 1.62f, BoardCenterZ - 0.01f), 0.027f, 30, _xMaterial, TextAlignment.Center);
        _scoreText = BuildLabel("", new Vector3(ControlsCenterX, 1.31f, BoardCenterZ - 0.01f), 0.025f, 28, _warmWhite, TextAlignment.Center);

        _resetButton = CreateButton("Reset game button", "NEW ROUND",
            new Vector3(ControlsCenterX, 0.73f, BoardCenterZ - 0.03f),
            new Vector3(0.68f, 0.11f, 0.045f), 9, _highlightMaterial, _boardMaterial);
        _backButton = CreateButton("Back to menu button", "BACK TO MENU",
            new Vector3(ControlsCenterX, 0.43f, BoardCenterZ - 0.03f),
            new Vector3(0.86f, 0.11f, 0.045f), 13, _oMaterial, _warmWhite);
        SetButtonVisible(_backButton, false);
        _menuButtons.Add(CreateButton("Local two player button", "LOCAL",
            new Vector3(ControlsCenterX, 1.12f, BoardCenterZ - 0.03f),
            new Vector3(0.82f, 0.13f, 0.045f), 10, _xMaterial, _boardMaterial));
        _menuButtons.Add(CreateButton("Player versus bot button", "PLAYER VS BOT",
            new Vector3(ControlsCenterX, 0.91f, BoardCenterZ - 0.03f),
            new Vector3(0.82f, 0.13f, 0.045f), 11, _highlightMaterial, _boardMaterial));

        GameObject reticle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        reticle.name = "Gaze cursor";
        reticle.transform.SetParent(_room, false);
        reticle.transform.localScale = Vector3.one * 0.035f;
        Renderer reticleRenderer = reticle.GetComponent<Renderer>();
        reticleRenderer.sharedMaterial = _highlightMaterial;
        DisableShadows(reticleRenderer);
        Collider reticleCollider = reticle.GetComponent<Collider>();
        Destroy(reticleCollider);
        _gazeReticle = reticleRenderer;
        reticle.SetActive(false);

        GameObject dwell = new GameObject("Gaze dwell progress");
        dwell.transform.SetParent(_room, false);
        _dwellFilter = dwell.AddComponent<MeshFilter>();
        MeshRenderer dwellRenderer = dwell.AddComponent<MeshRenderer>();
        dwellRenderer.sharedMaterial = _xMaterial;
        DisableShadows(dwellRenderer);
        dwell.SetActive(false);
    }

    private GameObject CreateButton(string name, string label, Vector3 position, Vector3 scale,
        int target, Material surface, Material text)
    {
        GameObject button = GameObject.CreatePrimitive(PrimitiveType.Cube);
        button.name = name;
        button.transform.SetParent(_room, false);
        button.transform.localPosition = position;
        button.transform.localScale = scale;
        button.layer = SelectableLayer;
        Renderer renderer = button.GetComponent<Renderer>();
        renderer.sharedMaterial = surface;
        DisableShadows(renderer);
        _actionTargets.Add(button.GetComponent<Collider>(), target);
        TextMesh buttonLabel = BuildLabel(label, position + Vector3.back * 0.03f, 0.024f, 30, text, TextAlignment.Center);
        _buttonLabels.Add(button, buttonLabel.gameObject);
        return button;
    }

    private void ShowMainMenu(string message)
    {
        _playMode = PlayMode.MainMenu;
        _gameStarted = false;
        SetButtonsVisible(_menuButtons, true);
        if (_resetButton != null)
            SetButtonVisible(_resetButton, false);
        if (_backButton != null)
            SetButtonVisible(_backButton, false);
        if (_statusText != null)
        {
            _statusText.text = message;
            _statusText.color = _warmWhite.color;
        }
        if (_scoreText != null)
            _scoreText.text = "CHOOSE LOCAL OR PLAYER VS BOT";
        SetHoveredCell(-1);
    }

    private void BeginGame(PlayMode mode)
    {
        _playMode = mode;
        _gameStarted = true;
        _rounds = 0;
        _xWins = 0;
        _oWins = 0;
        _draws = 0;
        SetButtonsVisible(_menuButtons, false);
        SetButtonVisible(_resetButton, true);
        SetButtonVisible(_backButton, true);
        ResetRound();
    }

    private void SetButtonsVisible(List<GameObject> buttons, bool visible)
    {
        foreach (GameObject button in buttons)
        {
            if (button != null)
                SetButtonVisible(button, visible);
        }
    }

    private void SetButtonVisible(GameObject button, bool visible)
    {
        if (button == null)
            return;

        button.SetActive(visible);
        GameObject label;
        if (_buttonLabels.TryGetValue(button, out label) && label != null)
            label.SetActive(visible);
    }

    private void ReturnToMainMenu()
    {
        ShowMainMenu("CHOOSE A GAME MODE");
    }

    private TextMesh BuildLabel(string value, Vector3 position, float characterSize, int fontSize, Material material, TextAlignment alignment)
    {
        GameObject label = new GameObject(value);
        label.transform.SetParent(_room, false);
        label.transform.localPosition = position;
        TextMesh text = label.AddComponent<TextMesh>();
        text.text = value;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.characterSize = characterSize;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = alignment;
        text.color = material.color;
        text.richText = false;
        MeshRenderer renderer = label.GetComponent<MeshRenderer>();
        DisableShadows(renderer);
        return text;
    }

    private GameObject Box(string name, Vector3 position, Vector3 scale, Material material, Quaternion rotation = default(Quaternion))
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(_room, false);
        box.transform.localPosition = position;
        box.transform.localRotation = rotation.Equals(default(Quaternion)) ? Quaternion.identity : rotation;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;
        DisableShadows(box.GetComponent<Renderer>());
        RemoveCollider(box);
        return box;
    }

    private GameObject Cylinder(string name, Vector3 position, Vector3 scale, Material material)
    {
        GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        cylinder.name = name;
        cylinder.transform.SetParent(_room, false);
        cylinder.transform.localPosition = position;
        cylinder.transform.localScale = scale;
        cylinder.GetComponent<Renderer>().sharedMaterial = material;
        DisableShadows(cylinder.GetComponent<Renderer>());
        RemoveCollider(cylinder);
        return cylinder;
    }

    private GameObject Sphere(string name, Vector3 position, Vector3 scale, Material material, Quaternion rotation = default(Quaternion))
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = name;
        sphere.transform.SetParent(_room, false);
        sphere.transform.localPosition = position;
        sphere.transform.localRotation = rotation.Equals(default(Quaternion)) ? Quaternion.identity : rotation;
        sphere.transform.localScale = scale;
        sphere.GetComponent<Renderer>().sharedMaterial = material;
        DisableShadows(sphere.GetComponent<Renderer>());
        RemoveCollider(sphere);
        return sphere;
    }

    private static void RemoveCollider(GameObject gameObject)
    {
        Collider collider = gameObject.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
    }

    private static void DisableShadows(Renderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private int GetTargetId(Collider collider)
    {
        int action;
        if (_actionTargets.TryGetValue(collider, out action))
            return action;
        int cell;
        return _cellTargets.TryGetValue(collider, out cell) ? cell : int.MinValue;
    }

    private bool TryGetPointerRay(out Ray ray)
    {
#if UNITY_EDITOR
        return TryGetScreenPointRay(Input.mousePosition, out ray);
#else
        if (Input.touchCount > 0)
            return TryGetScreenPointRay(Input.GetTouch(0).position, out ray);
        ray = new Ray(_camera.transform.position, _camera.transform.forward);
        return true;
#endif
    }

    private bool TryGetScreenPointRay(Vector3 screenPosition, out Ray ray)
    {
        ray = default(Ray);
        Rect cameraRect = _camera.pixelRect;
        if (float.IsNaN(screenPosition.x) || float.IsInfinity(screenPosition.x)
            || float.IsNaN(screenPosition.y) || float.IsInfinity(screenPosition.y)
            || cameraRect.width <= 0f || cameraRect.height <= 0f
            || !cameraRect.Contains(new Vector2(screenPosition.x, screenPosition.y)))
            return false;

        ray = _camera.ScreenPointToRay(screenPosition);
        return true;
    }

    private void UpdateGazeFeedback(int target, RaycastHit hit, Ray ray)
    {
        if (_gazeReticle == null || _dwellFilter == null)
        {
            if (!_missingGazeFeedbackLogged)
            {
                Debug.LogWarning("Gaze feedback is unavailable; use mouse clicks to play in the Unity Editor.", this);
                _missingGazeFeedbackLogged = true;
            }
            return;
        }

        if (target == int.MinValue)
        {
            _gazeReticle.gameObject.SetActive(false);
            _dwellFilter.gameObject.SetActive(false);
            SetHoveredCell(-1);
            _hoveredTarget = int.MinValue;
            _dwellElapsed = 0f;
            _targetConsumed = false;
            return;
        }

        _gazeReticle.gameObject.SetActive(true);
        _gazeReticle.transform.position = hit.point - ray.direction * 0.018f;
        _gazeReticle.transform.rotation = Quaternion.LookRotation(-ray.direction, _camera.transform.up);

        if (target != _hoveredTarget)
        {
            _hoveredTarget = target;
            _dwellElapsed = 0f;
            _targetConsumed = false;
        }

        SetHoveredCell(target < 9 ? target : -1);
        if (Application.isEditor)
        {
            _dwellFilter.gameObject.SetActive(false);
            _dwellElapsed = 0f;
            _targetConsumed = false;
            return;
        }

        if (_targetConsumed)
        {
            _dwellFilter.gameObject.SetActive(false);
            return;
        }

        _dwellElapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(_dwellElapsed / DwellDuration);
        _dwellFilter.gameObject.SetActive(progress > 0.015f);
        if (progress > 0.015f)
        {
            _dwellFilter.transform.position = hit.point - ray.direction * 0.012f;
            _dwellFilter.transform.rotation = Quaternion.LookRotation(-ray.direction, _camera.transform.up);
            SetDwellMesh(progress);
        }

        if (_dwellElapsed >= DwellDuration)
        {
            ActivateTarget(target);
            _targetConsumed = true;
            _dwellFilter.gameObject.SetActive(false);
        }
    }

    private void SetHoveredCell(int index)
    {
        for (int i = 0; i < _cellRenderers.Length; i++)
        {
            if (_cellRenderers[i] != null)
            {
                Color color = i == index ? _hoverTileColor : (i % 2 == 0 ? _idleTileColor : new Color(0.11f, 0.20f, 0.26f));
                _cellRenderers[i].material.color = color;
                if (_cellRenderers[i].material.HasProperty("_BaseColor"))
                    _cellRenderers[i].material.SetColor("_BaseColor", color);
            }
        }
    }

    private void SetDwellMesh(float progress)
    {
        const int steps = 48;
        float startAngle = -Mathf.PI * 0.5f;
        for (int i = 0; i <= steps; i++)
        {
            float angle = startAngle + Mathf.Min(i / (float)steps, progress) * Mathf.PI * 2f;
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);
            _dwellVertices[i * 2] = new Vector3(cos * 0.027f, sin * 0.027f, 0f);
            _dwellVertices[i * 2 + 1] = new Vector3(cos * 0.021f, sin * 0.021f, 0f);
        }

        int triangleCount = 0;
        for (int i = 0; i < steps; i++)
        {
            int vertex = i * 2;
            _dwellTriangles[triangleCount++] = vertex;
            _dwellTriangles[triangleCount++] = vertex + 1;
            _dwellTriangles[triangleCount++] = vertex + 2;
            _dwellTriangles[triangleCount++] = vertex + 2;
            _dwellTriangles[triangleCount++] = vertex + 1;
            _dwellTriangles[triangleCount++] = vertex + 3;
        }

        if (_dwellFilter.sharedMesh == null)
        {
            Mesh mesh = new Mesh { name = "Gaze dwell ring" };
            mesh.MarkDynamic();
            _ownedMeshes.Add(mesh);
            _dwellFilter.sharedMesh = mesh;
        }

        Mesh dwellMesh = _dwellFilter.sharedMesh;
        dwellMesh.Clear();
        dwellMesh.vertices = _dwellVertices;
        dwellMesh.triangles = _dwellTriangles;
        dwellMesh.RecalculateNormals();
        dwellMesh.RecalculateBounds();
    }

    private void ActivateTarget(int target)
    {
        if (target == 13 && _playMode != PlayMode.MainMenu)
        {
            ReturnToMainMenu();
            return;
        }

        if (_playMode == PlayMode.MainMenu)
        {
            if (target == 10)
                BeginGame(PlayMode.Local);
            else if (target == 11)
                BeginGame(PlayMode.Bot);
            return;
        }

        if (!_gameStarted)
            return;

        if (target == 9)
        {
            ResetRound();
            return;
        }

        if (target < 0 || target >= _moves.Length || _roundFinished || _moves[target] != '\0')
            return;

        ApplyMove(target);
    }

    private void ApplyMove(int index)
    {
        _moves[index] = _currentPlayer;
        CreateMark(index, _currentPlayer);
        int[] winningLine = FindWinningLine(_currentPlayer);
        if (winningLine != null)
        {
            _roundFinished = true;
            if (_currentPlayer == 'X')
                _xWins++;
            else
                _oWins++;
            ShowWinningLine(winningLine);
            string winner = _playMode == PlayMode.Bot
                ? (_currentPlayer == 'X' ? "YOU WIN!" : "BOT WINS!")
                : _currentPlayer + " WINS!";
            UpdateStatus(winner + "\nNEW ROUND");
            UpdateScore();
            return;
        }

        bool isDraw = true;
        for (int i = 0; i < _moves.Length; i++)
        {
            if (_moves[i] == '\0')
            {
                isDraw = false;
                break;
            }
        }

        if (isDraw)
        {
            _roundFinished = true;
            _draws++;
            UpdateStatus("IT'S A DRAW!\nNEW ROUND");
            UpdateScore();
            return;
        }

        _currentPlayer = _currentPlayer == 'X' ? 'O' : 'X';
        UpdateStatus();
        if (_playMode == PlayMode.Bot && _currentPlayer == 'O')
            ApplyMove(FindBestBotMove());
    }

    private int FindBestBotMove()
    {
        List<int> legalMoves = new List<int>();
        int[] moveScores = new int[_moves.Length];
        int bestScore = int.MinValue;
        for (int i = 0; i < _moves.Length; i++)
        {
            if (_moves[i] != '\0')
                continue;

            legalMoves.Add(i);
            _moves[i] = 'O';
            moveScores[i] = ScoreBotPosition('X', 1);
            _moves[i] = '\0';
            bestScore = Math.Max(bestScore, moveScores[i]);
        }

        if (legalMoves.Count == 0)
            throw new InvalidOperationException("The bot was asked to move when the board is full.");

        List<int> bestMoves = new List<int>();
        int secondBestScore = int.MinValue;
        foreach (int move in legalMoves)
        {
            if (moveScores[move] == bestScore)
                bestMoves.Add(move);
            else
                secondBestScore = Math.Max(secondBestScore, moveScores[move]);
        }

        List<int> secondBestMoves = new List<int>();
        foreach (int move in legalMoves)
        {
            if (moveScores[move] == secondBestScore)
                secondBestMoves.Add(move);
        }

        List<int> candidateMoves = secondBestMoves.Count > 0 && UnityEngine.Random.value < BotSuboptimalMoveChance
            ? secondBestMoves
            : bestMoves;
        return candidateMoves[UnityEngine.Random.Range(0, candidateMoves.Count)];
    }

    private int ScoreBotPosition(char player, int depth)
    {
        if (FindWinningLine('O') != null)
            return 10 - depth;
        if (FindWinningLine('X') != null)
            return depth - 10;

        bool hasEmptyCell = false;
        int bestScore = player == 'O' ? int.MinValue : int.MaxValue;
        for (int i = 0; i < _moves.Length; i++)
        {
            if (_moves[i] != '\0')
                continue;

            hasEmptyCell = true;
            _moves[i] = player;
            int score = ScoreBotPosition(player == 'O' ? 'X' : 'O', depth + 1);
            _moves[i] = '\0';
            bestScore = player == 'O' ? Math.Max(bestScore, score) : Math.Min(bestScore, score);
        }

        return hasEmptyCell ? bestScore : 0;
    }

    private void CreateMark(int index, char player)
    {
        int row = index / 3;
        int column = index % 3;
        Vector3 center = new Vector3((column - 1) * CellSpacing, BoardCenterY + (1 - row) * CellSpacing, BoardCenterZ - 0.075f);
        Material material = player == 'X' ? _xMaterial : _oMaterial;
        if (player == 'O')
        {
            GameObject ring = new GameObject("O mark");
            ring.transform.SetParent(_room, false);
            ring.transform.localPosition = center;
            MeshFilter filter = ring.AddComponent<MeshFilter>();
            filter.sharedMesh = CreateRingMesh(0.112f, 0.078f);
            MeshRenderer renderer = ring.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            DisableShadows(renderer);
            _markObjects.Add(ring);
        }
        else
        {
            GameObject first = Box("X mark", center, new Vector3(0.31f, 0.045f, 0.025f), material, Quaternion.Euler(0f, 0f, 45f));
            GameObject second = Box("X mark", center, new Vector3(0.31f, 0.045f, 0.025f), material, Quaternion.Euler(0f, 0f, -45f));
            _markObjects.Add(first);
            _markObjects.Add(second);
        }
    }

    private Mesh CreateRingMesh(float outerRadius, float innerRadius)
    {
        const int segments = 48;
        Vector3[] vertices = new Vector3[segments * 2];
        int[] triangles = new int[segments * 6];
        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            float x = Mathf.Cos(angle);
            float y = Mathf.Sin(angle);
            vertices[i * 2] = new Vector3(x * outerRadius, y * outerRadius, 0f);
            vertices[i * 2 + 1] = new Vector3(x * innerRadius, y * innerRadius, 0f);
            int next = (i + 1) % segments;
            int vertex = i * 2;
            int nextVertex = next * 2;
            int triangle = i * 6;
            triangles[triangle] = vertex;
            triangles[triangle + 1] = vertex + 1;
            triangles[triangle + 2] = nextVertex;
            triangles[triangle + 3] = nextVertex;
            triangles[triangle + 4] = vertex + 1;
            triangles[triangle + 5] = nextVertex + 1;
        }

        Mesh mesh = new Mesh { name = "O mark ring" };
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        _ownedMeshes.Add(mesh);
        return mesh;
    }

    private int[] FindWinningLine(char player)
    {
        foreach (int[] line in WinningLines)
        {
            if (_moves[line[0]] == player && _moves[line[1]] == player && _moves[line[2]] == player)
                return line;
        }

        return null;
    }

    private void ShowWinningLine(int[] line)
    {
        Vector3 first = CellPosition(line[0]);
        Vector3 last = CellPosition(line[2]);
        Vector3 center = (first + last) * 0.5f;
        Vector3 delta = last - first;
        float length = new Vector2(delta.x, delta.y).magnitude + 0.14f;
        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        Box("Winning line", new Vector3(center.x, center.y, BoardCenterZ - 0.11f),
            new Vector3(length, 0.025f, 0.025f), _highlightMaterial, Quaternion.Euler(0f, 0f, angle));
    }

    private Vector3 CellPosition(int index)
    {
        int row = index / 3;
        int column = index % 3;
        return new Vector3((column - 1) * CellSpacing, BoardCenterY + (1 - row) * CellSpacing, BoardCenterZ);
    }

    private void ResetRound()
    {
        Array.Clear(_moves, 0, _moves.Length);
        foreach (GameObject mark in _markObjects)
        {
            if (mark != null)
                Destroy(mark);
        }
        _markObjects.Clear();
        for (int i = _room.childCount - 1; i >= 0; i--)
        {
            Transform child = _room.GetChild(i);
            if (child.name == "Winning line")
                Destroy(child.gameObject);
        }

        _rounds++;
        _currentPlayer = _playMode == PlayMode.Bot || _rounds % 2 != 0 ? 'X' : 'O';
        _roundFinished = false;
        _dwellElapsed = 0f;
        _targetConsumed = true;
        UpdateStatus();
    }

    private void UpdateStatus(string message = null)
    {
        if (_statusText == null)
            return;

        string turnMessage = _playMode == PlayMode.Bot
            ? (_currentPlayer == 'X' ? "YOUR TURN (X)" : "BOT'S TURN (O)") + "\nLOOK + HOLD"
            : _currentPlayer + "'S TURN\nLOOK + HOLD";
        _statusText.text = message ?? turnMessage;
        _statusText.color = _currentPlayer == 'X' ? _xMaterial.color : _oMaterial.color;
        UpdateScore();
    }

    private void UpdateScore()
    {
        if (_scoreText != null)
            _scoreText.text = "X  " + _xWins + "   O  " + _oWins + "\nDRAWS  " + _draws;
    }

    private void StartAirTapRecognition()
    {
#if UNITY_WSA && !UNITY_EDITOR
        _gestureRecognizer = new GestureRecognizer();
        _gestureRecognizer.SetRecognizableGestures(GestureSettings.Tap);
        _gestureRecognizer.Tapped += OnAirTapped;
        _gestureRecognizer.StartCapturingGestures();
#endif
    }

#if UNITY_WSA && !UNITY_EDITOR
    private void OnAirTapped(TappedEventArgs eventArgs)
    {
        _airTapRequested = true;
    }
#endif
}
