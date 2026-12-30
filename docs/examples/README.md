# 纯扩展示例 / Extension-only mods

使用 [GEM Manager 17.14.0 或更高版本](https://github.com/AIRsLight/GEM-Manager/releases/latest)。[basics/](basics/) 是三段可直接复制的工坊入门代码，[mods/](mods/) 是四个可独立启用的完整示例。

## 工坊入门代码 / Workshop snippets

下面每个文件都是一份完整的清单。任选一个，复制为自己模组的 `extensions/manifest.gem`，与 `mod.info` 放在同一个模组中。已有清单时，只把需要的 `{patch …}` 放在现有的 `{extension …}` 内，不要重复外层。不要直接把 `basics/` 当作模组启用。

| 清单 / Manifest | 效果 / Result |
| --- | --- |
| [注册新单位 / Register a unit](basics/register-unit.gem) | 在 `set/registry/unit.reg` 的 `units` 中追加 `gem_demo_crate`，复用 `inf_crate_ger` 的视图。若已有同名条目则跳过。这里只登记视图映射，不会创建实体或加入购买菜单。 |
| [删除字段 / Remove a field](basics/remove-field.gem) | 只删除原版医疗包 `set/stuff/med/medkit` 的 `{preloaded}`。用 `exists` 检查该字段，已删除时跳过。 |
| [修改单个字段 / Modify one field](basics/modify-field.gem) | 将同一医疗包的 `item/mass` 由 `2` 设为 `1.5`。物品栏中的 `item/inventory/weight` 是另一个字段，保持原值。 |

Each snippet is a complete manifest. Copy **one** to `extensions/manifest.gem` in a mod with a `mod.info`. To combine snippets, put their `patch` blocks inside a single `extension` block. Do not install `basics/` as a mod. Registration adds a unit-to-view mapping only, not an entity or purchase entry. The medkit examples remove the optional `preloaded` flag and change `mass` without changing inventory `weight`.

## 完整示例 / Installable examples

1. 从 [mods/](mods/) 选择示例，把整个 `gem_…` 文件夹复制到游戏的 `mods/` 下，例如 `mods/gem_conquest_hook/mod.info`。保留文件夹名和以点开头的文件。
2. 在管理器中启用示例，打开「生成合并补丁」。在「当前排序」里点「配置」调整参数。
3. 审查最终结果，确认后应用。改动配置、排序或模组后请重新应用。仅用游戏自带管理器启用这些示例不会生效。

| 示例 | 默认效果 | 适合参考 |
| --- | --- | --- |
| [01 轻武器伤害](mods/gem_small_arms/extensions/manifest.gem) | 对匹配的步枪、狙击步枪、手枪和冲锋枪脚本，分别把显式对人伤害加 3，如 70 → 73、65 → 68。 | 正则匹配、`each_arg`、数字框和下拉框。只改 `"human health"` 的 `damage` 数字，不改对装甲伤害，也不重复修改继承值。 |
| [02 栓动步枪](mods/gem_bolt_action/extensions/set/stuff/rifle/.presets.gem) | 只把 `bolt_action` 仍为 `120 120` 的射程改为 `130 130`，独用时对人伤害加 3。 | 同路径分文件、`equals` 和跨模组条件。如果启用了 `local/gem_small_arms`，伤害交给 01，交换顺序也不会叠加。改文件夹名时记得同步改条件。 |
| [03 步兵补给箱](mods/gem_field_supplies/extensions/manifest.gem) | 原版五个阵营的步兵补给箱补给量翻倍，已有医疗包时不再加入。 | 路径通配符、参数乘法、滑条、开关、`exists` 和 `append`。同路径模式的其他模组箱子也可能命中。 |
| [04 征服地图脚本](mods/gem_conquest_hook/extensions/manifest.gem) | 所有已安装的原版和 DLC 征服任务导入同一个开局脚本，默认延迟 2 秒设置 `gem_conquest_hook/ready` 事件。 | 一条 `mission` 规则批量导入，片段先编译再引用。没有弹窗或战斗数值变化，不包含其他模组新增地图。 |

## 验证征服脚本 / Verify the Conquest hook

把[配置](mods/gem_conquest_hook/extensions/config.json)中的延迟通过管理器改为 7.5 秒。对照[源片段](mods/gem_conquest_hook/extensions/map/gem_conquest_hook/start.mi)，在补丁里检查这两处：

- `map/gem_conquest_hook/start.mi`：`{delay $config.delay}` 变为 `{delay 7.5}`，整个补丁只生成一份共享片段。
- `map/multi/…/campaign_capture_the_flag.mi`：每张图的 `{mission …}` 内只加一次 `(include "/map/gem_conquest_hook/start.mi")`。调整延迟不需要改写每张图的脚本逻辑。

要换成自己的脚本，在 `start.mi` 的 `actions` 中添加命令，或替换片段内容。不要再套一层 `{mission …}`。使用独有的文件路径、事件和触发器名字。管理器检查导入和文件结构，不执行游戏内动作。详见[扩展协议](../extensions.md#mission)。

## English

Use **GEM Manager 17.14.0+**. Copy any complete `gem_…` directory from [mods/](mods/) into the game's `mods/` directory. Keep names and dotfiles intact. Enable the mod and **Build merge patch**, edit **Settings**, review and apply. Reapply after changing settings or load order. There are no native resources or third-party dependencies.

1. **Small Arms Damage** adds a configurable bonus to each explicit numeric human damage argument in the selected weapon scripts, leaving armor damage alone.
2. **Bolt-Action Rifles** changes the default range only when both values still equal 120. With `local/gem_small_arms` enabled, only that mod applies the damage bonus, in either order.
3. **Infantry Supplies** scales supply and optionally adds one medkit if missing. The glob matches the five stock factions and can also match compatible modded crates.
4. **Conquest Mission Hook** sets a private event after a configurable delay. It targets installed stock and DLC Conquest missions only. Set the delay to 7.5 and check for `{delay 7.5}` in the single generated `start.mi` and one import per mission. Put your actions inside the fragment, without another mission wrapper. The manager validates imports; it does not simulate gameplay.

[freya/](freya/) 和 [configurable/](configurable/) 是语法片段，不是完整模组。These two directories are syntax references, not installable mods.
