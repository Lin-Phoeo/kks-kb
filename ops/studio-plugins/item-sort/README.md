# Studio 物件排序 1.0.0

适用环境为 Windows 版 Koikatsu Sunshine CharaStudio、BepInEx 5 和 HarmonyX。在「添加 → 物件」里，组、分类和物件都按显示名称排序。默认把基本类型、基础、家具、对象、配件五个组置顶，其余名称使用 Windows 自然排序，数字 2 排在 10 前面。

## 构建和安装

下载本目录的源码与脚本，在该目录打开 PowerShell，运行以下命令。将示例路径换成装有 BepInEx 的游戏目录。

```powershell
.\build.ps1 -Game 'C:\Games\Koikatsu Sunshine'
```

脚本读取所选安装的游戏及插件框架程序集，将 `KKS.StudioItemSort.dll` 生成在脚本旁。退出 Studio，把 DLL 放入游戏的 `BepInEx/plugins` 目录，再启动 Studio。

## 使用与回退

默认打开「添加 → 物件」即可浏览。在安装了 ConfigurationManager 的环境中按 F1，搜索「物件排序」，可即时切换「A到Z」「Z到A」「游戏原顺序」，或单独切换「常用基础分类置顶」。原顺序会恢复原始行位置。完全停用时，退出 Studio 并将 DLL 移出插件目录。

## 实机验收

2026-11-30 使用 Windows CharaStudio 冷启动加载插件。打开三层菜单，基础组位于前五位，带编号的分类从 1 至 10 自然递增。切换回「基本类型 → 普通」，点「八边形（普通）」后，工作面板新增同名物件。打开菜单时依次切换倒序、游戏原顺序和升序，行位置随之改变，最终配置读回升序、置顶开启。

本次实测安装文件的 SHA-256 为 `FCD1659F364483DC4F8707A90BCF7B69540EB24F5B32D7E212C2836E8A0E9B1C`。传统 .NET Framework 编译器重编译时会生成新的模块标识，核对实测构建请使用该安装文件的哈希。
