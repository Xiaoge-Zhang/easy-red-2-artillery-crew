# Artillery Crew

## Public Beta 4 · 0.9.6

- **Listen from the shell camera.** Hear the battlefield along the flight path, a whistle on descent and the game's original explosions timed from the camera. Turn off **Shell camera audio** in Settings → Gameplay to keep listening from the gun.
- **Hear naval salvos.** The lead shell gets dedicated launch and flight sounds. The two sounds are built into the DLL.
- **Watch the hit.** The camera stays for three seconds after a single impact. With **Zoom out on impact** enabled, it pulls back and descends gently. Salvos keep the longer observation window. Press B to return early.
- **Keep your aim when pausing.** Fixed an issue where pressing Esc with keyboard aim enabled could flatten the barrel or leave the turret turning. Shorter Gameplay labels make the options easier to read.

## 公开测试版 4 · 0.9.6

- **炮弹跟随音效。** 随镜头听见沿途战场声和炮弹下落时的呼啸声。原版爆炸声按镜头与落点的距离播放。在“设置 → 游戏设置”中关闭 **Shell camera audio** 即可保留炮位听感。
- **舰炮齐射音效。** 跟随首发炮弹时可听到专属的发射声和飞行声，两种音效均内置于 DLL。
- **观察落点。** 单发命中后镜头停留三秒。开启 **Zoom out on impact** 时，镜头会拉远并缓缓下降。齐射仍有更长的观察时间。按 B 可提前返回炮位。
- **暂停时保持瞄准。** 修复了键盘瞄准时按 Esc 可能导致仰角归零或炮塔持续转动的问题。精简了游戏设置中的选项名称，方便阅读。

## Public Beta 3 · 0.9.0

- Small translucent red dots mark your last confirmed hit or salvo on the map, even when the shell camera is off.
- Hover over a target to measure the distance from the last hit or salvo center. Optional directional readouts show how far to shift along and across the line of fire.
- The map remembers your zoom, pan and cursor even after respawning. Key reminders stay at the bottom when the map rotates.
- The shell camera pulls back gently after impact, widening the view for spread-out salvos while keeping explosions close enough to see.

- 地图用半透明红点标出上一发或上一轮齐射的实际落点，关闭炮弹跟随视角后依然可用。
- 将光标移到目标上，即可看到目标与上一发落点或齐射中心的距离。还可开启方向修正，查看沿射击方向及左右两侧的偏差。
- 地图会保留缩放比例、地图位置和光标位置，重生后也能恢复。修复了地图旋转时按键提示遮挡地图中央的问题。
- 镜头在命中后缓缓拉远，根据齐射散布调整视野，方便近距离观察后续爆炸。

## Public Beta 2 · 0.8.4

- **Naval gun fix** — When keyboard aim was already on, a naval turret could keep turning right as you opened the sight for the first time. The turret now holds its position when you take over. You can aim immediately without toggling F7 off and on.
- **舰炮修复** — 修复了已开启键盘瞄准时，接管舰炮后首次开镜，炮塔会持续自动右转的问题。现在接管时炮塔会保持原位，无需再按两次 F7。

## Artillery Crew — Public Beta 2 (0.8.3)

- **Terrain-Adjusted Range Estimation** — Added an optional range calculation that accounts for elevation differences. The map marker and scope now use the same distance measurement, allowing you to adjust your gun's elevation until both readings match.
- **Independent Dispersion Settings** — Added separate dispersion sliders for single-barrel guns and multi-barrel weapons, including rocket launchers. Enjoy precise artillery fire while maintaining wide-area rocket barrages.
- **Naval Gun and Rocket Launcher Support** — You can now spawn as a crew member and operate supported naval guns and rocket launchers in missions where they are available.

---

## 炮兵小队 — 公开测试版 2（0.8.3）

- **新增地形修正射程估算** — 新增可选的精确射程计算功能，将地形高低差纳入计算。地图标记与瞄准镜采用统一的距离计算方式，调整火炮仰角使两者读数一致，即可完成射程校准。
- **新增独立散布设置** — 单管火炮与多管火炮（包括火箭炮）现可分别调整散布，在保持单管火炮精确打击能力的同时，让火箭炮充分发挥大范围火力覆盖的优势。
- **新增舰炮与火箭炮支持** — 现在可以在提供相应装备的任务中，以炮组成员身份直接部署并操控舰炮及火箭炮。

## Public Beta 1 · v0.7.5-rc.1

First public test package for Easy Red 2 on Windows x64, single player. This distribution keeps the 0.7.5 RC1 plugin and adds bilingual installation, removal and feedback instructions.

- Follow your own shell through impact, leave with B or switch to a newer shot.
- Place a private target, zoom and pan the map, and hold Left Alt to adjust aim.
- Use the movement keys to aim, with 0.05° fine steps and mouse free look outside the sights.
- Deploy with an eligible crew or replace a lost crew on an intact gun.
- Set dispersion from 0% to 200%. The mod starts at 10%. Choose 100% and enable **Recoil affects aim** to restore the game’s spread and recoil shift.

### 公开测试版 1

这是面向 Windows 64 位单人玩家的首个公开测试包。沿用 0.7.5 RC1 插件，新增中英文安装、卸载和反馈说明。

- 炮弹跟随视角可追踪至落点，按 B 提前返回，再次发射可切换至新弹。
- 在地图上标记私人目标，缩放或拖动地图，按住左 Alt 调炮。
- 通过移动键瞄准，支持 0.05° 微调，未开镜时可自由观察。
- 在可用炮位部署或为完好的火炮补充炮组。
- 散布可调范围为 0% 至 200%，默认 10%。设为 100% 并开启 **Recoil affects aim** 即可恢复原版散布与后坐偏移。
