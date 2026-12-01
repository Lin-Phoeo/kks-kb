# Validation scope

2026-12-01，集成宿主执行两个独立 CharaStudio 进程，使用相同原版 RadialMenu 1.2.0 和相同 UI 用例。以下为已核对的原始回执摘要，不包含私人场景或完整日志。

| 操作 | 原版：183605-899-first | 候选：183800-980-first |
|---|---|---|
| Primary Add 打开 | PASS，原生 Add.onClick +1 | PASS，原生 Add.onClick +1 |
| Primary Add 关闭 | PASS，原生 Add.onClick +1 | PASS，原生 Add.onClick +1 |
| Secondary Light，System 关闭 | FAIL：System 打开，Light.onClick=0、alpha=0、select=-1 | PASS：System.onClick +1、Light.onClick +1、alpha=1、select=3 |
| Secondary Light，System 开且光源隐藏 | FAIL：误关闭 System，Light.onClick=0 | PASS：System.onClick=0、Light.onClick +1、alpha=1、select=3 |
| Secondary Light，光源已开 | 未执行，前置打开失败 | PASS：System.onClick +1、Light.onClick=0、System 关闭 |

两轮均由运行时 `SystemButtonCtrl.commonInfo[3]` 找到真实 Light 按钮 `StudioScene/Canvas Main Menu/04_System/Viewport/Content/Light`，配对面板为 `04_System/03_Light`。候选成功包含按钮回调、选择索引、面板活动状态及 CanvasGroup alpha/interactable/blocksRaycasts 一致，不以加载日志判成功。

验收通过插件局部的输入读取驱动现装插件自身 Update、悬停、松开与槽位协程；真实原生 UI 和回调执行。未验证物理键盘鼠标事件，不用替身面板。

身份：

- 原版 DLL SHA256：`07ea408b28a254337a880536b89176704c80bb16b6e9d868c815c8597e31ec6f`。
- 已运行 0.1.0 候选 DLL SHA256：`043acee9199a6cbbfb39358d397917d3033b85f3873f3f9966d409d646811177`。
- 已运行候选修复源码 SHA256：`fd5c12a2bbec54959b48daecc29203d26e597c29dd0d35d5183b2d0e9bdb7db4`。

1.0.0 的 `Rewrite` 和 `LightIsVisible` 保持候选修复逻辑；发布身份更新为 `codex.radialmenu.lightfix` / `Radial Menu KKS Light Fix` / `1.0.0`，输出 `Codex.RadialMenuLightFix.dll`。新增实例 `bool MoveNext()` 签名检查和旧候选 GUID 互斥，原版哈希及各一个修改点的保护保留。

## 正式产物复核

1.0.0 独立冷启动重新完成五项动作（每项含槽位悬停和原生回调结果，共 10 项通过）。最终 DLL SHA256：`0210db59bc48743f67a70daacc742784d23752f25f626d590fd8845eeacf65ce`。脱敏记录见 [runtime-summary.json](runtime-summary.json)。本机已安装同哈希产物，原版插件及槽位配置未修改；游戏窗口与其它插件组合的所有功能不在此覆盖范围。

构建脚本仍以 runtime_executed=false 标记每个新构建产物；一次构建不会自动取得此实机结论，必须核对其 DLL 哈希。
