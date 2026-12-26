# KKS Studio launch preflight / Studio 启动预检

On Windows, back up any matching scripts, then copy the **contents of `game-root/`** into the game folder that contains `InitSetting.exe`. Keep `tools/` and `scripts/` in place. The launch scripts require a PowerShell host that permits local scripts. The log viewer also requires Python 3 with the Windows `py` launcher.

在 Windows 上，先备份安装目录里的同名脚本，再把 **`game-root/` 的内容**复制到 `InitSetting.exe` 所在目录，保留 `tools/` 和 `scripts/` 的层级。PowerShell 需允许从该目录运行本地脚本。日志窗口还需要 Python 3 和 Windows 的 `py` 启动器。

| Entry / 入口 | Action / 用途 |
| --- | --- |
| `StartStudio.bat` | Open the native launcher after checking it, Studio and any installed main game or VR executable. 检查启动器、Studio 及已安装的本体和 VR 程序，然后打开原生启动器。 |
| `.\tools\Start-Kks.ps1 -Mode Studio` | Start Studio directly from PowerShell. 在 PowerShell 中直接启动 Studio。 |
| `CharaStudio_DX12.bat` | Start Studio directly with `-force-d3d12`. 以 DX12 直接启动 Studio。 |
| `StartStudio-WithLog.cmd` | Open a separate log window. It attaches to this installation's running Studio, or checks and starts Studio. 打开独立日志窗口，连接本安装已运行的 Studio，或先预检再启动。 |

Run this in PowerShell from the game folder to check Studio without launching it. 在游戏目录的 PowerShell 中执行下列命令，可只检查 Studio。

```powershell
.\tools\Kks-LaunchPreflight.ps1 -Entry CharaStudio.exe -CheckOnly
```

`repair-needed` means the known executable inherited a Low integrity label. Normal launch repairs that label to Medium. `unchanged` means no repair was needed. An unrecognized SHA-256 for `UnityPlayer.dll` or a selected EXE stops the launch. Keep repair receipts (`.scratch/launch-preflight/`) and log snapshots (`.scratch/studio-session-logs/`) private. To remove the wrappers, restore your backed-up scripts.

`repair-needed` 表示已识别的 EXE 继承了 Low 完整性标签，正常启动时会修复为 Medium。`unchanged` 表示无需修复。`UnityPlayer.dll` 或所选 EXE 的 SHA-256 不匹配时会中止启动。修复记录（`.scratch/launch-preflight/`）和日志快照（`.scratch/studio-session-logs/`）请留在本机。要撤回启动脚本，请恢复备份。

Run the regression from this package directory in a fresh PowerShell session. It uses the .NET Framework 4.x C# compiler and an NTFS temporary directory to build an inert EXE. One test pins this EXE in a temporary script and verifies that a default mandatory label reported as `S:NO_ACCESS_CONTROL` passes without a rewrite. The other tests check the original executable pins.

在新的 PowerShell 会话中，从本工具包目录运行以下 Windows 回归。测试在 NTFS 临时目录生成无操作的 EXE，用临时脚本登记它的哈希，验证预检可以接受 Windows 表示为 `S:NO_ACCESS_CONTROL` 的默认完整性标签。其他测试用原发行版的 EXE 指纹验证拒绝路径。

```powershell
.\tests\Test-LaunchPreflight.ps1
```

The operator verified repair on a real copy with inherited Low integrity, a second run with no changes, and the original desktop shortcut opening the native launcher. The main game and VR were not run.

操作者已实测带有自然继承 Low 标签的真实副本得到修复、重复运行无需改动，以及原桌面图标打开原生启动器。主游戏和 VR 未实际运行。
