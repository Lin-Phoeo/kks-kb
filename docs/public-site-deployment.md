# 公开静态站：构建、检查与 Pages 发布

生产地址为 <https://Lin-Phoeo.github.io/kks-kb/>，仓库路径前缀为 `/kks-kb/`。发布源是独立的 `pages` 分支；`main` 的 FastAPI 应用保持独立。站点不需要 FastAPI 服务、数据库或 Huawei 部署。

2026-12-01 用户已明确授权将资料站公开到 GitHub Pages。仓库 Pages 已设为 workflow，并允许 `pages` 分支部署；提交前完成内容审阅和本地检查，部署成功后再进行线上验收。公开站点及其内容可能被搜索引擎索引。

## 构建接口

在仓库根目录使用 Python 3.12。生成器读取经过公开审阅的 `site/`，只能向指定输出目录写入静态产物；构建过程不能依赖本机资料库、社区存档、游戏安装或运行时密钥。

```bash
python scripts/build_public_site.py --output _site
python scripts/check_public_site.py --site _site --expected-count 374
```

Pages 工作流不安装 FastAPI 的依赖锁。生成器和检查器按 Python 标准库接口运行；如果生成器以后引入依赖，应单独固定、审阅静态构建依赖，再同步工作流。

输出合同：

```text
_site/
  index.html
  catalog/index.html
  plugins/<slug>/index.html     # 每条目录记录一个实际文件
  progress/index.html
  guide/index.html
  about/index.html
  404.html
  sitemap.xml
  robots.txt
  assets/site.css
  assets/app.js
  assets/favicon.svg
  assets/projector-on.png
  assets/projector-off.png
  assets/PROVENANCE.md
  data/catalog.json
```

允许额外的空 `.nojekyll` 标记；其他文件默认拒绝，避免误打包原文、附件、隐藏配置或二进制。目录顶层为带 `records` 数组的对象，也兼容直接数组和单一 `items` / `plugins` 数组。每条记录必须带唯一的 `slug`，由 ASCII 字母、数字、短横线或下划线组成，首字符为字母或数字；记录与详情页须一一对应。默认 374 是当前目录条数，不代表 374 项全部经过游戏实测。目录扩充时要同步调整工作流中的 `--expected-count`，不能为绕过缺项随意降低要求。

本地导航和资源使用相对 URL：首页引用 `assets/site.css`，目录页引用 `../assets/site.css`，详情页引用 `../../assets/site.css`。`/assets/...`、`//host/...` 和本机路径不作为站内链接。canonical、sitemap 以及 robots 的 sitemap 字段使用生产绝对 URL，并检查目标文件存在。GET 搜索表单允许相对目录 URL 或 `/kks-kb/catalog/`；404 恢复页允许 `/kks-kb/` 下的根路径链接，以适应任意丢失 URL 的深度。普通页面导航不能借这些例外使用根路径。详情页应能从地址栏直接打开和刷新，不依赖首页 JavaScript 或服务器回退。

## 检查器的约束与边界

`scripts/check_public_site.py` 只读指定输出目录，不访问网络、不扫描 Git 历史、不修改输入。检查失败退出 1；通过退出 0；参数错误退出 2。日志报告文件和问题类别，不回显匹配到的私人文本。

检查内容：

- 必需文件、文本 UTF-8、非空页面、目录条数、重复 slug、详情页一一对应；拒绝链接文件、junction、硬链接及合同外文件。PNG 验证块边界和校验和，拒绝文本/EXIF 元数据和尾部载荷；必须有 `assets/PROVENANCE.md`，图片来源和画面仍需人工审阅。
- 所有 HTML `href` / `src` / `srcset` / `poster` 和 CSS `url()` / `@import` 的本地目标存在；大小写按 Linux 精确匹配，目录须有 `index.html`，HTML 锚点也必须存在。解析时模拟 `/kks-kb/`，拒绝越出仓库路径的相对链接。
- 拒绝 `file:` URL、Windows 盘符路径、UNC 路径、Discord 域名及附件地址、已知社区聊天导出/存档标记；也检查 HTML 实体、百分号编码和 JSON 解码后的文本。合法 `Az/Standard` 等 shader 名属于项目事实，不因斜杠或作者前缀而拒绝。
- 目录页静态 HTML 必须链接全部 374 项。唯一 `script#catalog-data[type=application/json]` 数据块必须是合法 JSON，条数、记录顺序和公开筛选字段均与 `data/catalog.json` 对应；客户端显示前 40 项不影响完整静态目录检查。目录字符串只能是纯文本。
- 脚本只允许外置 `assets/app.js`、上述 JSON 块，以及与检查器 `THEME_SCRIPT` 完整匹配的固定主题初始化串（从 localStorage 读取配色）。任何追加代码或不同内联脚本都拒绝；数据不能插入该主题脚本。JavaScript 检查常见 HTML 注入与动态执行接口，要求以 `textContent` / DOM 节点呈现数据。
- 允许本地目录 GET 搜索表单、submit 按钮、label，以及限定绘图元素/属性的静态 SVG。拒绝事件属性、外部嵌入、iframe、SVG 脚本/外链、POST 表单。目录页仅允许一个不属于表单的本地 JSON 文件选择器（selection-import），用于导入选择清单；文件在浏览器中解析，不上传。内联样式只允许 `list-style:none`、`padding:0`、`margin:0`，其余放在外置 CSS。CSS 去掉注释后检查资源 URL，拒绝转义令牌和主动执行规则；普通 `scroll-behavior` 合法。
- 默认未压缩总体积不超过 25 MiB、单文件不超过 5 MiB、单页 HTML 不超过 512 KiB。可用 `--max-site-mib`、`--max-file-mib`、`--max-page-kib` 调整，并在工作流中保持相同预算。这是本项目的轻量阅读预算，比 Pages 1 GB 的站点上限严格。

