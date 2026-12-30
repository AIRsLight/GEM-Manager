# GEM Manager 17.14 · 扩展脚本 / Extension rules

[四个可直接使用的纯扩展示例 / Four installable extension-only examples](examples/README.md)

**普通模组无需迁移。** 在 `resource/` 下新增脚本并修改原生 `include`，仍然照常生效。有原版基准的入口文件可以参与正常合并；没有原版基准的同名脚本按优先级整份覆盖。管理器不会搜索新脚本并自动添加导入。

Loose `.gem` files in `extensions/` **next to the mod’s resource folder** opt in. A manifest is optional. Both lists mark these mods **扩展 / EXT**. With **Build merge patch** off, only native resources take effect. A mod relying solely on extensions needs the generated patch. For native compatibility, keep any required fallback scripts and imports in `resource/`.

## 按目标分文件 / Per-target rules

从 17.10 开始，将目标的 `resource/` 换成 `extensions/`，保留完整相对路径和原后缀，再加 `.gem`。不需要在清单中逐个注册，也不需要在文件中重写目标路径。例如 [雷达的单位注册](examples/freya/extensions/set/registry/unit.reg.gem)：

```text
extensions/set/registry/unit.reg.gem   → resource/set/registry/unit.reg
extensions/set/panel_control/right_emplacement.set.gem
                                      → resource/set/panel_control/right_emplacement.set
```

```text
{patch
    {append "units" {"airs_freya_radar" {vehicle_view "airs_freya_radar"}}}
}
```

- 分文件不套 `{extension ...}`。可依次写多个 `{patch ...}`、`{create {file "extensions/…inc"}}`、`{merge {file "extensions/…inc"}}`，不能显式指定第二个目标。原有选择器、插入位置、导入去重和配置语法不变。新增脚本仍需通过游戏原生入口加载。
- 外层 `when` 可以判断模组、文件或配置；`patch` 内的 `when` 检查目标节点或配置。示例：

```text
; extensions/set/vision/vision.set.gem
{when {mod "local/example"}
    {patch
        {when {exists "visions/tank/h_fov"}
            {modify "visions/tank/h_fov" {value 60}}
        }
    }
}
```

