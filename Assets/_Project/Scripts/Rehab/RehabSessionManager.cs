using TMPro;
using PicoElderCare.Rehab.Tracking;
using UnityEngine;

namespace PicoElderCare.Rehab
{
    public enum RehabTrainingFlowState
    {
        Idle,
        WaitingForStart,
        StartPreparation,
        PreMovementCountdown,
        WaitingForUserInTrainingArea,
        TrainingActive,
        TrainingPausedOutOfArea,
        MovementRecovery,
        MovementFinishedByTimer
    }

    public class RehabSessionManager : MonoBehaviour
    {
        public HandPoseTracker handPoseTracker;
        public RehabPoseProviderSelector poseProviderSelector;
        public SafetyMonitor safetyMonitor;
        public MovementEvaluator movementEvaluator;
        public RehabUIController uiController;
        public RehabModeSelectUI modeSelectUI;
        public TrainingResultRecorder resultRecorder;
        public VirtualCoachController virtualCoachController;
        public CoachPlaybackState coachPlaybackStateOnMovementStart = CoachPlaybackState.Demonstration;
        public bool autoCreateVirtualCoach = true;
        public RehabVideoGuideController videoGuideController;
        public TrainingCircleAnchor trainingCircleAnchor;
        public RehabStartFlowController startFlowController;
        public RehabPanelPlacementController panelPlacementController;

        public Transform trainingAreaRoot;
        public Transform promptCanvas;
        public bool placePromptCanvasWithTrainingArea = true;
        public TMP_Text titleText;
        public TMP_Text statusText;
        public TMP_Text timerText;
        public TMP_Text debugText;

        public float sessionDurationSeconds = 300f;
        [SerializeField] private bool useGuotiDetailedBaduanjin = true;
        [SerializeField] private bool useVideoDurationForMovement = true;
        [SerializeField] private float defaultMovementDurationSeconds = 25f;
        [SerializeField] private float minMovementDurationSeconds = 10f;
        [SerializeField] private float maxMovementDurationSeconds = 180f;
        [SerializeField] private float videoDurationPaddingSeconds = 0f;
        [SerializeField] private float trainingRadius = 1.0f;
        public float trainingDistanceMeters = 1.5f;
        public float trainingFloorY = 0f;
        public float promptHeightMeters = 1.65f;
        public float promptForwardOffsetMeters = 0.85f;
        public bool autoStartSession = true;
        public bool placeTrainingAreaOnStart = true;
        public bool useOpenSpacePlacement = false;
        public bool refreshOpenSpaceAfterPlacement = false;
        public float openSpaceClearanceRadiusMeters = 0.85f;
        public float openSpaceClearanceHeightMeters = 1.7f;
        public float openSpaceMinDistanceMeters = 1.2f;
        public float openSpaceMaxDistanceMeters = 3.0f;
        public float openSpaceSearchDurationSeconds = 10f;
        public float openSpaceSearchIntervalSeconds = 0.5f;
        public LayerMask openSpaceObstacleMask = ~0;

        private RehabTrainingResult _currentResult;
        private Vector3 _trainingCenter;
        private float _elapsedTrainingSeconds;
        private bool _sessionActive;
        private bool _sessionEnded;
        private bool _trainingAreaPlaced;
        private float _openSpaceSearchUntilTime;
        private float _nextOpenSpaceSearchTime;
        private string _lastCoachMovementKey;
        private string _lastVideoMovementKey;
        private bool _currentMovementTargetReached;
        private float _currentMovementBestCompletion;
        private float _currentMovementRemainingSeconds;
        private float _currentMovementDurationSeconds;
        private bool _currentMovementVideoStarted;
        private bool _currentMovementUsesVideoTimer;
        private float _videoNoProgressSeconds;
        private float _lastVideoProgressTime = -1f;
        private bool _videoDecodeFailed;
        private RehabTrainingFlowState _trainingFlowState = RehabTrainingFlowState.Idle;
        private readonly RehabBodySample _providerBodySample = new RehabBodySample();
        private RehabPoseProviderSelector _subscribedPoseProviderSelector;
        public int TrackingSourceResetCount { get; private set; }

        public Vector3 TrainingCenter
        {
            get
            {
                if (trainingCircleAnchor != null && trainingCircleAnchor.HasTrainingCenter)
                {
                    return trainingCircleAnchor.TrainingCenter;
                }

                return _trainingCenter;
            }
        }

        public bool IsSessionActive
        {
            get { return _sessionActive && !_sessionEnded; }
        }

        public bool IsTrainingActive
        {
            get
            {
                return IsSessionActive &&
                       _trainingFlowState == RehabTrainingFlowState.TrainingActive;
            }
        }

        private void Awake()
        {
            ResolveReferences();
        }

        private void OnDestroy()
        {
            SubscribeToPoseProviderSelector(null);
            if (startFlowController != null)
            {
                startFlowController.MovementReadyToStart -= HandleStartFlowMovementReadyToStart;
            }
        }

        private void Start()
        {
            ResolveReferences();
            SetTrainingAreaVisible(false);
            SetVirtualCoachVisible(false);

            if (autoStartSession)
            {
                BeginSession();
            }
        }

