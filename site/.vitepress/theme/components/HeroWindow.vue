<script setup lang="ts">
import { withBase } from 'vitepress'

const logoSrc = withBase('/logo-small.svg')
</script>

<template>
  <figure class="jv-hero-window">
    <div
      class="jv-win"
      role="img"
      aria-label="Joruvo 投屏窗口示意：深色的 Windows 窗口里是一块竖屏手机画面，画面上叠加了摇杆、点击、视角与滑动标记。顶部状态行显示 LIVE、Wi-Fi，以及 FPS、RES、LINK、DECODE 的占位值；右上角是 INPUT 与 F1 帮助芯片。"
    >
      <div class="jv-win__titlebar" aria-hidden="true">
        <img class="jv-win__logo" :src="logoSrc" alt="" width="22" height="22" />
        <span class="jv-win__app">Joruvo</span>
        <span class="jv-win__slash">/</span>
        <span class="jv-win__doc">投屏窗口</span>
        <span class="jv-win__space"></span>
        <span class="jv-win__ctl jv-win__ctl--min"></span>
        <span class="jv-win__ctl jv-win__ctl--max"></span>
        <span class="jv-win__ctl jv-win__ctl--close"></span>
      </div>

      <div class="jv-win__stage" aria-hidden="true">
        <div class="jv-win__hudrow">
          <div class="jv-win__hud">
            <span class="jv-live"><i></i>LIVE</span>
            <span class="jv-hud__src">Wi‑Fi</span>
            <span class="jv-hud__m jv-hud__m--fps">FPS <b>—</b></span>
            <span class="jv-hud__m jv-hud__m--res">RES <b>—</b></span>
            <span class="jv-hud__m jv-hud__m--link">LINK <b>—</b></span>
            <span class="jv-hud__m jv-hud__m--dec">DECODE <b>—</b></span>
          </div>
          <div class="jv-win__chips">
            <span class="jv-hudchip">INPUT · 示例配置</span>
            <span class="jv-hudchip jv-hudchip--help"><kbd>F1</kbd><span>帮助</span></span>
          </div>
        </div>

        <div class="jv-device">
          <div class="jv-device__screen">
            <div class="jv-device__status">
              <span>9:41</span>
              <span class="jv-device__signal"><i></i><i></i><i></i></span>
            </div>
            <div class="jv-device__tiles">
              <span v-for="n in 8" :key="n" class="jv-tile" :class="`jv-tile--${((n - 1) % 4) + 1}`"></span>
            </div>
            <div class="jv-device__dock"><i></i><i></i><i></i><i></i></div>
          </div>

          <span class="jv-swipe"><span>滑动</span></span>

          <span class="jv-joy">
            <span class="jv-joy__ring"></span>
            <kbd class="jv-cap jv-cap--joy jv-cap--w">W</kbd>
            <kbd class="jv-cap jv-cap--joy jv-cap--a">A</kbd>
            <kbd class="jv-cap jv-cap--joy jv-cap--s">S</kbd>
            <kbd class="jv-cap jv-cap--joy jv-cap--d">D</kbd>
          </span>

          <span class="jv-look">视角</span>
          <kbd class="jv-cap jv-cap--btn jv-cap--e">E</kbd>
          <kbd class="jv-cap jv-cap--btn jv-cap--space">空格</kbd>
        </div>
      </div>
    </div>
    <figcaption class="jv-hero-window__caption">投屏窗口与键位叠加层示意，非实际截图。</figcaption>
  </figure>
</template>

<style scoped>
.jv-hero-window {
  container-type: inline-size;
  width: 100%;
  max-width: 620px;
  margin: 0 auto;
}

.jv-win {
  border-radius: clamp(10px, 2.4cqw, 16px);
  border: 1px solid #263342;
  background: #0d1219;
  overflow: hidden;
  box-shadow:
    0 30px 60px -30px rgba(4, 16, 26, 0.55),
    0 2px 10px rgba(4, 12, 20, 0.18),
    0 0 70px -30px rgba(92, 200, 255, 0.35);
}

