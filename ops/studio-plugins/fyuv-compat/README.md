# FYUV 半透明贴图与 EXR 修订

FYUV 2.0.0 在测试组合中把半透明图层的颜色合成得过暗。颜色修订让多个普通图层、或单层降低图层不透明度时使用 FYUV 自带的完整 GPU 合成。单层、图层不透明度为满时仍可直接复制。另一个修订解决 Aemeath 在 Unity 2019 导出 EXR 失败的问题：RGB 从 sRGB 转线性，Alpha 保持原覆盖率，输出四通道半精度。

## 构建与启用

准备可运行的 KKS CharaStudio、BepInEx 5、FYUV 2.0.0 及其依赖。实测构建环境为 PowerShell 7 和 .NET SDK 10.0.204。在 PowerShell 中进入本目录，显式指定**测试用 Studio 安装根目录**。脚本从中读取编译引用，两个产物默认写入当前脚本旁的 `build` 目录。可用 `-OutputDirectory` 指定其他位置。

```powershell
$game = Read-Host '测试安装根目录（包含 CharaStudio.exe）'
.\build.ps1 -GameRoot $game
```

关闭测试 Studio。确认插件目录中只有一份 `FYUV.KKS.dll` 和一份实际加载的 `Aemeath.dll`。先核对以下 SHA-256，再把所需的修订 DLL 放进一个专用目录，例如 `BepInEx/plugins/FYUV-Compat/`。要复测材质写回，还需要可正常使用的 Material Editor。

| 修订 DLL | 启用条件 |
| --- | --- |
| `KKS.FyuvStraightAlpha.dll` | `FYUV.KKS.dll` 的 SHA-256 为 `42ad384ca5372364d821903205ffe0a80b99083ccb40e6efd3a4e08f74d185bc` |
| `KKS.AemeathExrFix.dll` | CharaStudio / Unity `2019.4.9f1`。FYUV 运行时绑定的 Aemeath 版本为 `1.0.9740.40837`，SHA-256 为 `ba3bdc0f1bd9e1170d598b0874973b0cc9244275a6754eda51caf8debbf8b44a`，模块标识也须匹配 |

启动后在 `BepInEx/LogOutput.log` 查找 `Straight-alpha GPU compositing enabled` 或 `EXR patch active`。在 Studio 选择有主贴图的物件，按 **F7** 开关 FYUV。实测配置是 `BepInEx/config/com.fox.fuckyouruvs.cfg` 中 `[Keyboard shortcuts]` 下的 `Toggle editor = F7`。如果改过按键，使用当前设置。两个修订随插件加载。

## 复测

使用 Python 3.12。在本目录的虚拟环境中安装像素比较工具的依赖，生成有方向标记和透明度渐变的 48 × 32 图，以及同尺寸的透明底图。命令要求两个输出文件名尚未使用。

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python -m pip install -r requirements.txt
.\.venv\Scripts\python -B test_pixels.py
.\.venv\Scripts\python verify_pixels.py fixture clear.png --clear
.\.venv\Scripts\python verify_pixels.py fixture direction-alpha.png
```

1. 在测试物件的 `_MainTex` 上用 `clear.png` 作底层。按 F7，在 **Texture Paint** 中把 `direction-alpha.png` 导入为第二个普通图层；若处于浮动状态，确认变换。先导出 `import.png`，再对当前图层做水平翻转，导出 `flipped.png` 并提交编辑。
2. 验证 Material Editor 写回时，选择另一个物件，在 Material Editor 先选对应 Renderer 行，再选 Material 行，将翻转图通过 FYUV 的材质桥写回 `_MainTex`。把场景另存为新文件，先在当前 Studio 重载，再退出 Studio、开新进程重载同一文件。检查第一个物件仍有两层，第二个物件保有独立的材质贴图记录。
3. EXR 实测直接经过 Aemeath 的 `TextureElement.Save`。从绑定同一 Aemeath 的 Studio 插件在 Unity 主线程调用下列代码，`fixturePath` 是原方向的 `direction-alpha.png`，`exportPath` 是目标 `export.exr` 的路径。FYUV 编辑器的 PNG 导出单独验证。

```csharp
var texture = TexFac.Buffered.TextureFactory.Load(System.IO.File.ReadAllBytes(fixturePath));
texture.Save(exportPath, TexFac.ImageType.Exr);
```

```powershell
.\.venv\Scripts\python verify_pixels.py png import.png
.\.venv\Scripts\python verify_pixels.py png flipped.png --flipped
.\.venv\Scripts\python verify_pixels.py exr export.exr
```

PNG 按解码后的 RGBA 逐像素比较，EXR 按无压缩扫描线中每个 HALF 的位值比较；尺寸、方向、Alpha 或任一个通道值有差异都会报错。可用同一命令检查保存或重载后读回的贴图。

## 隔离 Studio 验收记录

2026-12-01，Unity `2019.4.9f1`，Linear 色彩空间。同一合成图、同一版本组合，按下表复核。

| 组合 | 观察结果 |
| --- | --- |
| 原组合 | Aemeath 的路径和字节输入都能写 PNG。FYUV 导入后 1,536 个像素中有 1,430 个超过 1 个通道值的容差，EXR 导出失败。 |
| 仅颜色修订 | 10 张 PNG 的 RGBA 全部精确，EXR 导出仍失败。 |
| 两个修订 | 23 项运行检查全部通过，包括原生 F7 开窗、提交、材质桥写回及同进程重载。原方向 3 张、水平镜像 7 张，10 张 PNG 的 RGBA 差异像素总数为 0。48 × 32 × 4 = 6,144 个 EXR 样本全部逐位匹配 HALF RGBA。 |
| 另起 Studio 进程 | 读取同一另存场景，4 项检查全部通过；两层 FYUV、Material Editor 实际贴图和材质记录均读回。3 张 PNG 逐像素精确。 |

实机覆盖普通图层、上述尺寸和绑定版本。其他混合模式、笔刷和大图性能仍需按各自用例验证。

## 回退

退出 Studio，将新增的一个或两个修订 DLL 移出整个 `BepInEx/plugins` 目录，重新启动。若曾为测试更换 FYUV、Aemeath 或快捷键配置，先在关闭 Studio 时还原自己的备份。需要恢复编辑前的画面时打开原始场景；移出插件不会撤销已经写入另存场景的贴图。