这是保守的产物检查，不是通用 HTML/JavaScript 消毒器，也不证明来源授权或“完全没有私人内容”。生成器仍须对插入 HTML 的数据执行 `html.escape(..., quote=True)`，在浏览器中用 `textContent` 输出目录字段；不可把未信任的片段直接拼入 HTML、属性、CSS 或 JavaScript。匹配规则无法识别所有编码、改写或动态生成的危险内容，新增模板、脚本和内容仍需审阅。外部作者链接只检查格式和禁止域名，不验证联网可达性、内容真实性或授权。

静态检查通过不能证明搜索、筛选、键盘、移动端排版或运行时脚本行为正确。需要由站点实现方另外在浏览器走通这些路径。它也不证明游戏兼容、插件安装状态、真实 Pages HTTP 响应或部署成功。

## 工作流与首次发布

工作流位于 `.github/workflows/pages.yml`：`push` 仅监听 `pages`，同时声明 `workflow_dispatch`；构建和部署任务均要求 `refs/heads/pages`。没有 PR 自动部署。构建采用浅克隆，生成并检查 `_site/` 后调用官方 `configure-pages`、`upload-pages-artifact`、`deploy-pages`，仅上传检查过的目录。

顶层权限为 `contents: read`、`pages: write`、`id-token: write`；构建任务进一步收窄为 `contents: read`、`pages: read`，部署任务使用写 Pages/OIDC 权限。使用统一 `github-pages` 并发组，`cancel-in-progress: false`，保护已在执行的部署；GitHub 仍可能用新排队任务替换较早的待执行任务。部署使用 `github-pages` environment，URL 取自 `deploy-pages` 的实际输出。

所有直接使用的官方 Action 均固定到完整 commit SHA，2026-12-01 通过只读 `gh api repos/actions/<action>/git/ref/tags/<tag>` 核对。SHA 以工作流为准。更新时核对官方 tag 指向和变更，再审阅替换；不要改成浮动 tag。产物保留 7 天，不应把它当永久备份。

维护者批准发布后：

1. 在本地 `pages` 分支只纳入公开站所需的源文件、生成器、检查器和工作流；审阅实际分支 diff 与待发布内容。无需合并与本站无关的 PR，也不需要把 FastAPI 服务器部署流程带入。
2. 在仓库 **Settings → Pages → Build and deployment → Source** 选择 **GitHub Actions**。主线也可在确认尚未启用（Pages GET 为 404，且当前账号有对应权限）后执行 `gh api --method POST repos/Lin-Phoeo/kks-kb/pages -f build_type=workflow`；已启用时先读取现状，不重复 POST。本次已执行该创建，并保留原有仓库设置。在 **Settings → Environments → github-pages** 将部署分支规则设为允许 `pages`；不能继续只允许 `main`。按维护者需要设置人工审批。
3. `configure-pages` 明确设置 `enablement: 'false'`：工作流不会替维护者启用 Pages；未设置好时会失败。无需提供 PAT、云密钥或额外部署 secret。
4. 完成公开审阅与本地检查后，由获授权的维护者提交并推送 `pages` 触发构建。确认 build、检查、artifact 上传和 deploy 全部成功，再核对生产 HTTP 与页面行为。

**手动触发的 GitHub 限制：** `workflow_dispatch` 需要工作流先存在于仓库默认分支。默认分支仍为 `main` 且未登记此文件时，不能保证有 Run workflow 按钮或能用 `gh workflow run ... --ref pages`。独立 `pages` 分支可以直接由 push 首次触发，不需要先合并无关 PR。如果以后确需手动入口，可另行审阅只登记这份工作流到默认分支；运行时必须选择 `pages`，选择 `main` 的任务会跳过。本次不改默认分支或登记工作流。

## 本地与线上验收

先用上面的 build/check 命令检查完整产物。需要模拟部署前缀时，在一个独立的临时预览目录中把输出放到其 `kks-kb/` 子目录，再执行：

```bash
python -m http.server 8765 --bind 127.0.0.1 --directory <preview-root>
```

