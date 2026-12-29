import { createApp } from 'vue'
import { createPinia } from 'pinia'
import './style.css'
import App from './App.vue'
import { router } from './router'
import { runMathSelfTest } from './utils/timelineMath.selftest'
import { runClipOpsSelfTest } from './utils/clipOps.selftest'

const app = createApp(App)
app.use(createPinia())
app.use(router)
app.mount('#app')

if (import.meta.env.DEV) {
  const r = runMathSelfTest()
  if (r.failed.length === 0) console.info(`[selftest:timelineMath] 全部通过（${r.passed} 项）`)
  runClipOpsSelfTest()
}