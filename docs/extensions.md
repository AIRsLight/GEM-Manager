# GEM Manager 17.5 · 拓展清单 / Extension manifest

**普通模组无需迁移。** 在 `resource/` 下新增脚本并修改原生 `include`，仍然照常生效。有原版基准的入口文件可以参与正常合并；没有原版基准的同名脚本按优先级整份覆盖。管理器不会搜索新脚本并自动添加导入。

Only a loose `extensions/manifest.gem` **next to the mod's resource folder** opts in. Both lists mark these mods **拓展 / EXT**. With **Build merge patch** off, only native resources take effect. A mod relying solely on extensions needs the generated patch. For native compatibility, keep any required fallback scripts and imports in `resource/`.

## 最小示例 / Example

```text
my_mod/
  mod.info
  resource/                      (可选的原生资源 / optional native content)
  extensions/
    manifest.gem
    fragments/probe.inc
```

`extensions/manifest.gem`：

```text
{extension
    {create "/set/vision/gem_probe.inc" {file "extensions/fragments/probe.inc"}}
    {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/gem_probe.inc")}}
}
```

`extensions/fragments/probe.inc`（演示结构，未分配给单位）：

```text
{"gem_probe" {h_fov 60}}
```

勾选「生成合并补丁」，在「兼容性审查」预览 `set/vision/gem_probe.inc` 和 `set/vision/vision.set`。应用时，末位补丁包含新脚本和追加导入的原生入口，不包含清单指令。检查失败时先按提示修正；清单标记只代表发现文件，不代表已成功编译。

若脚本已存在于本模组的 `resource/set/vision/gem_probe.inc`，则删去 `create`，只保留 `patch` 与 `append`。如果原生入口也已经导入了该脚本，默认模式下两条指令都不需要；双模式作者可用下方的 `prefer_extension` 并用 `append` 导入片段。

## prefer_extension

**拓展优先，原生兼容。** 从 17.4.1 开始，如果希望同一份模组既能直接在游戏中使用，又能让管理器只按拓展清单编译指定脚本，在 `extension` 的第一层加入 `{prefer_extension}`。例如随包提供：

```text
my_mod/
  mod.info
  resource/set/vision/vision.set       ; 原生兼容入口，含 (include "probe.inc")
  resource/set/vision/probe.inc        ; 新脚本，两个模式共用
  extensions/manifest.gem
```

```text
{extension
    {prefer_extension}
    {patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}
}
```

- 不使用管理器，或关闭「生成合并补丁」并应用时，游戏直接读取原生文件。开启合并时，管理器忽略**此模组自己的** `vision.set` 完整副本，保留 `probe.inc`，基于原版和其他模组的有效内容完成注册。原生文件不会被删除或改写。
- 不带参数时自动接管 `patch`、`merge`、`create` 的目标和 `mission` 匹配到的本模组原版任务副本。只接管目标文件，不接管文件夹、注册所用的片段、无关脚本或资源。`create` 仍不能覆盖原版或先前模组已经提供的文件。
- **按整份文件排除，而非只删一行导入。** 兼容入口里的其他必要修改也要写进拓展清单。若只想排除某个文件，或原生版在别处注册，可单独写 `{prefer_extension "/set/vision/vision.set"}`，可重复，也可和无参数形式并用。使用精确路径，不用通配符。没有对应副本的普通脚本路径无操作。
- 只在清单顶层声明。即使 `when` 条件不成立，自动接管的兼容副本也不参与合并，防止原生内容绕过条件。若该副本原本会被游戏选中，管理器会在末位补丁中写入有效内容；没有可替代的原版、其他来源或拓展结果时拒绝编译。不要用它来尝试隐藏游戏中唯一存在的新文件。
- 可在「检查文件」或「处理记录」确认被排除的原生兼容副本。未声明 `prefer_extension` 的模组沿用原规则。

**English:** Put `{prefer_extension}` directly inside `{extension ...}` to disregard only this mod's native copies of extension targets, including those under false conditions. Use `{prefer_extension "/set/vision/vision.set"}` for a specific file. Each ignored file is replaced as a whole: express all necessary changes in the manifest. The manager preserves other providers and emits a last-priority override when required. Without merging, the game uses the native copies as before.

## 局部修改 / Targeted edits

假定目标原文为 `{visions {"tank" {h_fov 45} {v_fov 70}} {"obsolete"}}`：

```text
{extension
    {patch "/set/vision/vision.set"
        {append "visions" {"new_vision" {h_fov 90}}}
        {modify "visions/tank/h_fov" {value 60}}
        {remove "visions/obsolete"}
    }
}
```

