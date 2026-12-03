using System;
using System.IO;
using UnityEngine;

namespace PicoElderCare.Memory
{
    internal sealed class MemoryPhotoImport : IDisposable
    {
        public byte[] Jpeg { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool IsPanorama => Width > 0 && Width == 2L * Height;
        public bool Waiting { get; private set; }
        public string Message { get; private set; }

#if UNITY_ANDROID && !UNITY_EDITOR
        private const string PluginClass = "com.lama.eldercare.memory.MemoryPhotoPicker";
        private AndroidJavaClass _plugin;
#endif

        public void Begin()
        {
            Jpeg = null;
            Message = null;
            Waiting = true;
            try
            {
#if UNITY_EDITOR
                string path = UnityEditor.EditorUtility.OpenFilePanelWithFilters("选择家庭照片", "",
                    new[] { "家庭照片", "jpg,jpeg,png" });
                if (path.Length == 0) Finish("已取消导入。");
                else ReadEditorPhoto(path);
#elif UNITY_ANDROID
                _plugin ??= new AndroidJavaClass(PluginClass);
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                    _plugin.CallStatic("open", activity);
#else
                Finish("请在 PICO 头显或 Unity 编辑器中选择照片。");
#endif
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Memory photo picker: " + exception.GetType().Name);
                Finish("无法打开或读取照片，请重试。");
            }
        }

        public void Poll()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Waiting) return;
            try
            {
                string result = _plugin.CallStatic<string>("pollResult");
                if (string.IsNullOrEmpty(result)) return;
                if (result.StartsWith("ok|", StringComparison.Ordinal))
                {
                    var parts = result.Split(new[] { '|' }, 4);
                    string path = parts[3];
                    try
                    {
                        Width = int.Parse(parts[1]);
                        Height = int.Parse(parts[2]);
                        Jpeg = File.ReadAllBytes(path);
                        Finish(null);
                    }
                    finally { MemoryAlbum.TryDelete(path); }
                    return;
                }
                switch (result)
                {
                    case "cancel": Finish("已取消导入。"); break;
                    case "size": Finish("照片超过 24 MB，请缩小文件后重试。"); break;
                    case "invalid": Finish("无法读取照片，请选择完整的 JPG 或 PNG。"); break;
                    case "unavailable": Finish("头显无法打开文件选择器，请检查系统文件应用后重试。"); break;
                    default: Finish("读取照片失败，请将文件复制到头显后重试。"); break;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Memory photo result: " + exception.GetType().Name);
                Finish("读取照片失败，请重试。");
            }
#endif
        }

#if UNITY_EDITOR
        private void ReadEditorPhoto(string path)
        {
            if (new FileInfo(path).Length > 24 * 1024 * 1024)
            {
                Finish("照片超过 24 MB，请缩小文件后重试。");
                return;
            }
            var source = new Texture2D(2, 2);
            try
            {
                if (!source.LoadImage(File.ReadAllBytes(path)))
                {
                    Finish("无法读取照片，请选择完整的 JPG 或 PNG。");
                    return;
                }
                Width = source.width;
                Height = source.height;
                float scale = Mathf.Min(1f, 4096f / Width, 2048f / Height);
                int height = Mathf.Max(1, Mathf.FloorToInt(Height * scale));
                int width = IsPanorama ? height * 2 : Mathf.Max(1, Mathf.FloorToInt(Width * scale));
                if (width == Width && height == Height)
                {
                    Jpeg = source.EncodeToJPG(93);
                    Finish(null);
                    return;
                }
                var target = RenderTexture.GetTemporary(width, height);
                var previous = RenderTexture.active;
                var scaled = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    Graphics.Blit(source, target);
                    RenderTexture.active = target;
                    scaled.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    Jpeg = scaled.EncodeToJPG(93);
                    Finish(null);
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(target);
                    UnityEngine.Object.Destroy(scaled);
                }
            }
            finally { UnityEngine.Object.Destroy(source); }
        }
#endif

        public void Clear() => Jpeg = null;

        private void Finish(string message)
        {
            Message = message;
            Waiting = false;
        }

        public void Dispose()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _plugin?.Dispose();
#endif
            Clear();
        }
    }
}
