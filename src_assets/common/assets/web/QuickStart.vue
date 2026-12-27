<script setup>
import { computed, onMounted, onBeforeUnmount, ref } from 'vue'
import { Gamepad2, Laptop, Smartphone, Monitor, Check, Plus, RefreshCw } from '@lucide/vue'
import Pin from './Pin.vue'

const devices = [
  { title: 'Wii U', icon: Gamepad2, app: 'WarpU', mode: '854 × 480 · 60 FPS · 3.5 Mbps' },
  { title: 'MacBook 12', icon: Laptop, app: 'Moonlight', mode: '1280 × 720 · 60 FPS · 7 Mbps' },
  { title: 'Moonlight', icon: Smartphone, app: 'Moonlight', mode: '' },
]
const device = ref(0)
const choice = computed(() => devices[device.value])
const host = ref(null)
const apps = ref(null)
const error = ref(false)
const adding = ref(false)
const waiting = ref(false)
const expired = ref(false)
const confirmed = ref('')
const clients = computed(() => host.value?.named_certs.filter(c => c.enabled !== false) || [])
const ready = computed(() => !adding.value && !waiting.value && !expired.value && clients.value.length > 0)
const desktop = computed(() => apps.value?.some(a => a.name === 'Desktop'))
let timer
let generation = 0

/** @brief Read local host data. A PIN acknowledgement alone cannot confirm a handshake. */
async function refresh(fingerprint = '', attempts = 0) {
  const request = ++generation
  clearTimeout(timer)
  error.value = false
  try {
    const response = await fetch('./api/clients/list', {cache: 'no-store'})
    if (!response.ok) throw new Error()
    const info = await response.json()
    if (!info.status || !Array.isArray(info.named_certs)) throw new Error()
    if (request !== generation) return
    host.value = info
    if (!waiting.value) return
    const match = clients.value.find(c => fingerprint && c.fingerprint === fingerprint)
    if (match) {
      confirmed.value = match.name
      waiting.value = adding.value = false
      return
    }
  } catch {
    if (request !== generation) return
    error.value = true
  }
  if (waiting.value && fingerprint && attempts < 19) {
    timer = setTimeout(() => refresh(fingerprint, attempts + 1), 1000)
  } else if (waiting.value) {
    waiting.value = false
    expired.value = true
  }
}

/** @brief Poll only the authenticated client list and never repeat a submitted PIN. */
function verify(fingerprint) {
  waiting.value = true
  refresh(fingerprint)
}

/** @brief Let the user start a new request after checking the client. */
function retry() {
  expired.value = false
  adding.value = true
  refresh()
}

onMounted(() => {
  refresh()
  fetch('./api/apps').then(r => r.json()).then(data => {
    if (Array.isArray(data.apps)) apps.value = data.apps
  }).catch(() => { /* Keep pairing accessible if the app list is unavailable. */ })
})
onBeforeUnmount(() => { generation++; clearTimeout(timer) })
</script>