- `append` 追加一个或多个完整节点。普通节点不去重，`include` 按作用域和参数去重。省略选择器时，单一花括号根节点追加到内部，其他情况追加到文件末尾。`append "/"` 明确追加到文件层。
- `modify` 的 `{value ...}` 只替换叶子值，保留字段名。要替换整个节点，使用 `{modify "visions/tank" {replace {"tank" {h_fov 90}}}}`，此时原有 `v_fov` 也会被替换掉。
- `remove` 删除指定节点，不能删除整个文件。选择器以 `/` 逐级定位，区分大小写，忽略值外层引号。`define:medic` 匹配 `(define "medic" ...)`；`item:kit` 匹配 `{item "kit" ...}`；具名宏调用可用 `模板名:实例名` 匹配 `name(...)`。
- 每一级必须唯一；未匹配、重名、路径越界、片段缺失都会导致本轮拓展编译失败，不提交部分结果。不要使用通配符、动态表达式或文件系统绝对路径。

## append

```text
{extension
    {patch "/set/vision/vision.set"
        {append "visions" first (include "init.inc")}
        {append "visions" before "include:base.inc" (include "prepare.inc")}
        {append "visions" after "include:base.inc"
            (include "extra.inc")
            (include "effects.inc")
        }
        {append "visions" last (include "finish.inc")}
    }
}
```

- 以上为示例，目标节点中需有 `base.inc`，片段需真实存在。`first` / `last` 放在直接子节点的最前／最后；`before` / `after` 相对于唯一的直接子节点。可用 `"include:路径"`，也可用 `"tank"`、`"item:kit"` 或 `"define:medic"`。路径相对于被修改的文件，或以 `/` 开头相对于 `resource/`。在文件层用 `{append "/" before "include:base.inc" ...}`。锚点不存在、重名、把导入定位到自己或试图直接移动间接导入时会报错。
- 一条 `append` 可包含多个节点，保持书写顺序。多条指令按顺序逐条定位，不是同时插入。若每次都指定同一个 `after` 锚点，后执行的指令会更靠近锚点；需要稳定顺序时把多条导入写在一起。后续模组仍可改动排序或覆盖目标。
- 不写位置时，普通节点追加到末尾，重复导入保留现有位置。指定位置时，已存在的同作用域同参数直接导入会移到指定位置。路径大小写、斜杠及可解析的相对路径差异不重复计入。不同参数或作用域的导入不会被合并。可静态识别的同层间接导入无需再次追加。
- 编译时检查最终资源中的静态导入及其依赖，允许来自原版、其他启用模组或本轮 `create` 的脚本。缺失、路径越界、循环引用和无法静态解析的导入会阻止提交。只写游戏的 `(include "...")`，不要在源脚本中写拓展指令。

**English:** Use `append "selector" first|last` or `append "selector" before|after "include:path"` followed by one or more nodes. Anchors are unique direct children. Without an explicit position, an existing equivalent import stays in place. An explicit position moves it. The manager checks final dependencies and rejects missing or cyclic imports.

## when

**条件补丁只由作者手写，导出拓展包不会猜测或生成条件。** 在清单里用 `{when {条件} {指令} ...}` 包住一条或多条指令。例如，仅当目标工坊模组排在本补丁之前，并且它提供的文件已出现时，才考虑把原值 45 改为 60：

```text
{extension
    {when {all {before "workshop/1234567890"} {file "/set/vision/custom.inc"}}
        {patch "/set/vision/custom.inc"
            {when {equals "visions/tank/h_fov" 45}
                {modify "visions/tank/h_fov" {value 60}}
            }
            {when {all {exists "visions/tank"} {not {exists "visions/tank/range"}}}
                {append "visions/tank" {range 220}}
            }
        }
    }
}
```

示例 ID 和字段为占位。两个层级的条件不可混写：

| 位置 | 条件 | 含义 |
| --- | --- | --- |
| `extension` 内 | `{mod "1234567890"}` | 当前列表已启用该模组，不限先后。也可写 `workshop/1234567890` 或 `local/文件夹名`；不用显示名。 |
| `extension` 内 | `{before "local/Example"}` | 目标模组已启用，且排在本模组前面（优先级更低）。修改对方新增脚本时推荐用此条件。 |
| `extension` 内 | `{file "/set/example.inc"}` | 原版、先前或本层的原生资源、此前的 `create` 已提供该虚拟文件。包含资源包内文件，不检查电脑上的任意路径。 |
| `patch` 内 | `{exists "root/key"}` | 当前目标脚本中存在该节点。文件或节点缺失为假；重名歧义仍报错。 |
| `patch` 内 | `{equals "root/key" 1 2}` | 叶子节点的完整参数序列与给定值逐项相同。区分 `1`、`1.0` 和 `"1"`；不作数值运算。 |

两个层级都支持 `{all ...}`、`{any ...}`、`{not {条件}}` 和嵌套 `when`。同一层级的条件组合最多嵌套 16 层。清单条件可控制 `patch`、`create`、`merge`、`mission`；脚本条件按书写顺序读取之前修改后的内容，一次判定控制整组操作。条件不成立时跳过整个分支，不要求其中的文件或选择器存在；命中后仍按正常规则严格检查。所有判定都发生在管理器审查／应用时，不在游戏内执行。悬停「当前排序」的 **拓展** 标记查看实际判断的分支数，外层跳过的内层不计入。

