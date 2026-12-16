<script setup lang="ts">
import { withBase } from 'vitepress'
import Version from '../Version.vue'
import SiteIcon from './SiteIcon.vue'
import HeroWindow from './HeroWindow.vue'
import EditorWindow from './EditorWindow.vue'

const repoUrl = 'https://github.com/fissssssh/joruvo'

const heroMeta = [
  { icon: 'monitor', text: 'Windows 10 / 11 · x64' },
  { icon: 'phone', text: 'Android 5.0+' },
  { icon: 'file', text: '自包含单文件，不需要预装 .NET' },
  { icon: 'shield', text: 'AGPL-3.0 开源' },
]

const modes = [
  {
    id: 'direct',
    tone: 'cyan',
    chip: '直控',
    tag: '无需配置',
    title: '直接控制',
    body: '不加载键位映射时，左键点按、长按、拖动，滚轮滚动；右键 BACK、中键 HOME、X1 多任务、X2 通知栏；键盘按 Android 键码输入，Ctrl+C / Ctrl+X 走设备复制与剪切。',
    points: ['左键触摸 · 滚轮滚动', '右键 BACK · 中键 HOME · 侧键', '键盘输入与双向剪贴板'],
    note: '不发送 hover，不显示鼠标指针。',
  },
  {
    id: 'keymap',
    tone: 'green',
    chip: '示例配置',
    tag: 'JSON 配置',
    title: '键位映射',
    body: '把键盘鼠标事件映射为触摸、按键、文本、滚动与视角动作。11 种可视化按钮，JSON 配置，严格校验；修改后约 300 ms 热加载。',
    points: ['圆形摇杆、相对视角、连点、滑动与宏', '键帽可叠加在投屏画面上', '未加载配置或关闭键位映射时自动回到直控'],
    note: '映射激活时，只保留左键与滚轮作为触摸回退。',
  },
]

const capabilities = [
  {
    icon: 'monitor',
    title: '视频与呈现',
    body: 'H.264 / H.265 / AV1 解码，D3D11VA 硬解与软解回退。默认交换链呈现，窗口自动适配旋转与 DPI；F11 切换无边框全屏。',
  },
  {
    icon: 'volume',
    title: '音频转发',
    body: 'Android 11 及以上支持音频回传：Opus / AAC / FLAC 解码，WASAPI 共享模式播放。本地音量、静音与缓冲可即时调整。',
  },
  {
    icon: 'wifi',
    title: '连接方式',
    body: 'USB、Wi-Fi、Android 11+ 配对码与 mDNS 发现；正在进行的 USB 会话也能一键切到 Wi-Fi，之后可以拔线。',
  },
  {
    icon: 'record',
    title: '录制与回放',
    body: '.joruvo 保存原始视频流，断线重连后自动轮转文件；没有设备时也能离线回放。',
  },
]

const requirements = [
  { label: '系统', desc: 'Windows 10 / 11，x64' },
  { label: '设备', desc: 'Android 5.0（API 21）及以上' },
  { label: '音频转发', desc: 'Android 11（API 30）及以上' },
  { label: '运行时', desc: '自包含单文件，不需要预装 .NET' },
  { label: '首次运行', desc: '缺少 adb、FFmpeg 或 scrcpy-server 时会自动下载，需要联网；也可以按文档离线准备' },
  { label: '调试', desc: '手机开启「USB 调试」；部分机型还需要「USB 调试（安全设置）」' },
]

const boundaries = [
  '只做输入映射：不读写其他进程的数据，不修改设备系统，不针对其他应用提供自动操作，也不加载外部脚本。',
  '键位宏只重放当前配置中定义的输入序列。',
  '没有账号，没有广告，没有遥测上传。',
]

const docLinks = [
  { href: '/docs/devices', title: '设备与连接', desc: 'USB、Wi-Fi、配对、mDNS 与排障' },
  { href: '/docs/keymap', title: '键位映射', desc: 'JSON 字段、动作语义与投屏内编辑器' },
  { href: '/docs/settings', title: '设置与窗口', desc: '视频、音频、窗口、HUD 与数据目录' },
  { href: '/docs/scenarios', title: '使用场景', desc: '它做什么、不做什么' },
  { href: '/docs/architecture', title: '架构与协议', desc: '分层、线程、会话与 scrcpy 协议' },
  { href: '/docs/build', title: '依赖与发布', desc: '运行时依赖、离线部署与安装包' },
]
</script>

