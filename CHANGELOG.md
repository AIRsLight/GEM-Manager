## GEM Manager v17.14.1

- 修正双列对比的增删方向。以右侧文件为对照，左侧当前文件新增的行标为绿色 +，删除的行在右侧标为红色 −。同步修正行内高亮、统计和对比箭头。合并逻辑未变。
- Fixed reversed diff markers, inline highlights, counts and arrow. The left file shows additions in green (+) relative to the right reference, which shows removals in red (−). Patch generation is unchanged.

## GEM Manager v17.14.0

- 统一中文「扩展」用语，新增[四个纯扩展示例](docs/examples/README.md)。任务片段支持先展开配置再导入；同一脚本由多张地图共享。
- 相对 17.5，新增模组配置、按路径拆分扩展、批量匹配任务和普通脚本、数值运算、单文件强制覆盖。改进差异浏览、日志、补丁卸载和运行进程检查。
- Added [four extension-only mods](docs/examples/README.md) and configurable mission fragments. Since 17.5: per-mod settings, per-file rules, bulk selectors, arithmetic, forced overrides, improved diff navigation, logging, patch removal and process checks.

## GEM Manager v17.5.0

**Windows x64 · .NET Framework 4.8 · English / 简体中文**

从下方下载 **GEMManager.exe** 即可，无需单独安装 DLL。应用模组列表前请退出游戏和编辑器。

- **双列差异**：可在原版、来源模组、合并预览和已应用补丁之间切换。长脚本分块比对、分页显示，按 F7 / Shift+F7 跨页跳转。大范围改写可能按整段标记，不影响补丁内容。
- **补丁审查**：应用后，带锁的补丁显示在排序末尾。双击可以检查实际写入的文件，区分直接覆盖和新增文件。更改排序后旧补丁自动隐藏。
- **扩展模组**：支持条件修改、片段合并、创建脚本、指定导入位置及去重。可把普通模组导出为文件夹或 ZIP，选择保留原生兼容副本。
- **宏和任务**：改进宏参数合并与冲突提示，支持部分原版任务记录和菜单导入的合并。请在游戏中确认任务及菜单兼容性。

Download **GEMManager.exe** from Assets. No separate DLL is needed. Close the game and editor before applying a load order.

- **Side-by-side diff:** Compare base files, source mods, previews and the installed patch. Large scripts use paged views with F7 / Shift+F7 navigation. Dense rewrites may appear as grouped changes; this does not affect patch generation.
- **Patch inspection:** Double-click the locked final row to inspect installed files and distinguish overrides from new files. Changing the load order hides the previous patch.
- **Extensions:** Use conditional edits, sparse fragments, new scripts and ordered, deduplicated includes. Export a mod to a folder or ZIP with optional native fallback copies.
- **Macros and missions:** Improved macro argument merging and conflict reports. Supported stock mission records and menu includes can now be merged. Test mission and menu compatibility in game.

[中文使用说明](https://github.com/AIRsLight/GEM-Manager/blob/v17.5.0/desktop/README.md) · [English guide](https://github.com/AIRsLight/GEM-Manager/blob/v17.5.0/README.md#quick-start) · [扩展协议 / Extensions](https://github.com/AIRsLight/GEM-Manager/blob/v17.5.0/docs/extensions.md)

**GEMManager.exe SHA-256**

```text
4bb84502d79b86c8781404bdbf57a4f46ee0a16dac305146d1b72eca2e906aca
```

## GEM Manager v17.0.0

**Windows x64 · .NET Framework 4.8 · English / 简体中文**

下载下方的 **GEMManager.exe** 即可运行，无需单独安装 DLL。应用前请退出游戏和编辑器。

- 拖拽启用、停用和排序模组，按文件查看覆盖关系、脚本差异和合并预览。
- 后台检查本地依赖、版本范围、脚本语法、引用和操作按钮占位。
- 可选生成末位合并补丁，补丁描述跟随界面语言。无法可靠合并的文件沿用游戏优先级。

Download **GEMManager.exe** from Assets. Close the game and editor before applying changes.

- Drag to enable, disable and reorder mods. Inspect file overrides, script differences and merge previews.
- Review local dependencies, version ranges, syntax, references and potential button-slot conflicts in the background.
- Optionally generate a patch at the end of the load order with a localized description. Unsupported files retain native load-order behavior.

[中文使用说明](https://github.com/AIRsLight/GEM-Manager/blob/v17.0.0/desktop/README.md) · [English guide](https://github.com/AIRsLight/GEM-Manager/blob/v17.0.0/README.md#quick-start)

**GEMManager.exe SHA-256**

```text
d11812a45048b7281298e84199aacb77fbc4e63397e7c18cf9c5c6513d23e021
```
