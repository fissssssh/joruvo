# site/

Joruvo 的官网与文档站，基于 [VitePress](https://vitepress.dev)，部署到 GitHub Pages。

## 本地开发

需要 Node.js 20+ 与 pnpm。

```powershell
cd site
pnpm install
pnpm dev        # http://localhost:5173
pnpm build      # 产物在 .vitepress/dist
pnpm preview    # 预览构建产物
```

## 内容来源

- **用户文档的唯一事实来源是仓库根目录的 `docs/`**。`pnpm dev` / `pnpm build` 会先跑
  `scripts/sync-docs.mjs`，把六篇文档复制成 `site/docs/<slug>.md` 并重写相对链接。
- `site/docs/*.md`（除 `index.md`）是生成物，已在 `.gitignore` 中忽略，**不要手改**。
- 新增一章文档时改两处：
  1. `scripts/sync-docs.mjs` 的 `slugs` 映射表；
  2. `.vitepress/config.mts` 里的 sidebar 条目。

## 部署路径（base）

`base` 会自动推导，不需要手改：

| 情况 | base |
|---|---|
| `site/public/CNAME` 存在 | `/` |
| 否则（项目页） | `/<仓库名>/`，仓库名取自 CI 的 `GITHUB_REPOSITORY` |
| 设置了 `SITE_BASE` 环境变量 | 直接用它 |

`site/public/CNAME` 里写的是 **joruvo.com**，所以线上站点永远从域名根提供服务。

**GitHub Pages 一个仓库只认一个自定义域**，所以 `joruvo.cn` 不在这里配置，而是在 Cloudflare
用 Redirect Rule 301 到 `https://joruvo.com`（保持路径）。`www` 由 GitHub Pages 自动重定向。

## 部署

推送到 `main` 后由 `.github/workflows/deploy-site.yml` 自动构建并发布。首次使用需要在仓库
**Settings → Pages → Build and deployment → Source** 选择 **GitHub Actions**。

工作流只在 `site/**`、`docs/**` 或它自己变动时触发，改 C# 代码不会浪费构建次数。

## 已知限制

- 本地搜索默认关闭：VitePress 的 MiniSearch 对中文分词效果差，搜出来基本不可用。
  需要搜索时接 Algolia DocSearch（开源项目免费）。
- 站点语言为简体中文；要加英文版需要在 `config.mts` 里配置 `locales`，并给每页补
  `en/` 目录下的对应文件。
