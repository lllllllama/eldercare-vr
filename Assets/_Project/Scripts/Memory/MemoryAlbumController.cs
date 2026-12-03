using System;
using System.Collections;
using System.IO;
using PicoElderCare.Rehab;
using PicoElderCare.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace PicoElderCare.Memory
{
    public sealed class MemoryAlbumController : MonoBehaviour
    {
        private const int PageSize = 6;
        private const float PanelScale = 0.00165f;
        private const float PageHeightAboveEyes = 0.15f;
        private const float HotspotDistance = 3f;
        private static readonly string[] SuggestedNames = { "客厅", "卧室", "餐厅", "厨房", "书房", "院子" };

        public Camera viewCamera;
        public RehabMixedRealityManager mixedReality;
        public TMP_FontAsset chineseFont;
        public Shader panoramicShader;

        private readonly MemoryPhotoImport _import = new MemoryPhotoImport();
        private MemoryAlbum _album;
        private TMP_FontAsset _font;
        private TMP_FontAsset _fontSource;
        private RectTransform _panel;
        private Vector2 _panelOffset;
        private Transform _hotspots;
        private Image _fade;
        private TMP_Text _status;
        private int _page;
        private bool _importPending;
        private bool _immersive;
        private bool _viewerControlsHidden;
        private bool _leaving;
        private Material _sky;
        private Material _previousSky;
        private CameraClearFlags _previousClearFlags;
        private Color _previousCameraColor;
        private Texture2D _viewPhoto;
        private MemoryRoom _viewRoom;
        private MemoryRoom _placementTarget;
        private Quaternion _roomRotation;
        private bool _released;
        private Coroutine _transition;
        private XRRayInteractor _leftRay;
        private XRRayInteractor _rightRay;

        private Transform Head => viewCamera.transform;
        private static Color Paper => ElderCareMenuDesignTokens.RiceLight;
        private static Color Ink => ElderCareMenuDesignTokens.TextPrimary;
        private static Color Secondary => ElderCareMenuDesignTokens.TextSecondary;

        private IEnumerator Start()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            if (viewCamera == null) yield break;
            _font = RuntimeTmpFontAssetUtility.PrepareDynamicFont(chineseFont, null, ref _font, ref _fontSource);
            foreach (var ray in FindObjectsOfType<XRRayInteractor>(true))
            {
                for (var ancestor = ray.transform; ancestor != null; ancestor = ancestor.parent)
                {
                    if (ancestor.name.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0) { _leftRay = ray; break; }
                    if (ancestor.name.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0) { _rightRay = ray; break; }
                }
            }
            try { _album = new MemoryAlbum(Path.Combine(Application.persistentDataPath, "MemoryAlbum")); }
            catch (Exception exception) { Debug.LogWarning("Cannot open MemoryAlbum: " + exception.GetType().Name); }

            // The camera can still be at its scene pose during the first frame after loading.
            yield return null;
            if (XRSettings.isDeviceActive)
            {
                float deadline = Time.unscaledTime + 0.75f;
                while (Time.unscaledTime < deadline &&
                    (!InputDevices.GetDeviceAtXRNode(XRNode.Head).TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked))
                    yield return null;
                yield return null;
            }
            ShowList();
        }

        private void Update()
        {
            if (_importPending)
            {
                _import.Poll();
                if (!_import.Waiting)
                {
                    _importPending = false;
                    if (_import.Jpeg == null) ShowList(message: _import.Message);
                    else ShowNameForm(null, _import.IsPanorama);
                }
            }
            if (_placementTarget != null && _transition == null) TickPlacement();
        }

        private void LateUpdate()
        {
            if (_hotspots != null) _hotspots.position = Head.position;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused && _immersive && _sky != null) ApplyImmersiveOutput();
        }

        private void OnDestroy()
        {
            RestorePassthrough();
            _import.Dispose();
            if (_sky != null) Destroy(_sky);
            if (_viewPhoto != null) Destroy(_viewPhoto);
            if (_fade != null) Destroy(_fade.transform.parent.gameObject);
            RuntimeTmpFontAssetUtility.DestroyRuntimeFont(ref _font, ref _fontSource);
        }

        private void ShowList(bool manage = false, string message = null, MemoryRoom source = null)
        {
            Page(source != null ? "选择目标房间" : manage ? "管理房间" : "往日时光",
                source != null ? "选好后，用手柄指向门口添加切换点" : manage ? "选择一个房间，修改名称或设置切换点" : "选择房间，重温熟悉的家");
            Button(source == null && !manage ? "返回首页" : "返回", -371, -258, 178,
                () => { if (source != null) ShowDetails(source); else if (manage) ShowList(); else ReturnHome(); });
            if (!manage && source == null)
                Button("示例房间", 0, -258, 178, () => ShowExampleList());
            if (_album == null)
            {
                Status("无法读取相册，请保留现有文件并联系工作人员。");
                return;
            }
            int shown = 0;
            var choices = new System.Collections.Generic.List<MemoryRoom>();
            foreach (var room in _album.Rooms)
                if (room != source) choices.Add(room);
            _page = Mathf.Clamp(_page, 0, Mathf.Max(0, (choices.Count - 1) / PageSize));
            for (int index = _page * PageSize; index < choices.Count && shown < PageSize; index++, shown++)
            {
                var room = choices[index];
                string description = room.panorama ? "360° 全景" : "普通照片";
                float x = (shown % 2 == 0 ? -1 : 1) * 224;
                float y = 128 - (shown / 2) * 89;
                Button(room.name + "\n" + description, x, y, 409, () =>
                {
                    if (source != null) OpenRoom(source, room);
                    else if (manage) ShowDetails(room);
                    else OpenRoom(room);
                }, height: 81);
            }
            if (choices.Count == 0)
                Label(source != null ? "请先导入另一个房间。" : "还没有照片。请先将家庭照片复制到头显，再点击「导入照片」。",
                    0, 18, 790, 160, 34);
            if (choices.Count > PageSize)
            {
                Button("上一页", -139, -128, 140, () => { _page--; ShowList(manage, source: source); }, _page > 0);
                Label((_page + 1) + " / " + Mathf.CeilToInt(choices.Count / (float)PageSize), 0, -128, 111, 60, 24);
                Button("下一页", 139, -128, 140, () => { _page++; ShowList(manage, source: source); }, (_page + 1) * PageSize < choices.Count);
            }
            if (!manage && source == null)
            {
                Button("导入照片", 353, 247, 217, BeginImport, _album.Rooms.Count < MemoryAlbum.MaxRooms);
                Button("管理房间", 371, -258, 178, () => ShowList(true), _album.Rooms.Count > 0);
                if (_album.Rooms.Count == MemoryAlbum.MaxRooms && message == null) message = "已保存 12 个房间。删除一个房间后可以导入新照片。";
            }
            Status(message);
        }

        private void ShowExampleList(string message = null)
        {
            Page("示例房间", "转头观看 360° 全景，点击「前往」切换房间");
            for (int i = 0; i < MemoryExampleRooms.Rooms.Count; i++)
            {
                var room = MemoryExampleRooms.Rooms[i];
                Button(room.name, 0, 116 - i * 86, 500, () => OpenRoom(room), height: 72);
            }
            Button("返回相册", -371, -258, 178, () => ShowList());
            Status(message);
        }

        private void BeginImport()
        {
            if (_importPending) return;
            Page("导入家庭照片", "请在系统文件选择器中选一张照片");
            Status("等待选择照片…");
            _importPending = true;
            _import.Begin();
        }

        private void ShowNameForm(MemoryRoom room, bool panorama)
        {
            bool adding = room == null;
            Page(adding ? "导入家庭照片" : "修改房间名称", "可点击常用名称，也可在名称框输入自己的名称");
            var fieldRect = Box(0, 96, 690, 68);
            var background = fieldRect.gameObject.AddComponent<Image>();
            background.color = Color.white;
            var field = fieldRect.gameObject.AddComponent<TMP_InputField>();
            var text = Text(fieldRect, 0, 0, 650, 58, 31);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            field.textViewport = fieldRect;
            field.textComponent = text;
            field.targetGraphic = background;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.characterLimit = MemoryAlbum.MaxNameLength;
            field.text = adding ? "" : room.name;
            Label("房间名称", 0, 156, 760, 52, 29);
            for (int i = 0; i < SuggestedNames.Length; i++)
            {
                string suggestion = SuggestedNames[i];
                Button(suggestion, -345 + (i % 3) * 345, 9 - (i / 3) * 72, 234, () => field.text = suggestion);
            }
            if (adding)
            {
                Button(panorama ? "照片类型  360° 全景" : "照片类型  普通照片", 0, -154, 460, () =>
                {
                    panorama = !panorama;
                    var label = _panel.Find("PhotoType").GetComponentInChildren<TMP_Text>();
                    label.text = panorama ? "照片类型  360° 全景" : "照片类型  普通照片";
                }).name = "PhotoType";
            }
            Button("取消", -364, -258, 183, () =>
            {
                _import.Clear();
                if (adding) ShowList(); else ShowDetails(room);
            });
            Button("保存房间", 364, -258, 183, () => RunStorageAction(() =>
            {
                if (adding)
                {
                    if (panorama && !_import.IsPanorama)
                        throw new ArgumentException("全景照片需要 2:1 比例。可切换为普通照片后保存。");
                    _album.Add(field.text, panorama, _import.Jpeg);
                    _import.Clear();
                    _page = (_album.Rooms.Count - 1) / PageSize;
                    ShowList(message: "照片已保存到本机。");
                }
                else { _album.Rename(room, field.text); ShowDetails(room, "已修改房间名称。"); }
            }));
        }

        private void ShowDetails(MemoryRoom room, string message = null)
        {
            Page(room.name, room.panorama ? "管理全景照片和房间切换点" : "管理普通照片");
            Button("查看照片", -226, 120, 398, () => OpenRoom(room, fromDetails: true));
            Button("修改名称", 226, 120, 398, () => ShowNameForm(room, room.panorama));
            if (room.panorama)
            {
                Button("添加切换点", -226, 23, 398, () => ShowList(source: room),
                    _album.Rooms.Count > 1 && room.hotspots.Count < MemoryAlbum.MaxHotspots);
                Button("删除切换点", 226, 23, 398, () => ShowHotspotList(room), room.hotspots.Count > 0);
                Label("已有 " + room.hotspots.Count + " / " + MemoryAlbum.MaxHotspots + " 个切换点", 0, -92, 720, 66, 32);
                if (message == null && _album.Rooms.Count == 1) message = "再导入一个房间，就可以设置切换点。";
            }
            Button("返回管理", -364, -258, 183, () => ShowList(true));
            Button("删除房间", 364, -258, 183, () =>
            {
                Page("删除「" + room.name + "」？", "将删除相册里的这张照片，并移除指向此房间的切换点。");
                Button("取消", -198, -20, 244, () => ShowDetails(room));
                Button("确认删除", 198, -20, 244, () => RunStorageAction(() =>
                {
                    _album.Remove(room);
                    ShowList(true, "房间已删除。");
                }));
            });
            Status(message);
        }

        private void ShowHotspotList(MemoryRoom room)
        {
            Page("删除切换点", "点击一个切换点即可删除，目标房间会留在相册中");
            for (int i = 0; i < room.hotspots.Count; i++)
            {
                var link = room.hotspots[i];
                Button("删除 " + (i + 1) + "  " + (_album.Find(link.targetRoom)?.name ?? "已移除房间"),
                    (i % 2 == 0 ? -1 : 1) * 220, 145 - i / 2 * 77, 398, () => RunStorageAction(() =>
                    {
                        _album.RemoveHotspot(room, link);
                        ShowDetails(room, "切换点已删除。");
                    }));
            }
            Button("返回管理", -364, -258, 183, () => ShowDetails(room));
        }

        private void OpenRoom(MemoryRoom room, MemoryRoom placementTarget = null, bool fromDetails = false)
        {
            if (_transition == null) _transition = StartCoroutine(SwitchRoom(room, placementTarget, fromDetails));
        }

        private IEnumerator SwitchRoom(MemoryRoom room, MemoryRoom placementTarget, bool fromDetails)
        {
            yield return FadeTo(1f);
            ClearPhoto();
            _placementTarget = null;
            if (TryLoad(room))
            {
                _viewRoom = room;
                _placementTarget = placementTarget;
                _released = false;
                if (room.panorama) EnterPanorama();
                else RestorePassthrough();
                ShowViewer(fromDetails);
            }
            else
            {
                RestorePassthrough();
                _viewerControlsHidden = false;
                if (MemoryExampleRooms.Find(room.id) != null)
                    ShowExampleList("无法打开「" + room.name + "」的示例全景。");
                else
                    ShowList(message: "无法打开「" + room.name + "」的照片，请返回管理页删除后重新导入。");
            }
            yield return FadeTo(0f);
            _transition = null;
        }

        private bool TryLoad(MemoryRoom room)
        {
            var texture = new Texture2D(2, 2);
            try
            {
                if (room.panorama && panoramicShader == null) return false;
                if (MemoryExampleRooms.Find(room.id) != null)
                {
                    var photo = Resources.Load<TextAsset>("MemoryExamples/" + room.id);
                    if (photo == null) return false;
                    try { if (!texture.LoadImage(photo.bytes, true)) return false; }
                    finally { Resources.UnloadAsset(photo); }
                }
                else if (!texture.LoadImage(File.ReadAllBytes(_album.PhotoPath(room)), true)) return false;
                texture.wrapMode = TextureWrapMode.Clamp;
                _viewPhoto = texture;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally { if (_viewPhoto != texture) Destroy(texture); }
        }

        private void ShowViewer(bool fromDetails)
        {
            var room = _viewRoom;
            if (!room.panorama)
            {
                Page(room.name, "普通照片");
                float ratio = _viewPhoto.width / (float)_viewPhoto.height;
                float width = Mathf.Min(880, 350 * ratio);
                var photo = Box(0, 20, width, width / ratio).gameObject.AddComponent<RawImage>();
                photo.texture = _viewPhoto;
                photo.raycastTarget = false;
                Button("返回房间列表", -335, -258, 230, () => CloseViewer(fromDetails));
                Button("重新对准", 338, -258, 190, AlignPanel);
                return;
            }
            if (_placementTarget != null)
            {
                CreatePanel(924, 147, -0.51f);
                Label("请指向门口，按扳机确认「" + _placementTarget.name + "」的切换点", 0, 40, 879, 52, 26);
                Button("取消设置", -278, -27, 246, () => CloseViewer(true));
                Button("重新对准", 278, -27, 203, RecenterPanorama);
                return;
            }

            ShowPanoramaControls(fromDetails);
            BuildHotspots();
        }

        private void ShowPanoramaControls(bool fromDetails)
        {
            if (_viewerControlsHidden)
            {
                CreatePanel(188, 72, -0.56f, 0.52f);
                Button("展开面板", 0, 0, 174, () =>
                {
                    _viewerControlsHidden = false;
                    ShowPanoramaControls(fromDetails);
                });
                return;
            }

            CreatePanel(530, 77, -0.47f);
            Button("返回", -177, 0, 145, () => CloseViewer(fromDetails));
            Button("重新对准", 0, 0, 188, RecenterPanorama);
            Button("最小化", 177, 0, 145, () =>
            {
                _viewerControlsHidden = true;
                ShowPanoramaControls(fromDetails);
            });
        }

        private void RecenterPanorama()
        {
            AlignPanel();
            AlignPanorama();
        }

        private void CloseViewer(bool fromDetails)
        {
            if (_transition != null) return;
            _transition = StartCoroutine(CloseRoom(fromDetails, null));
        }

        private IEnumerator CloseRoom(bool fromDetails, string message)
        {
            var room = _viewRoom;
            yield return FadeTo(1f);
            ClearPhoto();
            RestorePassthrough();
            _placementTarget = null;
            _viewerControlsHidden = false;
            if (fromDetails && room != null) ShowDetails(room, message);
            else if (room != null && MemoryExampleRooms.Find(room.id) != null) ShowExampleList(message);
            else ShowList(message: message);
            yield return FadeTo(0f);
            _transition = null;
        }

        private void EnterPanorama()
        {
            if (_sky == null) _sky = new Material(panoramicShader);
            if (!_immersive)
            {
                _previousSky = RenderSettings.skybox;
                _previousClearFlags = viewCamera.clearFlags;
                _previousCameraColor = viewCamera.backgroundColor;
                _immersive = true;
            }
            _sky.SetTexture("_MainTex", _viewPhoto);
            AlignPanorama();
            ApplyImmersiveOutput();
        }

        private void ApplyImmersiveOutput()
        {
            if (mixedReality != null)
            {
                mixedReality.enableVideoSeeThrough = false;
                mixedReality.ApplyMode();
            }
            RenderSettings.skybox = _sky;
            viewCamera.clearFlags = CameraClearFlags.Skybox;
            viewCamera.backgroundColor = Color.black;
        }

        private void RestorePassthrough()
        {
            if (!_immersive) return;
            _immersive = false;
            RenderSettings.skybox = _previousSky;
            if (mixedReality != null)
            {
                mixedReality.enableVideoSeeThrough = true;
                mixedReality.ApplyMode();
            }
            if (viewCamera == null) return;
            viewCamera.clearFlags = _previousClearFlags;
            viewCamera.backgroundColor = _previousCameraColor;
        }

        private void AlignPanorama()
        {
            _roomRotation = Quaternion.LookRotation(HorizontalForward(), Vector3.up);
            _sky.SetFloat("_Rotation", -_roomRotation.eulerAngles.y);
            if (_hotspots != null) _hotspots.rotation = _roomRotation;
        }

        private void BuildHotspots()
        {
            _hotspots = new GameObject("Room Hotspots").transform;
            _hotspots.SetParent(transform, false);
            _hotspots.SetPositionAndRotation(Head.position, _roomRotation);
            foreach (var hotspot in _viewRoom.hotspots)
            {
                var target = MemoryExampleRooms.Find(hotspot.targetRoom) ?? _album?.Find(hotspot.targetRoom);
                if (target == null) continue;
                var marker = WorldCanvas("Room Hotspot", _hotspots, 280, 70);
                Vector3 direction = hotspot.direction.normalized;
                marker.localPosition = direction * HotspotDistance;
                marker.localRotation = Quaternion.LookRotation(direction,
                    Mathf.Abs(direction.y) > 0.99f ? Vector3.forward : Vector3.up);
                AddButton(marker, "前往 " + target.name, 0, 0, 280, 70, () => OpenRoom(target), true);
            }
        }

        private void TickPlacement()
        {
            bool left = Trigger(XRNode.LeftHand);
            bool right = Trigger(XRNode.RightHand);
            if (!left && !right) { _released = true; return; }
            if (!_released) return;
            _released = false;
            var ray = right ? _rightRay : _leftRay;
            if (ray == null || !ray.isActiveAndEnabled || ray.TryGetCurrentUIRaycastResult(out _)) return;
            var origin = ray.rayOriginTransform != null ? ray.rayOriginTransform : ray.transform;
            RunStorageAction(() =>
            {
                _album.AddHotspot(_viewRoom, _placementTarget, Quaternion.Inverse(_roomRotation) * origin.forward);
                _transition = StartCoroutine(CloseRoom(true, "切换点已保存。"));
            });
        }

        private static bool Trigger(XRNode node)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            return device.TryGetFeatureValue(CommonUsages.trigger, out float value) && value > 0.65f;
        }

        private Vector3 HorizontalForward()
        {
            Vector3 direction = Vector3.ProjectOnPlane(Head.forward, Vector3.up);
            return direction.sqrMagnitude > 0.01f ? direction.normalized : Vector3.forward;
        }

        private void ClearPhoto()
        {
            if (_hotspots != null) { _hotspots.gameObject.SetActive(false); Destroy(_hotspots.gameObject); _hotspots = null; }
            if (_sky != null) _sky.SetTexture("_MainTex", null);
            if (_viewPhoto != null) { Destroy(_viewPhoto); _viewPhoto = null; }
            _viewRoom = null;
        }

        private IEnumerator FadeTo(float target)
        {
            if (_fade == null)
            {
                var overlay = WorldCanvas("Room Transition", Head, 800, 800, false);
                overlay.localPosition = Vector3.forward * Mathf.Max(0.24f, viewCamera.nearClipPlane + 0.12f);
                overlay.localScale = Vector3.one * (overlay.localPosition.z * 0.02f);
                overlay.GetComponent<Canvas>().overrideSorting = true;
                overlay.GetComponent<Canvas>().sortingOrder = 999;
                _fade = Rect(overlay, 0, 0, 800, 800).gameObject.AddComponent<Image>();
                _fade.color = Color.clear;
                _fade.raycastTarget = false;
            }
            _fade.gameObject.SetActive(true);
            float from = _fade.color.a;
            float began = Time.unscaledTime;
            const float duration = 0.22f;
            while (Time.unscaledTime - began < duration)
            {
                _fade.color = new Color(0, 0, 0, Mathf.Lerp(from, target, (Time.unscaledTime - began) / duration));
                yield return null;
            }
            _fade.color = new Color(0, 0, 0, target);
            _fade.gameObject.SetActive(target > 0);
        }

        private void ReturnHome()
        {
            if (_leaving) return;
            _leaving = true;
            RestorePassthrough();
            SceneManager.LoadSceneAsync("00_MainEntry");
        }

        private void RunStorageAction(Action action)
        {
            try { action(); }
            catch (ArgumentException exception) { Status(exception.Message); }
            catch (InvalidOperationException exception) { Status(exception.Message); }
            catch (IOException) { Status("保存失败，请检查设备存储后重试。"); }
            catch (UnauthorizedAccessException) { Status("无法写入本机相册，请重试。"); }
        }

        private void Page(string title, string subtitle)
        {
            CreatePanel(1000, 624, PageHeightAboveEyes);
            Label(title, -85, 247, 660, 72, 51, TextAlignmentOptions.MidlineLeft);
            Label(subtitle, 0, 187, 918, 52, 25, TextAlignmentOptions.MidlineLeft, Secondary);
            _status = Label("", 0, -191, 924, 55, 25, TextAlignmentOptions.Center, Secondary);
        }

        private void Status(string message)
        {
            if (_status != null) _status.text = message ?? "";
            else if (!string.IsNullOrEmpty(message) && _panel != null)
                Label(message, 0, -81, 895, 50, 25);
        }

        private void CreatePanel(int width, int height, float heightOffset, float rightOffset = 0f)
        {
            if (_panel != null) { _panel.gameObject.SetActive(false); Destroy(_panel.gameObject); }
            _status = null;
            _panel = WorldCanvas("Memory Panel", transform, width, height);
            _panelOffset = new Vector2(rightOffset, heightOffset);
            AlignPanel();
            var background = Box(0, 0, width, height).gameObject.AddComponent<Image>();
            background.color = Paper;
            background.raycastTarget = false;
        }

        private void AlignPanel()
        {
            Vector3 forward = HorizontalForward();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            _panel.SetPositionAndRotation(Head.position + forward * 1.65f + right * _panelOffset.x + Vector3.up * _panelOffset.y,
                Quaternion.LookRotation(forward, Vector3.up));
        }

        private RectTransform WorldCanvas(string name, Transform parent, float width, float height, bool interactive = true)
        {
            var rect = new GameObject(name, typeof(RectTransform), typeof(Canvas)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one * PanelScale;
            var canvas = rect.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = viewCamera;
            rect.gameObject.AddComponent<MrKeepVisible>();
            if (interactive)
            {
                rect.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
                rect.gameObject.AddComponent<GraphicRaycaster>();
            }
            return rect;
        }

        private RectTransform Box(float x, float y, float width, float height) => Rect(_panel, x, y, width, height);

        private static RectTransform Rect(Transform parent, float x, float y, float width, float height)
        {
            var rect = new GameObject("Element", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        private TMP_Text Label(string value, float x, float y, float width, float height, float size,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center, Color? color = null)
        {
            var label = Text(_panel, x, y, width, height, size);
            label.text = value;
            label.alignment = alignment;
            label.color = color ?? Ink;
            return label;
        }

        private TMP_Text Text(Transform parent, float x, float y, float width, float height, float size)
        {
            var label = Rect(parent, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = size;
            label.richText = false;
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.color = Ink;
            return label;
        }

        private Button Button(string title, float x, float y, float width, Action action, bool enabled = true, float height = 59)
            => AddButton(_panel, title, x, y, width, height, action, enabled);

        private Button AddButton(Transform parent, string title, float x, float y, float width, float height, Action action, bool enabled)
        {
            var rect = Rect(parent, x, y, width, height);
            rect.name = title;
            var image = rect.gameObject.AddComponent<Image>();
            image.color = ElderCareMenuDesignTokens.RiceMid;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.94f, 0.83f, 0.63f);
            colors.pressedColor = new Color(0.82f, 0.72f, 0.54f);
            button.colors = colors;
            button.interactable = enabled;
            Text(rect, 0, 0, width - 15, height - 6, 28).text = title;
            button.onClick.AddListener(() => { if (!_leaving && _transition == null) action(); });
            return button;
        }
    }
}