**English:** Hand-author `when` in the manifest. At the top level `mod` checks the active list, `before` requires a lower-priority mod and `file` checks installed resources up to this layer. Inside `patch`, `exists` checks a selector and `equals` matches the current leaf arguments exactly. Use `all`, `any` and `not` to combine conditions. Only matched branches run. Hover over **EXT** in the load order to see counts. Export never infers conditions.

## 片段合并 / Sparse merge

```text
{extension
    {merge "skills" {file "extensions/fragments/skills.inc"}}
}
```

`merge` 对已有目标按标识合并片段，不把省略的同级节点当成删除。可使用受支持的虚拟脚本路径，也可使用 `skills`、`specialties`、`fortify`、`item:/set/stuff/...` 或下表入口名。`skills` 等使用完整的宏定义作为片段；`unit_registry`、`right_emplacement` 只提供容器内的整行，物品只提供容器内的字段。注册表行、建造动作及不可拆分的逻辑块整体替换。删除字段请显式用 `remove`。

## mission

从 17.3 开始，可以把同一份菜单片段导入已安装的多份任务。下面的清单写在模组根目录的 `extensions/manifest.gem`，菜单片段放在 `resource/map/mymenu/show.mi`，内容为放在 `{mission ...}` 内部的原生语句，**不再套一层 mission**。

```text
{extension
    {mission "map/single/**/0.mi" {include "/map/mymenu/show.mi"}}
}
```

- 匹配范围限本机安装的原版和 DLC，目标以 `map/single/` 或 `map/multi/` 开头，使用小写和正斜杠。单独的 `*` 匹配一级，`**` 匹配零级或多级目录（每条最多一个），`*.mi` 匹配该目录下的任务文件。也可直接指定完整路径。例如 `map/multi/**/campaign_capture_the_flag.mi` 只选对应任务名。不会自动修改其他模组的新地图。
- 来源是同一模组提供的 `/map/` 下的 `.mi`，不得位于上述两个任务目录。引擎仍读取原生资源；只将修改过的目标任务写入末位补丁。对同一任务可以写多条声明，排序靠前的导入在前，相同路径只导入一次。已有其他模组修改任务时先处理任务正文。合并关闭时清单完全不生效。
- 清单无匹配、找不到片段、识别出循环引用或目标任务无法读取时，本轮编译失败。上限：2048 条任务声明、2048 个匹配目标、单任务 64 条新增导入、任务输出合计 384 MiB。
- 任务兼容性检查跟踪可识别的静态 `.mi` 导入并比较不同菜单的实体编号、事件、触发器和增援名称。它不执行游戏脚本，不尝试修正重复标识。正式使用前请在游戏内测试。

**English:** Put native mission statements (without an outer `{mission ...}`) in `resource/map/mymenu/show.mi`. The rule above imports them into installed single-player `0.mi` files. Use `*` for one segment, `**` for zero or more directories, or `*.mi` for all mission filenames in a directory. The manager processes installed stock and DLC missions only, not custom campaigns. With merging disabled, these rules are inactive. Missing files, unmatched patterns or detected cycles stop compilation.

## 入口速查 / Common entry points

| `merge` 别名 | `patch` 目标 | `append` 选择器 |
| --- | --- | --- |
| `vision` | `/set/vision/vision.set` | `visions` |
| `interaction_entity` | `/set/interaction_entity/entity.set` | `entities` |
| `terrain_effects` | `/set/interaction_terrain/effects.set` | `effects` |
| `unit_registry` | `/set/registry/unit.reg` | `units` |
| `right_emplacement` | `/set/panel_control/right_emplacement.set` | `panel_control` |

- 17.5 移除了独立的 `register` 声明，旧清单需改用 `patch` + `append`。例如表中第一行对应 `{patch "/set/vision/vision.set" {append "visions" (include "/set/vision/probe.inc")}}`。表中别名仍可用于 `merge`；追加不受这五个入口限制。
- `create` 只创建尚不存在的虚拟脚本，不会自动加载。`create` 和 `merge` 的来源必须是同一模组根目录 `extensions/` 下的 `.inc` 散文件。片段和清单使用 UTF-8，不放入游戏资源包。`patch` 和 `create` 的目标是相对于 `resource/` 的虚拟绝对路径，仅限管理器可处理的 GEM 脚本。`construction/placement.inc` 保留原专用导入规则。
- 从低到高按模组顺序处理；同一模组先处理原生文件，再依清单顺序编辑同一目标。完整原生文件仍相对原版计算差异，包含原版字段的省略删除。拓展指令编辑的是当时生效的文本，不会更改源文件。换序后需重新审查并应用。
- 拓展清单只处理静态文本，不执行作者代码；能编译不代表游戏一定接受所写的字段、单位或宏。单文件上限 8 MiB。
