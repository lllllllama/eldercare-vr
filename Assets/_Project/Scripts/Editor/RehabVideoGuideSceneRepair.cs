using PicoElderCare.Rehab;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;

public static class RehabVideoGuideSceneRepair
{
    private const string RehabScenePath = "Assets/_Project/Scenes/MR_Rehab_Main.unity";
    private const string RenderTexturePath = "Assets/_Project/RenderTextures/RehabVideoRT.renderTexture";
    private const string VideoMaterialPath = "Assets/_Project/Materials/RehabVideoMaterial.mat";

    private static readonly string[] LegacyBaduanjinMovementNames =
    {
        "\u4e24\u624b\u6258\u5929\u7406\u4e09\u7126",
        "\u5de6\u53f3\u5f00\u5f13\u4f3c\u5c04\u96d5",
        "\u8c03\u7406\u813e\u80c3\u987b\u5355\u4e3e",
        "\u4e94\u52b3\u4e03\u4f24\u5f80\u540e\u77a7",
        "\u6447\u5934\u6446\u5c3e\u53bb\u5fc3\u706b",
        "\u4e24\u624b\u6500\u8db3\u56fa\u80be\u8170",
        "\u6512\u62f3\u6012\u76ee\u589e\u6c14\u529b",
        "\u80cc\u540e\u4e03\u98a0\u767e\u75c5\u6d88"
    };
    private static readonly string[] LegacyBaduanjinVideoPaths =
    {
        "Assets/_Project/Videos/Rehab/Baduanjin/01_shuangshoutuotian.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/02_zuoyoukaigong.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/03_tiaolipiwei.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/04_wulaoqishang.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/05_yaotoubaiwei.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/06_liangshoupanzu.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/07_cuanquannumu.mp4",
        "Assets/_Project/Videos/Rehab/Baduanjin/08_beihouqidian.mp4"
    };

    private static readonly MovementDefinition[] BaduanjinMovements = BaduanjinGuotiDetailedCatalog.CreateMergedMovements();
    private static readonly RehabMovementId[] BaduanjinMovementIds =
        System.Array.ConvertAll(BaduanjinMovements, movement => movement.movementId);
    private static readonly string[] BaduanjinMovementNames =
        System.Array.ConvertAll(BaduanjinMovements, movement => movement.movementName);
    private static readonly string[] BaduanjinVideoPaths =
        System.Array.ConvertAll(BaduanjinGuotiDetailedCatalog.MergedVideoFiles,
            file => BaduanjinGuotiDetailedCatalog.MergedVideoFolder + file);

    [MenuItem("Tools/PICO ElderCare/Repair Rehab Baduanjin Video Guide")]
    public static void RepairRehabBaduanjinVideoGuide()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("Exit Play Mode before repairing the Rehab Baduanjin video guide.");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        var scene = EditorSceneManager.OpenScene(RehabScenePath, OpenSceneMode.Single);
        if (!scene.IsValid())
        {
            Debug.LogError($"Could not open rehab scene: {RehabScenePath}");
            return;
        }

        EnsureRehabBaduanjinVideoGuideInOpenScene();
        EditorSceneManager.MarkSceneDirty(scene);

