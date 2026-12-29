# GEM Manager

An offline mod manager and script merger for **Call to Arms – Gates of Hell: Ostfront**. Inspect conflicts, preview merged files and apply a load order using the game's own mod list.

**[Download GEMManager.exe](https://github.com/AIRsLight/GEM-Manager/releases/latest/download/GEMManager.exe)** · [Releases](https://github.com/AIRsLight/GEM-Manager/releases) · [中文使用说明](desktop/README.md)

Windows x64 · .NET Framework 4.8 · English / 简体中文

## 快速开始

1. 从发布页下载单文件 `GEMManager.exe`，放在游戏目录外运行。无需另装合并 DLL。
2. 确认游戏目录和玩家配置，拖动模组调整启用列表。**越靠下，优先级越高。**
3. 在文件树双击冲突文件，查看来源、差异和预计结果。需要合并时勾选「生成合并补丁」。
4. 退出游戏和编辑器，点击「应用到游戏」。应用时会保存游戏自己的模组列表；如需合并，会把本地补丁放在列表末尾。

管理器只读取本地模组和工坊记录，不下载依赖。它不向游戏注入代码，不修改原版资源或源模组，也不改变多人游戏的同步检查。静态检查只能提示潜在问题，不能保证所有模组在游戏中兼容。

## Quick start

1. Download the single executable and run it outside the game directory. No separate DLL is needed.
2. Check the detected game folder and player profile. Drag mods between lists and reorder the active list. **Lower entries have higher priority.**
3. Double-click a file in the conflict tree to compare sources and preview the result. Enable **Build merge patch** for structural merging, or leave it off to review the game's normal overrides.
4. Close the game and editor before choosing **Apply to game**. Reordering alone does not change the game configuration.

When changing the mod list, the manager backs up `options.set` beside the original as `options.gem-*.bak`. If merged output is needed, it creates a local `gem_patch_*` mod at the end of the list. It does not modify source mods or game assets, inject code into the game, or change multiplayer synchronization checks.

## What it checks

- Indexes loose files and supported local archives, including PAK and PAT. Workshop metadata and dependency declarations are read locally; missing mods are not downloaded.
- Compares supported GEM scripts against the installed game. Independent changes can be merged; conflicting edits may still follow load order. A missing base node is treated as a deletion.
- Double-click the applied patch in the load order to inspect the files on disk. Long comparisons are paged; use F7 / Shift+F7 to move between changes. Heavily rewritten sections may be shown as grouped changes. This only affects the viewer, not the patch.
- Merges unique macro calls by named parameter or fixed positional index, including construction actions. When a mod replaces a simple local call with literal records, the patch may contain expanded records. It does not execute mod code or evaluate dynamic directives.
- Reports competing macro edits in the review log and checks for duplicate top-level definitions along literal include paths. New scripts under `resource/` stay native: use normal includes; when there is no stock copy, the highest-priority file wins intact.
- **拓展 / EXT** in either list means the mod declares [manager extensions](docs/extensions.md) in `extensions/manifest.gem`. With merging enabled, these instructions can add, change or remove nodes, apply sparse fragments, create scripts and insert checked, deduplicated includes. With merging off, only native mod files take effect.
- **Export extension…** saves the selected mod as a replacement folder or ZIP. The manager compares it with the installed game, recompiles the edits to verify them, and retains native files when conversion is unsafe. Enable the replacement **instead of** the source, with merging on. Select [Keep native fallback copies](docs/extensions.md#prefer_extension) for a dual-mode package: it also works natively, while the manager ignores the corresponding compatibility copies when merging. [Conditional patches](docs/extensions.md#when) are always authored by hand.
- Reports declared version ranges, missing dependencies, syntax and reference issues, and potential action-button slot conflicts.
- Merges supported stock-backed `.mi` mission records and leading menu includes, with warnings for competing edits and overlapping menu identifiers. Authors can [target installed missions by pattern](docs/extensions.md#mission) instead of shipping full copies. This does not renumber entities or guarantee the menus work together.

Static analysis cannot guarantee compatibility. Review partial merges and test in game. Unsupported assets such as models and binary data retain native load-order behavior.

## Build from source / 从源码构建

Use PowerShell 7 on Windows x64 with Visual Studio 2022 Desktop development with C++, a Windows SDK, CMake 3.21+, the .NET Framework 4.8 targeting pack and a recent .NET SDK (Roslyn).

```powershell
pwsh -NoProfile -File ./build.ps1
```

The script builds [GEMCore](native/README.md), runs its CTest suite and embeds the core and its SHA-256 digest into `dist/GEMManager.exe`. The [WPF desktop app](desktop/) checks the embedded core before loading it. No game files are required to build the executable.
