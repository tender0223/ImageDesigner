# 图片设计器 ImageDesigner

面向**脚本作图 / 找图**场景的单文件 Windows 图片编辑器：精确读坐标与颜色、
多点找色分析（RGB/HSV/灰度+平均色+背景识别）、魔棒抠图、自动去背景、批量裁剪与重命名。

- **下载**：GitHub Releases 提供**单文件 exe**，免安装直接运行
- 运行环境：Windows 7 SP1+（需 .NET Framework 4.x；Win8/10/11 自带，Win7 如无请装 4.8）
- 完整设计说明（交互流程 / 边界情况）：[docs/DESIGN.md](docs/DESIGN.md)
- 开源协议：**MIT** —— 欢迎下载、二次开发与分发

## 下载

到 [Releases](../../releases) 页面下载 `ImageDesigner.exe`（单文件、免安装、绿色版）；
`ImageDesigner.selftest.exe` 为核心算法自测工具（可选）。

## 快速开始

双击 `dist\ImageDesigner.exe`：

1. **导入**：`Ctrl+O` / 拖入图片 / `Ctrl+V` 粘贴截图
2. **找图取数**：滚轮缩放 → 矩形选择(2) 框区域 → 右面板「复制 x,y,w,h」；
   放大镜面板实时显示坐标、HEX 与 HSV/灰度，画布右键随时取色
3. **多点找色**：工具栏「多点找色」→ 在画布上点选多个点位 → 自动识别背景色、
   按容差标注 目标/背景 → 查看逐点 RGB/HSV/灰度与平均色 → 复制结果文本
4. **抠图**：魔棒(1) 点选同色区 → `Del` 变透明 → 存 PNG
5. **自动裁剪**：`F8`，仅当四角颜色一致时去除多余背景（否则提示原因）
6. **保存**：`Ctrl+S`（PNG/JPG/BMP 按扩展名）
7. **批量**：工具栏「批量处理」「批量重命名」

常用快捷键：`1~5` 切工具 | `Ctrl+Z/Y` 撤销重做 | `+/-` 缩放 | `Ctrl+0` 适应窗口 | 中键拖动平移 | `Del` 删除选区内容 | `Esc` 取消选区。

HSV 约定：H 0-359（度），S/V 0-255；灰度为 BT.601 亮度。

## 构建与自测

无需安装任何 SDK，用系统自带的 .NET Framework 编译器：

```bat
build.bat
dist\ImageDesigner.selftest.exe --selftest   :: 核心算法自测（32 项断言）
dist\ImageDesigner.exe --uitest              :: GUI 冒烟测试（47 项断言 + 截图存档）
```

GUI 冒烟测试会启动真实界面逐项驱动全部功能，并对"画布像素格对齐"“放大镜逐格对齐”
做像素级断言，截图存档在 `dist\uitest-shots\`。

## 目录结构

```
ImageDesigner/
├── build.bat              构建脚本（csc，纯 ASCII；/win32icon 嵌入应用图标）
├── app.manifest           DPI 感知 + Win7~Win11 兼容声明
├── assets/icon.ico        应用图标（放大镜+像素色块，7 帧 16~256px）
├── tools/IconGen.cs       图标生成器源码（GDI+ 绘制 + ICO 编码，可重新生成）
├── src/
│   ├── Program.cs         入口（--selftest/--uitest 分发、全局异常兜底）
│   ├── Core/              ImageOps（泛洪/自动裁剪/安全保存等）、ColorMath、UndoManager、
│   │                      AppSettings、SelfTest（与 UI 无关，可独立验证）
│   └── Ui/                MainForm、CanvasControl、MagnifierControl、MultiPointColorDialog、
│                          BatchProcessDialog、BatchRenameDialog、NewImageDialog、HelpForm、
│                          UiTestRunner（GUI 冒烟测试）
└── dist/                  构建产物（exe、uitest-shots 截图）
```
