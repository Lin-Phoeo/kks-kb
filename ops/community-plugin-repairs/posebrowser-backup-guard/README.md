# Pose Browser：备份失败时停止后续删改

KKS Pose Browser 2.6.2 的 `BackupFile` 捕获备份异常后只输出警告，然后正常返回。删除、更新、转换及缩略图等调用方因此可能继续修改唯一原文件。本工具只把该异常处理末尾的正常返回改为重新抛出原异常，保留原警告和既有成功流程。

适用输入是准确的 `KKSSandbox.PoseBrowser.dll`，不是名字相近的 KK 构建 `KKSandbox.PoseBrowser.dll`：

| 文件 | SHA-256 |
| --- | --- |
| 官方 KKS 2.6.2 原件 | `2447acc863c7e858de85c3504f8db34bb2aedfe48aafbc1c91901be099dd1bca` |
| 本工具生成的候选 | `69416bc1404c0c49a84ac6ee15dc0e8b20e36203a86f2167f9a5578b1cb20fff` |

生成过程只改变 `PoseDataService.BackupFile` 的方法行为；1864 个其他方法的指令、局部变量和异常处理保持。类型、字段、程序集引用和内嵌资源不变。Cecil 会重写 PE 布局，不能把这个结论表述为整个文件只有几个字节不同。

## 使用

准备 .NET 10 SDK、Python 3.12 或更新版本、自行取得的准确作者 DLL 和 Mono.Cecil。输出必须是新目录，不能位于源码仓库、插件目录或用户内容目录。命令只生成候选并验证，不安装游戏插件。

```powershell
py -X utf8 run.py --original "C:/originals/KKSSandbox.PoseBrowser.dll" --cecil "C:/references/Mono.Cecil.dll" --output "C:/temp/posebrowser-backup-check"
```

查看输出中的 `verification-summary.json`、候选与每步日志。未知输入、二次补丁、原地覆盖、已有输出，以及指向插件、用户数据或仓库的输出会被拒绝。链接目录也不允许作为输出入口。

安装前正常退出 Studio，备份当前 DLL、相关配置和姿势库；确认目标仍是上述受检原件，再仅替换生成的候选。不要复制测试夹具或工具程序。回退也应在退出后只恢复仍与候选哈希相符的 DLL，保护之后的配置和内容修改。

## 验证

工具从新旧准确 DLL 提取九个实际方法的 CIL 和异常处理表，在隔离目录执行真实文件 I/O。日志、标签数据库、姿势序列化与 Unity 对象是显式合成协作者。

同一组 37 项检查中，原件 16 项通过、21 项失败；候选 37 项通过、0 失败。覆盖：

- 备份成功保存原字节，同名备份使用新名称而不覆盖旧备份。
- 备份目录不可用或源文件缺失时保留错误，阻止删除、改名、更新和 DAT 转换后的继续写入。
- 删除失败保留原文件与标签；混合批次报告失败，并继续处理另一项可成功备份的文件。
- 正常删除、更新、内部名称重建和 DAT 转 PNG 的原有成功行为保持。

公开入口独立重建得到相同候选哈希，十项输入/输出拒绝检查通过，包括 wrapper 与底层工具分别拒绝目标已失效的目录链接。早期夹具的 `Char` 类型映射及静态 `LoadPngBytes` 适配错误已在本地记录；这些是提取测试问题，不能计作原件行为失败。

六个生产调用位置已做异常路径分析。五个有自己的异常处理；PNG 缩略图提交由捕获流程的外层 `catch/finally` 承接。本修复不解决 DAT 缩略图分支忽略转换失败后继续刷新界面状态的既有问题，也不保证整批操作原子回退。没有新写入事务、自动恢复界面或后台清理器。

离线检查不等于真实人物、姿势格式全集、缩略图渲染、外部插件扩展数据或大库性能验收。只在临时自造文件中复现备份失败，绝不能用唯一原姿势库当故障测试目录。

参考安装另完成 45 项真实 Studio 检查，0 失败：使用独立服务和标签库实例，把全部路径限制到自造临时目录，调用实际备份、删除、转换与内部改名方法。备份失败保护、正常删除、同名备份及混合批次通过，十六个受保护配置与文件保持。没有调用会加载真实标签库的构造器，没有读取或写入用户姿势，也没有验证人物、捕获/修复界面或真实 `UpdatePose` 路径。

## 来源和分发

- [官方项目](https://github.com/SuitIThub/HS2-Sandbox)
- [准确发行](https://github.com/SuitIThub/HS2-Sandbox/releases/tag/release-r2026-06-22-posebrowser%2Bposebrowserkk%2Bposebrowserkks-5.7.2%2B1.2.2%2B2.6.2)
- [发行提交的文件操作源码](https://github.com/SuitIThub/HS2-Sandbox/blob/a984d90c22d3bf01c5f1fef04d1663e91a8bed3a/src/PoseBrowser/PoseDataService.cs)

作者为 Suit-Ji，原项目声明 CC BY 4.0。本仓库只提供自有定向转换和合成夹具，不携带原 DLL、游戏程序集、第三方完整源码、私人日志或姿势内容。原项目、Mono.Cecil 与游戏相关组件各自保留许可和权利边界。
