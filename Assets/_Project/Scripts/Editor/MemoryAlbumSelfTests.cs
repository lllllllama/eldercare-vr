using System;
using System.IO;
using PicoElderCare.Memory;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;

public static class MemoryAlbumSelfTests
{
    [MenuItem("Tools/PICO ElderCare/Run Memory Album Checks")]
    public static void RunAll()
    {
        MainEntryInteractionSelfTests.RunAll();
        TestCatalog();
        VerifyExampleRooms();
        VerifySceneSetup();
        Debug.Log("Memory Album self tests passed.");
    }

    private static void TestCatalog()
    {
        string root = Path.Combine("Temp", "MemoryAlbumTest", Guid.NewGuid().ToString("N"));
        try
        {
            var album = new MemoryAlbum(root);
            var livingRoom = album.Add("客厅", true, new byte[] { 1 });
            var bedroom = album.Add("卧室", true, new byte[] { 2 });
            var photo = album.Add("合影", false, new byte[] { 3 });
            album.AddHotspot(livingRoom, bedroom, Vector3.right * 3);
            album.AddHotspot(livingRoom, photo, Vector3.forward);
            album.AddHotspot(bedroom, livingRoom, Vector3.left);
            album.Rename(bedroom, "主卧");
            album = new MemoryAlbum(root);
            livingRoom = album.Find(livingRoom.id);
            bedroom = album.Find(bedroom.id);
            Check(album.Rooms.Count == 3 && bedroom.name == "主卧", "Rooms survive reopening.");
            Check(livingRoom.hotspots[0].targetRoom == bedroom.id &&
                livingRoom.hotspots[0].direction == Vector3.right, "Hotspots retain normalized room-local directions.");
            Check(File.ReadAllBytes(album.PhotoPath(bedroom))[0] == 2, "Each room has a separate local copy.");
            album.Remove(bedroom);
            Check(!File.Exists(album.PhotoPath(bedroom)), "Removing a room deletes its local copy.");
            album = new MemoryAlbum(root);
            livingRoom = album.Find(livingRoom.id);
            Check(livingRoom.hotspots.Count == 1 && livingRoom.hotspots[0].targetRoom == photo.id,
                "Deleting a room removes only incoming links to that room.");
            album.RemoveHotspot(livingRoom, livingRoom.hotspots[0]);
            Check(new MemoryAlbum(root).Find(livingRoom.id).hotspots.Count == 0, "Removing links persists.");
            while (album.Rooms.Count < MemoryAlbum.MaxRooms) album.Add("房间", false, new byte[] { 1 });
            try
            {
                album.Add("额外房间", false, new byte[] { 1 });
                throw new Exception("Album limit was not enforced.");
            }
            catch (InvalidOperationException) { }
            Check(new MemoryAlbum(root).Rooms.Count == MemoryAlbum.MaxRooms, "A failed import leaves the album intact.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void VerifyExampleRooms()
    {
        Check(MemoryExampleRooms.Rooms.Count == 3, "The sample tour includes three rooms.");
        foreach (var room in MemoryExampleRooms.Rooms)
        {
            Check(room.panorama && room.hotspots.Count == 2, "Every sample room links to two other panoramas.");
            foreach (var hotspot in room.hotspots)
            {
                var target = MemoryExampleRooms.Find(hotspot.targetRoom);
                Check(target != null && target != room && target.hotspots.Exists(link => link.targetRoom == room.id),
                    "Example links lead to another room and provide a return route.");
            }

            var photo = Resources.Load<TextAsset>("MemoryExamples/" + room.id);
            Check(photo != null, "Sample panorama is bundled for " + room.name);
            var texture = new Texture2D(2, 2);
            try
            {
                Check(texture.LoadImage(photo.bytes, true) && texture.width == 4096 && texture.height == 2048,
                    "The bundled image is a 4096 x 2048 panorama for " + room.name);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
                Resources.UnloadAsset(photo);
            }
        }
    }

    private static void VerifySceneSetup()
    {
        var scene = EditorSceneManager.OpenScene(MemoryAlbumSceneBuilder.ScenePath, OpenSceneMode.Additive);
        try
        {
            MemoryAlbumController controller = null;
            int eventSystemCount = 0;
            int rays = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (controller == null) controller = root.GetComponentInChildren<MemoryAlbumController>(true);
                eventSystemCount += root.GetComponentsInChildren<EventSystem>(true).Length;
                rays += root.GetComponentsInChildren<XRRayInteractor>(true).Length;
            }
            Check(controller != null && controller.viewCamera != null && controller.mixedReality != null &&
                controller.chineseFont != null && controller.panoramicShader != null, "Album scene references are configured.");
            Check(eventSystemCount == 1 && rays >= 2, "Album uses the existing PICO event system and controller rays.");
            Check(Array.Exists(EditorBuildSettings.scenes, entry => entry.enabled &&
                entry.path == MemoryAlbumSceneBuilder.ScenePath), "Album is in build settings.");
        }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