/* Title bar ------------------------------------------------------------- */
.jv-win__titlebar {
  display: flex;
  align-items: center;
  gap: clamp(4px, 1.1cqw, 8px);
  height: clamp(28px, 6.2cqw, 38px);
  padding: 0 clamp(8px, 2cqw, 14px);
  background: linear-gradient(180deg, #141c26, #0e141c);
  border-bottom: 1px solid #1e2a37;
  color: #dbe7f2;
  font-size: clamp(9px, 1.9cqw, 12px);
  line-height: 1;
}

.jv-win__logo {
  width: clamp(14px, 3.3cqw, 20px);
  height: auto;
  border-radius: 5px;
}

.jv-win__app {
  font-weight: 650;
  color: #f1f7fd;
}

.jv-win__slash {
  color: #5f7387;
}

.jv-win__doc {
  color: #a7bacb;
}

.jv-win__space {
  flex: 1;
}

.jv-win__ctl {
  display: block;
  flex: none;
  width: clamp(8px, 1.7cqw, 11px);
  height: clamp(8px, 1.7cqw, 11px);
  opacity: 0.75;
}

.jv-win__ctl--min {
  height: 1px;
  margin-top: 0.45em;
  background: #8fa2b4;
}

.jv-win__ctl--max {
  border: 1px solid #8fa2b4;
  border-radius: 1px;
}

.jv-win__ctl--close {
  background:
    linear-gradient(45deg, transparent 43%, #8fa2b4 43%, #8fa2b4 57%, transparent 57%),
    linear-gradient(-45deg, transparent 43%, #8fa2b4 43%, #8fa2b4 57%, transparent 57%);
}

/* Stage and HUD --------------------------------------------------------- */
.jv-win__stage {
  display: flex;
  flex-direction: column;
  gap: clamp(8px, 2.2cqw, 15px);
  padding: clamp(10px, 2.4cqw, 18px) clamp(10px, 2.4cqw, 18px) clamp(12px, 2.8cqw, 20px);
  background: radial-gradient(ellipse 70% 85% at 50% 55%, #101b27 0%, #070a0e 74%);
}

.jv-win__hudrow {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: clamp(6px, 1.5cqw, 12px);
  min-width: 0;
}

.jv-win__hud {
  display: flex;
  align-items: center;
  gap: clamp(6px, 1.5cqw, 12px);
  min-width: 0;
  font-family: var(--vp-font-family-mono);
  font-size: clamp(8px, 1.55cqw, 10.5px);
  letter-spacing: 0.02em;
  color: #9fb1c2;
  white-space: nowrap;
}

.jv-live {
  display: inline-flex;
  align-items: center;
  gap: 0.4em;
  color: #8cf0b0;
  font-weight: 600;
  letter-spacing: 0.05em;
}

.jv-live i {
  width: 0.65em;
  height: 0.65em;
  border-radius: 50%;
  background: #8cf0b0;
  box-shadow: 0 0 0 0.18em rgba(140, 240, 176, 0.18);
  animation: jv-pulse 2.6s ease-in-out infinite;
}

@keyframes jv-pulse {
  0%,
  100% {
    opacity: 1;
    box-shadow: 0 0 0 0.18em rgba(140, 240, 176, 0.18);
  }
  50% {
    opacity: 0.55;
    box-shadow: 0 0 0 0.32em rgba(140, 240, 176, 0.08);
  }
}

.jv-hud__src {
  color: #c1d1df;
}

.jv-hud__m b {
  color: #7b8fa2;
  font-weight: 500;
}

.jv-win__chips {
  display: flex;
  flex: none;
  gap: clamp(4px, 1cqw, 8px);
}

.jv-hudchip {
  display: inline-flex;
  align-items: center;
  gap: 0.35em;
  padding: 0.28em 0.55em;
  border-radius: 5px;
  background: rgba(11, 17, 24, 0.85);
  border: 1px solid rgba(248, 250, 252, 0.22);
  color: #f4f8fc;
  font-family: var(--vp-font-family-mono);
  font-size: clamp(8px, 1.55cqw, 10.5px);
  line-height: 1.2;
  white-space: nowrap;
}

.jv-hudchip kbd {
  font-family: inherit;
  font-weight: 600;
  color: #8cf0b0;
}

/* Device ----------------------------------------------------------------- */
.jv-device {
  position: relative;
  align-self: center;
  height: clamp(196px, 47cqw, 282px);
  aspect-ratio: 9 / 19.2;
  padding: clamp(3px, 0.6cqw, 5px);
  border-radius: clamp(12px, 2.7cqw, 23px);
  background: linear-gradient(160deg, #2b3948, #10171f 42%, #1d2833);
  box-shadow:
    0 22px 42px -18px rgba(0, 0, 0, 0.85),
    inset 0 0 0 1px rgba(244, 248, 252, 0.14);
}

.jv-device__screen {
  position: relative;
  width: 100%;
  height: 100%;
  overflow: hidden;
  border-radius: clamp(9px, 2.2cqw, 19px);
  background: linear-gradient(168deg, #18334c 0%, #102335 48%, #0a1421 100%);
}

.jv-device__screen::after {
  content: '';
  position: absolute;
  inset: 0;
  background: linear-gradient(180deg, rgba(4, 8, 12, 0.08), rgba(4, 8, 12, 0.36));
}

.jv-device__status {
  position: absolute;
  top: 4%;
  left: 9%;
  right: 9%;
  z-index: 1;
  display: flex;
  align-items: center;
  justify-content: space-between;
  color: #d7e5f2;
  font-family: var(--vp-font-family-mono);
  font-size: clamp(6px, 1.3cqw, 9px);
  opacity: 0.85;
}

.jv-device__signal {
  display: inline-flex;
  align-items: flex-end;
  gap: 1.5px;
}

.jv-device__signal i {
  width: 2px;
  border-radius: 1px;
  background: #d7e5f2;
}

.jv-device__signal i:nth-child(1) {
  height: 3px;
}

.jv-device__signal i:nth-child(2) {
  height: 5px;
}

.jv-device__signal i:nth-child(3) {
  height: 7px;
}

.jv-device__tiles {
  position: absolute;
  top: 13%;
  left: 10%;
  right: 10%;
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 9%;
}

.jv-tile {
  aspect-ratio: 1;
  border-radius: 30%;
  border: 1px solid rgba(244, 248, 252, 0.1);
}

.jv-tile--1 {
  background: rgba(92, 200, 255, 0.24);
}

.jv-tile--2 {
  background: rgba(140, 240, 176, 0.2);
}

.jv-tile--3 {
  background: rgba(244, 201, 107, 0.22);
}

.jv-tile--4 {
  background: rgba(200, 168, 255, 0.2);
}

.jv-device__dock {
  position: absolute;
  right: 11%;
  bottom: 4.5%;
  left: 11%;
  display: flex;
  justify-content: space-between;
}

.jv-device__dock i {
  width: 17%;
  aspect-ratio: 1;
  border-radius: 32%;
  background: rgba(244, 248, 252, 0.14);
  border: 1px solid rgba(244, 248, 252, 0.08);
}

/* Keymap overlay -------------------------------------------------------- */
.jv-joy {
  position: absolute;
  left: 6%;
  bottom: 11%;
  width: 44%;
  aspect-ratio: 1;
}

.jv-joy__ring {
  position: absolute;
  inset: 14%;
  border-radius: 50%;
  border: 2px solid #f4c96b;
  background: rgba(11, 17, 24, 0.42);
  box-shadow:
    0 0 0 4px rgba(4, 8, 12, 0.4),
    inset 0 0 18px rgba(244, 201, 107, 0.1);
}

.jv-cap {
  position: absolute;
  display: grid;
  place-items: center;
  width: clamp(16px, 4.6cqw, 27px);
  aspect-ratio: 1;
  padding: 0;
  border: 1.5px solid #8cf0b0;
  border-radius: 26%;
  background: rgba(11, 17, 24, 0.92);
  color: #f4f8fc;
  font-family: var(--vp-font-family-mono);
  font-size: clamp(7px, 1.65cqw, 10px);
  font-weight: 600;
  line-height: 1;
  box-shadow:
    0 2px 6px rgba(0, 0, 0, 0.5),
    inset 0 1px 0 rgba(255, 255, 255, 0.09);
}

.jv-cap--joy {
  border-color: #f4c96b;
  width: clamp(14px, 4cqw, 23px);
}

.jv-cap--w {
  top: -10%;
  left: 50%;
  transform: translateX(-50%);
}

.jv-cap--a {
  top: 50%;
  left: -10%;
  transform: translateY(-50%);
}

.jv-cap--s {
  bottom: -10%;
  left: 50%;
  transform: translateX(-50%);
}

.jv-cap--d {
  top: 50%;
  right: -10%;
  transform: translateY(-50%);
}

.jv-cap--space {
  right: 6%;
  bottom: 10%;
  width: auto;
  min-width: clamp(28px, 9cqw, 50px);
  padding: 0.55em 0.5em;
  white-space: nowrap;
}

.jv-cap--e {
  right: 9%;
  top: 56%;
}

.jv-look {
  position: absolute;
  top: 35%;
  right: 7%;
  display: grid;
  place-items: center;
  width: clamp(30px, 8.5cqw, 48px);
  aspect-ratio: 1;
  border-radius: 50%;
  border: 1.7px solid #5cc8ff;
  background: rgba(11, 17, 24, 0.5);
  color: #e6f6ff;
  font-size: clamp(7px, 1.55cqw, 10px);
  line-height: 1;
}

.jv-swipe {
  position: absolute;
  top: 31%;
  left: 13%;
  width: 34%;
  height: 2px;
  background: repeating-linear-gradient(90deg, #c8a8ff 0 6px, transparent 6px 11px);
  transform: rotate(26deg);
  transform-origin: left center;
}

.jv-swipe::before,
.jv-swipe::after {
  content: '';
  position: absolute;
  top: 50%;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #c8a8ff;
  transform: translateY(-50%);
}

.jv-swipe::before {
  left: -3px;
}

.jv-swipe::after {
  right: -3px;
  background: transparent;
  border: 1.5px solid #c8a8ff;
}

.jv-swipe span {
  position: absolute;
  top: -1.6em;
  left: 50%;
  color: #e7dcff;
  font-size: clamp(7px, 1.5cqw, 10px);
  line-height: 1;
  white-space: nowrap;
}

/* Caption ---------------------------------------------------------------- */
.jv-hero-window__caption {
  margin: 0.9rem 0 0;
  color: var(--jv-ink-3);
  font-size: 0.78rem;
  line-height: 1.6;
  text-align: center;
}

/* Keep the HUD readable and uncluttered on narrow layouts, mirroring the
   status line's progressive elision. */
@container (max-width: 470px) {
  .jv-hud__m--res,
  .jv-hud__m--link,
  .jv-hud__m--dec {
    display: none;
  }

  .jv-hudchip--help {
    display: none;
  }
}

@container (max-width: 400px) {
  .jv-hud__m--fps,
  .jv-hud__src {
    display: none;
  }
}

@media (prefers-reduced-motion: reduce) {
  .jv-live i {
    animation: none;
  }
}
</style>
