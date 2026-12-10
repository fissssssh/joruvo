import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { defineConfig } from 'vitepress'

const here = path.dirname(fileURLToPath(import.meta.url))
const siteRoot = path.resolve(here, '..')
const repoRoot = path.resolve(siteRoot, '..')

const repo = process.env.GITHUB_REPOSITORY?.split('/')[1] ?? 'joruvo'
const owner = process.env.GITHUB_REPOSITORY?.split('/')[0] ?? 'fissssssh'
const cnamePath = path.join(siteRoot, 'public', 'CNAME')
const cname = fs.existsSync(cnamePath) ? fs.readFileSync(cnamePath, 'utf8').trim() : ''
const hasCustomDomain = Boolean(cname)

// GitHub project pages live under /<repo>/. Dropping a CNAME file into
// site/public switches the whole site to the domain root.
const base = process.env.SITE_BASE ?? (hasCustomDomain ? '/' : `/${repo}/`)
const siteUrl =
  process.env.SITE_URL ?? (hasCustomDomain ? `https://${cname}/` : `https://${owner}.github.io/${repo}/`)

const repoUrl = process.env.SITE_REPO ?? 'https://github.com/fissssssh/joruvo'

// Single source of truth for the version: the app project file.
const version =
  /<Version>([^<]+)<\/Version>/.exec(
    fs.readFileSync(path.join(repoRoot, 'src', 'Joruvo.App', 'Joruvo.App.csproj'), 'utf8'),
  )?.[1] ?? '0.0.0'

const description =
  'Windows 上的 Android 投屏与键位映射：低延迟硬解、11 种映射按钮、投屏内编辑器，不需要 root，不在手机安装应用。'

export default defineConfig({
  lang: 'zh-CN',
  title: 'Joruvo',
  description,
  base,
  appearance: 'dark',
  // site/README.md is maintainer documentation, not a page.
  srcExclude: ['README.md'],
  lastUpdated: true,
  vite: {
    define: {
      __JORUVO_VERSION__: JSON.stringify(version),
    },
  },
  head: [
    ['link', { rel: 'icon', type: 'image/svg+xml', href: `${base}logo-small.svg` }],
    ['link', { rel: 'icon', type: 'image/x-icon', href: `${base}favicon.ico`, sizes: 'any' }],
    ['link', { rel: 'apple-touch-icon', href: `${base}icon-256.png` }],
    ['meta', { name: 'theme-color', content: '#0B0E12' }],
    ['meta', { property: 'og:type', content: 'website' }],
    ['meta', { property: 'og:title', content: 'Joruvo' }],
    ['meta', { property: 'og:site_name', content: 'Joruvo' }],
    ['meta', { property: 'og:url', content: siteUrl }],
    ['meta', { property: 'og:image', content: `${siteUrl}og.png` }],
    ['meta', { property: 'og:image:width', content: '1200' }],
    ['meta', { property: 'og:image:height', content: '630' }],
    ['meta', { property: 'og:description', content: description }],
    ['meta', { name: 'twitter:card', content: 'summary_large_image' }],
  ],
  themeConfig: {
    logo: '/logo-small.svg',
    siteTitle: 'Joruvo',
    nav: [
      { text: '首页', link: '/' },
      { text: '文档', link: '/docs/', activeMatch: '/docs/' },
      { text: '下载', link: '/download' },
      { text: `v${version}`, link: `${repoUrl}/releases` },
    ],
    sidebar: {
      '/docs/': [
        {
          text: '使用',
          items: [
            { text: '概览', link: '/docs/' },
            { text: '使用场景', link: '/docs/scenarios' },
            { text: '设备与连接', link: '/docs/devices' },
            { text: '设置与窗口', link: '/docs/settings' },
            { text: '键位映射', link: '/docs/keymap' },
          ],
        },
        {
          text: '深入',
          items: [
            { text: '架构与协议', link: '/docs/architecture' },
            { text: 'UI 设计', link: '/docs/ui' },
            { text: '依赖与发布', link: '/docs/build' },
          ],
        },
      ],
    },
    socialLinks: [{ icon: 'github', link: repoUrl }],
    outline: { level: [2, 3], label: '本页目录' },
    docFooter: { prev: '上一篇', next: '下一篇' },
    darkModeSwitchLabel: '外观',
    sidebarMenuLabel: '文档目录',
    returnToTopLabel: '回到顶部',
    lastUpdated: { text: '最后更新' },
    footer: {
      message: '以 AGPL-3.0 发布 · 基于 scrcpy 协议，与 Genymobile 及 scrcpy 项目无隶属关系',
      copyright: '© 2026 The Joruvo Project',
    },
  },
})