<template>
  <main class="jv-home">
    <!-- Hero -->
    <section class="jv-hero" aria-labelledby="jv-hero-title">
      <div class="jv-hero__bg" aria-hidden="true"></div>
      <div class="jv-shell jv-hero__grid">
        <div class="jv-hero__copy">
          <p class="jv-brandline">
            <img class="jv-brandline__logo" :src="withBase('/logo-small.svg')" alt="" width="28" height="28" />
            <span class="jv-brandline__name">Joruvo</span>
            <span class="jv-brandline__tag">Windows 投屏与键位映射</span>
          </p>
          <h1 id="jv-hero-title" class="jv-hero__title">
            把 Android 投到桌面<span class="jv-sr">，</span><br />
            <span>用键盘鼠标操作它。</span>
          </h1>
          <p class="jv-hero__lead">
            面向 Windows 10 / 11 的 Android 投屏与键位映射工具。11 种<span class="jv-nowrap">键位映射按钮</span>，投屏内直接编辑；免 root，不在手机安装应用。
          </p>
          <div class="jv-actions jv-hero__actions">
            <a class="jv-btn jv-btn--primary" :href="withBase('/download')">
              <SiteIcon name="download" :size="18" />下载 Joruvo
            </a>
            <a class="jv-btn jv-btn--secondary" :href="withBase('/docs/devices')">
              快速开始<SiteIcon name="arrow-right" :size="18" />
            </a>
            <a class="jv-btn jv-btn--ghost" :href="repoUrl" target="_blank" rel="noopener noreferrer">
              <SiteIcon name="github" :size="18" />GitHub<span class="jv-sr">（在新标签页打开）</span>
            </a>
          </div>
          <ul class="jv-hero__meta" aria-label="平台与发布信息">
            <li v-for="item in heroMeta" :key="item.text">
              <SiteIcon :name="item.icon" :size="16" />{{ item.text }}
            </li>
          </ul>
        </div>
        <div class="jv-hero__visual">
          <HeroWindow />
        </div>
      </div>
    </section>

    <!-- Input modes -->
    <section id="jv-modes" class="jv-section jv-section--modes" aria-labelledby="jv-modes-title">
      <div class="jv-shell">
        <header class="jv-head">
          <p class="jv-eyebrow"><span class="jv-eyebrow__num">01</span>输入</p>
          <h2 id="jv-modes-title">两种输入方式，同一块画面。</h2>
          <p class="jv-head__lead">
            不加载键位映射时是直控；加载配置后进入键位映射。投屏窗口右上角的 INPUT 芯片会显示当前是直控还是某个配置。
          </p>
        </header>
        <div class="jv-modes">
          <article v-for="mode in modes" :key="mode.id" class="jv-mode" :class="`jv-mode--${mode.tone}`">
            <div class="jv-mode__top">
              <span class="jv-chip"><span class="jv-chip__dot"></span>INPUT · {{ mode.chip }}</span>
              <span class="jv-mode__tag">{{ mode.tag }}</span>
            </div>
            <h3>{{ mode.title }}</h3>
            <p>{{ mode.body }}</p>
            <ul class="jv-checks">
              <li v-for="point in mode.points" :key="point">
                <SiteIcon name="check" :size="16" />{{ point }}
              </li>
            </ul>
            <p class="jv-mode__note">{{ mode.note }}</p>
          </article>
        </div>
        <p class="jv-section__more">
          <a class="jv-text-link" :href="withBase('/docs/keymap')">查看键位映射文档<SiteIcon name="arrow-right" :size="16" /></a>
        </p>
      </div>
    </section>

    <!-- Capabilities -->
    <section id="jv-features" class="jv-section" aria-labelledby="jv-features-title">
      <div class="jv-shell">
        <header class="jv-head">
          <p class="jv-eyebrow"><span class="jv-eyebrow__num">02</span>能力</p>
          <h2 id="jv-features-title">投屏窗口里，能做的事不止观看。</h2>
          <p class="jv-head__lead">
            视频、音频、连接、录制与键位映射放在同一个窗口里。先看投屏内编辑器，再看其余能力。
          </p>
        </header>

        <div class="jv-editor">
          <div class="jv-editor__copy">
            <p class="jv-kicker"><SiteIcon name="keyboard" :size="18" />投屏内编辑器</p>
            <h3>在画面上直接改键位，不用切出去编辑 JSON。</h3>
            <p>
              按 <kbd class="jv-kbd">Ctrl+Shift+E</kbd> 进入编辑器。它覆盖在实时视频上，拖动、缩放、录制触发键都在画面里完成。
            </p>
            <ul class="jv-checks">
              <li><SiteIcon name="check" :size="16" />对象列表、画布与属性检查器</li>
              <li><SiteIcon name="check" :size="16" />11 种按钮类型快速添加</li>
              <li><SiteIcon name="check" :size="16" />Ctrl+S 保存并应用；解析失败会指出 JSON 路径与行号</li>
            </ul>
            <p class="jv-stagekeys">
              <span><kbd class="jv-kbd">Ctrl+Shift+E</kbd>进入或退出编辑</span>
              <span><kbd class="jv-kbd">Ctrl+S</kbd>保存并应用</span>
            </p>
            <p class="jv-editor__more">
              <a class="jv-text-link" :href="withBase('/docs/keymap')">查看编辑器与动作语义<SiteIcon name="arrow-right" :size="16" /></a>
            </p>
          </div>
          <div class="jv-editor__visual">
            <EditorWindow />
          </div>
        </div>

        <ul class="jv-ledger">
          <li v-for="cap in capabilities" :key="cap.title" class="jv-ledger__item">
            <span class="jv-ledger__icon"><SiteIcon :name="cap.icon" :size="22" /></span>
            <div>
              <h3>{{ cap.title }}</h3>
              <p>{{ cap.body }}</p>
            </div>
          </li>
        </ul>
      </div>
    </section>

    <!-- Quick start -->
    <section id="jv-start" class="jv-section jv-section--start" aria-labelledby="jv-start-title">
      <div class="jv-shell">
        <header class="jv-head">
          <p class="jv-eyebrow"><span class="jv-eyebrow__num">03</span>快速开始</p>
          <h2 id="jv-start-title">三步，把手机放到 Windows 桌面上。</h2>
          <p class="jv-head__lead">
            从下载到开始投屏，不需要构建源码。需要无线连接、从源码构建或离线部署时，可以继续看文档。
          </p>
        </header>
        <ol class="jv-steps">
          <li class="jv-step">
            <span class="jv-step__num" aria-hidden="true">01</span>
            <h3>下载并启动</h3>
            <p>
              安装包或免安装 zip 都可以。缺少 adb、FFmpeg 或 scrcpy-server 时，首次运行会自动下载，这时需要联网；也可以按文档离线准备。
            </p>
            <a class="jv-text-link" :href="withBase('/download')">前往下载<SiteIcon name="arrow-right" :size="16" /></a>
          </li>
          <li class="jv-step">
            <span class="jv-step__num" aria-hidden="true">02</span>
            <h3>打开 USB 调试，选中设备</h3>
            <p>
              手机开启「USB 调试」，部分机型还需要「USB 调试（安全设置）」。在设备管理器里选中设备，点击「开始投屏」、按 <kbd class="jv-kbd">Enter</kbd> 或双击；也可以走无线调试。
            </p>
            <a class="jv-text-link" :href="withBase('/docs/devices')">设备与连接<SiteIcon name="arrow-right" :size="16" /></a>
          </li>
          <li class="jv-step">
            <span class="jv-step__num" aria-hidden="true">03</span>
            <h3>载入或编辑键位映射</h3>
            <p>
              按 <kbd class="jv-kbd">F3</kbd> 打开设置，在「键位映射」的「键位配置文件」里选择 JSON；或按 <kbd class="jv-kbd">Ctrl+Shift+E</kbd> 直接在投屏画面上编辑。不加载配置时保持直控。
            </p>
            <a class="jv-text-link" :href="withBase('/docs/keymap')">键位映射<SiteIcon name="arrow-right" :size="16" /></a>
          </li>
        </ol>
        <p class="jv-start__more">
          <a class="jv-text-link" :href="withBase('/docs/build')">从源码构建与离线部署<SiteIcon name="arrow-right" :size="16" /></a>
        </p>
      </div>
    </section>

    <!-- Compatibility and open source -->
    <section id="jv-compat" class="jv-section" aria-labelledby="jv-compat-title">
      <div class="jv-shell">
        <header class="jv-head">
          <p class="jv-eyebrow"><span class="jv-eyebrow__num">04</span>兼容与边界</p>
          <h2 id="jv-compat-title">先确认环境，再决定是否开始。</h2>
        </header>
        <div class="jv-compat">
          <div class="jv-compat__col">
            <h3>兼容性</h3>
            <dl class="jv-spec">
              <div v-for="req in requirements" :key="req.label" class="jv-spec__row">
                <dt>{{ req.label }}</dt>
                <dd>{{ req.desc }}</dd>
              </div>
            </dl>
            <p class="jv-compat__more">
              <a class="jv-text-link" :href="withBase('/docs/devices')">设备与连接文档<SiteIcon name="arrow-right" :size="16" /></a>
            </p>
          </div>
          <div class="jv-compat__col">
            <h3>它不做什么</h3>
            <ul class="jv-principles">
              <li v-for="item in boundaries" :key="item">
                <SiteIcon name="shield" :size="18" /><span>{{ item }}</span>
              </li>
            </ul>
          </div>
        </div>

        <div class="jv-open">
          <div>
            <p class="jv-kicker"><SiteIcon name="file" :size="18" />开源</p>
            <h3>AGPL-3.0 发布，依赖与许可写清楚。</h3>
          </div>
          <div>
            <p>
              设备端复用官方 <code>scrcpy-server</code> 5.0.1（Apache-2.0）；FFmpeg 以 LGPL 动态链接、不随仓库提交，可自行替换。
            </p>
            <p>
              代码以 <strong>AGPL-3.0</strong> 发布。如果 Joruvo 好用，给仓库点个 Star 就是最好的支持。
            </p>
            <div class="jv-open__links">
              <a class="jv-btn jv-btn--secondary jv-btn--sm" :href="repoUrl" target="_blank" rel="noopener noreferrer">
                <SiteIcon name="github" :size="18" />查看仓库<span class="jv-sr">（在新标签页打开）</span>
              </a>
              <a class="jv-text-link" :href="withBase('/docs/build')">依赖与发布<SiteIcon name="arrow-right" :size="16" /></a>
            </div>
          </div>
        </div>
      </div>
    </section>

    <!-- Documentation -->
    <section id="jv-docs" class="jv-section jv-section--docs" aria-labelledby="jv-docs-title">
      <div class="jv-shell">
        <header class="jv-head">
          <p class="jv-eyebrow"><span class="jv-eyebrow__num">05</span>文档</p>
          <h2 id="jv-docs-title">需要细节时，文档就在旁边。</h2>
          <p class="jv-head__lead">从连接、键位到窗口与渲染，使用说明与技术说明分开写。</p>
        </header>
        <ul class="jv-doclist">
          <li v-for="doc in docLinks" :key="doc.href">
            <a class="jv-doclink" :href="withBase(doc.href)">
              <span class="jv-doclink__title">{{ doc.title }}</span>
              <span class="jv-doclink__desc">{{ doc.desc }}</span>
              <SiteIcon class="jv-doclink__arrow" name="arrow-right" :size="18" />
            </a>
          </li>
        </ul>
        <p class="jv-section__more">
          <a class="jv-btn jv-btn--secondary jv-btn--sm" :href="withBase('/docs/')">全部文档<SiteIcon name="arrow-right" :size="18" /></a>
        </p>
      </div>
    </section>

    <!-- Final call to action -->
    <section class="jv-cta" aria-labelledby="jv-cta-title">
      <div class="jv-shell">
        <div class="jv-cta__panel">
          <div class="jv-cta__body">
            <p class="jv-eyebrow jv-eyebrow--dark">开始使用</p>
            <h2 id="jv-cta-title">现在，把手机放到 Windows 桌面上。</h2>
            <p>
              下载后打开 USB 调试并选中设备即可开始。需要键位映射时，按 F3 选择配置，或直接在投屏画面上编辑。
            </p>
          </div>
          <div class="jv-cta__actions">
            <div class="jv-actions">
              <a class="jv-btn jv-btn--signal" :href="withBase('/download')">
                <SiteIcon name="download" :size="18" />下载 Joruvo
              </a>
              <a class="jv-btn jv-btn--outline-inverse" :href="withBase('/docs/devices')">
                快速开始<SiteIcon name="arrow-right" :size="18" />
              </a>
              <a class="jv-btn jv-btn--ghost-inverse" :href="repoUrl" target="_blank" rel="noopener noreferrer">
                <SiteIcon name="github" :size="18" />GitHub<span class="jv-sr">（在新标签页打开）</span>
              </a>
            </div>
            <p class="jv-cta__meta">
              <span class="jv-mono">v<Version /></span> · Windows 10 / 11 x64 · AGPL-3.0
            </p>
          </div>
        </div>
      </div>
    </section>
  </main>
