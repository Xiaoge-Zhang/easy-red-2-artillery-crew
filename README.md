## AI Disclosure

I designed and playtested this mod. OpenAI Codex wrote the code and helped with the text and artwork. No AI service is needed to play.

## AI 使用说明

本模组由我设计并实机测试，AI（OpenAI Codex）编写代码并协助制作文字和插图。游玩时无需 AI 服务。

---

## Artillery Crew · Public Beta 4 (0.9.6)

**Artillery is the god of war—and this time, you’re the gunner.** Follow each shot by sight and sound, then use its impact to correct the next salvo.

[Watch the gameplay demo](https://www.youtube.com/watch?v=q597SGek-Pg)

- **Read your impacts.** On the M map, small red dots show where your last round or salvo landed, even with the shell camera off. Hover over your target to see the distance from the last hit or salvo center. Turn on Directional hints to see how many metres to aim left or right, farther or nearer.
- **Mark a target.** Press T to place or move a private marker. Press T over it to clear it. Zoom with the wheel and drag to pan. The map remembers your zoom, position and cursor throughout the battle, even after respawning.
- **Adjust on the map.** Hold Left Alt to aim with the mouse or keys. Release it to mark again. Terrain-aware range lets you compare the marker and sight readings on uneven ground.
- **Follow your shot.** F8 tracks your round or the lead round of a salvo. Listen to nearby fighting, the descent whistle and the game’s original explosions from the camera. Naval salvos have distinct launch and flight sounds. Turn off **Shell camera audio** to hear the battle from the gun instead.
- **Watch the impact.** The camera stays for three seconds after a single hit and longer for salvos. With **Zoom out on impact** on, it pulls back to show the spread and gently descends after single shots. Press B to return early.
- **Fine-tune your aim.** F7 toggles keyboard aim. Use W/S for elevation, A/D for traverse and Left Ctrl for 0.05° steps. Left Shift toggles the sight. Look around freely outside the sight.
- **Join a crew.** Deploy at supported field guns, mortars, SPGs, rocket launchers, naval guns and coastal guns where the mission provides them. Re-crew an intact, available gun or use Esc → Redeploy to switch roles.
- **Choose your spread.** Adjust single shots and salvos separately from 0% to 200%. At 100% you get the original spread. You can also choose whether recoil shifts your aim.

**Single player only.** Customize features in Settings → Gameplay and remap keys in Settings → Controls. F2 toggles the control reminders. Shell camera audio, impact markers, cursor distance and post-impact zoom default to on. Directional hints are off by default.

## Installation

1. Close the game. In Steam, right-click Easy Red 2 → Manage → Browse local files.
2. Already using [BepInEx 6 Unity IL2CPP x64](https://builds.bepinex.dev/projects/bepinex_be)? Skip this step. Otherwise, extract build 794 (BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip) beside Easy Red 2.exe. Avoid overwriting another loader. Launch online once and quit at the main menu.
3. Download and extract the [Public Beta 4 player ZIP](https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew/releases/download/v0.9.6-beta.4/ArtilleryCrew-PublicBeta4-0.9.6-win-x64.zip).
4. Copy **ER2Artillery.dll** from the extracted BepInEx\plugins folder into **Easy Red 2\BepInEx\plugins**. Replace the old DLL to update. Your settings carry over.

**Uninstall** — Close the game and remove BepInEx\plugins\ER2Artillery.dll. Leave BepInEx and other mods in place.

Found a bug? Open a [GitHub issue](https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew/issues) so I can look into it.

---

## 炮兵小队 · 公开测试版 4（0.9.6）

**火炮是战争之神——这一次，你就是炮手。** 跟随炮弹，听见沿途战场声，观察落点，修正下一轮齐射。

- **观察落点。** 按 M 打开地图，半透明红点会标出上一发或上一轮齐射的落点，关闭跟随镜头也能看到。将光标移到目标上，即可看到它与上一发落点或齐射中心的距离。开启 Directional hints 还能查看方向和射程各需修正多少米。
- **标记目标。** 指向目标按 T 放置或移动个人标记，指向原标记按 T 清除。滚轮缩放，拖动平移。整场战斗都会保留缩放比例、地图位置和光标位置，重生后也能接着用。
- **看图调炮。** 按住左 Alt 可用鼠标或键盘调炮，松开即可继续标记。开启地形修正射程后，即使炮位与目标有高低差，也能直接对照标记距离和瞄准镜读数。
- **跟随炮弹。** 按 F8 开启跟随，齐射时镜头跟随首发。随镜头听见沿途战场声、炮弹下落时的呼啸声和原版爆炸声。舰炮齐射还配有专属发射声和飞行声。关闭 **Shell camera audio** 即可恢复炮位听感。
- **观察落点。** 单发命中后镜头停留三秒，齐射的观察时间更长。开启 **Zoom out on impact** 后，镜头会拉远以展示散布范围，单发命中后还会缓缓下降。按 B 可提前返回炮位。
- **精细瞄准。** 按 F7 切换键盘瞄准，W/S 调仰角，A/D 调方向，按住左 Ctrl 可微调 0.05°。左 Shift 开关瞄准镜，未开镜时可自由观察。
- **加入炮组。** 可在任务提供的野战炮、迫击炮、自行火炮、火箭炮、舰炮和岸炮中选择支持的炮位。炮组阵亡后，仍可用的完好炮位可通过 Re-crew 补员。按 Esc → 重新部署 可切换角色。
- **自定义散布。** 单发与齐射的散布可分别调至 0%–200%，100% 为原版散布。还可选择是否让后坐力影响瞄准。

**仅限单人模式。** 在“设置 → 游戏设置”中调整各项功能，在“设置 → 按键设置”中自定义按键。按 F2 显示或隐藏按键提示。炮弹跟随音效、落点标记、光标测距和命中后拉远镜头默认开启，方向修正默认关闭。

## 安装与更新

1. 退出游戏，在 Steam 库中右键点击 Easy Red 2 → 管理 → 浏览本地文件。
2. 已有可用的 [BepInEx 6 Unity IL2CPP x64](https://builds.bepinex.dev/projects/bepinex_be) 可跳过此步。首次安装请下载第 794 版（BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip），将内容解压至 Easy Red 2.exe 所在目录，避免覆盖其他加载器。联网启动游戏一次，进入主菜单后退出。
3. 下载并解压[公开测试版 4 玩家安装包](https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew/releases/download/v0.9.6-beta.4/ArtilleryCrew-PublicBeta4-0.9.6-win-x64.zip)。
4. 将解压后 BepInEx\plugins 中的 **ER2Artillery.dll** 复制到游戏目录的 **BepInEx\plugins** 文件夹。更新时替换旧版 DLL 即可，原有设置会保留。

**卸载** — 退出游戏，移除 BepInEx\plugins\ER2Artillery.dll，保留共用加载器和其他模组。

如遇问题，欢迎在 [GitHub Issues](https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew/issues) 留言，我会查看并跟进。

[Changelog / 更新日志](CHANGELOG.md) · [Player guide / 安装说明](docs/README.txt) · [Build from source](BUILD.md)
