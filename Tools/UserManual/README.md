# 图文使用手册维护

交付入口：

- `output/pdf/PICO康养应用图文使用手册.pdf`：30 页，带 PDF 书签，适合查看和打印。
- `Documentation/UserManual/index.html`：离线网页版，与 `images` 文件夹一起使用。
- `Documentation/UserManual/功能与窗口对照.md`：完整按钮、提示、拖动和复位对照。
- `USER_GUIDE.md`：保留原详细说明并补充实机图、拖动说明和以上入口。

脚本 `build_user_manual.py` 从已归档的实机截图生成上述文件，并将 PDF 逐页渲染到
`tmp/pdfs/user-manual/` 供视觉检查。没有修改 Unity 运行逻辑。

## 素材和重建

原始实机图保持不变，归档在 `outputs/user-manual-sources/`，该目录不入 Git。
每张发布插图的原图文件名、SHA256、裁取范围和编号记录在
`Documentation/UserManual/source_manifest.json`。发布插图只做视图裁取和文档编号叠加。
手柄识别图是明确标注的示意图。

需要 Python、ReportLab、PyMuPDF、Pillow 和 Windows 微软雅黑字体。
本工作区的 ReportLab 安装在 `tmp/pdfs/deps/`，脚本会自动查找；也可使用已有的依赖环境。

```powershell
D:/Anaconda/python.exe Tools/UserManual/build_user_manual.py
```

更新日期和内容后重建，检查全部页面，确认图号指向正确、文字与按钮一致、没有裁切或溢出。
如功能变化，同时核对六个主场景的组件配置和对应交互代码，不能只根据类中存在的方法推定用户已有该按钮。

## 本次核对依据

- 乒乓球标题拖动区域：`PingPongUnifiedControlPanel.ConfigureDrag`。
- 通用拖动手势与高度限制：`WorldSpaceUiRayDragHandle`。
- 康复视频画面拖动：`RehabSpatialRayControl`。
- 康复选择页拖动条：`ComfortWorldSpaceUIPlacer`，场景目标为 `SelectionPanelRoot`。
- 康复整体复位：`RehabModeSelectUI.RecenterTrainingEnvironment` 与 `RehabPanelPlacementController`。
- 射箭、飞镖面板与靶位复位：各自的 `RecenterLane`；信息画布属于相应游戏根对象。
- 首页关闭确认与未开放最小化：`HtmlStyleMainEntryPanel.CreateWindowControls`。
- 传感器按钮与状态：`PicoWristTrackingStatusPanel`。
- 太极当前资源边界：主康复场景视频绑定、`TaiChiEvaluator` 和 `VirtualCoachController`。

健康游戏选择页虽有通用拖动辅助配置，但当前实机截图没有可见的独立拖动条，手册不承诺可从卡片任意位置拖动。
隐藏的旧版独立难度面板、调试控件和未开放入口，不作为当前可用操作教授。
