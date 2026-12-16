<script setup lang="ts">
const quickTypes = ['点击', '双击', '连点', '滑动', '摇杆', '开火', '小眼睛', 'FPS', '背包', '滚轮', '宏']
</script>

<template>
  <figure class="jv-editor-window">
    <div
      class="jv-ed"
      role="img"
      aria-label="投屏内键位编辑器示意：顶部命令栏显示 EDIT MODE、示例配置、未保存标记与保存并应用按钮；左侧是 11 种按钮类型的快速添加格和键位对象列表，中间是带安全框、中心线与键位的实时画面，右侧是属性检查器。"
    >
      <div class="jv-ed__bar" aria-hidden="true">
        <span class="jv-ed__mode">EDIT MODE</span>
        <span class="jv-ed__name">示例配置</span>
        <span class="jv-ed__dirty"><i></i>未保存</span>
        <span class="jv-ed__grow"></span>
        <span class="jv-ed__toggle jv-ed__hide-narrow">对象</span>
        <span class="jv-ed__toggle jv-ed__hide-narrow">属性</span>
        <span class="jv-ed__btn jv-ed__btn--ghost jv-ed__hide-small">另存为</span>
        <span class="jv-ed__btn jv-ed__btn--primary">保存并应用</span>
      </div>

      <div class="jv-ed__body" aria-hidden="true">
        <aside class="jv-ed__left">
          <p class="jv-ed__label">添加键位 <span>选择类型</span></p>
          <div class="jv-ed__types">
            <span v-for="type in quickTypes" :key="type" class="jv-ed__type">{{ type }}</span>
          </div>
          <p class="jv-ed__label jv-ed__label--list">键位对象 <span>示例</span></p>
          <ul class="jv-ed__objs">
            <li><i class="jv-ed__swatch jv-ed__swatch--joy"></i><span>摇杆</span><kbd>WASD</kbd></li>
            <li class="is-selected"><i class="jv-ed__swatch jv-ed__swatch--btn"></i><span>点击</span><kbd>空格</kbd></li>
            <li><i class="jv-ed__swatch jv-ed__swatch--look"></i><span>视角</span><kbd>E</kbd></li>
          </ul>
        </aside>

        <div class="jv-ed__canvas">
          <span class="jv-ed__safe"></span>
          <span class="jv-ed__axis jv-ed__axis--v"></span>
          <span class="jv-ed__axis jv-ed__axis--h"></span>

          <span class="jv-ed__swipe"><span>滑动</span></span>

          <span class="jv-ed__joy">
            <span class="jv-ed__ring"></span>
            <kbd class="jv-ed__key jv-ed__key--joy jv-ed__key--w">W</kbd>
            <kbd class="jv-ed__key jv-ed__key--joy jv-ed__key--a">A</kbd>
            <kbd class="jv-ed__key jv-ed__key--joy jv-ed__key--s">S</kbd>
            <kbd class="jv-ed__key jv-ed__key--joy jv-ed__key--d">D</kbd>
          </span>

          <span class="jv-ed__look">视角</span>
          <kbd class="jv-ed__key jv-ed__key--btn jv-ed__key--e">E</kbd>

          <span class="jv-ed__selected">
            <span class="jv-ed__selname">点击</span>
            <kbd class="jv-ed__key jv-ed__key--btn">空格</kbd>
            <i class="jv-ed__handle jv-ed__handle--tl"></i>
            <i class="jv-ed__handle jv-ed__handle--tr"></i>
            <i class="jv-ed__handle jv-ed__handle--bl"></i>
            <i class="jv-ed__handle jv-ed__handle--br"></i>
          </span>
        </div>

        <aside class="jv-ed__right">
          <p class="jv-ed__label">属性</p>
          <div class="jv-ed__identity">
            <i class="jv-ed__swatch jv-ed__swatch--btn"></i>
            <div><strong>点击</strong><span>空格</span></div>
          </div>
          <dl class="jv-ed__props">
            <div><dt>触发键</dt><dd>空格</dd></div>
            <div><dt>动作类型</dt><dd>点击</dd></div>
            <div><dt>在画面上显示</dt><dd class="is-on">开</dd></div>
            <div><dt>连发</dt><dd>关</dd></div>
          </dl>
          <p class="jv-ed__sublabel">位置与尺寸</p>
          <div class="jv-ed__fields">
            <span>X <b>—</b></span>
            <span>Y <b>—</b></span>
            <span>宽 <b>—</b></span>
            <span>高 <b>—</b></span>
          </div>
        </aside>
      </div>

      <div class="jv-ed__status" aria-hidden="true">
        <span><kbd>Ctrl+S</kbd>保存并应用</span>
        <span class="jv-ed__hide-narrow"><kbd>方向键</kbd>微移</span>
        <span class="jv-ed__hide-narrow"><kbd>Esc</kbd>退出编辑</span>
      </div>
    </div>
    <figcaption class="jv-editor-window__caption">投屏内编辑器示意，非实际截图。</figcaption>
  </figure>
