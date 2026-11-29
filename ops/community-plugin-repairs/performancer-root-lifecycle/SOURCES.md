# 来源与复用范围

本目录的补丁器、审计器、测试替身和文档用于修复已授权取得的准确二进制输入。第三方 DLL、反编译全文、人物卡、场景和运行日志不属于公开源码内容。

| 来源 | 本次用途 |
| --- | --- |
| [Starstorm/StarPlugins](https://gitgoon.dev/Starstorm/StarPlugins)；[历史 GitHub 地址](https://github.com/starstormhun/StarPlugins) | Performancer 上游身份与源码背景 |
| [v10 发行](https://gitgoon.dev/Starstorm/StarPlugins/releases/tag/v10) | 已核发行记录：2025-09-08；准确输入 BepInEx 版本为 1.2.6.10 |
| [作者源码提交 cef902e104bd25968ab514b51a5c7f7a4c007a1e](https://gitgoon.dev/Starstorm/StarPlugins/src/commit/cef902e104bd25968ab514b51a5c7f7a4c007a1e/src/Performancer.Core/Performancer.cs) | `Version` 由 `1.2.6.` 与 `BuildNumber.Version` 组成 |
| [同提交 BuildNumber](https://gitgoon.dev/Starstorm/StarPlugins/src/commit/cef902e104bd25968ab514b51a5c7f7a4c007a1e/src/Common.Core/BuildNumber.cs) | 已核本地源码内容为 `11`，因此不占用作者的 1.2.6.11 |
| 上游仓库 LICENSE | 已核本地文件为 GNU GPL v3 文本；原项目及任何第三方材料保留其许可。本目录不重新发布作者源码全文或 DLL |
| 使用者提供的准确 Performancer 1.2.6.10 DLL | 两个 hook 及 collider predicates 的真实 CIL；精确 SHA 见 README |
| 使用者提供的 Studio / 主游戏原生 Assembly-CSharp | 两套原生根保护的 CIL、public root 字段 ABI；准确 SHA/差异见 README 与比较报告 |
| BepInEx 自带 Mono.Cecil 0.10.4.0 | 只读分析、最小 CIL 插入、私有写出与提取；准确 SHA 由 verify.ps1 锁定 |
| 本仓库 `posebrowser-backup-guard/tool/Clone.cs` | 直接复用已有自有 CIL 克隆器，迁移完整指令/操作数/locals/EH，不从零构建通用安装器 |
| 本仓库 `perceptive-height-compatibility/verify.ps1`、`posebrowser-backup-guard/tool/Program.cs` | 复用精确输入、私有产物、新输出、红绿对照与拒绝验证模式 |

作者源码与发行信息来自本地已取得并逐项核对的副本；本任务未独立重新请求上游 API。选择 `.12` 只表示在已核资料中未发现冲突，不是对未来上游版本号的预留。原件公开发行描述不能推翻当前失效 root 案例的机制证据。本补丁依据准确 DLL 与原生 guard 的实际 CIL，不依据相邻版本源码猜测。

合成夹具为本目录自造，`Fixture.cs` 中待测方法初始只抛出“CIL not extracted”，验证时由工具把准确输入的五个完整方法体写入私有 Probe DLL。不会将该提取 DLL、原方法全文或实际用户数据提交公共仓库。原生保护只提取每变体六条指令；原生物理计算及 Unity 对象生命周期由替身界面隔离，测试结论按 README 的边界解释。