</template>

<style scoped>
/* Shell and shared primitives ------------------------------------------- */
.jv-home {
  color: var(--jv-ink);
  background: var(--jv-page);
}

.jv-home :deep(*) {
  box-sizing: border-box;
}

.jv-shell {
  width: 100%;
  max-width: 76rem;
  margin-inline: auto;
  padding-inline: clamp(1.25rem, 4vw, 2.5rem);
}

.jv-sr {
  position: absolute;
  width: 1px;
  height: 1px;
  margin: -1px;
  padding: 0;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border: 0;
}

.jv-mono {
  font-family: var(--vp-font-family-mono);
  font-variant-numeric: tabular-nums;
}

.jv-nowrap {
  white-space: nowrap;
}

.jv-eyebrow {
  display: inline-flex;
  align-items: center;
  gap: 0.65rem;
  margin: 0;
  color: var(--jv-ink-3);
  font-family: var(--vp-font-family-mono);
  font-size: 0.75rem;
  letter-spacing: 0.1em;
  line-height: 1.4;
}

.jv-eyebrow::before {
  content: '';
  width: 1.5rem;
  border-top: 1px dashed var(--jv-line-2);
}

.jv-eyebrow__num {
  color: var(--jv-accent);
}

.jv-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
}

.jv-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 0.5rem;
  min-height: 46px;
  padding: 0.65rem 1.1rem;
  border: 1px solid transparent;
  border-radius: 10px;
  font-family: inherit;
  font-size: 0.95rem;
  font-weight: 650;
  line-height: 1.2;
  letter-spacing: 0.01em;
  text-decoration: none;
  white-space: nowrap;
  cursor: pointer;
  transition:
    background-color 0.18s ease,
    border-color 0.18s ease,
    color 0.18s ease,
    box-shadow 0.18s ease;
}

