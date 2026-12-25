import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';
import { CategoryGroups } from './features/categories/category-groups';
import { Mailboxes, MailboxWorkspace } from './features/mailboxes/mailboxes';
import { Dashboard } from './features/dashboard/dashboard';
import { FoundrySettings } from './features/foundry-settings/foundry-settings';

export const routes: Routes = [
  { path: '', component: Mailboxes, pathMatch: 'full', title: 'Mailboxes · Siftly' },
  { path: 'mailbox', component: MailboxWorkspace, canActivate: [authGuard], title: 'Mailbox · Siftly' },
  { path: 'dashboard', component: Dashboard, canActivate: [authGuard], title: 'Dashboard · Siftly' },
  { path: 'categories', component: CategoryGroups, canActivate: [authGuard], title: 'Categories · Siftly' },
  { path: 'settings/foundry', component: FoundrySettings, canActivate: [authGuard], title: 'Foundry · Siftly' },
  { path: '**', redirectTo: '' },
];