从 `http://127.0.0.1:8765/kks-kb/` 打开首页，直接打开 `/kks-kb/catalog/`、`/kks-kb/progress/`、`/kks-kb/guide/` 和任意真实 slug 的 `/kks-kb/plugins/<slug>/`，刷新并检查资源、目录 JSON、搜索与筛选。预览产物放在临时目录，不能误提交到公开分支。

Windows 的 `http.server` 可能继承注册表中的错误 MIME 映射，本机曾把 `.js` 返回为 `text/plain`、`.svg` 返回为 `image/svg`。预览时须显式使用 `text/javascript`、`image/svg+xml`，不要用该本地映射推断 Pages 的响应类型。可在进程内注册类型，无需修改系统设置：

```bash
python -c "import mimetypes,runpy; mimetypes.init(); mimetypes.add_type('text/javascript','.js'); mimetypes.add_type('image/svg+xml','.svg'); runpy.run_module('http.server',run_name='__main__')" 8765 --bind 127.0.0.1 --directory <preview-root>
```

还需验证不存在的深层 URL：Pages 会在原 URL 下展示 `404.html`，相对资源并不一定相对于仓库根目录。404 shell 的资源、导航宜使用 `/kks-kb/` 前缀；检查器允许这个例外，但本地文件检查只证明 `/404.html` 自身可读，不模拟 Pages 的错误页回退。

线上验收要在获准的 deploy 完成后重复上述页面路径，核对 HTTP 200、CSS/JS/JSON MIME、详情页刷新、实际 374 条数据和移动端操作。记录 commit SHA、Actions run、部署 URL 与验收结果。未运行 Actions/部署/线上访问时只能标为“本地已验证，线上未验证”，不能用合成测试结果代替。

Source safety 与静态产物检查分别验证源码和页面。当前源码允许清单仅增加明确的 site 目录及三份公开 JSON；秘密扫描检查发布 HEAD 的完整祖先，避免不相关远程分支混入。Pages 工作流在检查静态产物后才上传部署；PR 的 Verify、Browser 与 Source safety 也须分别查看实际结果。

2026-12-01 最终发布以 `91a70ab5c10b1eeb77a6609a4189362c5b1658b8` 完成（Pages run `46641527755`）。最终产物为274文件、264 HTML页面、258条目录、约2.74 MiB，公开检查0违规。目录保留175项具体步骤，83项仅有用途/来源参考并明确说明步骤缺口；20项尚无可核公开来源。已有本地33项反例检查和3项生成器测试。正式网站首页、目录、详情页、进度页、CSS/JS/JSON均返回正确状态与MIME；真实Chrome CDP完成搜索、筛选后退、主题持久化、移动导航及深链接刷新。深层不存在URL返回自定义404且资源走项目根路径。Verify、Browser、Source safety、Pages build与deploy全部成功。详见 [发布验收记录](public-site-acceptance.json)。

## 2026-12-06 目录增量

当前目录为374项，保留旧258项ID与slug。使用 `scripts/export_public_catalog.py --refresh --records <明确指定的本地记录> --editorial site/data/editorial.json --baseline <原公开目录副本> --output site/data` 校验后生成公开数据；`--check`只核验。输入来源是显式文件，新增说明独立审阅，不复制本地路径、原包、私有回执或素材。原41项验收统计保持历史日期，不写入访客收藏。

收藏沿用原浏览器存储key，导入/导出为 `kks-public-selection/v1` 的选择清单，仅供讨论安装与验证。个人文件和选择不随部署共享。新增的updated/tags支持更新筛选与版本检索。

## 回滚

发布前记录最后一次正常的 `pages` commit 和 Actions run。构建或检查失败不会执行新的 deploy，已有线上版本不会因此被替换。

需要回滚时，先确认目标旧 commit 对应的完整公开源仍可构建。优先在 `pages` 创建新的 revert 提交，恢复到已验证内容，并运行同一 build/check；由维护者授权推送后触发正常 Pages 流程。这样分支历史和线上内容一致，无需 force push、修改 `main` 或合并无关 PR。

如果只是部署瞬时故障且该次内容正确，可在 Actions 重跑失败任务；仅重跑 deploy 依赖 7 天内仍存在的 artifact。旧产物过期时，应从已确认的源重新构建，不能依赖上传目录仍被保存。临时重跑旧成功 run 可能让线上内容与 `pages` 当前 HEAD 不一致；恢复后应同步分支并记录，不把历史 deployment 记录当作必然可一键回退的产物。

首次公开发布已获用户授权并完成；后续变更按实际维护范围审阅，回滚采用正常提交和同一检查流程。

## 官方依据

- [自定义 GitHub Pages 工作流](https://docs.github.com/en/pages/getting-started-with-github-pages/using-custom-workflows-with-github-pages)
- [手动运行工作流与默认分支要求](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
- [GitHub Pages 大小与使用限制](https://docs.github.com/en/pages/getting-started-with-github-pages/github-pages-limits)
- [configure-pages 输入与 enablement 默认值](https://github.com/actions/configure-pages/blob/983d7736d9b0ae728b81ab479565c72886d7745b/action.yml)