.jv-btn--sm {
  min-height: 44px;
  padding: 0.55rem 0.95rem;
  font-size: 0.9rem;
}

.jv-btn--primary {
  background: #5cc8ff;
  border-color: var(--jv-signal-edge);
  color: #04202c;
  box-shadow: 0 12px 28px -16px rgba(9, 128, 180, 0.85);
}

.jv-btn--primary:hover {
  background: #87ddff;
  color: #04202c;
}

.jv-btn--secondary {
  background: var(--jv-surface);
  border-color: var(--jv-control-line);
  color: var(--jv-ink);
}

.jv-btn--secondary:hover {
  border-color: var(--jv-accent);
  background: var(--jv-surface-2);
  color: var(--jv-ink);
}

.jv-btn--ghost {
  background: transparent;
  color: var(--jv-ink-2);
}

.jv-btn--ghost:hover {
  background: var(--jv-accent-soft);
  color: var(--jv-accent);
}

.jv-btn--signal {
  background: #5cc8ff;
  border-color: var(--jv-signal-edge);
  color: #04202c;
}

.jv-btn--signal:hover {
  background: #87ddff;
  color: #04202c;
}

.jv-btn--outline-inverse {
  background: rgba(244, 248, 252, 0.04);
  border-color: rgba(244, 248, 252, 0.45);
  color: #f4f8fc;
}

