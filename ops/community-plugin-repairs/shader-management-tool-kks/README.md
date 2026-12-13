# Shader Management Tool KKS 修复工具

为 **KKS 版 Shader Management Tool 2.2.0.0** 生成本地修复候选，不适用于 KK 版 3.2。使用者自备原插件，无需分发第三方 DLL。

## 修好了哪些问题

- 纠正 10 处预设调用的参数顺序，让颜色、Shader、数值、贴图选项对应正确参数。
- 每次应用预设前清空旧剪贴板，避免上次属性混入本次选择。
- 对不存在的预设、越界选择及 7 类角色部位的预设操作增加保护。
- 读取损坏预设时保留原文件，并恢复读取前可用的内存数据。
- 物件批量应用覆盖全部材质槽及未激活的子物件，跳过空槽和混选中的非物件。
- Shader、颜色、贴图通过 Material Editor 应用；启用保留渲染队列时，同时保留原队列并写入 Material Editor 记录，支持恢复默认 Shader。
- 预设转换由最多 4 次合并为 1 次，四项全关时不转换；合入 BranchSafety，修复插入 IL 后的分支安全问题。

**2026-12-12：r34 已部署到日常游戏，日常测试功能结果为 pass。**已通过 16 种属性组合、12 个方法 JIT、含未激活物件的 3 个材质目标及贴图显存读回检查，详见 [验证范围](verification.md)和[脱敏回执](verification-summary.json)。测试会话最后由 runner 强制结束，不记为正常退出。

## 简体中文界面

在启用 IMGUI 和插件翻译的 XUnity.AutoTranslator 中，使用 [Studio 专用词表](localization/KKS_ShaderManagementTool.zh-CN.txt)。关闭 Studio 后，将文件放入 `BepInEx/Translation/zh-CN/Text/Plugins/KKS_ShaderManagementTool/`。已有同插件译表时，先移至翻译目录外备份，再安装这一份，避免重复键的加载顺序影响结果。重启 Studio，检查主菜单是否显示“着色器管理工具”。需要回退时，将新增词表移出翻译目录并恢复备份。

词表保留原始空格和拼写，按完整文本匹配。两种角色入口分别按部位和着色器筛选，应用范围可涉及场景内多个角色。物件入口使用工作区所选物件。Shader 名、预设名和排除词属于实际输入，按原值显示。排除框的英文示例也参与匹配，编辑时请留意空行。

2026-12-13 在 r34 上比对了 45 个唯一固定界面词条，专属缓存全部命中。实机画面抽查了主菜单、预设加载、物件替换、面部、目标筛选、无数据提示六个窗口。其余窗口仅核对固定词条。此次界面抽查后预设文件哈希一致，测试进程等待退出超时后由运行器结束。

附加的[材质预设扩展](preset-studio/README.md)以独立 DLL 提供材质参数预览、单组预设和跨部位搭配，依赖修复版 SMT 与 Material Editor。它不是原版 SMT 内置界面或主修补器的一部分。当前 r16 完成保存 150 条与独立进程冷读 5 条检查，两次均正常退出；在 r13 颜色精度修复上，增加搭配贴图快照、法线预览与 ME 一致性及换 Shader 后撤销验证。衣料、头发、黑白袜与阴影起点的真实材质流程已验证，具体目标、冷读和视觉边界见扩展说明。

## 怎么应用与回滚

1. 关闭该安装的 Studio，用下面的工具生成候选，或使用自己已生成并核对过的 r34 文件。
2. 使用 [安装工具](tools/deploy_candidate.py)：`py tools/deploy_candidate.py install --game-root "<游戏目录>" --candidate "<候选 DLL>" --evidence-dir "<游戏外的新证据目录>"`。它备份当前 DLL、预设和配置后，只替换 `BepInEx/plugins/KKS_ShaderManagementTool.dll`；原件备份永久保留。
3. 启动 Studio，检查实际工作流程。未附验证报告的安装记录为 `staged`；随后可用 `record-validation --receipt "<证据目录>/receipt.json" --verified-report "<实际报告>"` 记录匹配候选哈希的结果。

**回滚：**关闭 Studio，运行 `py tools/deploy_candidate.py rollback --receipt "<证据目录>/receipt.json"`。当前 DLL 仍匹配本次安装时才恢复旧 DLL，不覆盖用户后来修改的预设和配置。

## 支持的文件与生成命令

修复工具按原件 SHA-256 匹配；安装工具可备份任意当前版本。r34 仍报告版本 `2.2.0.0`，因此用哈希区分文件。

| 文件 | SHA-256 |
| --- | --- |
| 支持的 KKS 2.2.0.0 原始插件 | `31AF0E869FB96A0F00A686C910B3E34E31D28BD8E6B1B2D7ECBBE56286141529` |
| 已部署并通过日常功能测试的 r34 | `AAD9F6EC7C9C6897A30F02B5217432B6C1E16C9E0690BCC2D2DB665E08EE5242` |

生成候选需要 .NET 10 SDK、本机 `Mono.Cecil.dll` 和上述原始插件；安装工具需要 Python 3.12+ 与 psutil。游戏继续使用已有的 BepInEx、KKAPI 与 Material Editor。生成候选与安装是两个独立命令。

在本组件目录打开 PowerShell，填写自己的 `GameRoot`、`CecilPath`、`WorkRoot`。工作目录放在仓库、游戏和原插件目录之外：

如果游戏已安装修复版，将下方 `$SourceDll` 改为备份的原始 DLL 路径。

```powershell
$GameRoot = '<你的 KKS 安装绝对路径>'
$CecilPath = '<本机 Mono.Cecil.dll 的绝对路径>'
$WorkRoot = '<游戏和原插件目录之外的新工作目录绝对路径>'

$SourceDll = Join-Path $GameRoot 'BepInEx/plugins/KKS_ShaderManagementTool.dll'
$CandidateDll = Join-Path $WorkRoot 'candidate/KKS_ShaderManagementTool.dll'
$ToolDll = Join-Path $WorkRoot 'tool/bin/Release/net10.0/Tool.dll'

dotnet build ./tool/Tool.csproj -c Release `
  "-p:CecilPath=$CecilPath" `
  "-p:BaseOutputPath=$WorkRoot/tool/bin/" `
  "-p:BaseIntermediateOutputPath=$WorkRoot/tool/obj/"
if ($LASTEXITCODE -ne 0) { throw '修复工具构建失败。' }

dotnet $ToolDll patch $SourceDll $GameRoot $CandidateDll
if ($LASTEXITCODE -ne 0) { throw '候选生成或检查失败，请保留输出供排查。' }

Get-FileHash -LiteralPath $CandidateDll -Algorithm SHA256
```

`patch` 的位置参数是原始 DLL、`GameRoot`、新输出 DLL；`CecilPath` 用于构建。输出文件不能已存在，也不能位于游戏或原插件目录内。`patch` 已自动分析候选；若命令失败，不使用残留输出。实现见 [Program.cs](tool/Program.cs) 和 [Tool.csproj](tool/Tool.csproj)。不同哈希的候选另记验证结果。

## 公开范围

只公开代码、合成测试和脱敏摘要，不包含第三方 DLL、构建产物、人物素材、作者或社区附件、本地路径映射与完整日志。[运行验证 harness](runtime-harness/RuntimeHarness.cs) 仅供维护者临时验收，会写入测试预设；本次日常验收后 SMT 预设恢复原哈希，不批量覆盖日常配置。
