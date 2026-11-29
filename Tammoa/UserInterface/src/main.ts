import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import router from './router'
import './assets/main.css'
import { installEnterActivation } from './components/context-menu/enterActivate'
import { installContextMenuPolicy } from './components/context-menu/contextPolicy'

installEnterActivation() // standard: a focused control is activated by Enter
installContextMenuPolicy() // standard: no browser menu (Reload, Back...); native menu only in text fields

createApp(App).use(createPinia()).use(router).mount('#app')
