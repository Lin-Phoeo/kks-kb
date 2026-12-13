# PresetStudio r16 实机验收

日期：2026-12-14（Asia/Shanghai）

## 结果

r16 扩展 SHA-256：`A5BEF9C5782070E5B635C38FF38D64C51A1BD7EE6EF113AAB501C62FE4372098`。依赖的 KKS SMT r34 哈希为 `AAD9F6EC7C9C6897A30F02B5217432B6C1E16C9E0690BCC2D2DB665E08EE5242`。

Studio 保存进程的 150 项检查与独立新进程冷读的 5 项检查均 `pass`、harness errors 为 0，均经原生退出确认且 `forcedExit=false`。保存专用场景 297,103 字节，冷读重新核对角色 `xukmi/MainItemPlus.Cutoff=0.653` 及物件 `Az/StandardItemCutout.Glossiness=0.732`，包括颜色、队列和 ME 读数。测试没有保存角色卡或用户场景。

## 实际材质流程

- 衣料日常、哑光、柔亮、强高光四种预设分别预览、应用及撤销。
- 头发自然、柔哑、低光、亮泽四种预设分别预览、应用及撤销。
- 青源柔白和中性黑预设分别预览、应用及撤销。
- AZ 真实阴影预设将可用的四个阴影值从低于 1 的现场值设为 1，并通过撤销还原。该轮目标为临时原生角色的一件袜子材质，先由 `xukmi/MainOpaquePlusTess` 转为 `Az/StandardClothCutout`，故它证明预设属性及 ME 写入/撤销，不证明原生 AZ 服装或最终画面的阴影观感。
- 衣料与原生物件均实测换 Shader 后撤销；原材质、Shader 属性、贴图、关键词、渲染队列及对应 ME 记录恢复。头发预设的外层 Shader 转换也恢复。
- `.look` 物件搭配保存/读取后，把目录内同名 PNG 换成不同内容；预览与应用仍采用读取时已验证快照，法线转换结果与 Material Editor 相同。应用后撤销恢复了原贴图与 ME 记录。试图在快照与磁盘图片不符时另存搭配被正确拒绝。

受测临时目标为 KKS 自带角色与原生物件，不涉及用户角色卡、日常场景或第三方角色素材。

## 恢复与部署

日常 PresetStudio 已部署上述同一已测哈希。r13 DLL `38F006DDBC89E3A22C93A2F51460F3F91AC0BC8BE540C66EDD70478A149F5660` 保存为本机回退件。两轮期间核对的 299 份 BepInEx 配置、SMT DLL 与 `ShaderManagementTool.sav` 均保持原哈希。Studio 测试进程均正常退出。

完整私有回执、原始日志、测试 DLL、场景和截图留在本机项目记录，不进入公开源码仓库。

## 边界

冷读阶段只核对保存链中的代表性 Shader、浮点、颜色、队列及 ME 读数，没有逐项冷读每个内置预设。`.look` 检查覆盖单个物件的 MainTex 和 NormalMap，不代表角色跨部位完整搭配、多材质纹理不同快照的所有组合、独立角色卡/穿搭存档、所有属性类型或大型场景性能。r16 保存时有 `LightSettings.OnSceneSave()` 空集合 `ArgumentNullException` 及其他资源的重复 AssetBundle 提示；场景仍写出并冷读成功。这些属于其他插件，本扩展没有修复，也不宣称整个 Studio 日志零错误。
