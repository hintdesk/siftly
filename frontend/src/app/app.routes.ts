import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';
import { CategoryGroups } from './features/categories/category-groups';
import { Mailboxes } from './features/mailboxes/mailboxes';
import { Dashboard } from './features/dashboard/dashboard';
import { FoundrySettings } from './features/foundry-settings/foundry-settings';
import { ConnectionSettings } from './features/settings/connection-settings';
import { SettingsPage } from './features/settings/settings';

export const routes: Routes = [
  { path: '', component: Mailboxes, pathMatch: 'full', title: 'Mailboxes · Siftly' },
  { path: 'dashboard', component: Dashboard, canActivate: [authGuard], title: 'Dashboard · Siftly' },
  {
    path: 'settings',
    component: SettingsPage,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'connection' },
      { path: 'connection', component: ConnectionSettings, title: 'IMAP connection · Siftly' },
      { path: 'categories', component: CategoryGroups, title: 'Categories · Siftly' },
      { path: 'foundry', component: FoundrySettings, title: 'Foundry AI · Siftly' },
    ],
  },
  { path: 'mailbox', redirectTo: 'settings/connection' },
  { path: 'categories', redirectTo: 'settings/categories' },
  { path: '**', redirectTo: '' },
];
