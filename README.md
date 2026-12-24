![Artillery Crew · Public Beta 1](docs/banner.jpg)

[简体中文](#zh) · [English](#en) · [Build from source](BUILD.md) · [Release history](CHANGELOG.md)

<a id="zh"></a>

**火炮是战争之神——这一次，你就是炮手。**

- 开启炮弹跟随视角，看清每一发炮弹的落点。
- 在地图上标记炮击目标，借助标记上的准星和距离读数瞄准。
- 用键盘精细调整火炮方向和仰角，每次可微调 0.05°。
- 加入野战炮、迫击炮或自行火炮（SPG）炮组。火炮仍可用时，可在原炮位重生。
- 自由调节炮弹散布，既能集中火力精确打击，也能扩大炮火覆盖范围。

**AI 声明**　我负责模组设计并参与实机测试。代码由 AI（OpenAI Codex）编写，文案与插图也由 AI 制作。游玩时无需 AI 服务。

## 安装

**Artillery Crew · 公开测试版 1（0.7.5 RC1） · Steam 版 · Windows 64 位 · 仅限单人模式**

1. 退出游戏。在 Steam 库中右键点击 **Easy Red 2 → 管理 → 浏览本地文件**，找到 `Easy Red 2.exe` 所在的游戏目录。
2. 从 GitHub Releases 的 Assets 中下载 Windows 版模组压缩包 `ArtilleryCrew-PublicBeta1-0.7.5-rc1-win-x64.zip`。
3. **首次安装 BepInEx**　如果已有可用的 BepInEx 6 Unity IL2CPP x64，跳到第 4 步。否则从 [BepInEx 官网](https://builds.bepinex.dev/projects/bepinex_be) 下载第 794 版 `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip`。若已有其他加载器或来源不明的 `winhttp.dll`，请先检查，避免覆盖。将加载器解压到游戏目录，联网启动游戏，等主菜单出现后退出。
4. 解压模组压缩包，只把其中 `BepInEx\plugins` 下的 `ER2Artillery.dll` 复制到游戏目录的 `BepInEx\plugins` 文件夹。
5. 启动游戏，打开 **设置 → 游戏设置**，在有“视角抖动强度”的页面滑到底部。看到五个 Artillery 开关和一个散布滑块即表示安装成功。

## 卸载与更新

**卸载**　退出游戏，将 `ER2Artillery.dll` 移出 `BepInEx\plugins`。保留 `BepInEx\config\er2.artillery.crew.cfg` 可保存偏好，删除该文件可重置设置。请保留其他模组和共用的加载器。

**更新**　下载并解压新版模组。退出游戏，用新版 DLL 替换旧版，只保留一份。

部分联机对局要求验证游戏版本。移除模组后，可能还需要停用 BepInEx 才能加入。

## 与原版相比，有哪些变化？

### 直接部署到炮位

部署列表新增友军炮位，图标区分炮种。可选炮位取决于任务、阵营和当前阶段，模组不会凭空添加火炮。若炮组全员阵亡，火炮仍完好且可用，可选 **Re-crew** 补充炮组。火炮被摧毁后，该选项消失。若你是装填手，可用原版换座键切到炮手席。

选择 **Esc → 重新部署** 会让当前士兵立即投降并返回部署界面，无需二次确认。

### 标记目标，边看地图边瞄准

按 **M** 打开地图，指向目标按 **T** 标记。指向别处再按 T 可移动标记，指向原标记按 T 则清除。炮弹图标、中心十字和距离仅自己可见，不会呼叫 AI 炮击。关闭地图后，T 仍可切换视角。

滚轮缩放，按住鼠标左键或中键拖动地图。若鼠标被锁定，可用方向键移动地图准星。浏览地图时炮口保持不动。按住 **左 Alt** 可用鼠标或键盘调炮，并在可用时查看预计落点。此时无法开火或标记，松开即可继续标记。

### 微调瞄准

默认沿用原版操控。按 **F7** 切换键盘瞄准，**W/S** 调整仰角，**A/D** 左右转动炮口。轻按一次调整 0.5°，按住 **左 Ctrl** 可微调 0.05°。未开镜时，鼠标可自由观察，不带动炮口。

按 **左 Shift** 切换瞄准镜，鼠标左键或空格开火。调整仰角时，视野保持稳定，预计射程随之更新。迫击炮瞄准镜新增十字准星。标记显示直线距离，预计射程按平地计算，遇到高低差时两者可能不同。

### 炮弹跟随视角

开火前按 **F8** 开启跟随，镜头会追踪你射出的炮弹直至命中。跟随时瞄准输入暂时锁定。按 **B** 提前返回炮位，下一发仍会跟随。上一发尚未落地就再次开火，镜头会切换到新炮弹。掷弹筒也支持跟随镜头，但没有架设式迫击炮的键盘瞄准和散布调节功能。镜头不会跟随高射炮、反坦克炮和机枪射出的弹药。

### 散布与后坐力

**Dispersion (%)** 只调整你操控的火炮和架设式迫击炮的随机散布，下一发即生效。点选滑块后，按左右方向键每次可调整 1%。

- **0%** 消除随机散布，射程和方向仍需自己掌握。
- **10%** 模组默认值，散布为原版的十分之一。
- **100%** 原版散布，滑块中点有标记。
- **200%** 原版散布的两倍。

默认保留后坐动画，射击后瞄准方向和仰角保持不变。要恢复原版射击表现，请将散布调至 **100%** 并开启 **Recoil affects aim**。初速、伤害和装填时间均未改变。

### 设置与兼容性

首次安装默认开启炮组部署和地图功能，关闭键盘瞄准、炮弹跟随视角和后坐力对瞄准的影响。可在 **设置 → 按键设置** 中自定义 13 项操作。移动和主开火键沿用你的原版绑定。按 **F2** 显示或隐藏按键提示。

已在 Easy Red 2 **2.1.2** 中实测德国 8 厘米迫击炮和 QF 25 磅野战炮。支持的自行火炮包括 M7 牧师和黄蜂。自定义武器和特殊部署脚本可能不兼容。模组新增的游戏内文字目前为英文。

### 反馈与排查

如果未显示设置，请检查是否误建了两层 `BepInEx` 文件夹，并查看 `BepInEx\LogOutput.log` 中是否出现 `Artillery Crew 0.7.5 RC1 ready`。若跟随视角卡顿，退出游戏后，可将配置文件中 `[Camera]` 下的 `RenderLimit` 改为 `1080` 或 `720`。`0` 恢复自动选择。

反馈时请说明游戏和模组版本、任务、阵营、阶段、炮种、瞄准模式、分辨率、操作步骤和实际结果。只附相关日志行，先移除个人信息。

---

<a id="en"></a>

**Artillery is the god of war—and this time, you’re the gunner.**

- Follow each round with the shell camera and see exactly where it lands.
- Mark a target on the map, then aim using the marker’s crosshair and distance readout.
- Fine-tune elevation and traverse in 0.05° steps with the keyboard.
- Deploy with a field gun, mortar or self-propelled gun (SPG) crew. Respawn at an intact, available gun.
- Tighten dispersion for precision shots or widen it to cover more ground.

**AI disclosure** — This mod was coded by AI (OpenAI Codex). I designed and playtested it. Codex also created the text and illustrations. No AI service is needed to play.

## Installation

**Windows 64-bit · Steam · Single player only · Artillery Crew · Public Beta 1 (0.7.5 RC1)**

**Already using BepInEx 6 Unity IL2CPP x64?** You only need to copy one DLL.

1. Close Easy Red 2. In your Steam Library, right-click **Easy Red 2 → Manage → Browse local files**. Keep the folder containing `Easy Red 2.exe` open.
2. Download the mod archive `ArtilleryCrew-PublicBeta1-0.7.5-rc1-win-x64.zip` from **Releases → Assets**. The automatic source archives are for developers.
3. **Set up BepInEx once.** If BepInEx 6 Unity IL2CPP x64 already works here, skip to step 4. Otherwise, get **build 794** from the [official BepInEx downloads](https://builds.bepinex.dev/projects/bepinex_be). Choose `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip`. Check for an existing loader or `winhttp.dll` first to avoid overwriting another mod. Extract the loader’s contents next to `Easy Red 2.exe`. Launch through Steam with an internet connection, wait for the main menu, then quit. The first launch can take longer than usual.
4. **Install Artillery Crew.** Extract the mod ZIP to a temporary folder. Open its `BepInEx\plugins` folder and copy just `ER2Artillery.dll` into the game’s `BepInEx\plugins` folder. The finished path should be `Easy Red 2\BepInEx\plugins\ER2Artillery.dll`.
5. Launch the game. Open **Settings → Gameplay** and scroll to the bottom of the page with Camera Shake. Look for five Artillery switches and the Dispersion slider.

## Uninstall or update

**Uninstall** — Close the game and move `ER2Artillery.dll` out of `BepInEx\plugins`. Keep `BepInEx\config\er2.artillery.crew.cfg` to save your preferences, or delete just that file to reset them. Leave other mods and the shared loader in place.

**Update** — Download and extract the latest mod ZIP. With the game closed, replace the old DLL with the new one. Keep only one copy under `BepInEx\plugins`.

**Multiplayer** — Some matches require a verified game build. Removing Artillery Crew leaves BepInEx installed. You may also need to disable the loader before joining those matches.

## What changes in battle

### Pick a gun at deployment

You can now join a friendly battery directly from the squad list. Separate icons identify artillery, mortars and self-propelled guns. If the crew is wiped out, **Re-crew** can bring replacements to an intact, unlocked gun. A destroyed gun loses its entry. The mod uses the guns and crews supplied by the mission. Which ones appear depends on your side and the current phase.

If you join as a loader, use the game’s change-seat controls to take the gunner’s seat. To switch roles, **Esc → Redeploy** immediately surrenders your current soldier and returns you to deployment. There’s no confirmation prompt.

### Mark a target without calling in a strike

Open the regular map with **M**. Point at a target and press **T**. Press T elsewhere to move the marker or over the marker to clear it. Your soldier sees a shell icon, a small crosshair and the distance in meters. Only you see the marker. It never orders an AI barrage. Outside the map, T keeps its normal function.

Zoom with the wheel and drag with the left or middle mouse button to pan. If the game locks your pointer, move the map crosshair with the arrow keys. The gun stays still while you browse. Hold **Left Alt** to adjust it with the mouse or aiming keys and check the projected impact area when available. Firing and marking are blocked while you adjust. Release Alt to mark again.

### Dial in the range

By default, you aim as you do in the base game. Press **F7** for keyboard aim. Use **W/S** for elevation and **A/D** for traverse. A tap moves the gun by **0.5°**. Hold **Left Ctrl** for **0.05°** steps. Outside the sights you can look around in first or third person without swinging the barrel.

Press **Left Shift** to toggle the sights. As you raise or lower the barrel, the sight stays steady and the estimated range updates. Mounted mortars get a small central crosshair. Fire with **left click** or **Space** in keyboard mode. The marker measures straight-line distance to the target. The range estimate uses the game’s calculation for level ground. A hillside can make those numbers differ.

### Watch where the round lands

Press **F8** before firing to follow your actual shell. The gun ignores aiming input during flight. Press **B** to return early without switching off future tracking. If you reload and fire again before impact, the camera switches to the newest round. The knee mortar also works with the camera, while keyboard aim and dispersion adjustments require a mounted weapon. The camera ignores anti-aircraft guns, anti-tank guns and machine guns.

### Choose how tightly your shots group

**Dispersion** scales the random spread of your own mounted artillery and mortar shots. Click the slider and use Left or Right Arrow for 1% steps. Changes apply to the next shot.

- **0%** removes random spread. You still have to get the range and direction right.
- **10%** is the mod default, with one tenth of each gun’s original spread.
- **100%** restores the game’s spread. Look for the mark at the center of the slider.
- **200%** doubles the original spread.

Recoil is still visible. By default, the gun keeps its bearing and elevation after firing. For the game’s original spread and aim shift, set dispersion to **100%** and turn on **Recoil affects aim**. Shell speed, damage and reload time stay unchanged.

### Settings and compatibility

On a fresh install, crew deployment and map controls are on. Keyboard aim, shell camera and the recoil setting are off. Change these independently in **Settings → Gameplay**. **Settings → Controls** lets you remap 13 artillery actions. Movement and primary fire inherit your game bindings. **F2** toggles the game’s control reminders, including the artillery hints.

Tested in Easy Red 2 **2.1.2** with the German 8 cm mortar and the QF 25-Pounder. Supported self-propelled guns include the M7 Priest and Wespe. Custom weapons and scripted deployments may have limited support. The added labels are in English.

### Troubleshooting and feedback

If the switches are missing, check for nested `BepInEx` folders. Look for `Artillery Crew 0.7.5 RC1 ready` in `BepInEx\LogOutput.log`. If the flight view runs slowly, close the game and set `RenderLimit` in the config’s `[Camera]` section to `1080` or `720`. Use `0` for automatic selection.

Please include your game and mod versions, mission, side, phase, weapon, aim mode, display resolution, steps and what happened. Share only relevant log lines after removing personal information.

---

Unofficial single-player mod for Easy Red 2. Game files and BepInEx are separate requirements.
