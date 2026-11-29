# MMDD：零时间步时继续更新

受检 mmddirector.py 的 hook_update 每帧无条件计算 `1 / Time.deltaTime`。时间步为零时，这条语句抛出除零异常，当前更新函数和随后注册的 VNGE update 监听器无法继续执行。合法暂停、切换或关闭阶段的零时间步需要在这里处理。

本工具仅将该赋值改为先读取一次有尺度时间步，再在时间步大于零时保持原倒数计算，否则将 mmdd_fps 置零。没有提前退出整个更新函数，也没有捕获或吞掉其他异常。

不能直接改成 unscaledDeltaTime，也不能沿用先前的非零 FPS：mmddplaylist.startAfterFpsStable 会用该值决定是否继续。暂停时保留或生成高 FPS 可能错误通过稳定帧率门。置零保持等待语义，正常时间恢复后仍可继续。

## 精确适用输入

本入口针对经过保护的特定 MMDD 3.0 脚本整合，包含既有本地界面与 gizmo 修改。不是按版本字符串处理任意 MMDD 3.0 文件。

| 文件 | SHA-256 |
| --- | --- |
| 受检 mmddirector.py | `f222143ecf24c4346c0b6f3e9f668bf0dc3f79c88a4bf69f94ca46c07d03f182` |
| 候选 | `3b586c90f4aa2c9c6725ba0b9550b7a8ba44f1bf663bfadaee454bfe685ee09b` |

只替换一条赋值为两行，保留其余所有字节、CRLF、中文和既有修改。工具不携带原脚本或第三方完整代码。未知哈希、重复补丁、原地覆盖、已有输出、运行/内容/源码仓库及链接输出被拒绝。

## 使用

只生成候选：

```powershell
py -B patch.py --original "C:/originals/mmddirector.py" --output "C:/temp/mmdd-check/candidate/mmddirector.py"
```

用准确配套脚本做实际函数对照：

```powershell
py -B verify.py --original "C:/originals/mmddirector.py" --engine "C:/originals/vngameengine.py" --playlist "C:/originals/mmddplaylist.py" --output "C:/temp/mmdd-check"
```

验证要求 Python 3.12 或更新版本。测试从使用者提供的准确文件中提取完整 hook_update、VNNeoController.Update、event_dispatch 与 startAfterFpsStable，在自造对象上执行；不导入原完整模块，不加载人物或场景，不调用模型，也不启动游戏。

## 已有验证及限制

CPython 隔离对照共25项：原件14通过、11失败；候选25通过、0失败，8项输出与输入拒绝检查通过。覆盖零、负、正时间步，暂停前非零值不能残留，实际帧率门暂停时等待、正常帧恢复后继续，后续监听器和原有维护逻辑继续执行，以及不吞掉无关回调错误。

另在真实 Studio 的现有 IronPython 引擎中，以独立 scope 执行相同完整函数和合成 System.Single 时间值。21项宿主保护、4项对照断言通过；原件仍为14通过/11失败，候选25通过/0失败。动态帧明确指向 Update → event_dispatch → 原 hook_update 第1003行，零步长产生 ZeroDivisionError，后续合成监听器没有执行。

这次原生对照没有导入完整 MMDD 模块、注册真实监听器、修改 Unity 的 timeScale 或操作用户对象；实际 VNGE事件注册、引擎global名称、受保护脚本和空场景保持。它验证实际IronPython数值语义和函数入口，不是完整 MMDD 播放、用户界面或所有退出路径验收。安装与加载后的脚本身份另由安装方记录。

已有日志中的相似 IronPython 除零栈没有脚本行号。隔离复现明确定位此输入文件第1003行，但仅凭匿名栈不能断言所有现场错误都来自它。比较两次启动时还要核 MMDD 是否已初始化，不能把另一次未启动 MMDD 时没有错误归因给其他插件补丁。

## 安装与回退

安装应在正常保存并退出 Studio 后，由安装方核输入哈希、备份再仅替换这一脚本。回退也只在目标仍为上述候选哈希时恢复原件；不要用官方整包覆盖既有中文、gizmo、配套INI或其他脚本。此工具不改游戏的 timeScale，不关闭用户暂停工具，不展开动画、角色或成人行为参数。

## 来源

MMDD 由 Countd360 维护，运行于 VNGE / IronPython：

- [维护者主页](https://www.patreon.com/c360plugins)
- [VNGE与MMDD安装说明](https://www.patreon.com/c360plugins/posts/vnge-and-mmdd-94912633)

本目录只有自有精确文本变换与合成测试。不分发第三方脚本、原包、游戏文件、私人日志或用户内容；原作者与依赖的许可及资源权利分别保留。
