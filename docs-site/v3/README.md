# LLRPCSharp V3 站点（静态草稿）

无外部 CDN 依赖的纯静态站点，可直接覆盖到仓库的 `docs-site/v3/`。本地预览：

```powershell
python -m http.server 8765 --directory docs-site
```

打开 `http://127.0.0.1:8765/v3/`（英文模式加 `?lang=en`，或访问 `en/index.html`）。

## 目录说明

- `index.html`：主页面（中英切换、SDK / CLI Tab、快速上手、兼容性与 LTK.NET 替代、文档与 FAQ）
- `styles.css`：本地样式表（已编译 Tailwind 工具类 + 末尾的页面新增组件样式）
- `app.js`：交互、语法高亮、中英词条（`i18n` 字典）与代码 Tab 的示例输出
- `assets/hero-showcase.png`：首屏主视觉（当前取自 `docs/images/tui-q30/result-status.png`）
- `assets/cli-dashboard.png`：CLI 区截图（当前取自 `docs/images/tui-q30/dashboard-tags.png`）
- `en/index.html`：跳转到 `index.html?lang=en`

## 替换图片

直接覆盖同名文件即可（建议 16:10、1280 × 800 左右）：

- `assets/hero-showcase.png`：SDK 盘点 / 状态界面
- `assets/cli-dashboard.png`：llrp.exe F2 Dashboard 或 `/diagnostics` 界面

## 修改文案

中英文案都在 `app.js` 的 `i18n` 对象里，`index.html` 通过 `data-i18n` / `data-i18n-alt` / `data-i18n-aria` 取词。新增 Tailwind 工具类需重新编译 `styles.css`，或把新组件样式追加到 `styles.css` 末尾。

## 发布注意

当前 `index.html` 已按 `3.0.0` 稳定快照钉到 `dotnet add package LlrpSdk --version 3.0.0`、`blob/v3.0.0/...` 文档链接与 `releases/tag/v3.0.0` / `LlrpTui-v3.0.0-win-x64.zip` 下载链接。`v3.0.0` 已发布；本子树随 `docs-site/` 在 `master` 上自动部署到 `https://newton5555.github.io/LLRPCSharp/v3/`，并保留 `docs-site/` 根的 V2 历史页面。