<template>
  <section class="setup my-4" aria-labelledby="setup-title">
    <header class="d-flex flex-wrap justify-content-between align-items-center gap-3">
      <div>
        <div class="eyebrow">WarpU Home</div>
        <h1 id="setup-title" class="h3 mt-2 mb-0">{{ $t(ready ? 'setup.library' : adding ? 'setup.add' : 'setup.title') }}</h1>
      </div>
      <button v-if="ready" class="btn btn-light" @click="adding = true; confirmed = ''">
        <Plus :size="17" /> {{ $t('setup.add') }}
      </button>
    </header>
    <div class="body">
      <div v-if="error && !waiting" class="alert alert-warning" role="alert">
        {{ $t('setup.error') }}
        <button class="btn btn-link" @click="refresh()"><RefreshCw :size="16" /> {{ $t('setup.refresh') }}</button>
      </div>
      <div v-if="!host && !error" role="status">{{ $t('setup.loading') }}</div>
      <template v-else-if="host">
        <div class="host d-flex flex-wrap align-items-center gap-3">
          <Monitor :size="25" aria-hidden="true" />
          <div class="flex-grow-1">
            <small class="text-body-secondary">{{ $t('setup.pc') }}</small>
            <strong class="d-block">{{ host.host_name }}</strong>
          </div>
          <div v-if="host.lan_addresses?.length">
            <small class="text-body-secondary">{{ $t('setup.manual') }}</small>
            <div class="d-flex gap-2 flex-wrap">
              <code v-for="address in host.lan_addresses" :key="address">{{ address }}{{ host.host_port && host.host_port !== 47989 ? ':' + host.host_port : '' }}</code>
            </div>
          </div>
        </div>
        <div v-if="ready" class="mt-3">
          <div v-for="client in clients" :key="client.uuid" class="d-flex align-items-center gap-2 py-1">
            <Check :size="18" class="text-success" /> {{ client.name }} · {{ $t('setup.paired') }}
          </div>
          <p v-if="confirmed" role="status" class="alert alert-success mt-3">{{ $t('setup.confirmed', { name: confirmed }) }}</p>
        </div>
        <p v-else-if="waiting" class="my-4" role="status">{{ $t('setup.verifying') }}</p>
        <div v-else-if="expired" class="my-3" role="alert">
          <p>{{ $t('setup.expired') }}</p>
          <button class="btn btn-outline-primary" @click="retry">{{ $t('setup.retry') }}</button>
        </div>
        <div v-else class="steps">
          <div>
            <h2 class="h5">{{ $t('setup.choose') }}</h2>
            <div class="choices" role="group" :aria-label="$t('setup.choose')">
              <button v-for="(item, i) in devices" :key="item.title" :aria-pressed="device === i"
                      type="button" class="choice" @click="device = i">
                <component :is="item.icon" :size="21" aria-hidden="true" />{{ item.title }}
              </button>
            </div>
            <p class="mt-3">{{ $t('setup.connect', { app: choice.app, pc: host.host_name }) }}</p>
            <details>
              <summary>{{ $t('setup.missing') }}</summary>
              <p class="mt-2">{{ $t('setup.help') }}</p>
              <button class="btn btn-outline-secondary btn-sm" @click="refresh()">{{ $t('setup.refresh') }}</button>
            </details>
          </div>
          <div>
            <h2 class="h5">{{ $t('setup.pin') }}</h2>
            <Pin embedded :device-name="choice.title" @submitted="verify" />
            <button v-if="clients.length" class="btn btn-link" @click="adding = false">{{ $t('setup.back') }}</button>
          </div>
        </div>
        <footer class="pt-3 mt-3 border-top">
          <h2 class="h5">{{ $t(ready ? 'setup.play' : 'setup.last') }}</h2>
          <p v-if="apps && !desktop" class="mb-1">{{ $t('setup.noDesktop') }} <RouterLink to="/apps">{{ $t('setup.apps') }}</RouterLink></p>
          <p v-else class="mb-1">{{ $t('setup.desktop') }}</p>
          <small v-if="!ready && choice.mode">{{ $t('setup.start') }} · H.264 · {{ choice.mode }}</small>
          <div v-if="ready" class="mt-3 d-flex gap-3 flex-wrap">
            <RouterLink to="/apps">{{ $t('setup.apps') }}</RouterLink>
            <RouterLink to="/config#warpu_pacing">{{ $t('setup.tune') }}</RouterLink>
            <RouterLink to="/troubleshooting">{{ $t('setup.diagnostics') }}</RouterLink>
          </div>
        </footer>
      </template>
    </div>
  </section>
</template>

<style scoped>
.setup { border: 1px solid var(--bs-border-color); border-radius: 1.15rem; overflow: hidden; overflow-wrap: anywhere; background: var(--bs-body-bg); }
header { background: radial-gradient(ellipse at 92% 120%, #127971, transparent 56%), #102944; color: white; }
header, .body { padding: 1.15rem clamp(1rem, 3vw, 1.6rem); }
.steps :deep(.alert-warning) { margin: 0; padding: .6rem .8rem; font-size: .88rem; color: var(--bs-warning-text-emphasis); }
.steps :deep(.btn-primary) { width: 100%; background: #086c62; border-color: #086c62; }
.steps :deep(.input-group.my-4) { margin-block: .5rem !important; }
.eyebrow { font-weight: 700; color: #87f4d0; letter-spacing: .14em; text-transform: uppercase; font-size: .79rem; }
.host { background: var(--bs-tertiary-bg); border-radius: .8rem; padding: 1rem; }
code { font-size: 1.03rem; font-weight: 600; color: var(--bs-body-color); user-select: all; }
.steps { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 22rem), 1fr)); gap: 1.6rem; margin-top: 1.5rem; }
.steps > div { min-width: 0; }
.choices { display: flex; flex-wrap: wrap; gap: .45rem; }
.choice { background: transparent; padding: .8rem .35rem; display: grid; justify-items: center; gap: .4rem; flex: 1 1 5.7rem; border: 1px solid var(--bs-border-color); border-radius: .75rem; color: inherit; font-size: .88rem; }
.choice[aria-pressed=true] { color: var(--bs-emphasis-color); box-shadow: inset 0 0 0 1px #12927e; border-color: #12927e; background: #10b99718; font-weight: 600; }
summary { color: var(--bs-link-color); }
</style>
