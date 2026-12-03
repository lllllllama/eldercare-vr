using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PicoElderCare.Rehab;
using PicoElderCare.Rehab.Tracking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Video;
using Object = UnityEngine.Object;

// Integration test: real authored scene, its enabled session Update and actual
// button routes. Only the XR poses are simulated; no private tick is invoked.
[InitializeOnLoad]
public static class RehabVideoReplacementSelfTests
{
    private const string Flag = "Rehab.StableVideoValidation";
    private static RehabSessionManager session;
    private static RehabModeSelectUI menu;
    private static RehabVideoGuideController guide;
    private static Transform head;
    private static double began, mark;
    private static float savedTime, savedElapsed, savedRemaining;
    private static int stage;
    private static VideoClip firstClip;
    private static bool recoveryObserved;
    private static int finishedClips;
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static float Read(string field) => (float)typeof(RehabSessionManager).GetField(field, Private).GetValue(session);
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    static RehabVideoReplacementSelfTests()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (!SessionState.GetBool(Flag, false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                session = Object.FindObjectOfType<RehabSessionManager>(true);
                menu = Object.FindObjectOfType<RehabModeSelectUI>(true);
                guide = Object.FindObjectOfType<RehabVideoGuideController>(true);
                head = GameObject.Find("__ValidationHead").transform;
                began = mark = EditorApplication.timeSinceStartup;
                stage = 0;
                recoveryObserved = false;
                EditorApplication.update += Tick;
            }
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(Flag, false);
                EditorApplication.Exit(SessionState.GetBool(Flag + ".Passed", false) ? 0 : 1);
            }
        };
    }

    public static void RunBatch()
    {
        try
        {
            RehabSelfTests.RunAll();
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/MR_Rehab_Main.unity");
            Check(RehabVideoVisibilityValidator.ValidateScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), true),
                "Existing MR video visibility validation failed.");
            session = Object.FindObjectOfType<RehabSessionManager>(true);
            guide = Object.FindObjectOfType<RehabVideoGuideController>(true);
            var movements = BaduanjinGuotiDetailedCatalog.CreateMergedMovements();
            Check(guide.bindings.Length == 11 && guide.bindings.All(b => b.videoClip != null), "Eleven approved videos must be bound.");
            for (var i = 0; i < movements.Length; i++)
            {
                Check(guide.bindings[i].movementId == movements[i].movementId.ToString(), "Video and movement order differ.");
                Check(AssetDatabase.GetAssetPath(guide.bindings[i].videoClip) ==
                    BaduanjinGuotiDetailedCatalog.MergedVideoFolder + BaduanjinGuotiDetailedCatalog.MergedVideoFiles[i], "Unexpected merged video asset.");
                Check(guide.bindings[i].videoClip.length > 6, "Merged video must contain its preparation and recovery.");
            }
            Check(Object.FindObjectsOfType<VideoPlayer>(true).Length == 1, "Keep the stable single VideoPlayer.");
            Check(guide.videoPlayer.targetTexture == guide.renderTexture, "Keep the authored RenderTexture binding.");
            Check(guide.videoIncludesPreparationAndRecovery && guide.videoPreparationSeconds == 3f && guide.videoRecoverySeconds == 3f, "Missing three-second padding settings.");
            foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>(true))
            {
                var name = behaviour.GetType().Name;
                if (name.StartsWith("PXR_") || name == "WristTrackingRuntime") behaviour.enabled = false;
            }
            var mocks = new GameObject("__ValidationPose");
            var tracker = mocks.AddComponent<HandPoseTracker>();
            tracker.autoResolveReferences = false;
            tracker.hmdTransform = MakeTransform("__ValidationHead", mocks.transform, new Vector3(0f, 1.6f, 0f));
            tracker.leftControllerTransform = MakeTransform("__ValidationLeft", mocks.transform, new Vector3(-0.2f, 1f, 0f));
            tracker.rightControllerTransform = MakeTransform("__ValidationRight", mocks.transform, new Vector3(0.2f, 1f, 0f));
            var provider = mocks.AddComponent<ControllerPoseProvider>();
            provider.HandPoseTracker = tracker;
            var selector = mocks.AddComponent<RehabPoseProviderSelector>();
            selector.FallbackProvider = provider;
            selector.Preference = RehabTrackingPreference.ControllersOnly;
            session.poseProviderSelector = selector;
            session.handPoseTracker = tracker;
            session.autoStartSession = false;
            if (session.trainingCircleAnchor != null) session.trainingCircleAnchor.headTransform = tracker.hmdTransform;
            if (session.resultRecorder != null)
                session.resultRecorder.resultFolderName = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/ValidationResults"));
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), "Assets/__RehabVideoValidation.unity");
            SessionState.SetBool(Flag, true);
            SessionState.SetBool(Flag + ".Passed", false);
            EditorApplication.isPlaying = true;
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    private static Transform MakeTransform(string name, Transform parent, Vector3 position)
    {
        var result = new GameObject(name).transform;
        result.SetParent(parent);
        result.position = position;
        return result;
    }

    private static void Tick()
    {
        try
        {
            var now = EditorApplication.timeSinceStartup;
            Check(now - began < 150, "Full-scene video test timed out. Stage=" + stage + ", status=" + session.statusText?.text);
            Check(session.enabled, "The real session Update must remain enabled.");
            if (stage == 0 && now-mark > 1)
            {
                menu.StartBaduanjinTraining();
                Check(session.movementEvaluator.movementDefinitions.Length == 11, "Runtime training did not use eleven merged movements.");
                stage = 1; mark = now;
            }
            else if (stage == 1 && now-mark > 0.5)
            {
                Check(session.startFlowController.State == RehabStartFlowState.WaitingForStart, "Actual training page must wait for its Start button.");
                session.startFlowController.startButton.onClick.Invoke();
                stage = 2; mark = now;
            }
            else if (stage == 2 && guide.videoPlayer.isPlaying && guide.GetCurrentVideoTimeSeconds() > 0.7f)
            {
                Check(now-mark >= 4.8, "Retain initial five-second preparation.");
                Check(Read("_elapsedTrainingSeconds") < 0.1f, "Video preparation must not count as movement time.");
                Check(guide.videoQuad.activeInHierarchy && guide.videoQuadRenderer.enabled, "Video quad must be visible in the real page hierarchy.");
                firstClip = guide.videoPlayer.clip;
                stage = 3; mark = now;
            }
            else if (stage == 3 && guide.GetCurrentVideoTimeSeconds() > 4.2f)
            {
                Check(Read("_elapsedTrainingSeconds") > 0.5f, "Real session Update must advance movement time.");
                Check(guide.videoQuadRenderer.sharedMaterial.mainTexture == guide.renderTexture, "Actual renderer lost its video texture.");
                Check(TextureHasPicture(guide.renderTexture), "Native video produced a black output after preparation.");
                savedTime = guide.GetCurrentVideoTimeSeconds();
                savedElapsed = Read("_elapsedTrainingSeconds");
                head.position = new Vector3(5f, 1.6f, 0f);
                stage = 4; mark = now;
            }
            else if (stage == 4 && now-mark > 1)
            {
                Check(Math.Abs(guide.GetCurrentVideoTimeSeconds()-savedTime) < 0.2f, "Leaving the real training circle did not pause video.");
                Check(Read("_elapsedTrainingSeconds")-savedElapsed < 0.2f, "Safety pause advanced movement time.");
                head.position = new Vector3(0f, 1.6f, 0f);
                stage = 5; mark = now;
            }
            else if (stage == 5 && now-mark > 1.2)
            {
                Check(guide.GetCurrentVideoTimeSeconds() > savedTime+0.5f, "Stable resume did not continue video.");
                stage = 6;
            }
            else if (stage == 6)
            {
                if (!recoveryObserved && guide.videoPlayer.clip == firstClip &&
                    guide.GetCurrentVideoTimeSeconds() >= guide.GetCurrentVideoDurationSeconds()-3f)
                {
                    recoveryObserved = true;
                    savedElapsed = Read("_elapsedTrainingSeconds");
                    mark = now;
                }
                if (guide.videoPlayer.clip != firstClip && guide.videoPlayer.isPlaying)
                {
                    Check(recoveryObserved, "First video must play its recovery tail naturally.");
                    Check(now-mark < 4, "An extra six-second wait was inserted between padded clips.");
                    Check(Read("_elapsedTrainingSeconds")-savedElapsed < 0.2f, "Video recovery must not count as movement time. Delta=" + (Read("_elapsedTrainingSeconds")-savedElapsed));
                    Check(Object.FindObjectsOfType<VideoPlayer>(true).Length == 1, "A second player was created.");
                    guide.enabled = false;
                    guide.videoPlayer.Stop();
                    stage = 7; mark = now;
                }
            }
            else if (stage == 7 && now-mark > 5.5)
            {
                Check(!(bool)typeof(RehabSessionManager).GetField("_currentMovementUsesVideoTimer", Private).GetValue(session), "A stalled/disabled video component must not block the session indefinitely.");
                savedRemaining = Read("_currentMovementRemainingSeconds");
                stage = 8; mark = now;
            }
            else if (stage == 8 && now-mark > 1)
            {
                Check(Read("_currentMovementRemainingSeconds") < savedRemaining-0.5f, "Fallback countdown is frozen.");
                menu.ShowTrainingSelectPanel();
                Check(!session.IsSessionActive && !guide.videoPlayer.isPlaying, "Returning to selection must stop training and video.");
                guide.enabled = true;
                menu.StartBaduanjinTraining();
                session.startFlowController.startButton.onClick.Invoke();
                finishedClips = 0;
                firstClip = null;
                stage = 9; mark = now;
            }
            else if (stage == 9 && session.IsSessionActive && guide.videoPlayer.isPlaying &&
                     guide.videoPlayer.clip != firstClip && guide.GetCurrentVideoTimeSeconds() > 0.2f)
            {
                Check(finishedClips < 11, "Training played more than eleven clips.");
                Check(guide.videoPlayer.clip == guide.bindings[finishedClips].videoClip,
                    "Runtime video order differs from the approved eleven clips.");
                Check(session.movementEvaluator.MovementResults.Count == finishedClips,
                    "Record exactly one result per merged video.");
                firstClip = guide.videoPlayer.clip;
                // Exercise each real decoder's EOF route without waiting through its whole body.
                guide.videoPlayer.time = guide.videoPlayer.clip.length - 0.4;
                finishedClips++;
                mark = now;
            }
            else if (stage == 9 && !session.IsSessionActive)
            {
                Check(finishedClips == 11 && session.movementEvaluator.Completed, "Last video did not complete the eleven-movement session.");
                Check(session.movementEvaluator.MovementResults.Count == 11, "Completed session must contain eleven results.");
                Check(menu.trainingResultPanel.activeInHierarchy && !guide.videoPlayer.isPlaying,
                    "Last video must stop and show the existing results page.");
                menu.ShowTrainingSelectPanel();
                menu.StartBaduanjinTraining();
                session.startFlowController.startButton.onClick.Invoke();
                stage = 10; mark = now;
            }
            else if (stage == 10 && guide.videoPlayer.isPlaying && guide.GetCurrentVideoTimeSeconds() > 0.4f)
            {
                Check(guide.videoPlayer.clip == guide.bindings[0].videoClip && guide.GetCurrentVideoTimeSeconds() < 3f,
                    "Training after completion must restart at the first clip's preparation.");
                Check(session.movementEvaluator.MovementResults.Count == 0, "Restart must clear previous movement results.");
                menu.ShowTrainingSelectPanel();
                Check(!session.IsSessionActive && !guide.videoPlayer.isPlaying, "Restarted training must cancel cleanly.");
                EditorApplication.update -= Tick;
                Debug.Log("Eleven-video full-scene playback, picture, padding, countdown, safety pause/resume, decoder fallback, ordered EOF/results and restart tests passed.");
                var log = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/stable_video_result.json"));
                Directory.CreateDirectory(Path.GetDirectoryName(log));
                File.WriteAllText(log, "{\"passed\":true,\"session_update_enabled\":true,\"video_players\":1,\"merged_clips\":11,\"ordered_eof_results\":11,\"restart\":true}");
                SessionState.SetBool(Flag + ".Passed", true);
                EditorApplication.isPlaying = false;
            }
        }
        catch (Exception e)
        {
            EditorApplication.update -= Tick;
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    private static bool TextureHasPicture(RenderTexture source)
    {
        var previous = RenderTexture.active;
        var small = RenderTexture.GetTemporary(16, 16);
        var cpu = new Texture2D(16, 16, TextureFormat.RGB24, false);
        try
        {
            Graphics.Blit(source, small);
            RenderTexture.active = small;
            cpu.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
            cpu.Apply();
            return cpu.GetPixels().Average(c => c.grayscale) > 0.05f;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(small);
            Object.DestroyImmediate(cpu);
        }
    }
}
