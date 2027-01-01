# Crosshair Overlay 1.1.0

[![License: MITNC-1.1](https://img.shields.io/badge/License-MITNC--1.1-red.svg)](https://github.com/the-shop/mitnc/blob/v1.1/LICENSE)

轻量级 Windows 桌面准心覆盖层，面向《使命召唤：现代战争 4》《战地 6》《严阵以待（RON）》《战术小队（Squad）》等**无边框全屏 / 窗口化全屏**游戏。

**技术栈：C# 12 · .NET 8 · WPF（设置界面与透明覆盖层）· WinForms `NotifyIcon`（仅托盘图标/菜单）· GDI+（物理像素级准心栅格化）· Win32 P/Invoke。**
不注入进程、不安装全局鼠标钩子、不加载驱动；只使用 `SetWindowDisplayAffinity`、`RegisterHotKey`、`GetAsyncKeyState`、`BitBlt` 等常规 Win32 API。

![内置三款矢量准心](docs/presets-preview.png)

![设置窗口](docs/settings-window.png)

> 当前版本默认热键：`Alt+Shift+Home` 显示/隐藏准心，`Alt+Shift+PageDown` 循环切换预设。
> **v1.1.0 对齐修复：** 三款内置矢量统一为 **128×128 偶数基准画布、几何中心精确锚定 (64.0, 64.0)**；经典款中心点改为 **Ø2px**。X/Y 偏移改为浮点 `double`，按钮/方向键默认 **0.5px** 步进，支持 `0.5`、`-1.5` 等小数，范围 `-300.0 ~ +300.0`；小数部分不再丢弃，而是作为亚像素相位进入 GDI+ 栅格化 / PNG 双线性位移。
> 发布包：`CrosshairOverlay-1.1.0-win-x64`（自包含单文件，免装运行时）；`CrosshairOverlay-1.1.0-framework-dependent-win-x64`（极小单文件，需要 .NET 8 Desktop Runtime x64）。

---

## 1. 快速开始

1. 将 `CrosshairOverlay.exe` 放到**可写目录**（例如 `D:\Tools\CrosshairOverlay\`），不要放在 `C:\Program Files` 下——`config.json` 与导入的 PNG（`Assets\`）都写在 exe 同目录。
2. 双击运行：不弹设置窗口，右下角出现托盘图标，主显示器物理中心出现预设 1 的荧光青准心。
3. **双击托盘图标**打开设置；**右键托盘图标**打开快捷菜单。
4. 设置窗口右上角 `×`、`Alt+F4` 或“隐藏到托盘”都只会隐藏设置窗口，不会退出准心。要退出请用托盘右键“退出程序”或设置窗口左下角“退出程序”。
5. 再次双击 exe 不会产生第二个实例；第二个进程会通知已运行的实例并弹开它的设置窗口，然后自己退出。

默认预设：

| # | 名称 | 款式 | 默认主色 | 默认右键开镜隐藏 |
|---|---|---|---|---|
| 1 | `预设1: COD/BF6 经典带点十字` | 经典带点十字 | 荧光青 `#00FFFF` | 禁用 |
| 2 | `预设2: 冲锋/霰弹圆环点` | 圆环中心点 | 荧光青 `#00FFFF` | 禁用 |
| 3 | `预设3: Squad/RON 战术人字翼` | 战术人字翼 | 亮黄 `#FFE600` | **按住右键隐藏** |

> `Alt+Shift` 恰好也是部分 Windows 输入法的语言切换热键。若按下热键时输入法跟着切换或热键不触发，可在“Windows 设置 → 时间和语言 → 输入 → 高级键盘设置 → 输入语言热键”里关闭 `Alt+Shift`，或在本程序设置窗口里改成其它组合键（如 `Ctrl+Alt+Home`）。

---

## 2. 功能清单

### 2.1 任务栏托盘

- 单实例（命名 `EventWaitHandle` 同时充当单实例令牌和“第二实例唤出设置”的 IPC）；支持从资源管理器、开始菜单、快捷方式多次启动。
- **双击**托盘图标 → 打开设置窗口；**右键** → 快捷菜单。
- 快捷菜单：
  - 显示 / 隐藏准心（带勾选状态）
  - 快速切换预设（内置 + 所有自定义预设，当前项带勾选）
  - 快速切换准心颜色（荧光青 / 纯黑 / 纯白 / 亮黄，带色块和勾选；PNG 预设下提示保留原色）
  - 防截屏与录屏隐藏（勾选切换）
  - 右键开镜隐藏子菜单（禁用 / 按住右键隐藏 / 点击右键切换）
  - 颜色可见性子菜单（原色 / 逐像素反色 / 智能亮度黑白切换）
  - 打开设置面板 / 退出程序
- 托盘图标在运行时用 GDI+ 动态绘制成带深色徽章的准心；DPI 缩放由系统托盘处理。

### 2.2 图形化设置窗口

紧凑的 944×836 深色面板（小屏自动限制高度并滚动）：

- 预设管理栏：下拉选择、`新建`（复制当前准心外观另存为自定义预设）、`重命名`、`删除`（仅自定义预设可删）、自动保存提示。
- 三款内置矢量款式卡片（带实时渲染的小预览），点击即把当前预设切换为该款式。
- 主色：荧光青 / 纯黑 / 纯白 / 亮黄四个色块按钮 + “自定义…”（系统调色板 `ColorDialog`，可调任意 RGB）。选择 PNG 时这些按钮禁用并说明“保留原色”。
- `导入透明 PNG…`：文件对话框只接受 `.png`；校验 PNG 签名/解码/尺寸后，复制到 `Assets\custom-<随机>.png` 并**自动新建并选中一个自定义预设**；原文件可以随后移动或删除。
- **灰白棋盘格预览框**：直接显示由同一套 `ArtworkRenderer` 生成的当前准心像素、棋盘格透底、当前不透明度，以及像素尺寸/缩放信息。
- X / Y 偏移：`−/+` 按钮、浮点数字输入框、`← → ↑ ↓` 四个 **0.5px** 步进按钮、归零；数值范围 `−300.0 ~ +300.0` 物理像素，**向上/向左为负**。输入支持 `0.5`、`-1.5`、`0.25` 等小数（存储精度 0.001px）。
- 数字框内：`←/→` 调 X，`↑/↓` 调 Y，每次 **0.5px**；`Enter` 提交，`Esc` 撤销未提交文字。焦点不在滑动条/下拉框/单选框/数字框时，窗口内方向键同样每次 0.5px 微调；Shift 不改变步进。界面输入框与提示均标明 0.5px。
- 缩放滑块 `20% ~ 300%`，透明度滑块 `10% ~ 100%`，带数值显示。
- 功能模式：右键开镜隐藏三选一；颜色可见性三选一；防截屏与录屏隐藏开关（带“已开启/未开启/需要 Win10 2004+”状态）。
- 全局热键：点击热键框直接按组合键（支持 Ctrl / Alt / Shift；Win 组合多数被系统保留，能否注册取决于系统），`Esc` 清除为“未设置”，`Tab` 离开输入框；`应用热键` 后原子校验并立即注册。两个动作不允许相同组合。
- 设置窗口本身**不调用** `SetWindowDisplayAffinity`，可以被正常截图；防截屏只施加在准心覆盖层 HWND 上。

### 2.3 配置与预设持久化

- 所有配置写入 exe 同目录的 `config.json`（UTF-8、无 BOM、中文不转义、枚举写为可读字符串、camelCase、缩进）；改动后 450 ms 防抖自动保存，`保存设置` 立即原子写入（先写 `config.json.tmp` 再替换）。
- 损坏的 JSON 会备份为 `config.corrupt-<时间>-<随机>.json` 并恢复默认配置；字段缺失/越界/重复 ID/缺少内置预设/PNG 文件丢失等会在加载时自动修复。
- **预设保存的字段**：名称、款式（`Classic` / `Ring` / `Chevron` / `Png`）、PNG 相对路径、主色、X/Y 浮点偏移、缩放、透明度、右键开镜模式。
- **全局字段**：显示状态、当前预设 ID、防截屏开关、颜色可见性模式、两个全局热键。
- 最多 40 个预设，名称 1~80 字符且不区分大小写唯一；内置预设始终存在、不可删除（但可重命名和改外观）；最多保留 40 个预设是为了菜单可用性。
- `Assets\` 里的 PNG 在删除预设后不自动删除（避免误删共享文件）；可手动清理不再引用的文件。

`config.json` 片段示例：

```json
{
  "version": 1,
  "visible": true,
  "selectedPresetId": "builtin-classic",
  "captureProtection": false,
  "colorMode": "Original",
  "hotkeys": {
    "toggleOverlay": { "modifiers": "Alt, Shift", "key": 36 },
    "cyclePreset": { "modifiers": "Alt, Shift", "key": 34 }
  },
  "presets": [
    {
      "id": "builtin-classic",
      "name": "预设1: COD/BF6 经典带点十字",
      "source": "Classic",
      "imagePath": "",
      "primaryColor": "#00FFFF",
      "offsetX": 0.5,
      "offsetY": -1.5,
      "scalePercent": 100,
      "opacityPercent": 100,
      "adsMode": "Disabled"
    }
  ]
}
```

`key` 是 Win32 虚拟键码（`36 = 0x24 = Home`，`34 = 0x22 = PageDown`）。`modifiers` 是 `Alt` / `Control` / `Shift` / `Windows` 的逗号组合或 `"None"`。`adsMode`：`Disabled` / `Hold` / `Toggle`。`colorMode`：`Original` / `Invert` / `Smart`。
`offsetX` / `offsetY` 是浮点数（示例中的 `0.5`、`-1.5`；默认 `0.0`），支持 0.5px 步进与小数输入；旧版 `config.json` 里的整数偏移可直接读取。

---

## 3. 内置矢量准心规格与亚像素对齐

所有尺寸均为 **100% 缩放下的物理像素**，与 Windows 显示缩放（100% / 125% / 150% / …）无关。着色由 GDI+ 抗锯齿栅格化到 32bpp 位图，再由 WPF 以 **1 图像像素 = 1 物理像素** 的 Pbgra32 `WriteableBitmap` 贴到屏幕；不使用 DIP 模糊缩放。`app.manifest` 声明 `PerMonitorV2`，窗口位置和尺寸最终由 `SetWindowPos` 的物理像素参数决定。

### 3.1 偶数对称画布基准

- 三款内置矢量统一使用 `ArtworkRenderer.BaseCanvasSize = 128`、`BaseCenter = (64.0f, 64.0f)`。坐标约定：物理像素 `i` 覆盖连续坐标 `[i, i+1)`，因此偶数宽度的屏幕中心（如 2560 → x=1280.0、1600 → y=800.0）落在像素交界线上；`(64.0, 64.0)` 就是 128×128 偶数画布的正中心交界线。
- 100% 时三款矢量都输出 **128×128 位图，锚点 (64, 64)**；不再有 44×44/40×40/46×46 之类的紧贴式奇数/小尺寸缓冲，也不再有旧版经典款 Ø3 圆点为了抗锯齿而单独偏移 0.5px 的“奇偶混用”。所有中心线、圆环、圆点、人字翼尖都以同一个 `(64,64)` 为对称基准。
- 规格里的跨度/直径/线宽仍指**主体几何**；强制 1px 外描边在主体外侧额外增加。线宽 2px 的十字/横线在整数相位下恰好覆盖中心界线两侧各 1 像素；圆点采用偶数直径（经典 Ø2、圆环 Ø4），其主体轮廓关于 `(64,64)` 精确对称。
- 128×128 是**最小基准画布**。绝大多数缩放（20%～约 290%）下三款都保持 128×128；当放大后 ± 外描边 + 亚像素相位的范围超过 64px 半宽时，画布按“每边增加整数个像素、总尺寸保持偶数”的方式对称扩展（例如 300% 人字翼为 134×134、锚点 (67,67)；带 0.5 相位时为 136×136、锚点 (68,68)）。逻辑几何中心 `(64,64)` 始终映射到 `锚点 + 相位`，绝非简单裁切。
- PNG 预设使用同样的偶数画布/锚点模型：画布为 `max(128, 偶数向上取整(缩放后图像尺寸 + 2px 透明保护边))`，100% 时小于 126px 的 PNG 也放在 128×128 画布中心 (64,64)；更大的 PNG 才对称扩大（如 200×100 的 PNG 放到 300% → 目标 600×300 → 画布 602×302、锚点 (301,151)）。透明保护边保证 0.5px 相位平移不会在窗口边缘被裁掉。

| 款式 | 主体几何（100% 物理像素） | 1px 外描边后的可见轮廓 | 100% 输出位图 |
|---|---|---|---|
| 经典带点十字 `Classic` | 中心实心圆点 **Ø2**；四向线宽 2；中心留空半径 6；单边线长 14；跨度 40×40 | 42×42（轴臂外扩 1px、圆点轮廓 Ø4） | **128×128**，锚点 (64,64) |
| 圆环中心点 `Ring` | 中心实心圆点 Ø4；完整正圆环外径 36、线宽 2（半径 16~18） | 同心环半径 15~19（外径 38）+ 圆点外径 6 | **128×128**，锚点 (64,64) |
| 战术人字翼 `Chevron` | 90° 尖角 `^`，外尖端在局部 (0,0)；单边中心线斜长 7px、线宽 2、斜接（miter）；两侧水平短横线各留空 10、向外延伸 11、总跨度 42、线宽 2 | 斜臂加粗到 4px；横线外扩 1px（跨度 44×高 4） | **128×128**，锚点 (64,64) |

### 3.2 0.5px 浮点偏移模型（核心修复）

配置字段 `offsetX` / `offsetY` 现为 JSON 浮点数，C# 为 `double`（精度 0.001px，NaN/Infinity 归一为 0，范围 `-300.0 ~ +300.0`）。由于 Win32 顶层窗口的 `SetWindowPos` 只能落在整数物理像素，`SubpixelOffset.Split()` 把每个偏移精确拆成两部分：

```
offset = integerShift + phase
integerShift = floor(offset)          // HWND 实际移动的整数物理像素
phase        = offset - floor(offset) // [0,1) 的亚像素相位，交给位图内部绘制
windowLeft   = monitorCentre + integerShift - anchor
绘制中心     = anchor + phase          // 位图内部
视觉中心     = windowLeft + anchor + phase = monitorCentre + offset
```

- `+0.5px`：窗口不动（shift 0），位图内部把整个准心向右下绘制 0.5px（phase 0.5）。
- `-1.5px`：取 `floor(-1.5) = -2` 而不是向零截断的 -1；窗口先移 -2px，位图内部再 +0.5px，最终精确落在 -1.5px。
- X、Y 两个相位独立传递：只调 X 时，水平方向发生半像素分配，垂直方向的整像素行覆盖完全不变；只调 Y 同理。跨过整数边界（如 0.5 → 1.0）时窗口移动 1px，同时相位从 0.5 回到 0，视觉上连续、不会出现 1px 跳变。
- **内置矢量**：`ArtworkRenderer` 把 `anchor + phase` 作为几何中心直接传入 GDI+（`SmoothingMode.AntiAlias` + `PixelOffsetMode.Half` + `CompositingQuality.HighQuality`）。小数坐标是真实几何坐标，不是先整数对齐再平移图像：2px 轴臂在 X 相位 0.5 时，外侧像素得到约 127/255 的半覆盖、内侧保持 255，覆盖质心移动 +0.500px。`Chevron` 的斜边、圆环/圆点的曲线同样按小数坐标抗锯齿。
- **PNG**：保持“先整数目标尺寸缩放（GDI+ HighQualityBicubic），再做预乘 Alpha 的亚像素定位”。相位为 0 且目标边长为偶数时是逐像素无损拷贝；相位 0.5 时用预乘 BGRA 双线性插值把缩放后的 PNG 平移半个像素，边缘像素按覆盖面积产生半透明过渡（例如 8×8 实心 PNG 于 100% 从 x=60..67 扩展为 x=60..68，右缘像素 Alpha≈128），不会在保护边处被裁切。
- **验证值**（`CrosshairOverlay.Tests`，100% 缩放）：三款矢量相位从 (0,0) 变为 (0.5,0) 时，覆盖率加权质心 X 位移实测均为 0.499~0.501px（Y 质心变化 <0.003px）；相位 (0,0.5) 时 Y 位移 0.499~0.503px；相位 (0.5,0.5) 时两轴同时 +0.5px；总覆盖面积变化 <0.2%。偏移拆分对 `±0.5、±1.5、±2.25、±299.5、±300.0` 等用例逐一校验 “shift + phase == 原偏移” 且 “窗口中心 + 相位 == 屏幕中心 + 偏移”。
- **可输入的小数范围**：输入框接受 `0.5、-1.5、0.25、1.75` 等任意有限小数并按 0.001px 存取；0.5 的整数倍步进（按钮/方向键默认）是本次修复的精确目标。GDI+ 抗锯齿自身的覆盖率对部分几何存在约 1/4px 级量化，因此非常规小数（如 0.125）的视觉位移可能有轻微取整，不承诺优于 0.25px 的任意小数精度。

### 3.3 人字翼尖端与高 DPI 说明

**关于款式三的“尖端”：** 普通描边会把 90° 尖角的斜接向外顶出约 `1.414×线宽/2` 像素，使黄色尖角看起来高于中心。本实现把整条人字形路径下移同样的斜接量，使 **2px 主体与 4px 轮廓的外尖端都精确落在 `y = 64 + phaseY` 的中心行**，1px 描边只在斜臂的外侧/下方增厚，不会把黄色尖端顶到中心上方。两侧横线仍以中心行对称（线宽 2px 跨中心行上下各 1px）。自动化几何测试锁定：中心行以上在中心列无任何像素，首个主体/轮廓像素恰好出现在中心行（`y=64`，300% 时为 `y=67`）。

**高 DPI 与缩放：** 1px 外描边与轴线在 100% / 200% / 300% 且相位为整数时逐像素对齐；20% 等小比例、125%/175% 等非整数倍率、以及任意 0.5px 相位均由 GDI+ 抗锯齿呈现平滑的亚像素覆盖。纹理上传仍为 1 图像像素 = 1 物理像素，WPF 不做额外 DPI 缩放模糊。

**外描边颜色规则：**

- 主色为荧光青 `#00FFFF`、纯白 `#FFFFFF`、亮黄 `#FFE600` 等亮色 → 描边纯黑 `#000000`。
- 主色为纯黑 `#000000` → 描边自动变为纯白 `#FFFFFF`。
- 自定义色：采用 BT.601 灰度，亮度 `< 110` 的深色（含纯黑、深蓝、纯红等）自动配纯白描边，其余自动配纯黑描边，保证 1px 边框始终可见。

---

## 4. 颜色可见性与动态采样

“颜色可见性”是针对整个覆盖层的全局模式，由后台采样线程驱动：

| 模式 | 内置矢量 | 导入的 PNG |
|---|---|---|
| `原色 Original` | 主体 = 当前主色，1px 外描边 = 上述对比色 | 原样显示 PNG 的 RGBA |
| `逐像素反色 Invert` | 主体每个像素 = `255 − 底层背景 RGB`（逐通道）；外描边仍用当前主色的对比色，保持轮廓可读 | 每个非透明像素的 RGB = `255 − 底层背景 RGB`，保留 PNG 的 Alpha；不额外加描边 |
| `智能亮度黑白切换 Smart` | 背景平均灰度 `L > 135` → 主体纯黑 + 1px 纯白描边；`L ≤ 135` → 恢复“原色”（当前主色 + 自动对比描边） | `L > 135` → 黑色剪影（保留 Alpha）；`L ≤ 135` → 原 PNG |

实现细节：

- 采样频率约 30 FPS（33 ms 周期，独立的 `CrosshairOverlay` 后台线程，优先级 BelowNormal）。
- 采样位置是准心中心所在屏幕点周围的 **48×48 物理像素**；准心被 X/Y 偏移后采样中心随准心移动，靠近屏幕边缘时把 48×48 方框夹在显示器内。偏移后准心在 48×48 采样区之外的像素，逐像素反色用最近的边缘采样像素（clamp）延伸，不会越界。
- 灰度 `L = 0.299R + 0.587G + 0.114B`；阈值是**严格大于 135** 才切到亮背景黑准心（135 本身仍为暗背景分支）。
- 屏幕读取：`BitBlt(..., SRCCOPY)`，**故意不加 `CAPTUREBLT`**；采样线程自己持有持久化的 GDI 48×48 内存位图，每帧只做一次 BitBlt + GetDIBits。
- **防截屏关闭时**：用当前准心位图的覆盖率（内置款=轮廓覆盖率，PNG=Alpha）在 48×48 内标出被准心覆盖的像素；计算平均灰度时**只使用未被覆盖的干净像素**；逐像素反色前，先用多源 BFS 把被覆盖像素替换成最近的干净邻居颜色（inpaint），所以不会“采样到自己的颜色”而 25~30 FPS 闪烁。若某个大 PNG 把 48×48 中心几乎全部遮住（干净像素 < 64），则自动改采**覆盖层窗口外侧相邻的 48×48 干净区域**（依次尝试右/左/下/上，出界则跳过）作为回退。
- **防截屏开启时**：`WDA_EXCLUDEFROMCAPTURE` 已让覆盖层从屏幕捕获中消失，直接信任 48×48 原始采样（反色也能准确取到准心正下方的背景），无需 inpainting。
- 原色模式下采样线程空闲（`SetJob(null)` 等待）；ADS 隐藏或主开关隐藏时也停止采样；恢复显示后重新开始。
- 采样帧通过“单槽合并”投递到 UI 线程：UI 忙时丢弃旧帧而不是积压；每次配置变化都递增 generation，过期帧被丢弃。

---

## 5. 防截屏、置顶穿透与 ADS

### 5.1 防截屏与录屏隐藏

- 准心窗口是 WPF `WindowStyle=None` + `AllowsTransparency=True` 的**逐像素透明分层窗口**（由 WPF 创建 `WS_EX_LAYERED` HWND；不是 DirectX SwapChain，也不是全屏色键窗口）。
- 窗口首次 `Show()` 且 HWND 有效后，只对这个覆盖层 HWND 调用：
  - 开启：`SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE /* 0x00000011 */)`
  - 关闭：`SetWindowDisplayAffinity(hwnd, WDA_NONE /* 0x00000000 */)`
- 调用后立即 `GetWindowDisplayAffinity` **回读校验**；失败（例如低版本 Windows 或不支持的合成环境）时不会留下半开状态，也不会隐藏/变黑窗口：程序恢复关闭状态并给出托盘提示。开启成功后覆盖层仍正常显示，只是捕获 API 看不到它。
- 仅覆盖层 HWND 被排除；设置窗口（WPF 的另一个普通 HWND）不调用该 API，可正常被系统截图/OBS 捕获。
- 需要 **Windows 10 版本 2004（Build 19041）或更高**，Windows 11 全部支持。更低版本可运行，但“防截屏与录屏隐藏”开关会被禁用/报“不支持”，不会导致准心消失。
- 实测（Windows 11，2560×1600 @150%）：用带 `CAPTUREBLT` 的 `BitBlt`（会把普通分层窗口也拍进去）对真实 `OverlayWindow` 截图——`WDA_NONE` 时中心 48×48 命中 114 个青色准心像素（v1.1 偶数画布/Ø2 圆点）；开启 `WDA_EXCLUDEFROMCAPTURE` 后同一区域青色命中为 0，同时 `IsWindowVisible(hwnd)=true`、窗口矩形不变。见 [docs/wda-evidence.png](docs/wda-evidence.png)。
- **不做任何保证的例外**：某些相机拍摄屏幕、HDMI 采集卡、部分反作弊/反录屏驱动、游戏自带的“反截图”可能绕过或与 WDA 无关；WDA 只影响遵守 Windows 捕获排除的 API（Win+Shift+S、PrtSc、OBS 的 Windows Graphics Capture/BitBlt、NVIDIA ShadowPlay 的常规捕获等）。

![WDA 实测对比](docs/wda-evidence.png)

### 5.2 置顶、穿透与动态守护

覆盖层窗口扩展样式（`GWL_EXSTYLE`）强制包含：

`WS_EX_TOPMOST`（WPF `Topmost=True` 并由 `SetWindowPos(HWND_TOPMOST)` 维持）`| WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`

- `WS_EX_TRANSPARENT + WS_EX_LAYERED`：鼠标点击/移动完全穿过准心，不影响游戏输入。
- `WS_EX_NOACTIVATE` + `ShowActivated=False` + `WS_EX_TOOLWINDOW`：不抢焦点、不进入 Alt+Tab、不占任务栏按钮。
- 窗口的 `Image.IsHitTestVisible=False`、`Focusable=False`，Window 本身 `Focusable=False`；鼠标命中测试即使想命中也会穿透。
- **后台每 1500 ms** 的守护定时器把任务投递到 UI 线程，在覆盖层有效显示时调用 `SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOOWNERZORDER|SWP_NOSENDCHANGING)`，只巩固 Z 序，不移动、不激活。同一守护还比较主显示器边界/有效 DPI，检测到分辨率、主屏或 DPI 变化时重新计算位置（另有 `WM_DISPLAYCHANGE` / `WM_DPICHANGED` 的即时重排）。
- 严格静态分层、无注入、无 `SetWindowsHookEx`、无驱动；不会读写游戏进程内存。

### 5.3 右键开镜隐藏（ADS）

- 独立的后台 `System.Threading.Timer` 每 **12 ms** 轮询一次 `GetAsyncKeyState(VK_RBUTTON) & 0x8000`；启动时调用一次 `timeBeginPeriod(1)` 提高系统定时器分辨率（退出时 `timeEndPeriod(1)` 还原），不使用全局鼠标钩子。
- 模式（每个预设独立保存）：
  - `禁用`：不影响显示。
  - `按住右键隐藏`：右键按住期间隐藏准心；松开恢复。
  - `点击右键切换`：检测到右键**按下沿**时在隐藏/显示间切换，保持按住不重复翻转；松开保持状态。
- 状态机 `AdsStateMachine` 与计时代码分离，可单元测试。切换模式/预设会清除临时隐藏状态并把当前右键按下状态作为基线（切入“按住隐藏”时若正按着右键则立刻隐藏；切入“点击切换”时正按着不会误当新点击）。
- **注意**：按需求只轮询全局 `VK_RBUTTON`，不判断前台窗口。因此“按住/切换”生效时，你在桌面、设置窗口或其它程序里点右键也可能让准心临时隐藏——这是 12 ms 轮询方案的固有取舍，不使用钩子就无法同时做到进程级过滤。若觉得干扰，可把对应预设设为“禁用”。
- 预设 3（`预设3: Squad/RON 战术人字翼`）默认 `按住右键隐藏`。

### 5.4 全局热键

- 通过**消息专用窗口**（`HWND_MESSAGE` 的 `HwndSource`）调用 `RegisterHotKey`，带 `MOD_NOREPEAT`；与覆盖层窗口是否可见无关，即使启动时 `visible=false` 也有效。
- 默认：`Alt+Shift+Home`（显示/隐藏主开关）、`Alt+Shift+PageDown`（循环切换预设）。可在设置窗口录制任意 `Ctrl/Alt/Shift/Win + 非修饰键` 组合；`Esc` 清除。
- 应用新热键是原子操作：先注销旧对，再注册新对；任一失败（如被其它程序占用）会恢复旧热键、不修改配置，并在设置窗口显示 Win32 错误码与原因。
- `WM_HOTKEY` 到达后：`Home` 动作切换主开关（若正被 ADS 隐藏，松开右键后按当前主开关显示/隐藏）；`PageDown` 动作按预设列表顺序循环并应用该预设的外观和 ADS 模式。

---

## 6. 技术兼容性说明（WPF 透明窗口 + WDA）

1. **为什么不会一开防截屏就变黑/消失**：本程序不使用 `WDA_MONITOR`（那个模式才会把窗口在截图中替换为黑块，且在各版本表现不同）。只使用 `WDA_EXCLUDEFROMCAPTURE`：它对**显示路径**无影响，只改变捕获路径。窗口绘制是 WPF 的分层窗口软件合成路径（`AllowsTransparency`），不是把 D3D 交换链直接绑到 HWND 上再被 DWM 重定向；因此不会出现部分游戏覆盖层/Electron 透明窗与 WDA 组合时的黑屏问题。开启、关闭后都做回读校验并保持原几何与可见性。
2. **调用时机**：`SetWindowDisplayAffinity` 要求顶层窗口已有有效 HWND，所以在 `Show()` 后调用；隐藏/反隐藏、显隐主开关、切换 ADS 后重新显示时都会再次施加当前有效的 affinity；`Disable` 也通过同一个 API 明确恢复 `WDA_NONE`。
3. **物理像素 + 亚像素定位**：应用清单声明 `PerMonitorV2`；覆盖层位图按目标缩放比例在物理像素域栅格化。设浮点偏移 `offset = floor(offset) + phase`：窗口左上角 = 主显示器 `rcMonitor` 中心 + `floor(offset)` − 位图锚点（全部是整数物理像素，交给 `SetWindowPos`）；小数 `phase ∈ [0,1)` 交给位图内部，使绘制中心位于 `锚点 + phase`。这样视觉中心 = 屏幕中心 + `offset`，且不依赖 `SetWindowPos` 支持小数（它不支持）。`GetDpiForMonitor`/`GetDpiForSystem` 取得的有效 DPI 只用于把位图映射到 WPF 的 DIP 尺寸以及窗口预布局；最终位置和尺寸由 `SetWindowPos` 的物理像素参数决定。本机 150% DPI（144 DPI）实测：经典款 100% 的 128×128 位图窗口矩形为 128×128 物理像素，中心精确落在 (1280,800)；请求偏移 `(30.5,-20.5)` 时窗口整数中心移到 `(1310,779)`（+30、−21），内部相位为 `(0.5,0.5)`，视觉中心精确落在 `(1310.5,779.5)`，与整数 DPI 缩放无关。
4. **多显示器**：默认按主显示器（`MONITOR_DEFAULTTOPRIMARY` 的 `rcMonitor`，包含任务栏区域）的物理中心定位，不支持在设置里选择副屏；全屏游戏在主屏时行为正确。
5. **WPF/.NET 支持范围**：.NET 8 支持 Windows 10 1607+ / Windows 11；但 `WDA_EXCLUDEFROMCAPTURE` 仅 Windows 10 2004+ 可用。程序在旧系统上仍可运行，只有防截屏开关会提示不支持。
6. **全屏独占**：真正独占全屏（Exclusive Fullscreen，游戏独占 DXGI 输出）通常会盖住所有 topmost 窗口。本程序面向无边框全屏/窗口化全屏；独占全屏需要游戏改为无边框窗口模式。这是 Windows 合成器行为，不是缺陷，也不通过注入/驱动绕过。
7. **反作弊与游戏条款**：本程序只使用普通桌面窗口 API，不读写游戏内存、不注入、不模拟输入。但任何外部覆盖层是否被某游戏的反作弊或服务条款允许，由游戏/发行商决定；使用前请自行确认对应游戏政策，风险自担。

---

## 7. 编译、运行与打包

### 7.1 环境

- Windows 10 2004+ 或 Windows 11，x64。
- **.NET 8 SDK**（含 WindowsDesktop 工作负载；官方 “.NET SDK x64” 安装包即可）。验证用 SDK：`8.0.428`。
- 运行时目标：`net8.0-windows`；启用 WPF + WinForms（仅托盘）两个桌面框架引用；未使用任何 NuGet 第三方包。

### 7.2 调试构建与运行

在项目目录（`CrosshairOverlay.csproj` 所在处）执行：

```powershell
dotnet build .\CrosshairOverlay.csproj -c Release
dotnet run   --project .\CrosshairOverlay.csproj -c Release
```

或：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\build.ps1 -Configuration Release
```

构建产物在 `bin\Release\net8.0-windows\`。直接运行该目录里的 `CrosshairOverlay.exe` 需要机器已安装 .NET 8 Desktop Runtime x64。

### 7.3 发布 A：自包含单文件（推荐给最终用户；免安装运行时）

```powershell
dotnet publish .\CrosshairOverlay.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None -p:DebugSymbols=false `
  -o .\dist\CrosshairOverlay-win-x64
```

或脚本：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\publish.ps1 -Mode self-contained -Runtime win-x64 -Output .\dist\CrosshairOverlay-win-x64
```

输出只有一个约 **68.5 MiB** 的 `CrosshairOverlay.exe`（v1.1.0 本机实测 71,814,426 字节）。.NET 单文件自解压会在首次运行时把原生库（WPF 的 `wpfgfx_cor3.dll` 等）解到 `%TEMP%\.net\CrosshairOverlay\<hash>\`，这是 .NET 8 单文件自包含的官方行为；因此 `%TEMP%` 必须可写。若企业环境限制了默认临时目录，可设置环境变量 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 指向可写目录后再运行。

> 本交付中 `dist\CrosshairOverlay-1.1.0-win-x64\CrosshairOverlay.exe` 就是该产物。

### 7.4 发布 B：框架依赖单文件（极小体积；需 .NET 8 Desktop Runtime x64）

```powershell
dotnet publish .\CrosshairOverlay.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\dist\CrosshairOverlay-framework-dependent-win-x64
```

或：

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\publish.ps1 -Mode framework-dependent -Runtime win-x64 -Output .\dist\CrosshairOverlay-framework-dependent-win-x64
```

输出只有一个约 **407 KiB** 的 `CrosshairOverlay.exe`（v1.1.0 实测 416,394 字节），无需解压原生库；目标电脑必须先安装 [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)。如果目标机没有运行时，启动时会出现 .NET 的安装提示窗口。两种发布的程序代码、功能完全相同。

`tools\publish.ps1` 还接受 `-Runtime win-arm64`（未在本机 arm64 上验证）。本交付只提供并验证了 `win-x64` 预编译包。

### 7.5 单文件“双击即用”的放置注意

- 把 exe 放到你有写权限的普通文件夹；第一次运行会在旁边生成 `config.json` 和按需生成 `Assets\`。
- 自包含版启动时的一次性解压如果遇到 “Failed to determine location for extracting embedded files”，请设置 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 或改用框架依赖版/多文件发布（`-p:PublishSingleFile=false`）。这是环境权限问题，不是准心逻辑崩溃。

---

## 8. 自动化验证与实测记录

仓库自带三套不依赖第三方测试框架的可执行验证程序，位于 `tests\`，随主工程一起编译（主工程打包时排除 `tests\**`）。

### 8.1 核心测试（14 组，全部通过）

```powershell
dotnet run --project .\tests\CrosshairOverlay.Tests\CrosshairOverlay.Tests.csproj -c Release -- .\artifacts\test-run
```

覆盖：

- 默认配置的 3 个预设名称/颜色/ADS 默认值；新默认热键 `Alt+Shift+Home` / `Alt+Shift+PageDown`。
- `Normalize`：缺失/重复 ID、浮点偏移的 ±300 截断/0.001px 取整/NaN/Infinity 归零、越界缩放/透明度、无效颜色、无效枚举、缺失 PNG、缺失内置预设、冲突热键、重命名保留、`builtin-*` 伪造 ID 等。
- JSON 保存/加载往返：中文预设名不转义、camelCase、字符串枚举、浮点偏移（`-37.5`、`48.25`）、`"Alt, Shift"` 修饰键、临时文件不残留。
- 损坏/空/部分 JSON 的备份与恢复。
- PNG 导入：签名、解码、扩展名、大小上限 1024、复制到 `Assets\`、路径遍历拒绝、相对/绝对路径拒绝、非对称像素不翻转、半透明 Alpha 保留；100% 时在 128px 偶数画布中逐像素无偏居中；0.5 相位时预乘双线性半像素扩展（8px 实心 PNG → x=60..68）；大 PNG 的偶数画布对称增长（200×100 @300% → 602×302 锚点 301,151）；PNG 原色/智能黑剪影/反色行为。
- 三款矢量在 100% 的逐像素几何：**统一 128×128 画布、锚点 (64,64)**；轴线/横线关于中心界线对称、像素长度、中心留空、圆环半径、**经典款 Ø2 圆点 / 圆环 Ø4 圆点**、人字翼尖端起始于中心行、1px 轮廓覆盖率、安全透明边框等；20%/200%/300% 缩放时的画布策略（300% 人字翼 134×134、锚点 67,67）与 0.5 相位下的无裁切（136×136）。
- 亚像素对齐：三款矢量在 X/Y 相位 `(0.5,0)`、`(0,0.5)`、`(0.5,0.5)` 下的覆盖率加权质心位移（+0.5px ±0.03px，另一轴不变）；经典款轴臂在 X/Y 相位 0.5 下的 127/255 半覆盖与未受影响的另一轴；`SubpixelOffset.Split` 对 `±0.5、±1.5、±2.25、±299.5、±300.0` 等用例验证 `shift+phase==offset`、`windowLeft+anchor+phase==monitorCentre+offset`，以及 `Normalize` 的钳制/取整/NaN 行为。
- 原色/智能亮背景合成的 BGRA 逐通道校验；纯黑主色→纯白描边；青/白/亮黄→纯黑描边；圆环内外描边。
- 逐像素反色与每像素背景的对应关系、PNG 反色保留 Alpha、大比例下越界 clamp。
- 48×48 采样数学：BT.601 灰度、阈值 135 严格大于、覆盖率掩码、干净像素均值、多源 BFS 最近邻填充、全遮挡判无效、边缘 clamp。
- ADS 状态机全部分支（禁用/按住/点击、模式切换、按住时切入切换不误触发、按住时切入 Hold 立即隐藏）。
- 热键格式化（Home、PageDown、Ctrl+Alt+Shift+P、F12、小键盘等）。
- 主显示器边界与有效 DPI（本机 2560×1600，144 DPI）。

最近一次输出：`PASSED 14, FAILED 0`。

### 8.2 设置窗口离屏 UI 快照（不创建可见 HWND）

```powershell
dotnet run --project .\tests\UiSnapshot\UiSnapshot.csproj -c Release -- .\artifacts\ui
```

把真实 `SettingsWindow` 的 XAML 可视树从窗口中取出，在内存里 `Measure/Arrange/RenderTargetBitmap`，输出三张 944×836 的 PNG：默认状态、预设 3 + 150% + 智能亮度 + 防截屏待生效状态、PNG 自定义预设 + 反色状态。用于检查真实样式、模板、棋盘格预览和列宽。当前仓库的 [docs/settings-window.png](docs/settings-window.png) 与 [docs/settings-window-chevron.png](docs/settings-window-chevron.png) 就来自该测试。

### 8.3 运行时冒烟测试（真实 HWND / WDA / 热键 / 采样线程）

```powershell
dotnet run --project .\tests\RuntimeSmoke\RuntimeSmoke.csproj -c Release -- .\artifacts\runtime-smoke
```

本机实测（Windows 11，2560×1600，显示缩放 150%，DPI 144）：

- `OverlayWindow` HWND 创建成功；`IsWindowVisible=true`；扩展样式 `0x080800A8` 含 `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`。
- 窗口矩形 `1216,736 128×128`：等于 100% 经典款的偶数画布物理尺寸，中心 `(1280,800)` 精确对齐主屏物理中心（尽管系统 DPI 为 144）。
- `RegisterHotKey` 成功注册 `Alt+Shift+Home` / `Alt+Shift+PageDown`；向消息专用窗口投递 `WM_HOTKEY` 后当前预设在约 180 ms 内由 1 切到 2，证明热键消息路径可用。
- `WDA_NONE`：带 `CAPTUREBLT` 的捕获在中心 48×48 找到 **114 个青色命中像素**（Ø2 圆点比旧版 Ø3 少 3 个）；开启 `WDA_EXCLUDEFROMCAPTURE` 并回读为 `0x11` 后，同一区域 **青色命中为 0**，而 `IsWindowVisible` 仍为 true、窗口几何不变；关闭后回读恢复 `0x00`。
- `Invert` 模式 550 ms 内实际应用 **17 帧**（约 31 FPS）；`Smart` 模式在 450 ms 内完成了亮/暗状态变化并应用帧。采样线程/定时器/单槽投递真实工作。
- **0.5px 浮点偏移实测**：请求 `(30.5,−20.5)` 后 HWND 整数中心变为 `(1310,779)`（即屏幕中心 +30/−21），`RenderPhaseX=0.500`、`RenderPhaseY=0.500`，并验证 `HWND centre + render phase == (1310.5,779.5)`，精确等于屏幕中心 + 请求偏移；窗口仍为 128×128 偶数画布。再请求 `(-1.5,+2.0)`：HWND 整数中心为 `(1278,802)`（负半像素用 floor −2，而不是向零截断 −1），X 相位仍为 +0.5、Y 相位为 0，证明 X/Y 两轴独立；配置中保存浮点值 `-1.5` 与 `2.0`。隐藏/显示切换、重新显示后的 WDA 状态一致。
- 导入 PNG → 自动新建并选中预设 → 新建副本 → 重命名/重复名拒绝 → 删除自定义/拒绝删除内置 → 保存；重新配置热键时相同组合被拒绝、`Alt+Shift+Home` / `Alt+Shift+PageDown` 可成功设置并写盘。

> `RuntimeSmoke` 会创建一个真实的最上层准心约 3 秒，再正常关闭。它尝试在私有 Win32 桌面上运行；若当前会话不允许创建私有桌面，会在当前桌面短暂显示。**不要在不希望出现准心的游戏/录屏过程中运行验证程序。**

### 8.4 真实 exe 启动 / 单实例 / 内存

对最终自包含单文件产物（约 68.5 MiB）做了真实启动（`--smoke-test` 仅用于验证，正常使用不需要）：

- 第一个实例启动后约 1.6 s 内完成托盘初始化并写出 `config.json`，退出码 0。
- 第二个实例在约 0.3 s 内退出（退出码 0），没有成为第二个准心/托盘；第一个实例仍存活，并多出一个可见的设置窗口（窗口标题 `Crosshair Overlay · 设置`），随后按 smoke 定时正常退出。第二个实例日志显示 `TryCreate: second instance, signaling existing instance`。
- `config.json` 中默认热键写入为 `"modifiers": "Alt, Shift", "key": 36/34`。
- 内存实测（同一进程，psapi `GetProcessMemoryInfo`）：
  - 启动后约 1.2 s（尚未整理空闲工作集）：工作集约 **229.5 MB**，私有提交约 **121.3 MB**。
  - 约 3.6 s（空闲工作集整理定时器触发后）：工作集降到约 **4.7 MB**，私有提交仍约 **121.8 MB**（两次运行在 1.8~4.7 MB 间波动，取决于系统回收的冷页）。
  - 第二实例唤出设置窗口后：工作集约 **123 MB**，私有提交约 **210 MB**（两次运行 207.8~209.8 MB）。
  - 说明：这是 WPF/.NET 桌面应用的典型特征——托管堆与 WPF 图形资源仍处于已提交状态（私有提交约 120 MB 是真实占用），`SetProcessWorkingSetSize(-1,-1)` 只把冷页换出以降低任务管理器“内存（工作集）”读数，不会减少提交量；不要把它误读为“总内存只要 2 MB”。关闭设置窗口后也会在约 2.6 s 后再次整理。对“常驻托盘但几乎不操作”的场景，工作集读数受益明显；若需要 10 MB 级的硬占用，应选择原生 C++ 实现，而非 WPF。

框架依赖单文件（约 407 KiB）用本机 .NET 8 运行时验证同样可启动、`--smoke-test` 退出码 0 且写出配置（需 `DOTNET_ROOT` 指向有 .NET 8 Desktop Runtime 的位置）。

### 8.5 未验证/不在保证范围

- 未在《CODMW4》《BF6》《RON》《Squad》的实际游戏进程中逐款实测覆盖层 Z 序/反作弊兼容性；Windows 的 DWM/独占全屏行为与游戏更新可能变化。本次 0.5px 对齐由栅格化掩码质心与真实 OverlayEngine 的“窗口整数中心 + 内部相位”验证，**尚未在你的《CODMW4》实机画面中与原版准心做像素级重合复测**——请用最新 1.1.0 包在游戏内确认，如有剩余偏差请提供显示器分辨率、游戏内分辨率/缩放、Windows 显示缩放和设置的 X/Y 值。
- 未在 Windows 10 实机验证；`WDA_EXCLUDEFROMCAPTURE` 在 Win10 2004+ 的 API 语义与 Win11 相同，但没有 Win10 截图实测记录。没有 Windows 10 2004 之前的截图排除方案（会明确提示不支持）。
- 未在 arm64 或其它 DPI（100%、125%、175%、200%）上做真实硬件运行验证；物理像素缩放公式与 150% 实测已覆盖核心路径。
- 未对多显示器副屏全屏、HDR、色盲模式、Windows 放大镜等组合做专门测试；程序始终按主显示器中心定位。

---

## 9. 项目结构

```
CrosshairOverlay/
├─ CrosshairOverlay.csproj       .NET 8 WPF 主工程（x64/Win32 均可构建）
├─ app.manifest                  PerMonitorV2 DPI、asInvoker、Win10/11 supportedOS
├─ App.xaml / App.xaml.cs        应用级深色主题资源、入口、OnExit 收尾
├─ AppController.cs              单实例、托盘事件、设置窗口懒加载、自动退出、空闲内存整理
├─ Models/
│  ├─ Enums.cs                   CrosshairSource / AdsMode / ColorMode / HotkeyModifiers
│  ├─ AppConfig.cs               config.json 根模型与内置预设默认值
│  ├─ PresetConfig.cs            单个预设与范围常量
│  ├─ HotkeyConfig.cs            热键模型
│  └─ ColorUtil.cs               十六进制颜色、BT.601 灰度、对比描边色、快捷色常量
├─ Overlay/
│  └─ OverlayWindow.cs           透明置顶穿透窗口、WDA、WriteableBitmap 上传、显示变化钩子
├─ Services/
│  ├─ OverlayEngine.cs           核心状态机：渲染刷新、显隐、ADS、WDA、预设、热键、定时器、采样任务
│  ├─ ArtworkRenderer.cs         128×128 偶数画布；GDI+ 抗锯齿亚像素矢量栅格化（轮廓/主体覆盖率）；PNG 缩放 + 预乘双线性相位位移；原色/智能/反色合成
│  ├─ SubpixelOffset.cs          浮点偏移拆分 integerShift=floor(offset) + phase、0.001px 归一化/范围钳制
│  ├─ DynamicSampling.cs         48×48 灰度、掩码、多源 BFS 修补、阈值、边缘 clamp
│  ├─ SamplingWorker.cs          30 FPS 采样线程、GDI 屏幕读取、后备采样区、单槽 UI 投递
│  ├─ AdsStateMachine.cs         纯逻辑右键开镜状态机
│  ├─ ConfigService.cs           加载/自动修复/原子保存、PNG 校验与复制
│  ├─ AppPaths.cs                Assets 相对路径解析与路径遍历拒绝
│  ├─ HotkeySink.cs              HWND_MESSAGE 消息专用窗口
│  ├─ HotkeyFormatter.cs         热键显示名
│  ├─ TrayIconService.cs         动态托盘图标、ContextMenuStrip 快捷菜单
│  ├─ NativeMethods.cs           Win32 P/Invoke 与显示器 DPI 查询、空闲工作集整理
│  └─ StartupTrace.cs            可选启动阶段日志（环境变量 CROSSHAIR_TRACE_FILE）
├─ Windows/
│  ├─ SettingsWindow.xaml(.cs)   紧凑图形设置面板（全部控件、热键录制、预览、预设管理）
│  └─ TextInputDialog.xaml(.cs)  新建/重命名预设的深色输入对话框
├─ Properties/app.ico            exe 图标
├─ tools/
│  ├─ build.ps1                  标准 dotnet build 包装
│  └─ publish.ps1                self-contained / framework-dependent 单文件发布包装
├─ tests/
│  ├─ CrosshairOverlay.Tests/    14 组核心逻辑/偶数画布/亚像素处理/采样/状态机测试 + 预览图生成
│  ├─ UiSnapshot/                离屏渲染设置窗口（无需可见 HWND）
│  └─ RuntimeSmoke/              真实 HWND/WDA/热键/采样线程/单实例冒烟
├─ docs/                         README 用截图与 WDA 捕获对比图
├─ LICENSE                       MIT + No Capture License (MITNC-1.1)，SPDX: LicenseRef-MITNC-1.1
└─ README.md
```

源码压缩包不包含：`bin/`、`obj/`、`artifacts/`、`dist/`、`config.json`、`Assets/`。项目目录里的 `dist/` 是单独提供的预编译交付，`artifacts/` 是本地测试产物。

---

## 10. 设计取舍与已知限制

- **WPF 而非 C++**：需求优先 C# .NET 8 WPF；设置 UI、托盘集成、XAML 模板与热键维护成本低，透明分层窗口与 WDA 已实测兼容。代价是私有提交约 120 MB；已在空闲时整理工作集，并在上文如实给出数据。若你更看重极低常驻内存，可以按同一 `ArtworkRenderer`/`AdsStateMachine`/`DynamicSampling` 逻辑移植到 C++ Win32 + `UpdateLayeredWindow`，但不在本交付范围。
- 仅主显示器定位；副屏游戏需把主显示器设为游戏屏，或自行修改 `DisplayInfo` 的目标 monitor。
- ADS 轮询是系统级右键状态，不区分前台窗口/鼠标是否在游戏内；适合无边框全屏、鼠标被游戏捕获的场景。
- **亚像素精度边界**：X/Y 偏移以 `double` 存取（0.001px 精度），0.5px 步进完全走通；“按钮/方向键默认 0.5px、输入框接受任意小数”不代表 GDI+ 对所有极小增量都能提供数学上无限精度的光栅化——抗锯齿覆盖率存在约 1/4px 的量化粒度，故极小增量（如 0.125px）的视觉位移可能被轻微取整。0.5px 及 0.5 的整数倍是本版本实测通过的对齐步进。PNG 的亚像素位移是双线性（预乘 Alpha），与矢量的 GDI+ AA 在细节观感上可能略有不同。
- 设置窗口没有最小化按钮；关闭（×）是隐藏到托盘，再次从托盘打开会重新显示。没有做“开机自启”开关（未在需求中）。
- PNG 不参与“主色/外描边”体系（保留原始像素；动态可见性三种模式仍生效）。PNG 单边上限 1024px，避免 300% 放大后超大分层表面。
- 准心覆盖层窗口等于当前偶数画布位图的物理尺寸（矢量在 100% 时为 128×128）；窗口内透明留白也完全点击穿透、不抢焦点，并随 WDA 一起从捕获中排除。PNG 很大或 300% 放大时窗口相应变大，但仍是独立的点击穿透小窗，不是全屏大窗。
- 单文件自包含首次启动依赖 `%TEMP%` 解压原生库，这是 .NET 官方行为；受限环境请用框架依赖版或多文件发布。
- 不提供自动更新、云同步、遥测或联网功能；全离线运行。

---

## 11. 许可证与使用声明

[![License: MITNC-1.1](https://img.shields.io/badge/License-MITNC--1.1-red.svg)](https://github.com/the-shop/mitnc/blob/v1.1/LICENSE)

本项目采用 **MIT + No Capture License（MITNC-1.1）**，SPDX 标识符：`LicenseRef-MITNC-1.1`。完整且未改写的许可证条款见根目录 [LICENSE](LICENSE)；其原文取自 [the-shop/mitnc v1.1](https://github.com/the-shop/mitnc/blob/v1.1/LICENSE)，仅将版权行中的版权人替换为本项目版权人 `AviatianaLyst`。

> **重要：MITNC-1.1 是 source-available（源代码可用）许可证，不是 OSI 认可的开源许可证**（GitHub 会显示为 "Other"）。`NC` 指 **No Capture**，不是 NonCommercial——普通商业使用、修改、分发与转售对非排除方仍然允许。它采用基于行为的排除条款：对“用公开作品训练通用/基础 AI 模型、却对公众封锁或降级合法科研能力，或把前沿能力 VIP 门槛化”的特定 Excluded Party，以及受其控制的抓取/训练/蒸馏等用途，不授予许可；同时明确保留文本与数据挖掘权（包括欧盟 2019/790 第 4(3) 条），仅许可给非排除方。安全港、30 天纠正恢复、终止、可分割性等以 [LICENSE](LICENSE) 原文为准。本说明不构成法律意见；如用于商业或 AI 相关场景，请自行阅读完整条款或咨询专业律师。

本项目按“现状”提供，不附带任何明示或默示担保。使用本工具即表示你理解并自行承担游戏服务条款、反作弊政策及在线对战公平性方面的责任；请勿在禁止第三方覆盖层的竞技/排位环境中使用。游戏名称/商标归各自权利人所有，本文仅作兼容性说明。
