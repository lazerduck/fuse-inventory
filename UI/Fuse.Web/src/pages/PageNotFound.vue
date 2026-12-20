<template>
  <main class="page-container">
    <div class="page-header"><h1>Page not found</h1></div>
    <p class="subtitle">The page may have moved or the link may be incomplete.</p>
    <div>
      <q-btn color="primary" icon="home" label="Return to overview" :to="{ name: 'home' }" />
    </div>
  </main>
</template>

<style scoped>
@import '../styles/pages.css';
</style>