        private void Update()
        {
            if (!_sessionActive || _sessionEnded) return;
            if ((poseProviderSelector == null && handPoseTracker == null) ||
                movementEvaluator == null ||
                safetyMonitor == null) return;

            var sample = GetCurrentPoseSample();
            if (!sample.hasHead)
            {
                SetStatus("等待 XR 追踪");
                if (_trainingFlowState == RehabTrainingFlowState.TrainingActive)
                {
                    PauseCurrentMovement("等待 XR 追踪");
                }

                return;
            }

            if (!_trainingAreaPlaced)
            {
                PlaceTrainingArea(sample);
            }
            else if (ShouldRefreshOpenSpacePlacement())
            {
                PlaceTrainingArea(sample);
                _nextOpenSpaceSearchTime = Time.time + Mathf.Max(0.1f, openSpaceSearchIntervalSeconds);
            }

            _trainingCenter = TrainingCenter;
            var safety = safetyMonitor.Evaluate(
                sample.headPosition,
                _trainingCenter,
                ShouldMonitorSafetyForCurrentFlow());
            var userInsideTrainingArea = IsUserInsideTrainingArea(sample.headPosition);
            var userSafeForTimedFlow = userInsideTrainingArea && !safety.isPaused;

            movementEvaluator.UpdateSessionBaselineCandidate(
                sample,
                Time.deltaTime,
                userSafeForTimedFlow && IsBaselinePreparationFlow());

            if (TickStartFlowIfNeeded(userSafeForTimedFlow))
            {
                return;
            }

            switch (_trainingFlowState)
            {
                case RehabTrainingFlowState.WaitingForStart:
                case RehabTrainingFlowState.StartPreparation:
                case RehabTrainingFlowState.PreMovementCountdown:
                case RehabTrainingFlowState.MovementRecovery:
                    ShowStartFlowPrompt();
                    return;

                case RehabTrainingFlowState.WaitingForUserInTrainingArea:
                    if (userInsideTrainingArea && !safety.isPaused)
                    {
                        if (movementEvaluator.HasSessionBaseline)
                        {
                            StartOrResumeCurrentMovement(false);
                        }
                        else
                        {
                            ShowBaselinePreparationPrompt();
                        }
                    }
                    else
                    {
                        ShowWaitingForUserPrompt();
                    }

                    return;

                case RehabTrainingFlowState.TrainingPausedOutOfArea:
                    if (!sample.IsValid)
                    {
                        SetStatus("等待 XR 追踪");
                        return;
                    }

                    if (userInsideTrainingArea && !safety.isPaused)
                    {
                        StartOrResumeCurrentMovement(true);
                    }
                    else
                    {
                        ShowPausedOutOfAreaPrompt();
                    }

                    return;

                case RehabTrainingFlowState.TrainingActive:
                    if (!sample.IsValid)
                    {
                        PauseCurrentMovement("等待 XR 追踪");
                        return;
                    }

                    if (!userInsideTrainingArea || safety.isPaused)
                    {
                        PauseCurrentMovement("请回到训练圈内，训练已暂停");
                        ShowPausedOutOfAreaPrompt();
                        return;
                    }

                    TickActiveTraining(sample, safety);
                    return;

                case RehabTrainingFlowState.MovementFinishedByTimer:
                    _trainingFlowState = RehabTrainingFlowState.WaitingForUserInTrainingArea;
                    return;
            }

            if (movementEvaluator.Completed)
            {
                EndSession(RehabSessionEndReason.Completed);
                return;
            }

        }

        public void BeginSession()
        {
            ResolveReferences();

            if (movementEvaluator == null || safetyMonitor == null || resultRecorder == null)
            {
                Debug.LogError("Rehab session cannot start because one or more required components are missing.");
                return;
            }

            SetTrainingAreaVisible(true);
            SetVirtualCoachVisible(true);

            movementEvaluator.ResetEvaluation();
            safetyMonitor.ResetMonitor();
            _elapsedTrainingSeconds = 0f;
            _sessionEnded = false;
            _sessionActive = true;
            _openSpaceSearchUntilTime = Time.time + Mathf.Max(0f, openSpaceSearchDurationSeconds);
            _nextOpenSpaceSearchTime = 0f;

            var firstMovement = movementEvaluator.CurrentMovement;
            _lastCoachMovementKey = null;
            _lastVideoMovementKey = null;
            _currentMovementTargetReached = false;
            _currentMovementBestCompletion = 0f;
            _currentMovementVideoStarted = false;
            _currentMovementUsesVideoTimer = false;
            if (videoGuideController != null)
            {
                videoGuideController.SetSessionManager(this);
                videoGuideController.loopVideo = false;
                videoGuideController.ShowPanelOnly();
            }

            if (startFlowController != null)
            {
                startFlowController.ResetFlow();
                startFlowController.preparationIncludedInVideo = TryGetCurrentVideoPadding(out _, out _);
            }

            PrepareCurrentMovementTimer();
            _trainingFlowState = RehabTrainingFlowState.WaitingForStart;

            _currentResult = RehabTrainingResult.CreateStarted(
                firstMovement != null ? firstMovement.movementId : movementEvaluator.movementId,
                GetTrainingDisplayName(),
                sessionDurationSeconds);

            RecenterTrainingAreaToUser();

            RefreshTitle();
            if (startFlowController != null)
            {
                startFlowController.BeginWaitingForStart(
                    firstMovement != null ? firstMovement.movementName : movementEvaluator.movementName);
                ShowStartFlowPrompt();
            }
            else
            {
                SetStatus("请站稳并准备开始");
                RefreshTimer();
                if (uiController != null)
                {
                    uiController.SetIdle(
                        firstMovement != null ? firstMovement.movementName : movementEvaluator.movementName,
                        "请站稳并准备开始",
                        _currentMovementRemainingSeconds);
                }
            }
        }

        public void StartTraining(RehabTrainingType trainingType)
        {
            ResolveReferences();

            CancelCurrentTraining();

            if (movementEvaluator == null)
            {
                Debug.LogError("Cannot start rehab training because MovementEvaluator is missing.");
                return;
            }

            switch (trainingType)
            {
                case RehabTrainingType.TaiChi:
                    movementEvaluator.trainingMode = RehabTrainingMode.TaiChiTraining;
                    movementEvaluator.movementDefinitions = TaiChiEvaluator.CreateDefaultMovements();
                    break;
                default:
                    movementEvaluator.trainingMode = RehabTrainingMode.Baduanjin;
                    movementEvaluator.movementDefinitions = useGuotiDetailedBaduanjin
                        ? BaduanjinGuotiDetailedCatalog.CreateMergedMovements()
                        : BaduanjinEvaluator.CreateDefaultMovements();
                    break;
            }

            movementEvaluator.autoCreateDefaultBaduanjinDefinitions = true;
            BeginSession();
        }

