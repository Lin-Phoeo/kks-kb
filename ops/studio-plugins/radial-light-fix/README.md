# Radial Menu KKS Light Fix 1.0.0

修复 KKS Studio 径向菜单中 CharacterLighting（Char Light）无法打开光源面板、或光源隐藏时误关闭 System 的问题。独立 BepInEx 5 / Harmony 插件，不替换原 RadialMenu DLL，不修改配置或场景数据。

| 字段 | 值 |
|---|---|
| 插件名称 | Radial Menu KKS Light Fix |
| GUID / Harmony owner | `codex.radialmenu.lightfix` |
| 插件版本 / 程序集版本 | `1.0.0` / `1.0.0.0` |
| 部署文件 | `BepInEx/plugins/Codex.RadialMenuLightFix.dll` |
| 宿主 | `CharaStudio`，Koikatsu Sunshine |
| 硬依赖 | `com.yourname.radialmenu`，已核 RadialMenu 1.2.0 |

0.1.0 候选已通过真实 Studio A/B：原版两个光源动作失败；候选两个主菜单动作、三个光源动作全部通过。1.0.0 保留同一修复逻辑，更新发布身份、程序集元数据，补充方法签名及旧候选互斥检查。**1.0.0 已在独立 Studio 冷启动中复验五项动作通过，并安装到本机；原 DLL 与配置未更改。** 证据范围见 [VALIDATION.md](VALIDATION.md)。

## 安装与使用

1. 退出目标 Studio。在解压目录先运行下面的只读校验，`GameRoot` 改为自己的目标根目录。

   ```powershell
   ./verify-package.ps1 -GameRoot 'X:/KKS-root'
   ```

2. 若曾部署 0.1.0，先把旧 `RadialLightFix.candidate.dll` 或 `RadialLightFix.dll` 移到插件扫描目录之外。其 GUID 为 `local.studiofocus.radial-light-fix`，与正式版声明互斥，不能同时使用。
3. 将包内 **唯一的部署 DLL** `BepInEx/plugins/Codex.RadialMenuLightFix.dll` 复制到目标游戏的 `BepInEx/plugins/`。保留原版 RadialMenu、BepInEx 和 Harmony。不要把源码、测试 DLL 或旧候选一起放进去。
4. 重新启动 CharaStudio，按现有径向菜单配置选择 Char Light。无需新增配置；原热键、槽位和按钮回调保持原样。

日志 `Light Fix 1.0.0 applied: native Light button path and CanvasGroup visibility; original DLL and two IL sites verified.` 仅说明补丁应用成功。验收还需看到真实光源面板打开，以及再次选择时正常关闭。最终应复验 System 关闭、System 已开且光源隐藏、光源已显示这三种状态，并保留主菜单 Add 开/关回归。

## 回退

退出 Studio，将 `Codex.RadialMenuLightFix.dll` 移出 `BepInEx/plugins` 及其所有子目录，再重新启动。原版 DLL 从未被覆盖，补丁仅存在于当前进程内，无需恢复配置或场景。若因原版升级导致哈希不匹配，先停用本补丁，核对新版方法后再出适配版本，不取消哈希保护。

## 修复与保护

- 原插件写死 `04_System/00_Root/Viewport/Content/Light`，KKS 原厂场景及运行时原生绑定实际为 `04_System/Viewport/Content/Light`。
- 原插件用 `03_Light.activeSelf` 判断已打开；原生 `SystemButtonCtrl` 通过 CanvasGroup 隐藏面板。修复后同时检查 `activeInHierarchy`、alpha、interactable 和 blocksRaycasts。
- 只修改 `RadialMenuPlugin.RadialMenuPlugin` 的 `ExecuteMenuOption` 迭代器 `MoveNext` 中上述两处。先要求唯一迭代器与实例 `bool MoveNext()` 签名，再要求路径与可见性调用各匹配一次；不匹配就拒绝应用。
- 支持的原版 DLL SHA256 固定为 `07ea408b28a254337a880536b89176704c80bb16b6e9d868c815c8597e31ec6f`，构建、可选部署前校验和运行时均核对。
- 不覆盖槽位选择、输入处理或原生按钮回调，不联网、不发送系统键鼠、不写用户配置。卸载时只撤销自己的 Harmony owner。

## 完整性与源码

ZIP 附有 `.zip.sha256`；包内 `SHA256SUMS.txt` 和 `package-manifest.json` 覆盖 DLL、源码、脚本、README 和验证说明。`source/source-lock.json` 锁定 C# 源码、程序集元数据及原版依赖 SHA256。`verify-package.ps1` 只读核对这些文件及程序集身份；省略 `-GameRoot` 时不核目标游戏依赖。哈希用于确认完整性和构建输入，不是数字签名。

包内只含本修复自有源码、脚本、文档、编译产物及脱敏的验证摘要，可用于公开留存。未附带原游戏/第三方 DLL、反编译整文件、私人场景、角色或原始运行日志；依赖由使用者自行提供。

## 重建

在原构建目录或解压包的 `source/` 目录执行：

```powershell
./build.ps1 -GameRoot 'X:/KKS-root' -SdkRoot 'C:/Program Files/dotnet/sdk/10.0.204'
```

使用指定 SDK 的 Roslyn，引用游戏自带 Mono/.NET Framework、Unity、BepInEx 与 Harmony 程序集；插件本身不依赖 .NET 10 运行时。C# 6，警告当错误，deterministic 编译；ZIP 固定条目顺序和时间戳。源锁不匹配时构建退出。修改源码需审阅后显式更新锁，勿用旧锁掩盖变更。

输出为 `dist/Codex.RadialMenuLightFix-1.0.0.zip`、对应 `.zip.sha256`、解包目录和 `build-result.json`。构建只写脚本所在目录，游戏根只读；不会启动游戏或安装插件。同一源码、引用、编译器和打包环境应得到相同 DLL 与 ZIP。