        Debug.Log("Rehab Baduanjin video guide repaired. RehabVideoPanel, VideoQuad, RehabVideoCanvas, RenderTexture, material, and controller references are ready.");
    }

    /// <summary>
    /// Creates missing video-guide components in the scene that is already open.
    /// Existing authored hierarchy and spatial transforms are preserved.
    /// </summary>
    public static RehabVideoGuideController EnsureRehabBaduanjinVideoGuideInOpenScene()
    {
        EnsureFolder("Assets/_Project/RenderTextures");
        EnsureFolder("Assets/_Project/Materials");

        var renderTexture = LoadOrCreateRenderTexture();
        var videoMaterial = LoadOrCreateVideoMaterial(renderTexture);
        var panel = EnsurePanelHierarchy(out var visualsRoot, out var panelCreated);
        var videoPlayer = EnsureComponent<VideoPlayer>(panel);
        var audioSource = EnsureComponent<AudioSource>(panel);
        var layoutController = panel.GetComponent<RehabVideoPanelLayoutController>();
        var layoutCreated = layoutController == null;
        if (layoutCreated)
        {
            layoutController = panel.AddComponent<RehabVideoPanelLayoutController>();
        }
        var guideController = EnsureComponent<RehabVideoGuideController>(panel);
        EnsureComponent<MrKeepVisible>(panel);
        var videoQuad = EnsureVideoQuad(panel.transform, videoMaterial, out var videoQuadCreated);
        var videoCanvas = EnsureVideoCanvas(panel.transform, out _);
        var rawImage = EnsureVideoRawImage(videoCanvas.transform, renderTexture, out _);
        var quadRenderer = videoQuad.GetComponent<Renderer>();

        if (panelCreated)
        {
            ConfigurePanelTransform(panel.transform);
        }
        ConfigureVideoPlayer(videoPlayer, audioSource, renderTexture);
        ConfigureAudioSource(audioSource);
        ConfigureLayout(layoutController, panel.transform, videoQuad.transform, layoutCreated || videoQuadCreated);
        ConfigureGuideController(
            guideController,
            panel,
            videoCanvas,
            rawImage,
            videoPlayer,
            audioSource,
            videoQuad,
            quadRenderer,
            videoMaterial,
            renderTexture,
            layoutController);

        BindGuideToSceneControllers(guideController, layoutController, panel.transform);

        videoQuad.SetActive(false);
        videoCanvas.SetActive(false);
        panel.SetActive(true);

        EditorUtility.SetDirty(visualsRoot);
        EditorUtility.SetDirty(panel);
        EditorUtility.SetDirty(videoPlayer);
        EditorUtility.SetDirty(audioSource);
        EditorUtility.SetDirty(layoutController);
        EditorUtility.SetDirty(guideController);
        return guideController;
    }

    [MenuItem("Tools/PICO ElderCare/Rehab/Check Baduanjin Video Guide Only")]
    public static void CheckBaduanjinVideoGuideOnly()
    {
        var activeScene = SceneManager.GetActiveScene();
        if (activeScene.path != RehabScenePath)
        {
            Debug.LogWarning($"Active scene is '{activeScene.path}'. Open {RehabScenePath} to check the rehab video guide in place.");
        }

        var panel = FindSceneObject("RehabVideoPanel");
        var videoPlayer = panel != null ? panel.GetComponent<VideoPlayer>() : null;
        var guide = panel != null ? panel.GetComponent<RehabVideoGuideController>() : null;
        var bindingCount = guide != null && guide.bindings != null ? guide.bindings.Length : 0;

        var message =
            "Baduanjin video guide check:\n" +
            $"- RehabVideoPanel exists: {panel != null}\n" +
            $"- VideoPlayer exists: {videoPlayer != null}\n" +
            $"- RehabVideoGuideController exists: {guide != null}\n" +
            $"- bindings count: {bindingCount}";

        if (guide != null && guide.bindings != null)
        {
            for (var i = 0; i < guide.bindings.Length; i++)
            {
                var binding = guide.bindings[i];
                var movementName = binding != null ? binding.movementName : "<null binding>";
                var clipState = binding != null && binding.videoClip != null ? binding.videoClip.name : "EMPTY";
                message += $"\n  [{i}] {movementName}: {clipState}";
            }
        }

        Debug.Log(message);
    }

    private static GameObject EnsurePanelHierarchy(out GameObject visualsRoot, out bool panelCreated)
    {
        var panel = FindSceneObject("RehabVideoPanel");
        panelCreated = panel == null;
        if (!panelCreated)
        {
            // The authored scene owns the video panel hierarchy and world pose.
            // A repair must never reparent an existing panel to a legacy visual root.
            visualsRoot = panel.transform.parent != null ? panel.transform.parent.gameObject : panel;
            return panel;
        }

        var rehab = FindSceneObject("Rehab") ?? new GameObject("Rehab");
        visualsRoot = FindChild(rehab.transform, "RehabUIRoot");
        if (visualsRoot == null)
        {
            visualsRoot = new GameObject("RehabUIRoot");
            visualsRoot.transform.SetParent(rehab.transform, false);
        }

        panel = new GameObject("RehabVideoPanel");
        panel.transform.SetParent(visualsRoot.transform, false);
        return panel;
    }

    private static GameObject EnsureVideoQuad(Transform panel, Material material, out bool created)
    {
        var quad = FindChild(panel, "VideoQuad");
        created = quad == null;
        if (created)
        {
            quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "VideoQuad";
            quad.transform.SetParent(panel, false);
        }

        var collider = quad.GetComponent<Collider>();
        if (collider != null)
        {
            Object.DestroyImmediate(collider);
        }

        if (created)
        {
            quad.transform.localPosition = Vector3.zero;
            quad.transform.localRotation = Quaternion.identity;
            quad.transform.localScale = new Vector3(0.78f, 0.44f, 1f);
        }

        var renderer = quad.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = material;
        }

        return quad;
    }

    private static GameObject EnsureVideoCanvas(Transform panel, out bool created)
    {
        var canvasObject = FindChild(panel, "RehabVideoCanvas");
        created = canvasObject == null;
        if (created)
        {
            canvasObject = new GameObject("RehabVideoCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(panel, false);
        }

        var rect = EnsureComponent<RectTransform>(canvasObject);
        if (created)
        {
            rect.sizeDelta = new Vector2(960f, 540f);
            rect.localPosition = Vector3.zero;
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one * 0.0015f;
        }

        var canvas = EnsureComponent<Canvas>(canvasObject);
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 20;

        var scaler = EnsureComponent<CanvasScaler>(canvasObject);
        scaler.dynamicPixelsPerUnit = 10f;

        return canvasObject;
    }

    private static RawImage EnsureVideoRawImage(Transform canvas, RenderTexture renderTexture, out bool created)
    {
        var rawObject = FindChild(canvas, "VideoRawImage");
        created = rawObject == null;
        if (created)
        {
            rawObject = new GameObject("VideoRawImage", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            rawObject.transform.SetParent(canvas, false);
        }

        var rect = EnsureComponent<RectTransform>(rawObject);
        if (created)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one;
        }

        EnsureComponent<CanvasRenderer>(rawObject);
        var rawImage = EnsureComponent<RawImage>(rawObject);
        rawImage.texture = renderTexture;
        rawImage.color = Color.white;
        rawImage.raycastTarget = false;
        return rawImage;
    }

    private static void ConfigurePanelTransform(Transform panel)
    {
        panel.localPosition = new Vector3(0f, 1.45f, 1.8f);
        panel.localRotation = Quaternion.identity;
        panel.localScale = Vector3.one;
    }

    private static void ConfigureVideoPlayer(VideoPlayer videoPlayer, AudioSource audioSource, RenderTexture renderTexture)
    {
        videoPlayer.playOnAwake = false;
        videoPlayer.isLooping = false;
        videoPlayer.renderMode = VideoRenderMode.RenderTexture;
        videoPlayer.targetTexture = renderTexture;
        videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
        videoPlayer.SetTargetAudioSource(0, audioSource);
        videoPlayer.enabled = true;
    }

    private static void ConfigureAudioSource(AudioSource audioSource)
    {
        audioSource.playOnAwake = false;
        audioSource.mute = false;
        audioSource.volume = 0.7f;
        audioSource.spatialBlend = 0f;
        audioSource.enabled = true;
    }

    private static void ConfigureLayout(
        RehabVideoPanelLayoutController layout,
        Transform panel,
        Transform quad,
        bool configureDefaults)
    {
        layout.panelRoot = panel;
        layout.videoQuad = quad;
        if (!configureDefaults) return;

        layout.panelDistance = 2.15f;
        layout.videoRightOffset = 0.9f;
        layout.heightOffset = 0.08f;
        layout.videoWidth = 0.78f;
        layout.videoHeight = 0.44f;
        layout.videoScale = 1f;
        layout.faceUser = true;
        layout.ApplyVideoSize();
    }

    private static void ConfigureGuideController(
        RehabVideoGuideController guide,
        GameObject panel,
        GameObject displayRoot,
        RawImage rawImage,
        VideoPlayer videoPlayer,
        AudioSource audioSource,
        GameObject videoQuad,
        Renderer quadRenderer,
        Material material,
        RenderTexture renderTexture,
        RehabVideoPanelLayoutController layout)
    {
        guide.videoPanel = panel;
        guide.displayRoot = displayRoot;
        guide.rawImage = rawImage;
        guide.videoPlayer = videoPlayer;
        guide.audioSource = audioSource;
        guide.videoQuad = videoQuad;
        guide.videoQuadRenderer = quadRenderer;
        guide.videoMaterial = material;
        guide.renderTexture = renderTexture;
        guide.layoutController = layout;
        guide.displayMode = RehabVideoDisplayMode.QuadMaterial;
        guide.requireActiveSession = true;
        guide.muteAudio = false;
        guide.volume = 0.7f;
        guide.loopVideo = false;
        guide.videoIncludesPreparationAndRecovery = System.IO.File.Exists(System.IO.Path.Combine(
            Application.dataPath, "_Project/Videos/Rehab/Baduanjin/GuotiMerged/merged_manifest.json"));
        guide.videoPreparationSeconds = 3f;
        guide.videoRecoverySeconds = 3f;
        guide.showDebugFrame = false;
        guide.bindings = CreateBaduanjinBindings(guide.bindings);
    }

    private static RehabMovementVideoBinding[] CreateBaduanjinBindings(RehabMovementVideoBinding[] existingBindings)
    {
        var count = Mathf.Min(
            BaduanjinMovementIds.Length,
            Mathf.Min(BaduanjinMovementNames.Length, BaduanjinVideoPaths.Length));
        var bindings = new RehabMovementVideoBinding[count];
        for (var i = 0; i < count; i++)
        {
            var clip = AssetDatabase.LoadAssetAtPath<VideoClip>(BaduanjinVideoPaths[i]);
            if (clip == null)
            {
                Debug.LogWarning($"Missing detailed Baduanjin video clip: {BaduanjinVideoPaths[i]}");
            }

            bindings[i] = new RehabMovementVideoBinding
            {
                movementId = BaduanjinMovementIds[i].ToString(),
                movementName = BaduanjinMovementNames[i],
                videoClip = clip
            };
        }

        if (count != 11)
        {
            Debug.LogWarning($"Detailed Baduanjin binding catalog expected 11 entries, but generated {count}.");
        }

        return bindings;
    }

    private static RehabMovementVideoBinding FindExistingBinding(RehabMovementVideoBinding[] bindings, string movementName, int index)
    {
        if (bindings == null) return null;

        for (var i = 0; i < bindings.Length; i++)
        {
            var binding = bindings[i];
            if (binding != null && binding.movementName == movementName)
            {
                return binding;
            }
        }

        return index >= 0 && index < bindings.Length ? bindings[index] : null;
    }

    private static void BindGuideToSceneControllers(
        RehabVideoGuideController guide,
        RehabVideoPanelLayoutController layout,
        Transform panelRoot)
    {
        foreach (var sessionManager in Object.FindObjectsOfType<RehabSessionManager>(true))
        {
            if (sessionManager == null) continue;
            sessionManager.videoGuideController = guide;
            EditorUtility.SetDirty(sessionManager);
        }

        foreach (var modeSelect in Object.FindObjectsOfType<RehabModeSelectUI>(true))
        {
            if (modeSelect == null) continue;
            modeSelect.videoGuideController = guide;
            EditorUtility.SetDirty(modeSelect);
        }

        foreach (var placement in Object.FindObjectsOfType<RehabPanelPlacementController>(true))
        {
            if (placement == null) continue;
            placement.videoPanelRoot = panelRoot;
            placement.videoLayoutController = layout;
            EditorUtility.SetDirty(placement);
        }

        foreach (var rayControl in Object.FindObjectsOfType<RehabSpatialRayControl>(true))
        {
            if (rayControl == null) continue;
            rayControl.videoLayoutController = layout;
            EditorUtility.SetDirty(rayControl);
        }
    }

    private static RenderTexture LoadOrCreateRenderTexture()
    {
        var renderTexture = AssetDatabase.LoadAssetAtPath<RenderTexture>(RenderTexturePath);
        if (renderTexture != null)
        {
            renderTexture.width = 1280;
            renderTexture.height = 720;
            EditorUtility.SetDirty(renderTexture);
            return renderTexture;
        }

        renderTexture = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32)
        {
            name = "RehabVideoRT"
        };
        AssetDatabase.CreateAsset(renderTexture, RenderTexturePath);
        AssetDatabase.SaveAssets();
        return renderTexture;
    }

    private static Material LoadOrCreateVideoMaterial(RenderTexture renderTexture)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(VideoMaterialPath);
        if (material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ??
                         Shader.Find("Unlit/Texture") ??
                         Shader.Find("Sprites/Default") ??
                         Shader.Find("Standard");
            material = new Material(shader)
            {
                name = "RehabVideoMaterial"
            };
            AssetDatabase.CreateAsset(material, VideoMaterialPath);
        }

        if (material.HasProperty("_BaseMap"))
        {
            material.SetTexture("_BaseMap", renderTexture);
        }

        if (material.HasProperty("_MainTex"))
        {
            material.SetTexture("_MainTex", renderTexture);
        }

        material.mainTexture = renderTexture;
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        return material;
    }

    private static T EnsureComponent<T>(GameObject gameObject) where T : Component
    {
        var component = gameObject.GetComponent<T>();
        return component != null ? component : gameObject.AddComponent<T>();
    }

    private static GameObject FindChild(Transform parent, string childName)
    {
        if (parent == null) return null;
        var child = parent.Find(childName);
        return child != null ? child.gameObject : null;
    }

    private static GameObject FindSceneObject(string objectName)
    {
        foreach (var transform in Object.FindObjectsOfType<Transform>(true))
        {
            if (transform != null && transform.gameObject.scene.IsValid() && transform.name == objectName)
            {
                return transform.gameObject;
            }
        }

        return null;
    }

    private static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath)) return;

        var parent = System.IO.Path.GetDirectoryName(folderPath);
        var folder = System.IO.Path.GetFileName(folderPath);
        if (!string.IsNullOrEmpty(parent))
        {
            parent = parent.Replace("\\", "/");
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder);
        }
    }
}