        public void StopSession()
        {
            if (!_sessionActive || _sessionEnded)
            {
                StopVideoGuide();
                return;
            }

            EndSession(RehabSessionEndReason.Stopped);
        }

        public void CancelCurrentTraining()
        {
            ResolveReferences();

            _sessionActive = false;
            _sessionEnded = true;
            _lastCoachMovementKey = null;
            _lastVideoMovementKey = null;
            _currentMovementTargetReached = false;
            _currentMovementBestCompletion = 0f;
            _currentMovementRemainingSeconds = 0f;
            _currentMovementDurationSeconds = 0f;
            _currentMovementVideoStarted = false;
            _currentMovementUsesVideoTimer = false;
            _trainingFlowState = RehabTrainingFlowState.Idle;
            _currentResult = null;

            if (startFlowController != null)
            {
                startFlowController.ResetFlow();
            }

            if (virtualCoachController != null)
            {
                SetVirtualCoachVisible(false);
            }

            SetTrainingAreaVisible(false);
            StopVideoGuide();
        }

        public void SetTrainingAreaVisible(bool visible)
        {
            if (trainingAreaRoot == null)
            {
                var anchor = trainingCircleAnchor != null
                    ? trainingCircleAnchor
                    : GetComponent<TrainingCircleAnchor>();
                if (anchor != null)
                {
                    trainingAreaRoot = anchor.trainingAreaRoot;
                }
            }

            if (trainingAreaRoot != null && trainingAreaRoot.gameObject != gameObject)
            {
                trainingAreaRoot.gameObject.SetActive(visible);
            }
        }

        public void RecenterTrainingArea()
        {
            RecenterTrainingAreaToUser();
        }

        public void RecenterTrainingAreaToUser()
        {
            _trainingAreaPlaced = false;
            ResolveReferences();

            if (trainingCircleAnchor != null)
            {
                _trainingCenter = trainingCircleAnchor.RecenterToUser();
                _trainingAreaPlaced = true;
            }
            else
            {
                TryPlaceTrainingArea();
            }

        }

        public void RecenterPanels()
        {
            ResolveReferences();

            if (panelPlacementController != null)
            {
                panelPlacementController.RecenterPanels();
            }
            else if (IsSessionActive && videoGuideController != null)
            {
                videoGuideController.PlacePanelForCurrentView();
            }
        }

        public void SetTrainingAreaCenter(Vector3 center, Vector3 forward, Vector3 headPosition)
        {
            center.y = trainingFloorY;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = center - headPosition;
                forward.y = 0f;
            }

            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.forward;
            }

            _trainingCenter = center;
            if (trainingCircleAnchor != null)
            {
                trainingCircleAnchor.SetTrainingCenter(center);
                _trainingCenter = trainingCircleAnchor.TrainingCenter;
                _trainingAreaPlaced = true;
                return;
            }