</template>

<style scoped>
.jv-editor-window {
  container-type: inline-size;
  width: 100%;
  max-width: 720px;
  margin: 0 auto;
}

.jv-ed {
  overflow: hidden;
  border-radius: clamp(10px, 2.2cqw, 15px);
  border: 1px solid #263342;
  background: #0c1118;
  color: #e6eef7;
  box-shadow:
    0 26px 50px -30px rgba(4, 16, 26, 0.5),
    0 2px 10px rgba(4, 12, 20, 0.16),
    0 0 60px -30px rgba(92, 200, 255, 0.28);
}

/* Command bar ------------------------------------------------------------ */
.jv-ed__bar {
  display: flex;
  align-items: center;
  gap: clamp(4px, 1.2cqw, 9px);
  height: clamp(30px, 6cqw, 40px);
  padding: 0 clamp(8px, 1.8cqw, 13px);
  background: linear-gradient(180deg, #141c26, #0e141c);
  border-bottom: 1px solid #1e2a37;
  font-size: clamp(8px, 1.75cqw, 11px);
  white-space: nowrap;
}

.jv-ed__mode {
  padding: 0.25em 0.5em;
  border: 1px solid rgba(92, 200, 255, 0.42);
  border-radius: 4px;
  color: #8ad9ff;
  font-family: var(--vp-font-family-mono);
  font-size: 0.9em;
  letter-spacing: 0.06em;
}

.jv-ed__name {
  color: #eef5fc;
  font-weight: 600;
}

.jv-ed__dirty {
  display: inline-flex;
  align-items: center;
  gap: 0.35em;
  color: #f4c96b;
}

.jv-ed__dirty i {
  width: 0.5em;
  height: 0.5em;
  border-radius: 50%;
  background: #f4c96b;
}

.jv-ed__grow {
  flex: 1;
}

.jv-ed__toggle {
  padding: 0.3em 0.45em;
  border-radius: 4px;
  background: #18212c;
  color: #b9c9d9;
}

.jv-ed__btn {
  padding: 0.35em 0.65em;
  border-radius: 5px;
  font-weight: 600;
}

.jv-ed__btn--ghost {
  border: 1px solid #2c3b4c;
  color: #c5d3e1;
}

.jv-ed__btn--primary {
  background: #5cc8ff;
  color: #04202c;
}

/* Body ------------------------------------------------------------------- */
.jv-ed__body {
  display: grid;
  grid-template-columns: 22% minmax(0, 1fr) 27%;
  min-height: 0;
  background: #0a0f16;
}

.jv-ed__left,
.jv-ed__right {
  min-width: 0;
  padding: clamp(8px, 1.8cqw, 13px);
  font-size: clamp(8px, 1.55cqw, 10.5px);
  line-height: 1.45;
}

.jv-ed__left {
  border-right: 1px solid #1c2632;
  background: #0a0f16;
}

.jv-ed__right {
  border-left: 1px solid #1c2632;
  background: #0a0f16;
}

.jv-ed__label {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 0.5em;
  margin: 0 0 0.5em;
  color: #dbe7f3;
  font-weight: 600;
}

.jv-ed__label span {
  color: #7d90a4;
  font-weight: 400;
  font-size: 0.9em;
}

.jv-ed__label--list {
  margin-top: 0.9em;
}

.jv-ed__types {
  display: flex;
  flex-wrap: wrap;
  gap: 0.3em;
}

.jv-ed__type {
  padding: 0.22em 0.4em;
  border: 1px solid #243140;
  border-radius: 4px;
  background: #111924;
  color: #c4d3e2;
  line-height: 1.3;
  white-space: nowrap;
}

.jv-ed__objs {
  margin: 0;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 0.3em;
}

.jv-ed__objs li {
  display: flex;
  align-items: center;
  gap: 0.45em;
  padding: 0.35em 0.45em;
  border: 1px solid transparent;
  border-radius: 5px;
  color: #c4d3e2;
  background: #0e151e;
}

.jv-ed__objs li span {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
}

.jv-ed__objs kbd {
  padding: 0.05em 0.3em;
  border: 1px solid #2c3b4c;
  border-radius: 3px;
  background: #0a0f16;
  color: #93a6b9;
  font-family: var(--vp-font-family-mono);
  font-size: 0.9em;
  white-space: nowrap;
}

.jv-ed__objs li.is-selected {
  border-color: rgba(92, 200, 255, 0.55);
  background: rgba(92, 200, 255, 0.12);
  color: #f1f8ff;
}

.jv-ed__swatch {
  flex: none;
  width: 3px;
  height: 1.15em;
  border-radius: 2px;
}

.jv-ed__swatch--btn {
  background: #8cf0b0;
}

.jv-ed__swatch--joy {
  background: #f4c96b;
}

.jv-ed__swatch--look {
  background: #5cc8ff;
}

/* Canvas ----------------------------------------------------------------- */
.jv-ed__canvas {
  position: relative;
  container-type: inline-size;
  overflow: hidden;
  min-height: clamp(206px, 36cqw, 300px);
  background:
    radial-gradient(ellipse 60% 70% at 50% 45%, rgba(37, 68, 96, 0.55), transparent 72%),
    linear-gradient(160deg, #14293d, #0b1622 58%, #0a1118);
}

.jv-ed__canvas::before {
  content: '';
  position: absolute;
  inset: 0;
  background:
    linear-gradient(rgba(120, 170, 210, 0.06) 1px, transparent 1px),
    linear-gradient(90deg, rgba(120, 170, 210, 0.06) 1px, transparent 1px);
  background-size: 12% 12%;
}

.jv-ed__safe {
  position: absolute;
  inset: 7% 9%;
  border: 1px dashed rgba(244, 248, 252, 0.18);
  border-radius: 2px;
}

.jv-ed__axis {
  position: absolute;
  background: repeating-linear-gradient(90deg, rgba(140, 240, 176, 0.22) 0 5px, transparent 5px 11px);
}

.jv-ed__axis--v {
  top: 7%;
  bottom: 7%;
  left: 50%;
  width: 1px;
  background: repeating-linear-gradient(180deg, rgba(140, 240, 176, 0.22) 0 5px, transparent 5px 11px);
}

.jv-ed__axis--h {
  top: 50%;
  right: 9%;
  left: 9%;
  height: 1px;
}

.jv-ed__key {
  position: absolute;
  display: grid;
  place-items: center;
  width: clamp(16px, 7cqw, 28px);
  height: clamp(16px, 7cqw, 28px);
  padding: 0;
  border: 1.5px solid #8cf0b0;
  border-radius: 26%;
  background: rgba(11, 17, 24, 0.92);
  color: #f4f8fc;
  font-family: var(--vp-font-family-mono);
  font-size: clamp(7px, 2.6cqw, 10px);
  font-weight: 600;
  line-height: 1;
  box-shadow: 0 2px 6px rgba(0, 0, 0, 0.5);
}

.jv-ed__key--joy {
  border-color: #f4c96b;
  width: clamp(14px, 6cqw, 24px);
  height: clamp(14px, 6cqw, 24px);
}

.jv-ed__joy {
  position: absolute;
  bottom: 9%;
  left: 7%;
  width: 27%;
  aspect-ratio: 1;
}

.jv-ed__ring {
  position: absolute;
  inset: 14%;
  border-radius: 50%;
  border: 2px solid #f4c96b;
  background: rgba(11, 17, 24, 0.42);
  box-shadow: 0 0 0 4px rgba(4, 8, 12, 0.35);
}

.jv-ed__key--w {
  top: -8%;
  left: 50%;
  transform: translateX(-50%);
}

.jv-ed__key--a {
  top: 50%;
  left: -8%;
  transform: translateY(-50%);
}

.jv-ed__key--s {
  bottom: -8%;
  left: 50%;
  transform: translateX(-50%);
}

.jv-ed__key--d {
  top: 50%;
  right: -8%;
  transform: translateY(-50%);
}

.jv-ed__look {
  position: absolute;
  top: 24%;
  right: 30%;
  display: grid;
  place-items: center;
  width: clamp(30px, 11cqw, 46px);
  height: clamp(30px, 11cqw, 46px);
  border-radius: 50%;
  border: 1.7px solid #5cc8ff;
  background: rgba(11, 17, 24, 0.5);
  color: #e6f6ff;
  font-size: clamp(7px, 2.4cqw, 10px);
  line-height: 1;
}

.jv-ed__key--e {
  top: 16%;
  right: 10%;
}

.jv-ed__swipe {
  position: absolute;
  top: 44%;
  left: 38%;
  width: 30%;
  height: 2px;
  background: repeating-linear-gradient(90deg, #c8a8ff 0 6px, transparent 6px 11px);
  transform: rotate(23deg);
  transform-origin: left center;
}

.jv-ed__swipe::before,
.jv-ed__swipe::after {
  content: '';
  position: absolute;
  top: 50%;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #c8a8ff;
  transform: translateY(-50%);
}

.jv-ed__swipe::before {
  left: -3px;
}

.jv-ed__swipe::after {
  right: -3px;
  background: transparent;
  border: 1.5px solid #c8a8ff;
}

.jv-ed__swipe span {
  position: absolute;
  top: -1.7em;
  left: 38%;
  color: #e7dcff;
  font-size: clamp(7px, 2.2cqw, 9.5px);
  line-height: 1;
  white-space: nowrap;
}

.jv-ed__selected {
  position: absolute;
  right: 9%;
  bottom: 12%;
  display: grid;
  place-items: center;
  padding: 0.5em;
  border: 1.2px dashed #5cc8ff;
  border-radius: 5px;
}

.jv-ed__selname {
  position: absolute;
  top: -1.75em;
  left: 50%;
  transform: translateX(-50%);
  padding: 0.12em 0.42em;
  border-radius: 3px;
  background: #5cc8ff;
  color: #04202c;
  font-size: clamp(7px, 2.2cqw, 9.5px);
  font-weight: 600;
  line-height: 1.4;
  white-space: nowrap;
}

.jv-ed__selected .jv-ed__key {
  position: static;
  width: auto;
  min-width: clamp(30px, 12cqw, 52px);
  height: auto;
  padding: 0.55em 0.5em;
  font-size: clamp(7px, 2.4cqw, 10px);
  white-space: nowrap;
}

.jv-ed__handle {
  position: absolute;
  width: 5px;
  height: 5px;
  border: 1px solid #04202c;
  border-radius: 1px;
  background: #f4f8fc;
}

.jv-ed__handle--tl {
  top: -3px;
  left: -3px;
}

.jv-ed__handle--tr {
  top: -3px;
  right: -3px;
}

.jv-ed__handle--bl {
  bottom: -3px;
  left: -3px;
}

.jv-ed__handle--br {
  right: -3px;
  bottom: -3px;
}

/* Inspector -------------------------------------------------------------- */
.jv-ed__identity {
  display: flex;
  align-items: center;
  gap: 0.5em;
  padding: 0.45em 0.5em;
  margin-bottom: 0.55em;
  border: 1px solid #243140;
  border-radius: 5px;
  background: #111924;
}

.jv-ed__identity .jv-ed__swatch {
  height: 1.7em;
}

.jv-ed__identity strong {
  display: block;
  color: #f1f8ff;
  font-weight: 600;
}

.jv-ed__identity span {
  display: block;
  color: #7d90a4;
  font-size: 0.9em;
}

.jv-ed__props {
  margin: 0;
}

.jv-ed__props div {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 0.6em;
  padding: 0.32em 0;
  border-top: 1px solid #1a2430;
}

.jv-ed__props dt {
  color: #7d90a4;
}

.jv-ed__props dd {
  margin: 0;
  color: #d7e4f1;
  text-align: right;
}

.jv-ed__props dd.is-on {
  color: #8cf0b0;
  font-weight: 600;
}

.jv-ed__sublabel {
  margin: 0.9em 0 0.45em;
  color: #a9bccd;
  font-weight: 600;
}

.jv-ed__fields {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0.3em;
}

.jv-ed__fields span {
  display: flex;
  justify-content: space-between;
  padding: 0.28em 0.4em;
  border: 1px solid #243140;
  border-radius: 4px;
  background: #0e151e;
  color: #7d90a4;
}

.jv-ed__fields b {
  color: #93a6b9;
  font-weight: 500;
}

/* Status bar ------------------------------------------------------------- */
.jv-ed__status {
  display: flex;
  align-items: center;
  gap: clamp(6px, 1.6cqw, 14px);
  min-height: clamp(24px, 4.6cqw, 30px);
  padding: 0 clamp(8px, 1.8cqw, 13px);
  border-top: 1px solid #1e2a37;
  background: #0d131b;
  color: #7f93a7;
  font-size: clamp(7.5px, 1.5cqw, 10px);
  line-height: 1.3;
  white-space: nowrap;
}

.jv-ed__status span {
  display: inline-flex;
  align-items: center;
  gap: 0.4em;
}

.jv-ed__status kbd {
  padding: 0.06em 0.32em;
  border: 1px solid #2c3b4c;
  border-radius: 3px;
  background: #0a0f16;
  color: #a9bccd;
  font-family: var(--vp-font-family-mono);
  font-size: 0.92em;
}

.jv-editor-window__caption {
  margin: 0.9rem 0 0;
  color: var(--jv-ink-3);
  font-size: 0.78rem;
  line-height: 1.6;
  text-align: center;
}

/* Narrow layouts: keep the command bar and the canvas, drop the side panels
   so the illustration stays legible instead of squeezing three columns. */
@container (max-width: 540px) {
  .jv-ed__body {
    grid-template-columns: minmax(0, 1fr);
  }

  .jv-ed__left,
  .jv-ed__right,
  .jv-ed__hide-narrow,
  .jv-ed__hide-small {
    display: none;
  }

  /* The status bar sets inline-flex on its spans; match that specificity so
     the shortcut hints disappear with the side panels. */
  .jv-ed__status .jv-ed__hide-narrow {
    display: none;
  }
}

@container (max-width: 380px) {
  .jv-ed__name {
    display: none;
  }
}
</style>
