import { createRouter, createWebHistory } from 'vue-router'
import ProjectListPage from '../views/ProjectListPage.vue'
import EditorPage from '../views/EditorPage.vue'

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', name: 'projects', component: ProjectListPage },
    { path: '/editor/:id', name: 'editor', component: EditorPage, props: true }
  ]
})