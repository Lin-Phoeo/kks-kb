# Kokyu：Studio 滑条读取正确字段

KKS Kokyu 的 Studio `Speed` 和 `Magnitude` 滑条分别写入 `BreathSpeed`、`BreathMagnitude`，读取当前值时却都调用 `get_BreathRotation()`。切换选中对象或刷新面板时，显示值因此可能来自另一个字段。本工具仅修正两个读取委托，保留 Rotation、所有写入委托、效果算法与默认值。

适用于官方 KoikSunshine Plugins 合集 1.2 中的准确 `KKS_Kokyu.dll`。合集发行号与插件号不同：该 DLL 的插件及程序集仍为 1.0.0，修复不修改版本。

| 文件 | SHA-256 |
| --- | --- |
| 受检原件 | `ad2751af5be75e6a3b0274d6cc31ede1b80b889758845fc2f3c0802d7815faf4` |
| 本工具生成的候选 | `52a24a99d9825e630f48a341a24a1be9a4de2c81dbcd3349a5f0de57ffb68029` |

## 生成和验证

需要 .NET 10 SDK、Python 3.12 或更新版本，以及自行取得的 Mono.Cecil 和准确原件。输出必须为新的独立目录，不能放进源码仓库、插件或用户内容目录。命令生成候选并运行离线验证，不安装或启动游戏。

```powershell
py -X utf8 run.py --original "C:/originals/KKS_Kokyu.dll" --cecil "C:/references/Mono.Cecil.dll" --output "C:/temp/kokyu-readback-check"
```

查看输出中的 `verification-summary.json` 和 `candidate/KKS_Kokyu.dll.receipt.json`。工具先核原件 SHA，再检查三个读取委托的完整五指令形状，仅替换 Speed、Magnitude 两个 `callvirt` 的方法目标。写出前读取序列化结果，逐方法对比指令、局部变量、异常处理、初始化标志和栈大小，并校验程序集身份、引用、成员与内嵌资源保持。

输出会拒绝未知原件、二次补丁、原地覆盖、已有文件、插件/内容目录、仓库和目录链接。不要把生成的 Tool、Probe 或测试运行库复制到游戏。

## 验证结果与边界

已观察到的离线结果：

- 原件的实际三个 getter 在同一组 20 项检查中为 **10 通过、10 失败**。
- 候选为 **20 通过、0 失败**。使用三个互不相同的值、切换选中对象、更新同一对象和只改变 Rotation 的情况，验证读取来源与状态不被 getter 改写。
- 原有 Rotation 读取及空对象异常行为保持。测试没有添加空值兜底。
- 116 个方法中只改变两个 getter，其他 **114 个方法**、所有 setter、程序集引用、成员元数据和资源保持；版本未变。
- 11 项输入/输出拒绝检查通过，包括原件与测试夹具保护、运行目录、仓库、未知提取对象和失效目录链接。

测试从受检 DLL 提取完整 getter CIL，映射到自造的 `OCIChar`、Unity Component 和控制器属性。未载入原插件或运行游戏模块初始化；这证明字段选择修正，不能证明实际 Unity 面板刷新、选择切换、布局或相邻插件交互已经通过。真实安装与游戏验收仍须单独记录。

参考安装另完成20项真实 Studio 只读检查：准确修正版已加载，KKSAPI 创建的三个真实滑条分别绑定到正确生产委托，运行时 IL 字段目标与 Mono JIT 准备通过，配置字节保持。该检查没有构造人物、调用角色 getter 或拖动滑条；实际人物上的选择切换与视觉刷新仍需独立确认，不与离线合成对象对照混称完成。

Cecil 会重写 PE 布局，因此不能将“两个方法变化”表述成整个文件只变两个字节。提取校验按泛型参数位置比较 `GetComponent<T>` 签名，避免把原件的 `!!0` 与合成参数名差别误记为行为变化；补丁自身的完整方法比较保持原始签名。

## 安装、回退与审阅

本工具只提供候选。正常保存并退出 Studio 后，安装方应备份当前 DLL 与相关配置，确认输入仍为受检原件，再只替换候选 DLL。回退时也须先退出，并仅在目标仍为该候选哈希时恢复原件，保护用户后续修改。

审阅重点是两个 lambda 的读取字段、Rotation 和 setters 未变、完整方法集合差异，以及实际 getter 的修复前后对照。运行中不热写插件；原生验证应使用可区分的字段读回及实际委托路径，截图只能补充可见结果。修复范围不包含身体效果调节、算法、参数默认值、卡片格式或生命周期清理。

## 来源与分发

- [官方仓库](https://github.com/obedientGolem/KoikPlugins)
- [准确合集 1.2](https://github.com/obedientGolem/KoikPlugins/releases/tag/1.2)
- [发行标签的 Studio GUI](https://github.com/obedientGolem/KoikPlugins/blob/1.2/src/Shared_Kokyu/KokyuGui.cs)

作者仓库声明 GPL-3.0。本目录只包含自有定向转换工具、合成协作者和说明，不携带第三方完整源码、原 DLL、游戏程序集、用户数据或私人运行日志。公开方法名和哈希用于限定适用对象，原件由使用者从作者取得；原项目、Mono.Cecil 和游戏相关组件保留各自权利范围。