.jv-btn--outline-inverse:hover {
  background: rgba(244, 248, 252, 0.1);
  border-color: rgba(244, 248, 252, 0.65);
  color: #ffffff;
}

.jv-btn--ghost-inverse {
  background: transparent;
  color: #d7e3ef;
}

.jv-btn--ghost-inverse:hover {
  background: rgba(244, 248, 252, 0.08);
  color: #ffffff;
}

.jv-text-link {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  padding: 0.25rem 0;
  color: var(--jv-accent);
  font-size: 0.92rem;
  font-weight: 600;
  line-height: 1.5;
  text-decoration: none;
  text-underline-offset: 0.25em;
}

.jv-text-link:hover {
  text-decoration: underline;
}

.jv-kbd {
  display: inline-block;
  padding: 0.06rem 0.4rem;
  border: 1px solid var(--jv-line-2);
  border-radius: 6px;
  background: var(--jv-surface-2);
  color: var(--jv-ink);
  font-family: var(--vp-font-family-mono);
  font-size: 0.82em;
  line-height: 1.55;
  white-space: nowrap;
  box-shadow: inset 0 -1px 0 var(--jv-line-2);
}

.jv-checks {
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
  margin: 1rem 0 0;
  padding: 0;
  list-style: none;
}

.jv-checks li {
  display: flex;
  align-items: flex-start;
  gap: 0.55rem;
  color: var(--jv-ink);
  font-size: 0.92rem;
  line-height: 1.65;
}

.jv-checks .jv-icon {
  margin-top: 0.25rem;
  color: var(--jv-accent);
}

.jv-kicker {
  display: inline-flex;
  align-items: center;
  gap: 0.45rem;
  margin: 0;
  color: var(--jv-accent);
  font-size: 0.86rem;
  font-weight: 650;
  letter-spacing: 0.02em;
}

/* Hero ------------------------------------------------------------------- */
.jv-hero {
  position: relative;
  isolation: isolate;
  overflow: hidden;
  padding: clamp(2.25rem, 5vw, 4.25rem) 0 clamp(3rem, 6vw, 5rem);
}

.jv-hero__bg {
  position: absolute;
  inset: 0;
  z-index: -1;
  pointer-events: none;
  background: radial-gradient(ellipse 58% 62% at 82% 32%, var(--jv-glow), transparent 72%);
}

.jv-hero__bg::before {
  content: '';
  position: absolute;
  inset: 0;
  background-image:
    linear-gradient(var(--jv-grid) 1px, transparent 1px),
    linear-gradient(90deg, var(--jv-grid) 1px, transparent 1px);
  background-size: 48px 48px;
  -webkit-mask-image: radial-gradient(ellipse 72% 72% at 66% 38%, #000 12%, transparent 74%);
  mask-image: radial-gradient(ellipse 72% 72% at 66% 38%, #000 12%, transparent 74%);
}

.jv-hero__grid {
  display: grid;
  gap: clamp(2.25rem, 5vw, 3.5rem);
  align-items: center;
}

.jv-hero__copy {
  min-width: 0;
}

.jv-brandline {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.6rem;
  margin: 0 0 1.2rem;
}

.jv-brandline__logo {
  width: 28px;
  height: 28px;
  border-radius: 8px;
}

.jv-brandline__name {
  color: var(--jv-ink);
  font-size: 1.02rem;
  font-weight: 700;
  letter-spacing: 0.01em;
}

.jv-brandline__tag {
  padding-left: 0.65rem;
  border-left: 1px solid var(--jv-line-2);
  color: var(--jv-ink-3);
  font-size: 0.8rem;
  line-height: 1.5;
}

.jv-hero__title {
  margin: 0;
  color: var(--jv-ink);
  font-size: clamp(1.95rem, 4.4vw, 3.4rem);
  font-weight: 720;
  letter-spacing: -0.028em;
  line-height: 1.16;
  text-wrap: balance;
}

.jv-hero__title span {
  color: var(--jv-accent);
}

.jv-hero__lead {
  max-width: 37rem;
  margin: 1.25rem 0 0;
  color: var(--jv-ink-2);
  font-size: clamp(0.98rem, 1.2vw, 1.06rem);
  line-height: 1.85;
  text-wrap: pretty;
}

.jv-hero__actions {
  margin-top: 1.75rem;
}

.jv-hero__meta {
  display: flex;
  flex-wrap: wrap;
  gap: 0.55rem 1.15rem;
  margin: 1.5rem 0 0;
  padding: 0;
  list-style: none;
  color: var(--jv-ink-3);
  font-size: 0.8rem;
  line-height: 1.6;
}

.jv-hero__meta li {
  display: inline-flex;
  align-items: center;
  gap: 0.38rem;
}

.jv-hero__meta .jv-icon {
  color: var(--jv-accent);
}

.jv-hero__visual {
  min-width: 0;
}

@media (min-width: 1000px) {
  .jv-hero__grid {
    grid-template-columns: minmax(0, 1.04fr) minmax(0, 0.96fr);
    gap: clamp(2.5rem, 4vw, 4.25rem);
  }
}

@media (max-width: 540px) {
  .jv-hero__actions .jv-btn--primary,
  .jv-cta__actions .jv-btn--signal {
    flex-basis: 100%;
  }

  .jv-hero__actions .jv-btn,
  .jv-cta__actions .jv-btn {
    flex-grow: 1;
  }
}

/* Sections ---------------------------------------------------------------- */
.jv-section {
  padding: clamp(3.5rem, 7vw, 6rem) 0;
}

.jv-section--modes,
.jv-section--start,
.jv-section--docs {
  background: var(--jv-surface);
  border-top: 1px solid var(--jv-line);
  border-bottom: 1px solid var(--jv-line);
}

#jv-modes,
#jv-features,
#jv-start,
#jv-compat,
#jv-docs {
  scroll-margin-top: 5rem;
}

.jv-head {
  max-width: 48rem;
  margin-bottom: clamp(2rem, 4vw, 3rem);
}

.jv-head h2 {
  margin: 0.7rem 0 0;
  color: var(--jv-ink);
  font-size: clamp(1.75rem, 3.2vw, 2.5rem);
  font-weight: 700;
  letter-spacing: -0.02em;
  line-height: 1.24;
  text-wrap: balance;
}

.jv-head__lead {
  margin: 1rem 0 0;
  color: var(--jv-ink-2);
  font-size: clamp(0.98rem, 1.15vw, 1.06rem);
  line-height: 1.85;
  text-wrap: pretty;
}

.jv-section__more {
  margin: 1.5rem 0 0;
}

/* Input modes ------------------------------------------------------------- */
.jv-modes {
  display: grid;
  gap: 1rem;
}

.jv-mode {
  position: relative;
  display: flex;
  flex-direction: column;
  min-width: 0;
  padding: clamp(1.35rem, 2.4vw, 1.9rem);
  overflow: hidden;
  border: 1px solid var(--jv-line);
  border-radius: 18px;
  background: var(--jv-page);
}

.jv-mode::before {
  content: '';
  position: absolute;
  inset: 0 0 auto;
  height: 2px;
  background: linear-gradient(90deg, var(--mode-accent), transparent 72%);
}

.jv-mode--cyan {
  --mode-accent: #5cc8ff;
  --mode-dot: #5cc8ff;
}

.jv-mode--green {
  --mode-accent: #8cf0b0;
  --mode-dot: #8cf0b0;
}

.jv-mode__top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
}

