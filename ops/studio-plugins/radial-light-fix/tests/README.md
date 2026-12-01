# Radial Light Fix 合成边界验证

在本目录运行（Windows PowerShell 5.1 或 PowerShell 7）：

```powershell
./run-tests.ps1
```

非默认 .NET 安装目录可传 `-DotnetRoot`。脚本直接调用本机 SDK 的 Roslyn，使用已安装且有对应运行时的 .NET 引用包，无 NuGet 下载或 restore。编译均采用 C# 6、警告视为错误。

验证顺序：核对父目录源锁 → 编译最小 API stub → 直接编译父目录两份实际 C# 源码 → 编译并运行控制台测试 → 复核源码与源锁未改变。所有输出在已忽略的 `.output/` 下，每次运行使用独立子目录，避免旧结果或锁定的 DLL 干扰。

- `Rewrite`：反射调用实际私有函数，输入自造的 `HarmonyLib.CodeInstruction`（操作码为 `System.Reflection.Emit.OpCodes`）。检查恰好两条指令改变；其余指令、前后无关 `activeSelf`、相似路径、标签和异常块元数据保留。路径/可见性位点的 0、1、2 组合中，只有 1/1 被接受；另检查悬空面板标记、错误调用操作码、错误声明类型、错误 getter、非 MethodInfo 操作数及已替换路径。
- 可见性：把实际 `Rewrite` 返回的指令通过 `DynamicMethod` 发射执行，最终调用实际 `LightIsVisible`。显式真值表覆盖层级活动状态、alpha 是否为正、interactable、blocksRaycasts 的全部 16 种组合；包含 CanvasGroup 的可见、透明、不交互、不阻挡射线四个单独状态。另覆盖空面板、缺组件、负 alpha、最小正 alpha、NaN。
- 卸载：反射调用实际 `OnDestroy`，Harmony spy 记录撤销 owner；检查同一方法上原插件与相近 GUID 的注册均保留，以及未创建 patch 时没有撤销调用。注入的仅是生命周期外部依赖，不复写产品逻辑。

标准输出为一行简明 JSON；`.output/result.json` 保存最近一次结果与源码哈希，所引用的 `test-results.json` 列出每个用例。成功退出码为 0；编译失败、断言失败、缺结果或源锁不符均非 0，无跳过用例。

这里不读取游戏或第三方 DLL，不启动 Studio，不调用 `Awake`，不验证真实 Harmony 的 IL 安装、DLL 哈希/迭代器发现、Unity 销毁对象的特殊空值语义或真实 UI。本测试是源码的合成边界证据，现有 A/B 证据与正式产物冷启动状态仍以父目录 `VALIDATION.md` 为准。
