ARTILLERY CREW  ·  炮兵小队
Easy Red 2  |  Public Beta 2  |  0.8.4  |  Single player only
简体中文说明见下半部分

NAVAL GUN FIX
With keyboard aim already on, a naval turret now holds its position when
you first open the sight. You can aim without toggling F7 off and on.

UPDATING
Close Easy Red 2. Replace BepInEx\plugins\ER2Artillery.dll with the copy
in this ZIP. Keep just one copy. Your settings carry over.
If upgrading from Beta 1, your existing spread applies to single shots.
Salvos start at 100% of the game's original spread.

FIRST INSTALL
1. Close Easy Red 2. In Steam, right-click the game → Manage → Browse local
   files. This opens the folder containing Easy Red 2.exe.
2. Already running BepInEx 6 for Unity IL2CPP x64? Skip to step 3.
   Otherwise, download the tested loader separately from
   https://builds.bepinex.dev/projects/bepinex_be
   Choose BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip.
   Check for an existing loader or winhttp.dll before extracting. Avoid
   overwriting another loader. Extract the loader's contents next to
   Easy Red 2.exe. Start the game online through Steam, then exit at the menu.
3. Extract this mod ZIP. Copy only ER2Artillery.dll from BepInEx\plugins
   into the game's BepInEx\plugins folder. The final path should be
   Easy Red 2\BepInEx\plugins\ER2Artillery.dll
4. Launch the game. Look for six Artillery switches and two sliders at the
   bottom of Settings → Gameplay.

AT THE GUN
• Deploy with an available crew or use Re-crew at an intact, eligible gun.
  Beta 2 adds supported rocket launchers, naval turrets and coastal guns.
  Availability depends on the mission, side and phase. BM-13 keyboard aim
  compensates for sideways tilt when changing elevation.
• M opens the map. T places or moves your private marker. Press T over it
  to clear it. Hold Left Alt to aim while the map is open.
• F7 toggles keyboard aim. W/S changes elevation, A/D turns the gun.
  Hold Left Ctrl for 0.05° steps. Left Shift toggles the sight.
• F8 toggles the shell camera. It follows the lead round of a salvo and
  stays on the impact area for later explosions. B returns you to the gun.
• Turn on Terrain-adjusted range to compare your marker and estimated
  landing point in horizontal metres from the gun. Terrain, obstacles and
  spread can affect the result. This option starts off.
• Single-shot and salvo dispersion are independent. Fresh installs use 10%
  and 100% respectively. Set either to 100% for the game's original spread.

UNINSTALL
Close the game and remove ER2Artillery.dll from BepInEx\plugins. Keep
BepInEx\config\er2.artillery.crew.cfg to save your preferences. Leave the
loader and other mods in place. Unsubscribing alone leaves the installed DLL.

Found a bug? Leave a comment on the mod page or open a GitHub issue.
https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew/issues
Code written by AI (OpenAI Codex).

─────────────────────────────────────────────────────────────────────

炮兵小队  ·  公开测试版 2  ·  0.8.4  ·  仅限单人模式

舰炮修复
如果接管舰炮时已开启键盘瞄准，首次开镜后炮塔不会再自动右转，无需再按两次 F7。

更新
退出游戏，用压缩包里的新版 DLL 替换游戏目录中的 BepInEx\plugins\ER2Artillery.dll。
只保留一份 DLL，原有设置会保留。从公开测试版 1 升级时，旧版散布值沿用于单发火炮，
齐射散布默认使用原版的 100%。

首次安装
1. 退出游戏，在 Steam 库中右键点击 Easy Red 2 → 管理 → 浏览本地文件，
   找到 Easy Red 2.exe 所在的游戏目录。
2. 已有可用的 BepInEx 6 Unity IL2CPP x64，可跳到第 3 步。否则请前往
   https://builds.bepinex.dev/projects/bepinex_be
   下载实测使用的 BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip。
   如果已有加载器或 winhttp.dll，请先核实，避免覆盖。将加载器压缩包内的文件
   解压到游戏目录，联网通过 Steam 启动游戏，进入主菜单后退出。
3. 解压本模组，只把 BepInEx\plugins 中的 ER2Artillery.dll 复制到游戏的
   BepInEx\plugins 文件夹。最终路径应为
   Easy Red 2\BepInEx\plugins\ER2Artillery.dll
4. 启动游戏，在“设置 → 游戏设置”底部应能看到六个 Artillery 开关和两个散布滑块。

炮手操作
• 部署时选择炮组，炮位完好且允许补员时可选 Re-crew。新版支持部分火箭炮、舰炮和岸炮。
  可用炮位取决于任务、阵营和阶段。使用键盘调整 BM-13 仰角时，会补偿车身侧倾引起的方向偏移。
• M 打开地图，T 放置或移动个人标记，对准原标记按 T 清除。按住左 Alt 可在地图上调炮。
• F7 切换键盘瞄准，W/S 调整仰角，A/D 左右转动。按住左 Ctrl 可微调 0.05°，左 Shift 切换瞄准镜。
• F8 开关炮弹跟随视角。齐射时镜头跟随首发弹药，命中后停留片刻，方便观察后续爆炸。按 B 提前返回。
• 开启 Terrain-adjusted range（地形修正射程）后，标记距离与预计射程都以炮口为起点，
  显示水平距离。该功能默认关闭。地形、障碍物和散布仍会影响实际落点。
• 单发散布和齐射散布可以分别调整。首次安装默认分别为 10% 和 100%，100% 为游戏原版散布。

卸载
退出游戏，移除 BepInEx\plugins 中的 ER2Artillery.dll。保留 BepInEx\config\er2.artillery.crew.cfg
可保存设置。请保留共用加载器和其他模组。只取消创意工坊订阅不会移除已安装的 DLL。

发现问题可以直接在模组页面留言，或在 GitHub 提交反馈。
https://github.com/Xiaoge-Zhang/easy-red-2-artillery-crew/issues
本模组代码由 AI（OpenAI Codex）编写。
