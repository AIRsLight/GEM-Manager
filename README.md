# GEM Manager

An offline mod manager and script merger for **Call to Arms – Gates of Hell: Ostfront**. Inspect conflicts, preview merged files and apply a load order using the game's own mod list.

**[Download GEMManager.exe](https://github.com/AIRsLight/GEM-Manager/releases/latest/download/GEMManager.exe)** · [Releases](https://github.com/AIRsLight/GEM-Manager/releases) · [中文使用说明](desktop/README.md)

Windows x64 · .NET Framework 4.8 · English / 简体中文

**[四个纯扩展示例 / Four extension-only mods](docs/examples/README.md)** · GEM Manager 17.14+ · [扩展协议 / Extension rules](docs/extensions.md)

The interface follows the Windows display language by default, with English as the fallback. Choose **System**, **简体中文** or **English** in the toolbar. While the game, editor or server is running, you can still review and reorder mods. Apply and launch become available again after those processes exit.

## 快速开始

1. 从发布页下载单文件 `GEMManager.exe`，放在游戏目录外运行。无需另装合并 DLL。
2. 确认游戏目录和玩家配置，拖动模组调整启用列表。**越靠下，优先级越高。**
   支持[扩展配置](docs/extensions.md#模组配置--mod-settings)的模组启用后会显示「配置」按钮。保存设置后重新审查并应用。
   在任一模组列表中右键模组，可打开本地或创意工坊模组文件夹，或选择「导出扩展包…」。
3. 在文件树双击冲突文件，查看来源、差异和预计结果。需要合并时勾选「生成合并补丁」。
   在「警告」中双击按钮占位、宏重名或宏冲突，跳转到已定位的定义行。用「上一处 / 下一处」或下拉框切换位置。
   悬停冲突标签查看来源，悬停处理方案查看原因。两个模组的同路径脚本内容相同时，两边都显示「2冲突 / 保留」。
   要排除某个文件，在兼容性审查中选中它，点击「自动处理 ▾」选择「强制覆盖」，或右键已启用模组的文件。该路径只采用排序最靠下的原始文件，不合并、不执行针对它的扩展操作。可随时切回自动处理，规则随列表保存。
4. 退出游戏和编辑器，点击「应用到游戏」。应用时会保存游戏自己的模组列表；如需合并，会把本地补丁放在列表末尾。
5. 有末位补丁时，原按钮变为「卸载补丁」。调整排序、增减模组或关闭合并也会自动卸载旧补丁，其他已保存的模组和排序不变。新排序仍需应用才会生效。

管理器只读取本地模组和工坊记录，不下载依赖。它不向游戏注入代码，不修改原版资源或源模组，也不改变多人游戏的同步检查。静态检查只能提示潜在问题，不能保证所有模组在游戏中兼容。

## Quick start

1. Download the single executable and run it outside the game directory. No separate DLL is needed.
2. Check the detected game folder and player profile. Drag mods between lists and reorder the active list. **Lower entries have higher priority.**
   Right-click a mod in either list to open its local or Workshop folder in Explorer or choose **Export extension…**.
3. Double-click a file in the conflict tree to compare sources and preview the result. Enable **Build merge patch** for structural merging, or leave it off to review the game's normal overrides.
4. Close the game and editor before choosing **Apply to game**. If a patch was installed, the same button becomes **Uninstall patch**.
5. Reordering, adding or removing mods, or turning merging off also uninstalls the old patch. Only the patch is removed from the saved list. Apply the draft when you want the new order to take effect.

Uninstall moves an unchanged patch to the Recycle Bin unless another detected profile still uses it. Turn off **Build merge patch** to launch with native overrides. If launching would install a patch, the manager asks you to confirm first.

When changing the mod list, the manager backs up `options.set` beside the original as `options.gem-*.bak`. If merged output is needed, it creates a local `gem_patch_*` mod at the end of the list. It does not modify source mods or game assets, inject code into the game, or change multiplayer synchronization checks.

## What it checks

**Reporting a problem:** Open **Log** at the lower left. Select an error and choose **Copy report** to include the original failure and the load order at that time. **Copy all** and **Save log…** include the entire session buffer (up to 200 events) regardless of filters. Check the text before sharing. Logs are not uploaded or saved automatically.

- Indexes loose files and supported local archives, including PAK and PAT. Workshop metadata and dependency declarations are read locally; missing mods are not downloaded.
- Compares supported GEM scripts against the installed game. Independent changes can be merged; conflicting edits may still follow load order. A missing base node is treated as a deletion.
- Double-click a button slot, duplicate macro or macro conflict warning to jump to its identified definitions. Use **Previous**, **Next** or the location dropdown to switch between them.
- Hover over the first file badge to see the sources in load order, or the second to see the resolution. Identical files at the same path still count as a conflict: both copies show **2 sources / Keep**.
- With merging enabled, select a file in Compatibility and choose **Automatic ▾ → Force override**, or right-click a file in an enabled mod. The last full file wins, bypassing both merges and extension edits for that path. Choose **Automatic** to reset. Saved lists include these rules.
- Double-click the applied patch in the load order to inspect the files on disk. Long scripts and comparisons scroll continuously; use F7 / Shift+F7 to move between changes. In a mod's file inspector the left side always shows the file you opened, even if an extension takes priority. Choose **Final result** on the right to compare it with the output. The right file is the reference: additions appear in green (+) on the left and removals in red (−) on the right. Heavily rewritten sections may be shown as grouped changes. This only affects the viewer, not the patch.
- Merges unique macro calls by named parameter or fixed positional index, including construction actions. When a mod replaces a simple local call with literal records, the patch may contain expanded records. It does not execute mod code or evaluate dynamic directives.
- Reports competing macro edits in the review log and checks for duplicate top-level definitions along literal include paths. New scripts under `resource/` stay native: use normal includes; when there is no stock copy, the highest-priority file wins intact.
- **扩展 / EXT** in either list means the mod declares [manager extensions](docs/extensions.md) in `extensions/<target>.gem` or the optional `extensions/manifest.gem`. With merging enabled, these instructions can add, change or remove nodes, apply sparse fragments, create scripts and insert checked, deduplicated includes. With merging off, only native mod files take effect.
- **Export extension…** saves the selected mod as a replacement folder or ZIP with one `.gem` rule file per converted target. The manager compares it with the installed game, recompiles the edits to verify them, and retains native files when conversion is unsafe. Enable the replacement **instead of** the source, with merging on. Select [Keep native fallback copies](docs/extensions.md#prefer_extension) for a dual-mode package: it also works natively, while the manager ignores the corresponding compatibility copies when merging. [Conditional patches](docs/extensions.md#when) are always authored by hand.
- Reports declared version ranges, missing dependencies, syntax and reference issues, and potential action-button slot conflicts.
- Manifest `patch` and `merge` declarations can [match scripts by glob or regex](docs/extensions.md#patterns). Inner `when` conditions run for each target. `create` and per-file rules remain exact.
- [Numeric operations](docs/extensions.md#arithmetic) apply `add`, `sub`, `mul` or `div` to the current value of a field or macro argument. Use `each_arg` to update repeated calls and `$config` for a configurable amount.
- Merges supported stock-backed `.mi` mission records and leading menu includes, with warnings for competing edits and overlapping menu identifiers. Authors can [target installed missions with globs or regex](docs/extensions.md#mission) in `extensions/manifest.gem`; `map/**/*.mi` covers both single-player and multiplayer. Per-file rules remain exact. This does not renumber entities or guarantee the menus work together.

Static analysis cannot guarantee compatibility. Review partial merges and test in game. Unsupported assets such as models and binary data retain native load-order behavior.

## Build from source / 从源码构建

Use PowerShell 7 on Windows x64 with Visual Studio 2022 Desktop development with C++, a Windows SDK, CMake 3.21+, the .NET Framework 4.8 targeting pack and a recent .NET SDK (Roslyn).

```powershell
pwsh -NoProfile -File ./build.ps1
```

The script builds [GEMCore](native/README.md), runs its CTest suite and embeds the core and its SHA-256 digest into `dist/GEMManager.exe`. The [WPF desktop app](desktop/) checks the embedded core before loading it. No game files are required to build the executable.
