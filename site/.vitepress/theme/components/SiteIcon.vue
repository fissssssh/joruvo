<script setup lang="ts">
withDefaults(
  defineProps<{
    /** Icon name; every icon is drawn as an inline 24px-stroke SVG. */
    name: string
    size?: number | string
  }>(),
  { size: 20 },
)
</script>

<template>
  <svg
    class="jv-icon"
    :width="size"
    :height="size"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    stroke-width="1.7"
    stroke-linecap="round"
    stroke-linejoin="round"
    aria-hidden="true"
    focusable="false"
  >
    <template v-if="name === 'github'">
      <path
        fill="currentColor"
        stroke="none"
        d="M12 .3a12 12 0 0 0-3.8 23.4c.6.1.8-.3.8-.6v-2.2c-3.3.7-4-1.4-4-1.4-.6-1.4-1.4-1.8-1.4-1.8-1.1-.7.1-.7.1-.7 1.2.1 1.8 1.2 1.8 1.2 1.1 1.8 2.8 1.3 3.5 1 0-.8.4-1.3.8-1.6-2.7-.3-5.5-1.3-5.5-5.9 0-1.3.5-2.4 1.2-3.2-.1-.3-.5-1.5.1-3.2 0 0 1-.3 3.3 1.2a11.5 11.5 0 0 1 6 0c2.3-1.5 3.3-1.2 3.3-1.2.6 1.7.2 2.9.1 3.2.8.8 1.2 1.9 1.2 3.2 0 4.6-2.8 5.6-5.5 5.9.4.4.8 1.1.8 2.2v3.3c0 .3.2.7.8.6A12 12 0 0 0 12 .3Z"
      />
    </template>
    <template v-else-if="name === 'download'">
      <path d="M12 3v12" />
      <path d="m7 10 5 5 5-5" />
      <path d="M5 21h14" />
    </template>
    <template v-else-if="name === 'book'">
      <path d="M12 6.5C10.5 5.3 8.4 4.8 5.8 5.1c-.7.1-1.3.6-1.3 1.4v11.2c0 .9.8 1.5 1.7 1.4 2.3-.2 4.3.3 5.8 1.4 1.5-1.1 3.5-1.6 5.8-1.4.9.1 1.7-.5 1.7-1.4V6.5c0-.8-.6-1.3-1.3-1.4-2.6-.3-4.7.2-6.2 1.4Z" />
      <path d="M12 6.5v14" />
    </template>
    <template v-else-if="name === 'arrow-right'">
      <path d="M4 12h15" />
      <path d="m13 6 6 6-6 6" />
    </template>
    <template v-else-if="name === 'external'">
      <path d="m7 17 10-10" />
      <path d="M8 7h9v9" />
    </template>
    <template v-else-if="name === 'monitor'">
      <rect x="3" y="4" width="18" height="12" rx="2" />
      <path d="M8 20h8" />
      <path d="M12 16v4" />
    </template>
    <template v-else-if="name === 'phone'">
      <rect x="7" y="2.5" width="10" height="19" rx="2.5" />
      <path d="M11 5.5h2" />
    </template>
    <template v-else-if="name === 'volume'">
      <path d="M4 9.5v5h3.5L12 18V6L7.5 9.5Z" />
      <path d="M15.5 9a4.5 4.5 0 0 1 0 6" />
      <path d="M18 6.5a8 8 0 0 1 0 11" />
    </template>
    <template v-else-if="name === 'wifi'">
      <path d="M3.5 9.5a14 14 0 0 1 17 0" />
      <path d="M6.5 13a9.5 9.5 0 0 1 11 0" />
      <path d="M9.5 16.5a5 5 0 0 1 5 0" />
      <circle cx="12" cy="19.5" r=".8" fill="currentColor" stroke="none" />
    </template>
    <template v-else-if="name === 'record'">
      <circle cx="12" cy="12" r="9" />
      <circle cx="12" cy="12" r="3.2" fill="currentColor" stroke="none" />
    </template>
    <template v-else-if="name === 'keyboard'">
      <rect x="2.5" y="6" width="19" height="12" rx="2" />
      <path d="M6.5 10h.01" />
      <path d="M10 10h.01" />
      <path d="M13.5 10h.01" />
      <path d="M17 10h.01" />
      <path d="M8 14h8" />
    </template>
    <template v-else-if="name === 'check'">
      <path d="m5 12.5 4.5 4.5L19 6.5" />
    </template>
    <template v-else-if="name === 'shield'">
      <path d="M12 3 5 6v5.5c0 4.2 2.8 7.2 7 8.5 4.2-1.3 7-4.3 7-8.5V6Z" />
      <path d="m9 12 2 2 4-4" />
    </template>
    <template v-else-if="name === 'lock'">
      <rect x="5" y="10" width="14" height="10" rx="2" />
      <path d="M8 10V7a4 4 0 0 1 8 0v3" />
    </template>
    <template v-else-if="name === 'file'">
      <path d="M6 3h8l4 4v14H6Z" />
      <path d="M14 3v4h4" />
    </template>
    <template v-else-if="name === 'terminal'">
      <path d="m5 8 4 4-4 4" />
      <path d="M12 16h7" />
    </template>
    <template v-else>
      <circle cx="12" cy="12" r="8.5" />
      <path d="M12 8v5" />
      <path d="M12 16h.01" />
    </template>
  </svg>
</template>

<style scoped>
.jv-icon {
  display: inline-block;
  flex: none;
  vertical-align: -0.15em;
}
</style>
