import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

// Copies the user documentation from ../docs into site/docs with stable,
// ASCII slugs, and rewrites the relative links between the pages so the
// generated site does not depend on Chinese file names in URLs.
//
// The source of truth stays ../docs. site/docs/*.md is generated and ignored
// by git (only docs/index.md is committed).

const here = path.dirname(fileURLToPath(import.meta.url))
const siteRoot = path.resolve(here, '..')
const repoRoot = path.resolve(siteRoot, '..')
const sourceDir = path.join(repoRoot, 'docs')
const targetDir = path.join(siteRoot, 'docs')

const REPO_URL = process.env.SITE_REPO ?? 'https://github.com/fissssssh/joruvo'

/** Source file name -> slug used in the published URL. */
const slugs = {
  '设备与连接.md': 'devices',
  '使用场景.md': 'scenarios',
  '键位映射.md': 'keymap',
  '设置与窗口.md': 'settings',
  'UI设计.md': 'ui',
  '架构与协议.md': 'architecture',
  '依赖与发布.md': 'build',
}

/** Links that leave the documentation set and point into the repository. */
const external = {
  '../tools/ffmpeg/README.md': `${REPO_URL}/blob/main/tools/ffmpeg/README.md`,
  '../keymaps/README.md': `${REPO_URL}/blob/main/keymaps/README.md`,
  '../tools/README.md': `${REPO_URL}/blob/main/tools/README.md`,
}

function rewriteLinks(markdown) {
  return markdown.replace(/\]\(([^)\s]+?\.md)(#[^)\s]*)?\)/g, (match, target, hash = '') => {
    const clean = target.replace(/^\.\//, '')

    if (Object.hasOwn(slugs, clean)) {
      return `](${slugs[clean]}.md${hash})`
    }

    if (clean === '../README.md' || clean === '../README.md/') {
      return `](../index.md${hash})`
    }

    if (Object.hasOwn(external, clean)) {
      return `](${external[clean]}${hash})`
    }

    // Unknown relative target: send the reader to the file in the repository
    // instead of leaving a dead link on the site.
    const repoPath = path.posix.normalize(path.posix.join('docs', clean))
    return `](${REPO_URL}/blob/main/${repoPath}${hash})`
  })
}

function main() {
  if (!fs.existsSync(sourceDir)) {
    console.error(`docs directory not found: ${sourceDir}`)
    process.exit(1)
  }

  fs.mkdirSync(targetDir, { recursive: true })

  let count = 0
  for (const [file, slug] of Object.entries(slugs)) {
    const source = path.join(sourceDir, file)
    if (!fs.existsSync(source)) {
      console.warn(`skip missing doc: ${file}`)
      continue
    }

    const markdown = rewriteLinks(fs.readFileSync(source, 'utf8'))
    fs.writeFileSync(path.join(targetDir, `${slug}.md`), markdown, 'utf8')
    count += 1
  }

  console.log(`synced ${count} doc page(s) into site/docs`)
}

main()
