<script setup lang="ts">
// Injected at build time from src/Joruvo.App/Joruvo.App.csproj.
const version = __JORUVO_VERSION__
</script>

<template>
  <span class="joruvo-version">{{ version }}</span>
</template>

<style scoped>
.joruvo-version {
  font-variant-numeric: tabular-nums;
}
</style>
