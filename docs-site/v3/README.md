# LLRPCSharp Docs Site (Static Bundle)

无外部 CDN 依赖的纯静态站点文件，可直接覆盖到仓库的 `docs-site/v3/`（或作为主站首页覆盖 `docs-site/`）。

## 目录说明

- `index.html`：站点主页面（含中英文切换、SDK / CLI 双 Tab 与 C# 示例）
- `styles.css`：已编译压缩的本地样式表（无 Tailwind CDN / Google Fonts 外部请求）
- `app.js`：交互与语法高亮脚本
- `assets/`：图片素材目录

## 替换占位图片（建议 1280 × 800）

1. 将主视觉截图放到 `assets/hero-showcase.png`，替换 `index.html` 中主视觉占位框内的占位容器为：
   `<img src="./assets/hero-showcase.png" alt="LLRPCSharp Showcase" class="w-full h-full object-cover rounded-xl">`
2. 将 Rust CLI 截图放到 `assets/cli-dashboard.png`，替换 `index.html` 中 CLI 占位框内的占位容器为：
   `<img src="./assets/cli-dashboard.png" alt="llrp.exe Dashboard" class="w-full h-full object-cover rounded-xl">`
