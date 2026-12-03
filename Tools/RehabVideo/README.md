# 八段锦重剪

当前项目使用已确认的 11 段合并版，位于
`Assets/_Project/Videos/Rehab/Baduanjin/GuotiMerged/`，完整视频约 4 分 42 秒。
预览源为 `outputs/rehab-merged-preview-v2/`，原始编号 08、09 已移除，文件保留编号空缺。
托天、提踵各两遍，出拳左右各两遍；这三段的末尾使用保持末姿、静音渐黑，避免出现第三遍。
重现合并版使用 `merge_baduanjin_preview.py --revision 2`（其余参数见 `--help`）。
通过 `python Tools/RehabVideo/install_merged_baduanjin.py` 校验预览 SHA256 并安装，
更新场景中 11 条视频引用；保留播放器、纹理、面板和已有 GUID，安装前备份场景。
原 30 段留在 `GuotiDetailed/`，已不参与当前训练；下面的 30 段命令用于重现历史剪辑。

输入为工程根目录的 `八段锦.mp4`。原片保持不变。
`baduanjin_recut_segments.json` 记录按原片 25 fps 选择的动作主体起止帧。

每段成品包含 3 秒准备、动作主体、3 秒调息。画面渐亮/渐黑和
原声 25%→100%→25% 的音量曲线直接编码进 MP4。首末超出原片的
部分使用首末帧与静音补足，没有音频循环。

需要 Python 3.11+、FFmpeg（含 libx264）和 FFprobe：

```powershell
python Tools/RehabVideo/recut_baduanjin.py --ffmpeg '<ffmpeg.exe>' --ffprobe '<ffprobe.exe>'
python Tools/RehabVideo/recut_baduanjin.py --ffmpeg '<ffmpeg.exe>' --ffprobe '<ffprobe.exe>' --verify-only --install
```

第一条命令渲染、完整解码检查并生成 `outputs/rehab-recut/` 下的
30 段 MP4、连续三式预览、JSON 和 CSV 清单。清单记录原片位置、
重选情况、前后补帧，以及相邻片段原声区间重叠；重叠不代表使用循环补音。
第二条命令重新检查后，先备份旧视频至输出目录的 `backup/时间戳/`，
再替换工程视频内容，保留原 `.meta` 和 GUID，并复制剪辑元数据。

运行时保留稳定版的单个 VideoPlayer、原 RenderTexture、材质与播放回调。
主康复场景仅启用 `videoIncludesPreparationAndRecovery`，设置
`videoPreparationSeconds=3`、`videoRecoverySeconds=3`；旧场景默认关闭。
会话跳过视频前后各三秒的评分，取消与视频重复的准备、恢复等待。
首式前的五秒准备保留。视频连续五秒无进度时，切换为普通动作倒计时，
避免空画面同时把训练流程锁住。

双播放器、备用纹理及等待首帧才能交接的新增实现已撤回，备份位于
`outputs/rehab-stability-recovery/`。

Unity 菜单：`Tools/PICO ElderCare/Run Rehab Self Tests`。
完整场景批处理使用 `RehabVideoReplacementSelfTests.RunBatch`，不要同时使用 `-quit`；
它运行现有自测，再在实际康复场景中通过真实开始按钮和正常 Session.Update
检查画面、计时、准备与恢复、安全暂停、下一式和卡住时的降级；
再通过原生播放器跳至各片尾，检查 11 段顺序、11 条结果和结束后重新训练，完成后退出。
测试仅替换 XR 姿态输入，不手动调用训练会话的私有 Tick 方法。
请在独立项目副本中运行批处理，不与已打开的同一路径项目争用。

PICO 实机的解码性能、佩戴听感和所有口令切点仍需设备验收。
