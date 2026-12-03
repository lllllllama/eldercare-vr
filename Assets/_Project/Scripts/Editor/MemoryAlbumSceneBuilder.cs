using System;
using System.Linq;
using PicoElderCare.HealthGame;
using PicoElderCare.Memory;
using PicoElderCare.Rehab;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;

public static class MemoryAlbumSceneBuilder
{
    public const string ScenePath = "Assets/_Project/Scenes/05_MemoryAlbum.unity";
    private const string SourcePath = "Assets/_Project/Scenes/02_HealthGameMenu.unity";

    public static void BuildBatch()
    {
        var scene = EditorSceneManager.OpenScene(SourcePath);
        var menuRoot = scene.GetRootGameObjects().Single(root => root.name == "HealthGameMenuRoot");
        UnityEngine.Object.DestroyImmediate(menuRoot);
        foreach (var oldRoute in UnityEngine.Object.FindObjectsOfType<HealthGameMenuController>(true))
            UnityEngine.Object.DestroyImmediate(oldRoute);

        var camera = Camera.main;
        var mr = UnityEngine.Object.FindObjectOfType<RehabMixedRealityManager>(true);
        if (camera == null || mr == null || UnityEngine.Object.FindObjectsOfType<XRRayInteractor>(true).Length < 2 ||
            UnityEngine.Object.FindObjectsOfType<EventSystem>(true).Length != 1)
            throw new InvalidOperationException("Memory scene requires the working PICO camera, MR manager, rays and event system.");

        var controller = new GameObject("Memory Album").AddComponent<MemoryAlbumController>();
        controller.viewCamera = camera;
        controller.mixedReality = mr;
        controller.chineseFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/_Project/Materials/Rehab/RehabChineseTMP.asset");
        controller.panoramicShader = Shader.Find("Skybox/Panoramic");
        if (controller.chineseFont == null || controller.panoramicShader == null)
            throw new InvalidOperationException("Memory scene requires the Chinese font and panoramic shader.");

        if (!EditorSceneManager.SaveScene(scene, ScenePath, true))
            throw new InvalidOperationException("Could not save the Memory Album scene.");
        var scenes = EditorBuildSettings.scenes.Where(entry => entry.path != ScenePath).ToList();
        scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        Debug.Log("Memory Album scene generated: " + ScenePath);
    }
}