.jv-mode__tag {
  color: var(--jv-ink-3);
  font-size: 0.78rem;
  white-space: nowrap;
}

.jv-chip {
  display: inline-flex;
  align-items: center;
  gap: 0.42rem;
  padding: 0.3rem 0.55rem;
  border: 1px solid rgba(248, 250, 252, 0.22);
  border-radius: 6px;
  background: #0b1118;
  color: #f4f8fc;
  font-family: var(--vp-font-family-mono);
  font-size: 0.72rem;
  line-height: 1.3;
  white-space: nowrap;
}

.jv-chip__dot {
  width: 0.45rem;
  height: 0.45rem;
  border-radius: 50%;
  background: var(--mode-dot);
  box-shadow: 0 0 0 0.16rem rgba(140, 240, 176, 0.16);
}

.jv-mode h3 {
  margin: 0.95rem 0 0.55rem;
  color: var(--jv-ink);
  font-size: clamp(1.25rem, 1.8vw, 1.45rem);
  font-weight: 680;
  letter-spacing: -0.01em;
  line-height: 1.35;
}

.jv-mode > p:not(.jv-mode__note) {
  margin: 0;
  color: var(--jv-ink-2);
  font-size: 0.96rem;
  line-height: 1.8;
}

.jv-mode__note {
  margin: auto 0 0;
  padding-top: 1rem;
  border-top: 1px dashed var(--jv-line);
  color: var(--jv-ink-3);
  font-size: 0.82rem;
  line-height: 1.65;
}

.jv-mode .jv-checks {
  margin-bottom: 1rem;
}

@media (min-width: 860px) {
  .jv-modes {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: clamp(1.25rem, 2vw, 2rem);
  }
}

/* Editor showcase --------------------------------------------------------- */
.jv-editor {
  display: grid;
  gap: clamp(2rem, 4vw, 3.5rem);
  align-items: center;
  margin-bottom: clamp(2.75rem, 6vw, 4.5rem);
}

.jv-editor__copy {
  min-width: 0;
}

.jv-editor__copy h3 {
  margin: 0.8rem 0 0.75rem;
  color: var(--jv-ink);
  font-size: clamp(1.4rem, 2.4vw, 1.9rem);
  font-weight: 680;
  letter-spacing: -0.015em;
  line-height: 1.35;
  text-wrap: balance;
}

.jv-editor__copy > p:not(.jv-kicker):not(.jv-stagekeys):not(.jv-editor__more) {
  margin: 0 0 0.85rem;
  color: var(--jv-ink-2);
  font-size: 0.96rem;
  line-height: 1.8;
  text-wrap: pretty;
}

.jv-editor__copy .jv-checks {
  margin-top: 0.25rem;
}

.jv-stagekeys {
  display: flex;
  flex-wrap: wrap;
  gap: 0.55rem 1.25rem;
  margin: 1.1rem 0 0.9rem;
  color: var(--jv-ink-3);
  font-size: 0.8rem;
}

.jv-stagekeys span {
  display: inline-flex;
  align-items: center;
  gap: 0.45rem;
}

