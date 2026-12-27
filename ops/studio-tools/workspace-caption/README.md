# 在 KKS Studio 工作区验证 UnityHotReload 1.0.1

在空工作区里看同一行文件夹标题，从 `Studio A / 41` 变成 `Studio B / 42`，再变成 `Studio C / 43`。字母来自每版 `Next()` 的方法体，数字来自同一个 `Caption` 实例。这个示例供开发者在自己有权使用的隔离测试 Studio 里复验，日常创作无须安装。

## 本地构建

在 Windows 上准备 KKS Studio、BepInEx 5、Python 3.12 和可从命令行调用的 .NET SDK（稳定版 6 或更高）。从作者的 **v1.0.1** 发行包解出 `UnityHotReload.dll`。构建脚本会核对该 DLL 的 SHA-256，用它和所选 Studio 的 `CharaStudio_Data/Managed`、`BepInEx/core` 编译。脚本只读取这些引用，输出只含本例自建文件。[作者发行页](https://github.com/xiaoxiao921/UnityHotReload/releases/tag/v1.0.1)

在本 README 所在目录打开 PowerShell，输入两个本机路径（含空格时也无须在输入框内加引号）。

```powershell
$GameRoot = Read-Host '隔离 Studio 根目录（含 CharaStudio.exe）'
$HotReload = Read-Host '从作者 v1.0.1 解出的 UnityHotReload.dll 完整路径'
py -3.12 -B .\build.py --game-root "$GameRoot" --hot-reload "$HotReload"
```

成功后脚本打印 `out/game-root` 的完整位置。相同产物可以重复构建；如果旧输出有改动，先把旧目录移到别处再构建。带到测试机时，使用这次构建的整套文件。

```text
out/game-root/
  BepInEx/plugins/KksWorkspaceCaption/
    KKS.WorkspaceCaption.dll        ← 示例驱动
    KKS.CaptionDemo.dll             ← 启动时载入的 A
    KKS.CaptionDemo.pdb
  KksWorkspaceCaption/
    B/         KKS.CaptionDemo.dll + KKS.CaptionDemo.pdb
    C/         KKS.CaptionDemo.dll + KKS.CaptionDemo.pdb
    NoSymbols/ KKS.CaptionDemo.dll  ← 单独编译的无符号 C
```

## 核对工作区

1. 关闭隔离 Studio，确认其中没有另一套同名示例。按上述相对位置放置 `out/game-root/` 的内容，并将自己的官方 `UnityHotReload.dll` 单独放进该安装的 `BepInEx/plugins/`（已有同一份则复用）。B、C 和 NoSymbols 的共同目录在游戏根目录，与 `BepInEx` 并列。
2. 正常启动 `CharaStudio.exe`，使用空场景，等工作区出现 `Studio A / 41`。驱动只在启动时的空工作区创建一个文件夹。测试时保持该窗口在前台，观察同一行。
3. 按下并松开 **F2** 一次，读到 `Studio B / 42`，再松开一次读到 `Studio C / 43`。**F2 是本示例驱动的松键绑定**。驱动把已加载的 `typeof(Caption).Assembly` 和本次构建的固定版本传给 `LoadNewAssemblyVersion`。版本路径由驱动决定，并核对编译时写入的文件哈希。
4. 第三次松开 F2 运行无符号对照。Cecil 应抛出 `Mono.Cecil.Cil.SymbolsNotFoundException`，驱动再调用原实例，工作区应显示 `Studio C / 44`。这一轮到此结束。

正常更新要把**同一次编译**产生的 portable PDB 和 DLL 放在同一目录。若步骤 3 中 B 或 C 的 PDB 漏放、混用，公开驱动会在调用 API 前报告文件缺失或哈希不符，保留当前标题和待验步骤；从同一份 `out/game-root` 放回配对文件，再松开 F2。步骤 4 则特意将独立无符号构建交给官方 API，因此可以看到 Cecil 自己的失败。若 API 已被调用却出现其他异常，退出测试 Studio，从完整产物重开一轮。

**冷启动和收尾。** 退出且不保存测试场景，把测试用的官方 DLL 移出插件目录，保留 A 和示例驱动，重新用空场景启动。应看到 `Studio A / 41`，松开一次 F2 后为 `Studio A / 42`。验完关闭 Studio，移出此次放入的两个 `KksWorkspaceCaption` 目录，以及仅为测试放入的官方 DLL。

## 验证记录与适用范围

2026-12-01，用本目录的 `build.py` 从源码构建示例，在隔离的 KKS Studio（Unity 2019.4.9f1、BepInEx 5.4.23.6）中启动三个独立进程。每次都从空场景开始，由公开驱动创建文件夹。私有探针调用 [WorkspaceCaption.cs](WorkspaceCaption.cs) 中 F2 松键时执行的 `OnF2Released()`，随后从 Studio 场景字典取回文件夹，读取工作区节点文字。三轮均使用 `-batchmode -nographics`，没有发送键盘或鼠标输入。

| 公开驱动的实测场景 | 同一工作区行的回读 |
| --- | --- |
| 正常热更新，第三次调用时使用独立无符号构建 | `Studio A / 41` → `Studio B / 42` → `Studio C / 43`。驱动记录 `Mono.Cecil.Cil.SymbolsNotFoundException`，原计数器随后读到 `Studio C / 44`。 |
| B 缺少 PDB，C 错配了 B 的 PDB | 缺文件时保持 `Studio A / 41`，补回 B 的 PDB 后到 `Studio B / 42`。错配时保持 `Studio B / 42`，换回 C 的 PDB 后到 `Studio C / 43`。两次都能在原步骤重试。 |
| 移出 `UnityHotReload.dll` 后冷启动 | 新进程读到 `Studio A / 41`，调用一次松键处理方法后读到 `Studio A / 42`。 |

探针在每次读数时核对了同一进程内的文件夹、树节点和计数器对象引用，以及场景对象键、节点实例 ID 和 `Count`。这些读数验证了工作区数据和驱动动作。公开版的窗口画面与物理 F2 输入未在这三轮中复验。

同日，**原始观测器**在另外三个进程中留下了以下读数，其中一轮向前台 Studio 发送了实际 F2 按键事件。

| 原始观测器的运行方式 | 同一工作区行的回读 | 失败或恢复 |
| --- | --- | --- |
| 直接调用 1.0.1 API | `Studio A / 41` → `Studio B / 42` → `Studio C / 43` | 独立无 PDB 构建抛出 `Mono.Cecil.Cil.SymbolsNotFoundException`，再次调用读到 `Studio C / 44`。 |
| 向前台 Studio 发送两次 F2，由 Unity 接收松键 | `Studio A / 41` → `Studio B / 42` → `Studio C / 43` | 两次松键之后观测器自动运行同一无符号对照，也读到 `Studio C / 44`。 |
| 移出热更新工具后，使用 A 启动新进程 | `Studio A / 41` → `Studio A / 42` | 新进程从原方法和初始计数开始。 |

[Caption.cs](Caption.cs) 是两组实测使用的源文件。A、B、C 的程序集都叫 `KKS.CaptionDemo`，版本均为 `1.0.0.0`，类型 `KksCaptionDemo.Caption` 的唯一字段始终是 `int Count`，初始值为 40。这些结果只覆盖已有无参数实例方法的方法体变更。