- 单个任务可写在 `extensions/map/single/example/0.mi.gem`，内容为 `{mission {include "/map/mymenu/show.mi"}}`。批量匹配[普通脚本](#patterns)或[任务](#mission)只能写在清单中。
- 仍按模组加载顺序处理。同一模组先读 `manifest.gem`，再按规范化相对路径的字典序读分文件。两处对同一目标的指令都会执行，不要重复写相同修改。需要跨文件指定顺序时可继续在清单里集中声明。
- 需要原生兼容时，在[清单](examples/freya/extensions/manifest.gem)写 `{extension {prefer_extension}}`，对两种写法声明的目标均生效。仅有分文件时默认不排除原生副本。每个模组至多 4096 份分文件；`.inc` 片段和 `config.json` 不会被当成规则。示例中的[六份雷达规则](examples/freya/extensions)需要原模组资源，并非独立模组。

**English:** Mirror the path relative to `resource/` under `extensions/` and append `.gem`. Use targetless declarations as above, without an `extension` wrapper. The optional manifest runs first, followed by per-target files in normalized path order. Both contribute edits; avoid duplicating them. Manifest-level `prefer_extension` covers both forms. Keep mission globs in the manifest.

## 传统清单示例 / Manifest example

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

**扩展优先，原生兼容。** 从 17.4.1 开始，如果希望同一份模组既能直接在游戏中使用，又能让管理器只按扩展清单编译指定脚本，在 `extension` 的第一层加入 `{prefer_extension}`。例如随包提供：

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
- **按整份文件排除，而非只删一行导入。** 兼容入口里的其他必要修改也要写进扩展清单。若只想排除某个文件，或原生版在别处注册，可单独写 `{prefer_extension "/set/vision/vision.set"}`，可重复，也可和无参数形式并用。使用精确路径，不用通配符。没有对应副本的普通脚本路径无操作。
- 只在清单顶层声明。即使 `when` 条件不成立，自动接管的兼容副本也不参与合并，防止原生内容绕过条件。若该副本原本会被游戏选中，管理器会在末位补丁中写入有效内容；没有可替代的原版、其他来源或扩展结果时拒绝编译。不要用它来尝试隐藏游戏中唯一存在的新文件。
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
- `remove` 删除指定节点，不能删除整个文件。选择器以 `/` 逐级定位，忽略值外层引号。花括号中未加引号的结构键先精确匹配，找不到时允许 ASCII 大小写不同，例如 `extender:inventory/Box` 可以命中 `{extender "inventory" {box}}`。保留原拼写，不产生大小写警告。候选不唯一时仍报错。此规则也适用于 `exists`、`equals` 的选择器和节点插入锚点。引号中的名称、冒号后的标识、宏调用和参数值仍区分大小写。`define:medic` 匹配 `(define "medic" ...)`；`item:kit` 匹配 `{item "kit" ...}`；具名宏调用可用 `模板名:实例名` 匹配 `name(...)`。
- 每一级必须唯一；未匹配、重名、路径越界、片段缺失都会导致本轮扩展编译失败，不提交部分结果。节点选择器不支持通配符。不要使用文件系统绝对路径。

## Arithmetic

从 17.13 开始，`modify` 可对单个数字或宏调用参数做四则运算。`{add 3}` 加 3，`{sub 3}` 减 3，`{mul 1.5}` 乘 1.5，`{div 2}` 除以 2；`{value 3}` 仍是设为 3。计算使用执行到这条规则时的值：原值 70，先加 3 再乘 2 得 146，反过来得 143。重新审查从源文件开始，不会在上次的补丁上重复运算。

**批量增加对人伤害**：在 `extensions/manifest.gem` 中，对下列六个目录内所有 `("human health" damage(...))` 调用的数字各加 3。`damage(70)` 变成 `damage(73)`，`damage(65)` 变成 `damage(68)`；不会改 `"armor health"`。若只想修改步枪，可将目标改为 `"/set/stuff/rifle/**/*"`。

```text
{extension
    {patch "regex:/set/stuff/(rifle|mgun|pistol|smg|gun|bazooka)/.*"
        {modify "/" {each_arg "human health" "damage" {add 3}}}
    }
}
```

如需让玩家设置增量，把 `{add 3}` 换成 `{add $config.damage_bonus}`，并在 `extensions/config.json` 声明数字选项：

```json
{"options":[{"id":"damage_bonus","type":"number","default":3,"min":-20,"max":20}]}
```

也可以只改一个普通字段或指定的一次宏调用。以下是分别放入相应 `patch` 的独立示例：

```text
; {mass 5.3} → {mass 2.65}
{modify "from/mass" {div 2}}
; set/stuff/rifle/.presets 里半自动步枪的宏调用
{modify "define:semi_rifle/human health" {arg "damage" {add 3}}}
; ("penetration" args 10 7.5 2) → ("penetration" args 10 15 2)
{modify "from/penetration" {arg "%1" {mul 2}}}
```

- `arg` 要求唯一调用和指定参数；位置参数从 `"%0"` 开始。`each_arg` 在指定节点下递归查找所有同名调用，`"/"` 表示整个文件。宏名和参数名精确匹配。没有该调用或参数则跳过。共享预设按源码修改一次，不会为每件引用它的武器重复加成。它不展开继承链或推算游戏内最终伤害。
- 仅接受未加引号的十进制数字，绝对值不超过 10 亿，最多六位小数；每步四舍五入到六位小数，恰好一半时远离零。除零、溢出、重复参数、以变量、表达式或多个值作为操作目标会报错，不提交部分补丁。`$config` 数字在计算前替换。需要同时修改同一值时按加载顺序和声明顺序叠加，重叠规则会重复生效。

**English:** `modify` accepts `add`, `sub`, `mul` and `div` on a numeric leaf or macro argument. Use `arg` for a unique call (positional arguments start at `%0`), or `each_arg` for all matching calls beneath a node, skipping absent arguments. `/` means the entire file. The example adds 3 to explicit human damage values, not armor damage. This edits source literals, not inherited runtime values. Numeric options are substituted first. Operations stack in load and declaration order. Use unquoted decimals within ±1 billion, up to six fractional digits; ties round away from zero. Division by zero, overflow, ambiguous or nonnumeric values abort the build.

## Patterns

从 17.12 开始，可在 `extensions/manifest.gem` 的 `patch` 和 `merge` 目标中使用通配符或正则。普通脚本从虚拟根目录 `/` 开始，不含 `resource`。以下示例只改文件中直接声明的 `from/mass`，不修改缺少该字段的脚本：

```text
{extension
    {patch "/set/stuff/**/*.weapon"
        {when {exists "from/mass"}
            {modify "from/mass" {value 6}}
        }
    }
}
```

若想按文件名选择多个目标、共用同一个片段，例如两个自定义表 `/set/example/east.set` 和 `/set/example/west.set`，在清单中写：

```text
{extension
    {merge "regex:/set/example/(east|west)\.set" {file "extensions/changes.inc"}}
}
```

- `*` 匹配同一级内任意数量的字符，`?` 匹配一个字符，独立的 `**` 匹配零级或多级目录，每条最多一个。`regex:` 后为 .NET 正则，默认忽略大小写，匹配完整路径（包括开头的 `/`），单次超时 50 毫秒。例如 `/entity/-vehicle/*/tank_medium/**/*.def`。
- 只匹配管理器支持的普通 GEM 脚本，包括原版、DLC、排在当前模组之前及当前模组的原生脚本、之前已执行 `create` 的目标。散文件和资源包同样处理。不会改到后续才新增的文件、任务、二进制资源、扩展文件或专用的 `set/interaction_entity/construction/placement.inc`。
- 外层 `when` 控制整条规则，`patch` 内层 `when` 对每个文件独立判断。不同规则按声明顺序叠加；重叠模式不会自动删除重复的普通节点。`{prefer_extension}` 同样排除本模组匹配的兼容副本，即使外层条件不成立。强制覆盖的目标跳过，其他文件照常处理。
- `create`、分文件、片段来源、`include`、显式 `prefer_extension` 和节点选择器仍须精确指定。自动导出不会把精确修改扩大为批量规则。
- 生效的模式未匹配任何脚本、正则错误、操作无法执行或超过限制时整次编译失败。单条最多 4096 个匹配；每次审查最多 512 次模式展开（自动排除兼容副本另计一次）、16384 个展开后操作（含内层条件），普通脚本输出最多 4096 份、合计 64 MiB。

**English:** Manifest `patch` and `merge` accept absolute resource globs or `regex:` expressions matching the entire path, including the leading slash. `*` and `?` stay within a segment; one standalone `**` can span zero or more directories. Regex matching is case-insensitive by default and times out after 50 ms per match. Eligible files are supported non-mission scripts from stock, current and earlier layers, including prior `create` operations. The dedicated placement entry is excluded. Outer guards control a rule; inner `patch` guards run per file. Overlapping edits run in order. Forced overrides are skipped. Sidecars, `create`, fragment sources, explicit fallback paths and node selectors remain exact. An active pattern with no matches or any failed edit aborts the build.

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
- 编译时检查最终资源中的静态导入及其依赖，允许来自原版、其他启用模组或本轮 `create` 的脚本。缺失、路径越界、循环引用和无法静态解析的导入会阻止提交。只写游戏的 `(include "...")`，不要在源脚本中写扩展指令。

**English:** Use `append "selector" first|last` or `append "selector" before|after "include:path"` followed by one or more nodes. Anchors are unique direct children. Without an explicit position, an existing equivalent import stays in place. An explicit position moves it. The manager checks final dependencies and rejects missing or cyclic imports.

## 模组配置 / Mod settings

在模组根目录添加 UTF-8 的 `extensions/config.json`，不放在 `resource/` 内。玩家启用模组后，在「当前排序」对应行点击「配置」。保存会重新审查，应用后游戏才会使用新补丁。只声明配置而不引用它，不会改变游戏。可直接参考示例：[五种控件](examples/configurable/extensions/config.json) · [条件清单](examples/configurable/extensions/manifest.gem) · [参数化片段](examples/configurable/extensions/radar.inc)。这是演示结构，不会注册或替换游戏中的雷达。

```json
{
  "options": [
    {"id":"enabled","type":"toggle","label":"启用","labelEn":"Enabled","default":true},
    {"id":"mode","type":"dropdown","label":"模式","default":"sweep",
      "choices":[{"value":"sweep","label":"旋转"},{"value":"fixed","label":"固定"}]},
    {"id":"title","type":"text","label":"呼号","default":"Freya","maxLength":32},
    {"id":"seconds","type":"number","label":"周期","min":10,"max":60,"step":0.5,"default":25},
    {"id":"range","type":"slider","label":"范围","min":100,"max":600,"step":10,"default":400}
  ]
}
```

- 每个选项必填 `id`、`type`、`default`。ID 区分大小写，用字母或下划线开头，其余为字母、数字或下划线，限 ASCII，最多 64 字符。配置限 256 KiB、1–128 项。可用 `label`、`description` 和对应的 `labelEn`、`descriptionEn` 设置双语文案。下拉项按 `value` 匹配，不按标签或下标匹配。
- 数字框、滑条默认范围 0–100，步长 1；支持负数和最多六位小数，范围不超过 ±10 亿。最大值、默认值相对最小值须对齐步长，滑条最多一百万步。文本默认上限 128，最长 256。下拉列表最多 256 项，值非空、不重复、最长 128。文本与下拉值不允许双引号、反斜杠、控制字符。
- `{config "enabled"}` 等同于 `{config "enabled" true}`。两层 `when` 都支持 `{config "mode" "fixed"}`、`{config "mode" ne "sweep"}`。运算符默认 `eq`，另有 `ne`；数字额外支持 `lt`、`le`、`gt`、`ge`。可以与同层条件组合，示例：`{when {all {config "range" ge 500} {exists "radar/range"}} {modify "radar/range" {value $config.range}}}`。
- 在清单、分文件和引用的扩展片段内使用独立标记 `$config.id`。写成 `{value $config.title}`，不要给标记加引号。文本和下拉值自动带引号，数字和布尔值直接输出。不会替换注释、引号内文字或普通游戏文件，不递归展开。引用不存在的选项会报错。先展开当前文件，再计算分支。
- 设置只保存在本机 `%LOCALAPPDATA%\GEMManager\Options`，按模组 ID 隔离，与玩家配置和排序列表分开。只保存非默认值。作者更新时请保持选项 ID 和下拉值稳定；失效选项回退到新默认值。联机玩家需自行确保配置与最终补丁一致。

**English:** Add [config.json](examples/configurable/extensions/config.json) in the `extensions/` directory. In **Load order**, click **Settings** on the enabled mod, save and apply. Use `config` in either level of `when`, with `eq` (default), `ne` or numeric `lt/le/gt/ge`. Use standalone `$config.id` tokens in the manifest, per-target rules or extension fragments. Strings are quoted automatically; numbers and booleans are not. Overrides are local per mod ID, not part of exported load orders.

## when

**条件补丁只由作者手写，导出扩展包不会猜测或生成条件。** 在清单里用 `{when {条件} {指令} ...}` 包住一条或多条指令。例如，仅当目标工坊模组排在本补丁之前，并且它提供的文件已出现时，才考虑把原值 45 改为 60：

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

示例 ID 和字段为占位。`config` 在两层都可用，其他条件仅适用于各自层级：

| 位置 | 条件 | 含义 |
| --- | --- | --- |
| 两层通用 | `{config "range" ge 500}` | 读取当前模组自己的配置，支持与同层其他条件组合。 |
| `extension` 内 | `{mod "1234567890"}` | 当前列表已启用该模组，不限先后。也可写 `workshop/1234567890` 或 `local/文件夹名`；不用显示名。 |
| `extension` 内 | `{before "local/Example"}` | 目标模组已启用，且排在本模组前面（优先级更低）。修改对方新增脚本时推荐用此条件。 |
| `extension` 内 | `{file "/set/example.inc"}` | 原版、先前或本层的原生资源、此前的 `create` 已提供该虚拟文件。包含资源包内文件，不检查电脑上的任意路径。 |
| `patch` 内 | `{exists "root/key"}` | 当前目标脚本中存在该节点。文件或节点缺失为假；重名歧义仍报错。 |
| `patch` 内 | `{equals "root/key" 1 2}` | 叶子节点的完整参数序列与给定值逐项相同。区分 `1`、`1.0` 和 `"1"`；不作数值运算。 |

两个层级都支持 `{all ...}`、`{any ...}`、`{not {条件}}` 和嵌套 `when`。同一层级的条件组合最多嵌套 16 层。清单条件可控制 `patch`、`create`、`merge`、`mission`；脚本条件按书写顺序读取之前修改后的内容，一次判定控制整组操作。条件不成立时跳过整个分支，不要求其中的文件或选择器存在；命中后仍按正常规则严格检查。所有判定都发生在管理器审查／应用时，不在游戏内执行。悬停「当前排序」的 **扩展** 标记查看实际判断的分支数，外层跳过的内层不计入。

**English:** Hand-author `when` in the manifest. At the top level `mod` checks the active list, `before` requires a lower-priority mod and `file` checks installed resources up to this layer. Inside `patch`, `exists` checks a selector and `equals` matches the current leaf arguments exactly. Use `all`, `any` and `not` to combine conditions. Only matched branches run. Hover over **EXT** in the load order to see counts. Export never infers conditions.

## 片段合并 / Sparse merge

```text
{extension
    {merge "skills" {file "extensions/fragments/skills.inc"}}
}
```

`merge` 对已有目标按标识合并片段，不把省略的同级节点当成删除。可使用受支持的虚拟脚本路径，也可使用 `skills`、`specialties`、`fortify`、`item:/set/stuff/...` 或下表入口名。`skills` 等使用完整的宏定义作为片段；`unit_registry`、`right_emplacement` 只提供容器内的整行，物品只提供容器内的字段。注册表行、建造动作及不可拆分的逻辑块整体替换。删除字段请显式用 `remove`。

## mission

将菜单片段放在 `resource/map/mymenu/show.mi`，内容为放在 `{mission ...}` 内部的原生语句，**不再套一层 mission**。从 17.11 开始，在 `extensions/manifest.gem` 中用一条规则即可导入所有已安装的原版和 DLC 单人、多人任务：

```text
{extension
    {mission "map/**/*.mi" {include "/map/mymenu/show.mi"}}
}
```

| 目标 / Selector | 匹配范围 / Matches |
| --- | --- |
| `map/**/*.mi` | 所有单人和多人任务 / All missions |
| `map/single/**/0.mi` | 单人任务入口 / Single-player `0.mi` |
| `map/multi/**/campaign_capture_the_flag.mi` | 全部已安装的原版及 DLC 征服任务 / All installed stock and DLC Conquest missions |
| `map/multi/**/campaign_*.mi` | 多人目录中以 `campaign_` 开头的任务 / Multiplayer campaign files |
| `map/single/0?-usa/**/0.mi` | `0` 后有一个字符的美军战役目录 / One character after `0` |
| `regex:map/multi/(?:[^/]+/)*(battle_zones\|frontlines)\.mi` | 两种指定模式 / Either named mode |

- 任务的模式匹配只能写在清单中的 `mission` 目标上。`*` 匹配同一级内零个或多个字符，`?` 匹配同一级内一个字符，独立的 `**` 匹配零级或多级目录（每条最多一个）。路径使用正斜杠，按完整路径匹配。`.mi.gem` 分文件仍只能操作自身路径，`include` 和显式 `prefer_extension` 仍要求精确路径。自动导出不推测通配范围。
- 前缀 `regex:` 启用 .NET 正则，默认忽略大小写，匹配整个相对路径；直接写 `\.mi` 即可。每次匹配超时限制 50 毫秒。无论模式如何，候选始终限已安装的 `map/single/` 和 `map/multi/` 下的原版与 DLC `.mi` 文件，不含其他模组新增的任务或菜单片段。
- 来源是同一模组提供的 `/map/` 下的 `.mi`，不得位于上述两个任务目录。放在 `resource/map/` 的原生片段由游戏直接读取，不替换配置。纯扩展片段见下文。对同一任务可以写多条声明，排序靠前的导入在前，相同路径只导入一次。已有其他模组修改任务时先处理任务正文。合并关闭时清单完全不生效。
- 清单无匹配、找不到片段、识别出循环引用或目标任务无法读取时，本轮编译失败。上限：2048 条任务声明、2048 个匹配目标、单任务 64 条新增导入、任务输出合计 384 MiB。
- 任务兼容性检查跟踪可识别的静态 `.mi` 导入并比较不同菜单的实体编号、事件、触发器和增援名称。它不执行游戏脚本，不尝试修正重复标识。正式使用前请在游戏内测试。

### 纯扩展任务片段 / Extension-only mission fragments

从 17.14 起，可把[开局片段](examples/mods/gem_conquest_hook/extensions/map/gem_conquest_hook/start.mi)放在 `extensions/map/gem_conquest_hook/start.mi`，再用[清单](examples/mods/gem_conquest_hook/extensions/manifest.gem)批量引用：

```text
{extension
    {mission "map/multi/**/campaign_capture_the_flag.mi"
        {include "/map/gem_conquest_hook/start.mi"}
    }
}
```

1. 管理器按模组读取配置，展开清单并判断条件。只为实际需要导入的任务准备片段。
2. 用**同一份配置**展开片段中的独立词元，例如 `{delay $config.delay}` → `{delay 7.5}`。引号和注释中的文本不替换。片段写原生任务语句，不套 `{mission …}`，也不在片段中写扩展指令。
3. 检查片段结构和可识别的静态 `.mi` 导入。同模组 `extensions/map/` 中被引用的子片段也会编译。选项不存在、循环引用、缺少文件或输出路径与原版、原生文件或其他扩展片段冲突时停止生成补丁。建议使用模组专属子目录。
4. 每个片段只在补丁的 `resource/map/` 下生成一份。每张目标地图只导入一次，未引用的片段不写出。重新应用时从源文件重新编译。

**English (17.14+):** A `mission` rule can import a loose fragment from `extensions/map/` instead of `resource/map/`. Only active references are compiled. The manager resolves standalone `$config.id` tokens with the owning mod's settings snapshot, checks the fragment and recognized nested `.mi` imports, then adds the include to each matching mission. A single compiled copy is emitted under `resource/map/` in the generated patch. Use a unique output path: collisions fail instead of overwriting other files. Native fragments remain literal.

**English (matching):** Use native mission statements without an outer `{mission ...}`. The `map/**/*.mi` rule targets all installed stock and DLC missions under `map/single/` and `map/multi/`, not new mod campaigns. Use mission patterns only in manifest `mission` targets. Use `*` for zero or more characters within a segment, `?` for one character, and one standalone `**` for zero or more directories. Prefix a full-path .NET expression with `regex:` (case-insensitive by default, 50 ms per match). Sidecars, include paths and explicit `prefer_extension` paths stay exact. Overlapping rules deduplicate imports. With merging disabled these rules are inactive. Missing files, unmatched patterns, invalid expressions, timeouts or detected cycles stop compilation.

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
- 从低到高按模组顺序处理；同一模组先处理原生文件，再依清单顺序编辑同一目标。完整原生文件仍相对原版计算差异，包含原版字段的省略删除。扩展指令编辑的是当时生效的文本，不会更改源文件。换序后需重新审查并应用。
- 扩展清单只处理静态文本，不执行作者代码；能编译不代表游戏一定接受所写的字段、单位或宏。单文件上限 8 MiB。
