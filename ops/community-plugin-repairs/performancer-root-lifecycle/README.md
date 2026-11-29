# Performancer：失效 root 的生命周期保护

Performancer 1.2.6.10 的 DynamicBone 优化分支在判断无需更新时直接调用 `ApplyParticlesToTransforms`。当组件仍在、root 已销毁而粒子缓存残留时，这条路径绕过原生 `UpdateDynamicBones` 的 Unity null 保护。补丁仅在两个 Harmony hook 的最前方识别对应 root 失效：prefix 返回 `true`，让原生 LateUpdate 接手；postfix 直接返回，避免读取位置、更新倒计时或缓存。

正常 root 继续执行完整原优化逻辑。新增判断最多进行三次固定类型检查、一次 root 读取和一次 Unity `Object.op_Equality` 调用，没有每帧粒子扫描、异常吞掉、删组件、重建骨树或持久状态。真实 null 和 Unity 已销毁对象的伪 null 均覆盖。恢复 root 后，下次调用重新进入原优化分支；补丁不修复正常 root 下原有的其他缓存错误。

| 准确身份 | 值 |
| --- | --- |
| 输入 DLL | `Performancer.KoikatsuSunshine.dll` |
| 输入 GUID / BepInEx 版本 | `starstorm.performancer` / `1.2.6.10` |
| 输入 SHA-256 | `bace0307c112620e864d549b5898243e95ffa479b377f3cc1d2767bc3a189c66` |
| 候选 BepInEx 本地修订 | `1.2.6.12` |
| 冻结候选 SHA-256 | `2a7f1e66eccd0b9e886b9df86cc221fa5bf46e85649d25817893d22dba30eceb` |

`1.2.6.11` 已被作者开发分支使用，因此本地修订选 `.12`。这不是作者发布的新版本；已核本地作者源码/发行记录中未见 `.12`，不能推断作者未来不会使用相同数字。以 GUID、SHA 和本目录来源记录识别候选。AssemblyVersion 保持 `1.0.0.0`，AssemblyFileVersion 与原 `Version` 常量保持 `1.2.6.10`；只更新 `BepInPlugin` 版本参数，避免扩大修改范围。

## 依赖身份：Studio 与主游戏必须分清

验证推荐传入 **CharaStudio** 的原生程序集。早期冻结构建使用主游戏程序集，并非 publicized 编译引用。两套程序集 SHA 不同，补丁器只接受下表两个已审字节，并检查三个变体准确的原生 root guard。

| `GameAssemblyPath` 对应来源 | SHA-256 |
| --- | --- |
| **首选** `CharaStudio_Data/Managed/Assembly-CSharp.dll` | `ef0896bfc9ec4475825d3003281b699be3c21f54f3cfea77a0f2b622a3c29b89` |
| `KoikatsuSunshine_Data/Managed/Assembly-CSharp.dll` | `d6a1fc24375fdc05165dfd268f524df373a844ef43847dd5818e13b0c7dd9924` |

两个文件中的 `UpdateDynamicBones` 和粒子列表仍为 private。独立比较核实三个完整 `UpdateDynamicBones` 方法的 93、93、94 条 CIL、locals、分支、异常区及方法属性一致。所有变体入口的前六条指令均读取 root、调用 Unity equality、失效时返回。`DynamicBone` / `DynamicBone_Ver01` 使用 public 字段 `m_Root`，`DynamicBone_Ver02` 使用 public 字段 `Root`。同名版本的未知、publicized 或改写程序集均拒绝，不能只按文件名替代。

## 复现验证

需要 .NET 10 SDK、准确原插件、上述原生程序集、BepInEx 自带的 Mono.Cecil **0.10.4.0**（SHA `7ae470288fff4a402899c254d0a76cefef55877f5c54f96e83c797cc5bb6e2f6`）。这些依赖由使用者自行提供；公共目录不含第三方 DLL 或反编译全文。

在 PowerShell 运行，替换示例路径。`ArtifactsPath` 必须是尚不存在的私有目录，位于公共仓库和真实 runtime/content 目录之外。脚本拒绝原地覆盖、仓库输出和链接目录。所有编译中间产物及提取 CIL 均写入该目录。

```powershell
./verify.ps1 `
  -InputPath 'X:/private/original/Performancer.KoikatsuSunshine.dll' `
  -GameAssemblyPath 'X:/KKS/CharaStudio_Data/Managed/Assembly-CSharp.dll' `
  -AlternateGameAssemblyPath 'X:/KKS/KoikatsuSunshine_Data/Managed/Assembly-CSharp.dll' `
  -CecilPath 'X:/KKS/BepInEx/core/Mono.Cecil.dll' `
  -ArtifactsPath 'X:/private/performancer-root-verification'
