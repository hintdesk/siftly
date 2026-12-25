import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';
import { Login } from './features/login/login';
import { AdminUsers } from './features/admin-users/admin-users';
import { ChangePassword } from './features/profile/change-password';
import { CategoryGroups } from './features/categories/category-groups';
import { Mailboxes } from './features/mailboxes/mailboxes';
import { Dashboard } from './features/dashboard/dashboard';
import { WorkspaceHome } from './app';
import { FoundrySettings } from './features/foundry-settings/foundry-settings';

export const routes: Routes = [
  { path: 'login', component: Login, title: 'Sign in · Siftly' },
  {
    path: 'dashboard',
    canActivate: [authGuard],
    data: { roles: ['User', 'Admin'] },
    component: Dashboard,
    title: 'Category dashboard · Siftly',
  },
  {
    path: 'mailboxes',
    canActivate: [authGuard],
    data: { roles: ['User'] },
    component: Mailboxes,
    title: 'Mailboxes · Siftly',
  },
  {
    path: 'categories',
    canActivate: [authGuard],
    data: { roles: ['User'] },
    component: CategoryGroups,
    title: 'Category groups · Siftly',
  },
  {
    path: 'settings/foundry',
    canActivate: [authGuard],
    data: { roles: ['User'] },
    component: FoundrySettings,
    title: 'Foundry settings · Siftly',
  },
  {
    path: 'admin/users',
    canActivate: [authGuard],
    data: { roles: ['Admin'] },
    component: AdminUsers,
    title: 'Manage users · Siftly',
  },
  {
    path: 'profile/password',
    canActivate: [authGuard],
    component: ChangePassword,
    title: 'Change password · Siftly',
  },
  {
    path: '',
    canActivate: [authGuard],
    component: WorkspaceHome,
    pathMatch: 'full',
    title: 'Mailbox overview · Siftly',
  },
  { path: '**', redirectTo: '' },
];
