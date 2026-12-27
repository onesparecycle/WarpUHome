<template>
  <nav class="navbar navbar-sunshine">
    <div class="container-fluid">
      <span class="navbar-brand" title="WarpU Home · Sunshine">
        <img src="/images/logo-sunshine-45.png" height="33" alt=""> <strong class="fs-6">WarpU Home</strong>
      </span>
      <ThemeToggle/>
    </div>
  </nav>
</template>

<script>
import ThemeToggle from './ThemeToggle.vue'

export default {
  components: {
    ThemeToggle,
  },
}
</script>