```

`AlternateGameAssemblyPath` 可省略；提供时会比较 Studio/主游戏原生方法，并用另一程序集再次生成候选。`InputPath` 可指向原插件备份，`GameAssemblyPath` 的安装布局用于只读解析 BepInEx 属性依赖，需保留同安装的 `BepInEx/core`。脚本不加载游戏程序集执行，不扫描或修改 live 配置，不安装候选，不启动 Studio。

输出包括：`candidate/Performancer.KoikatsuSunshine.dll`、对应 `.receipt.json`、`original-probe/result.json`、`candidate-probe/result.json`、`metadata-audit.json`、`audit-negative-tests.json`、拒绝记录及 `verification-summary.json`；提供两套依赖时另有 `native-assembly-comparison.json`。重复运行请使用新产物目录，不能覆盖冻结候选。

补丁器 CLI 使用已构建的 `Patcher.dll`，各输出同样要求新路径：

```text
dotnet Patcher.dll patch <exact-original> <exact-game-assembly> <new-candidate>
dotnet Patcher.dll probe <original-or-receipted-candidate> <exact-game-assembly> <synthetic-template> <new-probe>
dotnet Patcher.dll audit <exact-original> <candidate> <exact-game-assembly> <new-report>
dotnet Patcher.dll audit-tests <exact-original> <candidate> <exact-game-assembly> <new-report>
dotnet Patcher.dll compare-native <exact-studio-assembly> <exact-main-game-assembly> <new-report>
```

## 验证结果与准确范围

| 检查 | 结果 |
| --- | --- |
| 原件合成执行 | 100 项；36 项具名回归用例预期失败，64 项原行为通过 |
| 候选合成执行 | 100/100 通过 |
| 输入 / 输出拒绝 | 7/7：未知输入、补丁二次输入、错误游戏程序集、原地覆盖、已有输出、runtime 输出、仓库输出 |
| 审计反向用例 | 12/12：方法体、原 suffix、root 字段、Unity equality、返回值、分支、版本、GUID、常量、字段篡改均被拒绝 |
| 生成确定性 | 重复生成、Studio/主游戏两种已核依赖均得到冻结 SHA |
| 构建 | 补丁器与夹具均 0 warnings / 0 errors |

测试执行从准确原件/候选提取的**完整 prefix、完整 postfix 及三个 collider predicate，共五个真实方法体**，不是重新用 C# 写一份 root 判断替代待测逻辑。分支、操作数、局部变量和异常区由复用的 Cecil 克隆器迁移到自造依赖夹具。三个原生 `UpdateDynamicBones` 则提取真实开头六条 root gate 指令，把 guard 后的物理计算替换成可观察计数器。

覆盖三变体的真实 null、Unity 伪 null、有效 root、残留 destroyed 父粒子、Start 前无缓存、root 恢复、有效→失效→恢复；正常 idle Apply/Ver02 Init、更新倒计时、位置/力变化、collider 变化、DBDE/KKPE、空粒子、零权重、优化关闭、VideoExport；另有 unrelated MonoBehaviour 和 null instance。正常 root 的原有异常仍传播。固定工作量用例统计 1,000 次 hook 配对的 equality 调用，无每帧时间/性能结论。

Unity equality、位置读取、粒子 Apply、配置及外部集成状态都是合成替身。测试不证明 Unity 原生物理、实际帧率/CPU、Harmony 与全部插件的组合效果、用户场景或作品安全；这些由独立的真实运行验收负责，本目录不借用其结论。

## CIL 与 metadata 差异

94 个原方法中仅修改 `Performancer.HookPatch/Hooks::DynamicBonesBeforeLateUpdate` 与 `DynamicBonesAfterUpdate`；其余 92 个方法体不变。分别在原 534 / 52 条指令之前插入 39 / 36 条指令。自动审计固定新增 guard 的类型、字段、Unity equality、返回值和跳转目标，并比较原完整 suffix 的指令、操作数、分支目标、locals、MaxStack、InitLocals 和异常区。原分支不会回跳进新 guard。

唯一的定义 metadata 值变化是 `Performancer.Performancer` 的 `BepInPlugin` 构造参数 2：`.10` → `.12`。审计比较 assembly/module 属性、MVID、引用程序集、类型/成员定义、属性/事件、参数/泛型、常量、资源、custom attributes 与原始 security declaration blob；没有新增类型、方法、字段或 AssemblyRef。

这是**定义与语义级比较**，并非二进制布局逐字节相同：新增三个 root 字段 MemberRef；Cecil 去掉未被正文引用的 `SecurityPermissionAttribute` 构造器 MemberRef 与 `SecurityAction` / `SecurityPermissionAttribute` 两个 TypeRef，但保留实际安全声明 blob。PE 时间戳固定为 0，表索引、RVA/布局由 Cecil 重排。这些准确引用表差异也由审计断言并写入报告。

## 安装交接

本目录只生成候选。主维护者另行负责备份、退出进程、部署、确认 BepInEx 版本/哈希、开启优化、真实机制与性能对照，以及 GitHub 留存。回退应使用原件哈希对应的备份并恢复之前记录的配置值。不要把测试 Probe DLL 放入 plugins，也不要用删除组件或重新建立骨树代替验证。

来源和复用说明见 [SOURCES.md](SOURCES.md)；可公开的脱敏验证摘要见 [verification-summary.json](verification-summary.json)、[metadata-audit.json](metadata-audit.json) 与 [native-assembly-comparison.json](native-assembly-comparison.json)。

## 参考安装的后续实机验收

精确冻结候选已在真实Studio完成开关对照，优化最终开启且全测量窗口0错误；有效骨骼的正常优化仍被观测到。具体性能、混淆因素、插件集成边界和配置见[实机与性能记录](RUNTIME.zh-CN.md)。上述合成验证摘要仍保持其原范围，不把游戏验收写成合成套件本身的能力。