.jv-editor__more {
  margin: 0.9rem 0 0;
}

.jv-editor__visual {
  min-width: 0;
}

@media (min-width: 1000px) {
  .jv-editor {
    grid-template-columns: minmax(0, 0.82fr) minmax(0, 1.18fr);
  }
}

/* Capability ledger ------------------------------------------------------- */
.jv-ledger {
  display: grid;
  gap: 0 3rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.jv-ledger__item {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  gap: 1rem;
  padding: 1.35rem 0 1.5rem;
  border-top: 1px solid var(--jv-line);
}

.jv-ledger__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 2.5rem;
  height: 2.5rem;
  border: 1px solid var(--jv-line);
  border-radius: 10px;
  background: var(--jv-accent-soft);
  color: var(--jv-accent);
}

.jv-ledger__item h3 {
  margin: 0.2rem 0 0.4rem;
  color: var(--jv-ink);
  font-size: 1.05rem;
  font-weight: 650;
  line-height: 1.4;
}

.jv-ledger__item p {
  margin: 0;
  color: var(--jv-ink-2);
  font-size: 0.93rem;
  line-height: 1.78;
}

@media (min-width: 760px) {
  .jv-ledger {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

/* Quick start ------------------------------------------------------------- */
.jv-steps {
  display: grid;
  gap: clamp(1.75rem, 3vw, 2.25rem);
  margin: 0;
  padding: 0;
  list-style: none;
}

.jv-step {
  position: relative;
  min-width: 0;
  padding-top: 1.4rem;
  border-top: 1px dashed var(--jv-line-2);
}

.jv-step::before {
  content: '';
  position: absolute;
  top: -4px;
  left: 0;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--jv-accent);
  box-shadow: 0 0 0 4px var(--jv-accent-soft);
}

.jv-step__num {
  display: block;
  margin-bottom: 0.6rem;
  color: var(--jv-accent);
  font-family: var(--vp-font-family-mono);
  font-size: 0.78rem;
  letter-spacing: 0.1em;
}

.jv-step h3 {
  margin: 0 0 0.55rem;
  color: var(--jv-ink);
  font-size: 1.12rem;
  font-weight: 650;
  line-height: 1.4;
}

.jv-step p {
  margin: 0 0 0.9rem;
  color: var(--jv-ink-2);
  font-size: 0.93rem;
  line-height: 1.82;
  text-wrap: pretty;
}

.jv-start__more {
  margin: 2rem 0 0;
}

@media (min-width: 900px) {
  .jv-steps {
    grid-template-columns: repeat(3, minmax(0, 1fr));
    gap: clamp(1.5rem, 3vw, 2.75rem);
  }
}

/* Compatibility and open source ------------------------------------------ */
.jv-compat {
  display: grid;
  gap: clamp(2rem, 4vw, 3.5rem);
}

.jv-compat__col {
  min-width: 0;
}

.jv-compat__col h3 {
  margin: 0 0 1rem;
  color: var(--jv-ink);
  font-size: 1.15rem;
  font-weight: 650;
  line-height: 1.4;
}

.jv-spec {
  margin: 0;
}

.jv-spec__row {
  display: grid;
  grid-template-columns: minmax(5.5rem, 8rem) minmax(0, 1fr);
  gap: 1rem;
  padding: 0.8rem 0;
  border-top: 1px solid var(--jv-line);
}

.jv-spec__row:last-child {
  border-bottom: 1px solid var(--jv-line);
}

.jv-spec dt {
  color: var(--jv-ink-3);
  font-size: 0.86rem;
  line-height: 1.65;
}

.jv-spec dd {
  margin: 0;
  color: var(--jv-ink);
  font-size: 0.93rem;
  line-height: 1.7;
}

.jv-compat__more {
  margin: 1.25rem 0 0;
}

.jv-principles {
  display: flex;
  flex-direction: column;
  gap: 0.95rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.jv-principles li {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  gap: 0.7rem;
  color: var(--jv-ink-2);
  font-size: 0.93rem;
  line-height: 1.8;
}

.jv-principles .jv-icon {
  margin-top: 0.25rem;
  color: var(--jv-accent);
}

.jv-open {
  display: grid;
  gap: 1.5rem;
  margin-top: clamp(2.5rem, 5vw, 4rem);
  padding: clamp(1.5rem, 3vw, 2.25rem);
  border: 1px solid var(--jv-line);
  border-radius: 18px;
  background: var(--jv-surface);
}

.jv-open h3 {
  margin: 0.65rem 0 0;
  color: var(--jv-ink);
  font-size: clamp(1.2rem, 1.8vw, 1.45rem);
  font-weight: 650;
  line-height: 1.4;
  text-wrap: balance;
}

.jv-open p:not(.jv-kicker) {
  margin: 0 0 0.85rem;
  color: var(--jv-ink-2);
  font-size: 0.93rem;
  line-height: 1.82;
}

.jv-open code {
  padding: 0.1rem 0.35rem;
  border: 1px solid var(--jv-line);
  border-radius: 5px;
  background: var(--jv-surface-2);
  color: var(--jv-ink);
  font-family: var(--vp-font-family-mono);
  font-size: 0.86em;
}

.jv-open strong {
  color: var(--jv-ink);
}

.jv-open__links {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.85rem 1.5rem;
  margin-top: 1.2rem;
}

@media (min-width: 860px) {
  .jv-open {
    grid-template-columns: minmax(0, 0.85fr) minmax(0, 1.15fr);
    gap: 2.5rem;
  }
}

@media (min-width: 960px) {
  .jv-compat {
    grid-template-columns: minmax(0, 1.05fr) minmax(0, 0.95fr);
  }
}

@media (max-width: 480px) {
  .jv-spec__row {
    grid-template-columns: minmax(0, 1fr);
    gap: 0.15rem;
  }
}

/* Documentation ----------------------------------------------------------- */
.jv-doclist {
  display: grid;
  gap: 0 3rem;
  margin: 0;
  padding: 0;
  list-style: none;
  border-bottom: 1px solid var(--jv-line);
}

.jv-doclist li {
  min-width: 0;
}

.jv-doclink {
  display: grid;
  grid-template-areas:
    'title arrow'
    'desc arrow';
  grid-template-columns: minmax(0, 1fr) auto;
  column-gap: 1rem;
  align-items: center;
  min-height: 64px;
  padding: 1.05rem 0.25rem;
  border-top: 1px solid var(--jv-line);
  color: inherit;
  text-decoration: none;
}

.jv-doclink__title {
  grid-area: title;
  color: var(--jv-ink);
  font-size: 1rem;
  font-weight: 650;
  line-height: 1.5;
  transition: color 0.18s ease;
}

.jv-doclink__desc {
  grid-area: desc;
  margin-top: 0.2rem;
  color: var(--jv-ink-3);
  font-size: 0.86rem;
  line-height: 1.65;
}

.jv-doclink__arrow {
  grid-area: arrow;
  color: var(--jv-ink-3);
  transition:
    color 0.18s ease,
    transform 0.18s ease;
}

.jv-doclink:hover .jv-doclink__title,
.jv-doclink:focus-visible .jv-doclink__title {
  color: var(--jv-accent);
}

.jv-doclink:hover .jv-doclink__arrow,
.jv-doclink:focus-visible .jv-doclink__arrow {
  color: var(--jv-accent);
  transform: translateX(3px);
}

@media (min-width: 820px) {
  .jv-doclist {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

/* Final call to action ---------------------------------------------------- */
.jv-cta {
  padding: clamp(2.5rem, 5vw, 4.5rem) 0 clamp(3.5rem, 7vw, 5.5rem);
  background: var(--jv-page);
}

.jv-cta__panel {
  --jv-focus: #7bd7ff;
  position: relative;
  display: grid;
  gap: 2rem;
  overflow: hidden;
  padding: clamp(1.75rem, 4vw, 3.25rem);
  border: 1px solid #223041;
  border-radius: 24px;
  background: linear-gradient(135deg, #0b0e12 0%, #101a25 62%, #0c141d 100%);
  color: #f4f8fc;
  box-shadow: 0 26px 70px -34px rgba(4, 12, 20, 0.5);
}

.jv-cta__panel::before {
  content: '';
  position: absolute;
  inset: 0;
  pointer-events: none;
  background:
    radial-gradient(circle at 88% 8%, rgba(92, 200, 255, 0.26), transparent 44%),
    linear-gradient(rgba(120, 180, 220, 0.07) 1px, transparent 1px),
    linear-gradient(90deg, rgba(120, 180, 220, 0.07) 1px, transparent 1px);
  background-size:
    auto,
    44px 44px,
    44px 44px;
  -webkit-mask-image: linear-gradient(180deg, rgba(0, 0, 0, 0.95), transparent 88%);
  mask-image: linear-gradient(180deg, rgba(0, 0, 0, 0.95), transparent 88%);
}

.jv-cta__body,
.jv-cta__actions {
  position: relative;
  z-index: 1;
  min-width: 0;
}

.jv-cta__panel h2 {
  margin: 0.85rem 0 0;
  color: #f4f8fc;
  font-size: clamp(1.65rem, 3vw, 2.35rem);
  font-weight: 700;
  letter-spacing: -0.02em;
  line-height: 1.28;
  text-wrap: balance;
}

.jv-cta__body > p:not(.jv-eyebrow) {
  margin: 1rem 0 0;
  color: #b8c7d6;
  font-size: 0.96rem;
  line-height: 1.82;
  text-wrap: pretty;
}

.jv-eyebrow--dark {
  color: #9fb3c4;
}

.jv-eyebrow--dark::before {
  border-color: rgba(244, 248, 252, 0.3);
}

.jv-cta__actions .jv-actions {
  margin-bottom: 1rem;
}

.jv-cta__meta {
  margin: 0;
  color: #93a7b9;
  font-family: var(--vp-font-family-mono);
  font-size: 0.76rem;
  line-height: 1.6;
}

@media (min-width: 960px) {
  .jv-cta__panel {
    grid-template-columns: minmax(0, 1.15fr) minmax(0, 0.85fr);
    align-items: end;
    gap: 2.75rem;
  }
}

@media (prefers-reduced-motion: reduce) {
  .jv-doclink:hover .jv-doclink__arrow,
  .jv-doclink:focus-visible .jv-doclink__arrow {
    transform: none;
  }
}
</style>
