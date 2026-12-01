# Skybox 2 旧场景离线迁移

Skybox 2 从 1.0 升到 2.0.0 后，旧场景里的天空可能变成占位球或一片黑。两个版本对同一组天空使用了不同的物件分类。这个工具逐个确认旧物件的归属，在场景副本中改写对应的四字节分类字段。原档、缩略图、物件变换、材质设置、插件数据及文件尾部都保留。

## 预览和迁移

在本目录用 Python 3.12 创建独立环境，目标目录所在的文件系统须支持硬链接（如 NTFS）。先保留 v1 原档和对应的 mod，再选择要预览的场景 `.png`。

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python -m pip install -r requirements.txt
.\.venv\Scripts\python -B test_synthetic.py -v
$source = Read-Host '要预览的场景 PNG 路径'
.\.venv\Scripts\python -B migrate.py "$source"
```

预览输出 JSON。`patches` 给出命中的物件 `key`、`slot`、`prefab` 和分类偏移，`unchanged_candidates` 说明哪些候选被保留。确认后使用新文件名写出副本。输出必须位于 `migrate.py` 所在目录或其已有子目录内。

```powershell
.\.venv\Scripts\python -B migrate.py "$source" -o .\migrated-copy.png
```

| `status` | 结果 |
| --- | --- |
| `preview` | 找到可迁移物件，列出改动，尚未写出。 |
| `created` | 新副本已写好，`migrated_sha256` 是其 SHA-256。 |
| `existing-identical` | 已有输出与预期逐字节相同，可以直接使用。 |
| `unchanged` | 无符合条件的旧物件，本次未创建输出。 |
| `refused` | 命令以退出码 2 结束。查看 `error`；例如输入输出同名、已有目标内容不同、版本不支持或物件与解析器记录冲突。 |

把副本以新名字放入 `UserData/studio/scene`，在安装了 Skybox 2 v2.0.0 的 Studio 中重开，核对实际天空、位置、旋转及缩放。v2 使用自己的贴图和材质；实测 Cloudy Drinking 的 v2 天空比 v1 暗。若须保留 v1 成片的外观，回退到备份的 v1 mod 与原始场景。需要手动恢复该物件时，在另一份副本里用 **Items → Az → Skybox 2 → Cloudy Drinking** 加入 v2 天空，复制旧物件变换，移除已确认的占位球后另存。

## 支持范围和验证

- 输入为 KKS `SceneInfo 1.1.2.1`，上限 192 MiB。识别独立物件及层级内的物件。带扩展数据时要求 `KKEx` v3；Sideloader Universal Auto Resolver 的 `PluginData` 版本为 `0`。
- 归属须与 `Az.Studio.Skybox2` 精确匹配，组号为 `119911`，旧分类为 `2`，槽位为 `1` 至 `10`。按场景物件键和槽位交叉核对后，将分类换成 `119911002`。原生 v2、其他组、归属不明和未知旧槽位跳过；键冲突、归属记录悬空或已识别物件的槽位矛盾会拒绝整个文件。
- `test_synthetic.py` 从空白场景对象和自造的 1 × 1 缩略图开始，生成带文件夹、十个旧槽位、原生 v2、其他物件及不透明插件数据的场景。测试通过真实 CLI 预览、写入和重跑，将整个输出与独立生成的预期字节比较，并核对原档和既有输出。没有游戏、zipmod 或私人场景依赖。
- 离线记录另外核过一个旧天空和一个四物件混合场景：将输出中获准变更的分类恢复后，整文件与输入逐字节相同；解析出的其他字段一致。离线结果验证的是场景数据。各槽位在具体 Studio 组合中的外观仍需实际重载判断。

工具按实测版本固定 `kkloader 0.1.24` 和 `msgpack 1.2.4`。2026-12-01 的 `pip-audit` 在 `kkloader` 要求的间接依赖 `cryptography 46.0.7` 上报告了 4 个不同的公告编号；已公布的修订版本超出上游 `<47` 约束。此环境限本地离线迁移，依赖审计尚未通过。