            ApplyTrainingAreaTransform(forward.normalized, headPosition);
        }

        private void EndSession(RehabSessionEndReason reason)
        {
            if (_sessionEnded) return;

            _sessionEnded = true;
            _sessionActive = false;
            _trainingFlowState = RehabTrainingFlowState.Idle;
            if (startFlowController != null)
            {
                startFlowController.ResetFlow();
            }

            var completed = reason == RehabSessionEndReason.Completed;
            if (_currentResult != null)
            {
                if (!completed && movementEvaluator != null)
                {
                    movementEvaluator.FinalizeCurrentMovement(
                        _elapsedTrainingSeconds,
                        safetyMonitor != null ? safetyMonitor.PauseCount : 0);
                }

                _currentResult.Finish(
                    reason,
                    completed,
                    _elapsedTrainingSeconds,
                    movementEvaluator != null ? movementEvaluator.CompletionTimeSeconds : -1f,
                    movementEvaluator != null ? movementEvaluator.BestHoldSeconds : 0f,
                    safetyMonitor != null ? safetyMonitor.PauseCount : 0,
                    safetyMonitor != null ? safetyMonitor.MaxHeadDistanceFromCenterMeters : 0f,
                    movementEvaluator != null ? movementEvaluator.GetMovementResultsSnapshot() : null);

                if (resultRecorder != null)
                {
                    resultRecorder.SaveResult(_currentResult);
                }
            }

            SetStatus(completed ? "训练完成" : "训练结束");
            RefreshTimer();
            if (virtualCoachController != null)
            {
                SetVirtualCoachVisible(false);
            }

            SetTrainingAreaVisible(false);
            StopVideoGuide();

            if (modeSelectUI != null)
            {
                modeSelectUI.ShowTrainingResultPanel();
            }
        }

        private void TickActiveTraining(RehabPoseSample sample, RehabSafetyState safety)
        {
            if (TickVideoPreparationOrRecovery(safety.pauseCount)) return;
            var deltaTime = Mathf.Max(0f, Time.deltaTime);
            _elapsedTrainingSeconds += deltaTime;
            if (_currentMovementUsesVideoTimer)
            {
                SyncCurrentMovementTimerToVideo();
            }
            else
            {
                _currentMovementRemainingSeconds = Mathf.Max(0f, _currentMovementRemainingSeconds - deltaTime);
            }

            var evaluation = movementEvaluator.Evaluate(
                sample,
                deltaTime,
                false,
                _elapsedTrainingSeconds,
                safety.pauseCount);
            _currentMovementTargetReached = evaluation.targetReached;
            _currentMovementBestCompletion = Mathf.Max(
                _currentMovementBestCompletion,
                evaluation.currentMovementBestCompletion);
            evaluation.remainingSeconds = _currentMovementRemainingSeconds;
            evaluation.completion01 = Mathf.Max(evaluation.completion01, _currentMovementBestCompletion);
            evaluation.currentMovementBestCompletion = _currentMovementBestCompletion;

            RefreshUi(evaluation, safety);

            if (ShouldFinishCurrentMovementByTimer())
            {
                FinishCurrentMovementByTimer(safety.pauseCount);
                return;
            }

            if (movementEvaluator.Completed)
            {
                EndSession(RehabSessionEndReason.Completed);
                return;
            }

        }

        private void StartOrResumeCurrentMovement(bool resume)
        {
            _trainingFlowState = RehabTrainingFlowState.TrainingActive;

            var movement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
            if (movement != null && videoGuideController != null)
            {
                var movementKey = movement.movementId + "|" + movement.movementName;
                if (resume && _currentMovementVideoStarted && movementKey == _lastVideoMovementKey)
                {
                    videoGuideController.Resume();
                }
                else
                {
                    _lastVideoMovementKey = movementKey;
                    _currentMovementVideoStarted = true;
                    videoGuideController.loopVideo = false;
                    videoGuideController.PlayForMovement(movement.movementId.ToString(), movement.movementName);
                }
            }

            NotifyCoachForCurrentMovement(true);
            SetStatus(resume ? "已回到训练圈，准备继续" : "训练开始");
        }

        private void PauseCurrentMovement(string message)
        {
            if (_trainingFlowState != RehabTrainingFlowState.TrainingActive) return;

            _trainingFlowState = RehabTrainingFlowState.TrainingPausedOutOfArea;
            if (videoGuideController != null)
            {
                videoGuideController.Pause();
            }

            SetStatus(message);
        }

        private void FinishCurrentMovementByTimer(int safetyWarningCount)
        {
            bool recoveryIncluded = !_videoDecodeFailed && TryGetCurrentVideoPadding(out _, out _);
            var completedMovement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
            var completedMovementName = completedMovement != null ? completedMovement.movementName : string.Empty;
            _trainingFlowState = RehabTrainingFlowState.MovementRecovery;
            SetStatus("本动作已完成，请自然呼吸，稍作休息");

            if (videoGuideController != null)
            {
                videoGuideController.PauseAtLastFrameKeepPanelVisible();
            }

            movementEvaluator.FinishCurrentMovementByTimer(_elapsedTrainingSeconds, safetyWarningCount);
            _lastVideoMovementKey = null;
            _currentMovementVideoStarted = false;
            _currentMovementTargetReached = false;
            _currentMovementBestCompletion = 0f;

            if (movementEvaluator.Completed)
            {
                EndSession(RehabSessionEndReason.Completed);
                return;
            }

            PrepareCurrentMovementTimer();
            RefreshTitle();
            var nextMovement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
            if (recoveryIncluded && TryGetCurrentVideoPadding(out _, out _))
            {
                StartOrResumeCurrentMovement(false);
                return;
            }
            if (startFlowController != null)
            {
                startFlowController.BeginMovementRecovery(
                    completedMovementName,
                    nextMovement != null ? nextMovement.movementName : string.Empty);
                SyncTrainingFlowStateFromStartFlow();
                ShowStartFlowPrompt();
            }
            else
            {
                ShowWaitingForUserPrompt();
            }
        }

        private void PrepareCurrentMovementTimer()
        {
            _videoNoProgressSeconds = 0f;
            _lastVideoProgressTime = -1f;
            _videoDecodeFailed = false;
            _currentMovementDurationSeconds = ResolveCurrentMovementDurationSeconds();
            _currentMovementRemainingSeconds = _currentMovementDurationSeconds;
            _currentMovementUsesVideoTimer = CurrentMovementHasVideoDuration();
            _currentMovementTargetReached = false;
            _currentMovementBestCompletion = 0f;
        }

        private float ResolveCurrentMovementDurationSeconds()
        {
            var duration = Mathf.Max(1f, defaultMovementDurationSeconds);
            if (TryResolveCurrentMovementVideoDuration(out var videoDuration))
            {
                duration = videoDuration + videoDurationPaddingSeconds;
                if (TryGetCurrentVideoPadding(out var preparation, out var recovery))
                    return Mathf.Max(0.1f, videoDuration - preparation - recovery);
            }

            return Mathf.Clamp(
                duration,
                Mathf.Max(1f, minMovementDurationSeconds),
                Mathf.Max(minMovementDurationSeconds, maxMovementDurationSeconds));
        }

        private bool CurrentMovementHasVideoDuration()
        {
            return TryResolveCurrentMovementVideoDuration(out _);
        }

        private bool TryResolveCurrentMovementVideoDuration(out float duration)
        {
            duration = -1f;
            var movement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
            if (!useVideoDurationForMovement || videoGuideController == null || movement == null)
            {
                return false;
            }

            duration = videoGuideController.GetVideoDurationForMovement(
                movement.movementId.ToString(),
                movement.movementName);
            return duration > 1f;
        }

        private void SyncCurrentMovementTimerToVideo()
        {
            if (videoGuideController == null || !videoGuideController.HasPlayableCurrentVideo())
            {
                return;
            }

            var remaining = videoGuideController.GetCurrentVideoRemainingSeconds(_currentMovementRemainingSeconds);
            if (TryGetCurrentVideoPadding(out _, out var recovery)) remaining -= recovery;
            _currentMovementRemainingSeconds = Mathf.Min(
                _currentMovementDurationSeconds,
                Mathf.Max(0f, remaining + Mathf.Max(0f, videoDurationPaddingSeconds)));
        }

        private bool TryGetCurrentVideoPadding(out float preparation, out float recovery)
        {
            preparation = recovery = 0f;
            var movement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
            return movement != null && videoGuideController != null &&
                videoGuideController.TryGetVideoPadding(movement.movementId.ToString(), movement.movementName,
                    out preparation, out recovery);
        }

        private bool TickVideoPreparationOrRecovery(int safetyWarningCount)
        {
            if (!_currentMovementUsesVideoTimer || _videoDecodeFailed ||
                !TryGetCurrentVideoPadding(out var preparation, out var recovery)) return false;

            // Retain the stable scene-authored VideoPlayer and RenderTexture.
            // This guard runs from the session Update, so a disabled or stalled
            // video component cannot leave the training waiting indefinitely.
            var time = videoGuideController.GetCurrentVideoTimeSeconds();
            if (videoGuideController.CurrentVideoReachedEnd())
            {
                FinishCurrentMovementByTimer(safetyWarningCount);
                return true;
            }
            _videoNoProgressSeconds = time > _lastVideoProgressTime + 0.001f
                ? 0f : _videoNoProgressSeconds + Mathf.Max(0f, Time.deltaTime);
            _lastVideoProgressTime = time;
            if (_videoNoProgressSeconds >= 5f)
            {
                _videoDecodeFailed = true;
                _currentMovementUsesVideoTimer = false;
                videoGuideController.StopAndHide();
                Debug.LogWarning("Rehab video made no progress for 5 seconds; continuing with the movement timer.", this);
                return false;
            }

            if (time < preparation)
            {
                ShowVideoPaddingPrompt("请准备，下一式即将开始", preparation - time);
                return true;
            }
            var duration = videoGuideController.GetCurrentVideoDurationSeconds();
            if (duration > 0f && time >= duration - recovery)
            {
                _currentMovementRemainingSeconds = 0f;
                ShowVideoPaddingPrompt("本动作已完成，请自然呼吸，稍作休息", duration - time);
                return true;
            }
            return false;
        }

        private void ShowVideoPaddingPrompt(string message, float remaining)
        {
            string timer = Mathf.CeilToInt(Mathf.Max(0f, remaining)).ToString();
            SetStatus(message);
            if (timerText != null) timerText.text = timer;
            if (uiController != null)
                uiController.SetFlowPrompt(GetCurrentMovementDisplayName(), message, timer, message);
        }

        private bool ShouldFinishCurrentMovementByTimer()
        {
            if (!_currentMovementUsesVideoTimer)
            {
                return _currentMovementRemainingSeconds <= 0f;
            }

            if (videoGuideController == null || !videoGuideController.HasPlayableCurrentVideo())
            {
                return false;
            }

            return videoGuideController.CurrentVideoReachedEnd();
        }

        private bool TickStartFlowIfNeeded(bool userInsideTrainingArea)
        {
            if (startFlowController == null) return false;

            var state = startFlowController.State;
            if (state == RehabStartFlowState.Idle) return false;

            if (state == RehabStartFlowState.WaitingForStart)
            {
                SyncTrainingFlowStateFromStartFlow();
                ShowStartFlowPrompt();
                return true;
            }

            startFlowController.Tick(Time.deltaTime, userInsideTrainingArea);
            if (startFlowController.State != RehabStartFlowState.Idle)
            {
                SyncTrainingFlowStateFromStartFlow();
                ShowStartFlowPrompt();
            }

            return true;
        }

        private void HandleStartFlowMovementReadyToStart()
        {
            if (!IsSessionActive) return;
            if (movementEvaluator != null && movementEvaluator.HasSessionBaseline)
            {
                StartOrResumeCurrentMovement(false);
                return;
            }

            _trainingFlowState = RehabTrainingFlowState.WaitingForUserInTrainingArea;
            ShowBaselinePreparationPrompt();
        }

        private void SyncTrainingFlowStateFromStartFlow()
        {
            if (startFlowController == null) return;

            switch (startFlowController.State)
            {
                case RehabStartFlowState.WaitingForStart:
                    _trainingFlowState = RehabTrainingFlowState.WaitingForStart;
                    break;
                case RehabStartFlowState.StartPreparation:
                    _trainingFlowState = RehabTrainingFlowState.StartPreparation;
                    break;
                case RehabStartFlowState.PreMovementCountdown:
                    _trainingFlowState = RehabTrainingFlowState.PreMovementCountdown;
                    break;
                case RehabStartFlowState.MovementRecovery:
                    _trainingFlowState = RehabTrainingFlowState.MovementRecovery;
                    break;
            }
        }

        private bool ShouldMonitorSafetyForCurrentFlow()
        {
            switch (_trainingFlowState)
            {
                case RehabTrainingFlowState.StartPreparation:
                case RehabTrainingFlowState.PreMovementCountdown:
                case RehabTrainingFlowState.TrainingActive:
                case RehabTrainingFlowState.TrainingPausedOutOfArea:
                case RehabTrainingFlowState.MovementRecovery:
                    return true;
                default:
                    return false;
            }
        }

        private void ShowStartFlowPrompt()
        {
            if (startFlowController == null) return;

            var movementName = !string.IsNullOrEmpty(startFlowController.DisplayMovementName)
                ? startFlowController.DisplayMovementName
                : GetCurrentMovementDisplayName();
            var status = startFlowController.DisplayStatusMessage;
            var timer = startFlowController.DisplayTimerText;
            var safety = startFlowController.DisplaySafetyMessage;

            if (titleText != null)
            {
                titleText.text = movementName;
            }

            SetStatus(status);

            if (timerText != null)
            {
                timerText.text = timer;
            }

            if (debugText != null &&
                safetyMonitor != null &&
                (poseProviderSelector != null || handPoseTracker != null))
            {
                var sample = GetCurrentPoseSample();
                var distance = sample.hasHead
                    ? SafetyMonitor.CalculateHorizontalDistance(sample.headPosition, TrainingCenter)
                    : 0f;
                debugText.text = string.Format("流程 {0} | 距中心 {1:0.00}m", startFlowController.State, distance);
            }

            if (uiController != null)
            {
                uiController.SetFlowPrompt(movementName, status, timer, safety);
            }
        }

        private void ShowWaitingForUserPrompt()
        {
            SetStatus("请进入训练圈开始训练");
            RefreshTitle();
            RefreshTimer();

            if (uiController != null)
            {
                var movement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
                uiController.SetIdle(
                    movement != null ? movement.movementName : movementEvaluator != null ? movementEvaluator.movementName : string.Empty,
                    "请进入训练圈开始训练",
                    _currentMovementRemainingSeconds);
            }
        }

        private void ShowPausedOutOfAreaPrompt()
        {
            SetStatus("请回到训练圈内，训练已暂停");
            RefreshTimer();

            if (uiController != null)
            {
                uiController.SetSafetyPrompt("请回到训练圈内，训练已暂停");
            }
        }

        private void TryPlaceTrainingArea()
        {
            if (trainingCircleAnchor != null)
            {
                _trainingCenter = trainingCircleAnchor.RecenterToUser();
                _trainingAreaPlaced = true;
                return;
            }

            if (poseProviderSelector == null && handPoseTracker == null) return;

            var sample = GetCurrentPoseSample();
            if (sample.hasHead)
            {
                PlaceTrainingArea(sample);
                return;
            }

            _trainingCenter = new Vector3(0f, trainingFloorY, trainingDistanceMeters);
            ApplyTrainingAreaTransform(Vector3.forward, new Vector3(0f, 1.6f, 0f));
        }

        private void PlaceTrainingArea(RehabPoseSample sample)
        {
            if (trainingCircleAnchor != null)
            {
                if (!trainingCircleAnchor.HasTrainingCenter)
                {
                    _trainingCenter = trainingCircleAnchor.RecenterToUser();
                }
                else
                {
                    _trainingCenter = trainingCircleAnchor.TrainingCenter;
                }

                _trainingAreaPlaced = true;
                return;
            }

            var forward = sample.headRotation * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.forward;
            }

            forward.Normalize();
            if (useOpenSpacePlacement)
            {
                var placement = OpenSpacePlacementSolver.FindBestPlacement(
                    sample.headPosition,
                    sample.headRotation,
                    trainingFloorY,
                    trainingDistanceMeters,
                    openSpaceMinDistanceMeters,
                    openSpaceMaxDistanceMeters,
                    openSpaceClearanceRadiusMeters,
                    openSpaceClearanceHeightMeters,
                    openSpaceObstacleMask);

                _trainingCenter = placement.center;
                ApplyTrainingAreaTransform(placement.forward, sample.headPosition);
                return;
            }

            _trainingCenter = sample.headPosition + forward * trainingDistanceMeters;
            _trainingCenter.y = trainingFloorY;
            ApplyTrainingAreaTransform(forward, sample.headPosition);
        }

        private bool ShouldRefreshOpenSpacePlacement()
        {
            if (trainingCircleAnchor != null) return false;
            if (!useOpenSpacePlacement) return false;
            if (!refreshOpenSpaceAfterPlacement && _trainingAreaPlaced) return false;
            if (Time.time > _openSpaceSearchUntilTime) return false;
            return Time.time >= _nextOpenSpaceSearchTime;
        }

        private void ApplyTrainingAreaTransform(Vector3 forward, Vector3 headPosition)
        {
            _trainingCenter.y = trainingFloorY;

            if (trainingAreaRoot != null)
            {
                trainingAreaRoot.position = _trainingCenter;
                trainingAreaRoot.rotation = Quaternion.identity;
            }

            if (promptCanvas != null && placePromptCanvasWithTrainingArea)
            {
                var promptForward = forward;
                promptForward.y = 0f;
                if (promptForward.sqrMagnitude < 0.0001f)
                {
                    promptForward = Vector3.forward;
                }

                promptForward.Normalize();
                promptCanvas.position = _trainingCenter + promptForward * promptForwardOffsetMeters + Vector3.up * promptHeightMeters;
                var toPrompt = promptCanvas.position - headPosition;
                toPrompt.y = 0f;
                if (toPrompt.sqrMagnitude < 0.0001f)
                {
                    toPrompt = forward;
                }

                promptCanvas.rotation = Quaternion.LookRotation(toPrompt.normalized, Vector3.up);
            }

            _trainingAreaPlaced = true;
        }

        private void ResolveReferences()
        {
            if (handPoseTracker == null) handPoseTracker = FindObjectOfType<HandPoseTracker>(true);
            if (poseProviderSelector == null) poseProviderSelector = FindObjectOfType<RehabPoseProviderSelector>(true);
            SubscribeToPoseProviderSelector(poseProviderSelector);
            if (poseProviderSelector != null && !poseProviderSelector.IsRunning)
            {
                poseProviderSelector.StartTracking();
            }
            if (safetyMonitor == null) safetyMonitor = FindObjectOfType<SafetyMonitor>(true);
            if (movementEvaluator == null) movementEvaluator = FindObjectOfType<MovementEvaluator>(true);
            if (uiController == null) uiController = FindObjectOfType<RehabUIController>(true);
            if (modeSelectUI == null) modeSelectUI = FindObjectOfType<RehabModeSelectUI>(true);
            if (resultRecorder == null) resultRecorder = FindObjectOfType<TrainingResultRecorder>(true);
            if (videoGuideController == null) videoGuideController = FindObjectOfType<RehabVideoGuideController>(true);
            if (trainingCircleAnchor == null) trainingCircleAnchor = GetComponent<TrainingCircleAnchor>();
            if (trainingCircleAnchor == null) trainingCircleAnchor = FindObjectOfType<TrainingCircleAnchor>(true);
            if (trainingCircleAnchor == null) trainingCircleAnchor = gameObject.AddComponent<TrainingCircleAnchor>();
            if (startFlowController == null) startFlowController = GetComponent<RehabStartFlowController>();
            if (startFlowController == null) startFlowController = FindObjectOfType<RehabStartFlowController>(true);
            if (startFlowController == null) startFlowController = gameObject.AddComponent<RehabStartFlowController>();
            if (panelPlacementController == null) panelPlacementController = GetComponent<RehabPanelPlacementController>();
            if (panelPlacementController == null) panelPlacementController = FindObjectOfType<RehabPanelPlacementController>(true);
            if (panelPlacementController == null) panelPlacementController = gameObject.AddComponent<RehabPanelPlacementController>();

            if (trainingCircleAnchor != null)
            {
                if (trainingCircleAnchor.headTransform == null && handPoseTracker != null)
                {
                    trainingCircleAnchor.headTransform = handPoseTracker.hmdTransform;
                }

                if (trainingCircleAnchor.trainingAreaRoot == null)
                {
                    trainingCircleAnchor.trainingAreaRoot = trainingAreaRoot;
                }

                trainingCircleAnchor.fallbackFloorY = trainingFloorY;
            }

            if (startFlowController != null)
            {
                startFlowController.uiController = uiController;
                startFlowController.MovementReadyToStart -= HandleStartFlowMovementReadyToStart;
                startFlowController.MovementReadyToStart += HandleStartFlowMovementReadyToStart;
            }

            if (panelPlacementController != null)
            {
                if (panelPlacementController.headTransform == null && handPoseTracker != null)
                {
                    panelPlacementController.headTransform = handPoseTracker.hmdTransform;
                }

                if (panelPlacementController.promptPanelRoot == null)
                {
                    panelPlacementController.promptPanelRoot = promptCanvas;
                }
            }

            if (videoGuideController != null)
            {
                videoGuideController.SetSessionManager(this);
                videoGuideController.panelPlacementController = panelPlacementController;
            }

            if (virtualCoachController == null) virtualCoachController = FindObjectOfType<VirtualCoachController>(true);
            if (virtualCoachController == null && autoCreateVirtualCoach)
            {
                virtualCoachController = CreateVirtualCoachController();
            }

            if (virtualCoachController != null && virtualCoachController.userHeadTransform == null && handPoseTracker != null)
            {
                virtualCoachController.userHeadTransform = handPoseTracker.hmdTransform;
            }

            if (panelPlacementController != null && videoGuideController != null && videoGuideController.videoPanel != null)
            {
                panelPlacementController.videoPanelRoot = videoGuideController.videoPanel.transform;
                panelPlacementController.videoLayoutController = videoGuideController.layoutController;
            }
        }

        private void ShowBaselinePreparationPrompt()
        {
            const string message = "请放松双臂并保持站稳，正在记录自然姿态";
            SetStatus(message);
            RefreshTitle();
            RefreshTimer();

            if (uiController != null)
            {
                var movement = movementEvaluator != null ? movementEvaluator.CurrentMovement : null;
                uiController.SetIdle(
                    movement != null ? movement.movementName : movementEvaluator != null ? movementEvaluator.movementName : string.Empty,
                    message,
                    _currentMovementRemainingSeconds);
            }
        }

        private bool IsBaselinePreparationFlow()
        {
            return _trainingFlowState == RehabTrainingFlowState.StartPreparation ||
                   _trainingFlowState == RehabTrainingFlowState.PreMovementCountdown ||
                   _trainingFlowState == RehabTrainingFlowState.WaitingForUserInTrainingArea;
        }

        private void SubscribeToPoseProviderSelector(RehabPoseProviderSelector selector)
        {
            if (_subscribedPoseProviderSelector == selector) return;
            if (_subscribedPoseProviderSelector != null)
            {
                _subscribedPoseProviderSelector.ProviderChanged -= HandlePoseProviderChanged;
            }

            _subscribedPoseProviderSelector = selector;
            if (_subscribedPoseProviderSelector != null)
            {
                _subscribedPoseProviderSelector.ProviderChanged += HandlePoseProviderChanged;
            }
        }

        private void HandlePoseProviderChanged(RehabProviderChange change)
        {
            if (!_sessionActive || _sessionEnded || change.oldProvider == null)
            {
                return;
            }

            if (movementEvaluator != null)
            {
                movementEvaluator.ResetCurrentMovementTransientState();
            }

            TrackingSourceResetCount++;

            _currentMovementTargetReached = false;
            _currentMovementBestCompletion = 0f;
            if (_trainingFlowState == RehabTrainingFlowState.TrainingActive ||
                _trainingFlowState == RehabTrainingFlowState.TrainingPausedOutOfArea)
            {
                _trainingFlowState = RehabTrainingFlowState.WaitingForUserInTrainingArea;
                if (videoGuideController != null)
                {
                    videoGuideController.Pause();
                }

                SetStatus(change.newProvider != null
                    ? "追踪方式已切换，请保持站稳后继续"
                    : "追踪信号暂时丢失，请保持站稳");
            }
        }

        private RehabPoseSample GetCurrentPoseSample()
        {
            RehabPoseSample legacySample;
            if (poseProviderSelector != null)
            {
                if (!poseProviderSelector.IsRunning)
                {
                    poseProviderSelector.StartTracking();
                }

                if (poseProviderSelector.TryGetSample(_providerBodySample))
                {
                    if (_providerBodySample.IsTrackingUsable &&
                        BodySampleToLegacyAdapter.TryConvert(_providerBodySample, out legacySample))
                    {
                        return legacySample;
                    }

                    return default(RehabPoseSample);
                }

                // The selector owns fallback policy. Falling through to the
                // raw controller tracker here would violate WristTrackersOnly.
                return default(RehabPoseSample);
            }

            if (handPoseTracker != null)
            {
                return handPoseTracker.GetCurrentSample();
            }

            return default(RehabPoseSample);
        }

        private VirtualCoachController CreateVirtualCoachController()
        {
            var coachObject = new GameObject("VirtualCoach");
            coachObject.transform.SetParent(transform, false);

            var binder = coachObject.AddComponent<CoachAnimationBinder>();
            binder.SetDefaultMovementBindings();

            var controller = coachObject.AddComponent<VirtualCoachController>();
            controller.userHeadTransform = handPoseTracker != null ? handPoseTracker.hmdTransform : null;
            controller.coachRoot = coachObject.transform;
            controller.animationBinder = binder;
            controller.defaultMovementPlaybackState = coachPlaybackStateOnMovementStart;
            controller.playbackState = CoachPlaybackState.Idle;
            controller.preferredDistanceMeters = 2f;
            controller.minDistanceMeters = 1.8f;
            controller.maxDistanceMeters = 2.2f;
            controller.floorY = trainingFloorY;
            controller.placeInFrontOnStart = true;
            controller.useComfortFollow = true;
            controller.followYawThresholdDegrees = 35f;
            controller.followPositionThresholdMeters = 0.8f;
            controller.followSmoothTime = 0.35f;
            controller.maxFollowSpeedMetersPerSecond = 1.25f;
            controller.followRotationSlerpSpeed = 4f;
            controller.autoCreatePlaceholderCue = false;
            return controller;
        }

        public void SetVirtualCoachVisible(bool visible)
        {
            if (virtualCoachController == null) return;

            var coachObject = virtualCoachController.coachRoot != null
                ? virtualCoachController.coachRoot.gameObject
                : virtualCoachController.gameObject;

            if (visible)
            {
                coachObject.SetActive(true);
                return;
            }

            virtualCoachController.SetIdle();
            coachObject.SetActive(false);
        }

        private void NotifyCoachForCurrentMovement(bool force)
        {
            if (movementEvaluator == null) return;

            var movement = movementEvaluator.CurrentMovement;
            if (movement == null) return;

            var movementKey = movement.movementId + "|" + movement.movementName;

            if (virtualCoachController == null) return;
            if (!force && movementKey == _lastCoachMovementKey) return;

            _lastCoachMovementKey = movementKey;
            virtualCoachController.PlayMovement(movement, coachPlaybackStateOnMovementStart);
        }

        private bool IsUserInsideTrainingArea(Vector3 headPosition)
        {
            if (trainingCircleAnchor != null)
            {
                return trainingCircleAnchor.IsPositionInside(headPosition, trainingRadius);
            }

            var center = trainingAreaRoot != null ? trainingAreaRoot.position : _trainingCenter;
            return SafetyMonitor.CalculateHorizontalDistance(headPosition, center) <= Mathf.Max(0.1f, trainingRadius);
        }

        private void RefreshTitle()
        {
            if (titleText != null && movementEvaluator != null)
            {
                titleText.text = movementEvaluator.CurrentMovement != null ? movementEvaluator.CurrentMovement.movementName : movementEvaluator.movementName;
            }
        }

        private string GetTrainingDisplayName()
        {
            if (movementEvaluator == null) return "\u5eb7\u590d\u8bad\u7ec3";

            switch (movementEvaluator.trainingMode)
            {
                case RehabTrainingMode.TaiChiTraining:
                    return "\u592a\u6781\u8bad\u7ec3";
                default:
                    return "\u516b\u6bb5\u9526\u8bad\u7ec3";
            }
        }

        private string GetCurrentStepInstruction(string fallback)
        {
            if (movementEvaluator == null) return fallback;

            var step = movementEvaluator.CurrentStep;
            if (step != null && !string.IsNullOrEmpty(step.instruction))
            {
                return step.instruction;
            }

            var movement = movementEvaluator.CurrentMovement;
            return movement != null && !string.IsNullOrEmpty(movement.movementName)
                ? movement.movementName
                : fallback;
        }

        private string GetCurrentMovementDisplayName()
        {
            if (movementEvaluator == null) return string.Empty;

            var movement = movementEvaluator.CurrentMovement;
            return movement != null && !string.IsNullOrEmpty(movement.movementName)
                ? movement.movementName
                : movementEvaluator.movementName;
        }

        private void SetStatus(string message)
        {
            if (statusText != null)
            {
                statusText.text = message;
            }
        }

        private void RefreshTimer()
        {
            if (timerText == null) return;

            var remaining = _sessionActive
                ? Mathf.Max(0f, _currentMovementRemainingSeconds)
                : Mathf.Max(0f, sessionDurationSeconds - _elapsedTrainingSeconds);
            timerText.text = string.Format("当前动作剩余 {0:00}:{1:00}", Mathf.FloorToInt(remaining / 60f), Mathf.FloorToInt(remaining % 60f));
        }

        private void RefreshUi(RehabMovementEvaluation evaluation, RehabSafetyState safety)
        {
            if (titleText != null) titleText.text = evaluation.movementName;
            if (statusText != null) statusText.text = safety.isPaused ? "请回到训练圈内" : evaluation.statusMessage;
            if (timerText != null)
            {
                var remaining = Mathf.Max(0f, evaluation.remainingSeconds);
                timerText.text = string.Format("当前动作剩余 {0:00}:{1:00}", Mathf.FloorToInt(remaining / 60f), Mathf.FloorToInt(remaining % 60f));
            }

            if (debugText != null)
            {
                debugText.text = string.Format(
                    "保持 {0:0.0}s | 最佳 {1:0.0}s | 距中心 {2:0.00}m | 完成 {3:0}%",
                    evaluation.currentHoldSeconds,
                    evaluation.bestHoldSeconds,
                    safety.headDistanceFromCenterMeters,
                    evaluation.completion01 * 100f);
            }

            if (uiController != null)
            {
                uiController.Refresh(
                    evaluation,
                    safety,
                    Mathf.Max(0f, _currentMovementRemainingSeconds));
                if (_videoDecodeFailed && !safety.isPaused)
                    uiController.SetSafetyPrompt("视频暂不可用，请按动作提示继续训练");
            }
        }

        private void StopVideoGuide()
        {
            if (videoGuideController != null)
            {
                videoGuideController.StopAndHide();
            }
        }

        private string GetCurrentMovementKey()
        {
            if (movementEvaluator == null || movementEvaluator.CurrentMovement == null)
            {
                return string.Empty;
            }

            var movement = movementEvaluator.CurrentMovement;
            return movement.movementId + "|" + movement.movementName;
        }
    }
}
