import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Icon, IconName } from '../../shared/icon';

interface SettingsTab {
  path: string;
  label: string;
  description: string;
  icon: IconName;
}

@Component({
  selector: 'app-settings',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, Icon],
  template: `
    <section class="mx-auto max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
      <p class="text-sm font-medium text-indigo-600">Mailbox</p>
      <h1 class="mt-1 text-2xl font-semibold tracking-tight text-slate-900 sm:text-3xl">Settings</h1>
      <div class="mt-8 grid gap-8 lg:grid-cols-[15rem_1fr]">
        <nav aria-label="Settings sections" class="flex gap-1 overflow-x-auto lg:flex-col">
          @for (tab of tabs; track tab.path) {
            <a [routerLink]="tab.path" routerLinkActive="bg-white text-slate-900 shadow-sm ring-1 ring-slate-200"
              [routerLinkActiveOptions]="{ exact: true }" ariaCurrentWhenActive="page"
              class="flex shrink-0 items-center gap-3 rounded-xl px-3 py-2.5 text-sm font-medium text-slate-600 transition hover:bg-white/70 hover:text-slate-900">
              <app-icon [name]="tab.icon" [size]="18" class="text-slate-400" />
              <span>
                <span class="block">{{ tab.label }}</span>
                <span class="hidden text-xs font-normal text-slate-400 lg:block">{{ tab.description }}</span>
              </span>
            </a>
          }
        </nav>
        <div class="min-w-0"><router-outlet /></div>
      </div>
    </section>
  `,
})
export class SettingsPage {
  protected readonly tabs: SettingsTab[] = [
    { path: 'connection', label: 'IMAP connection', description: 'Server and login', icon: 'server' },
    { path: 'categories', label: 'Categories', description: 'Groups and labels', icon: 'tag' },
    { path: 'foundry', label: 'Foundry AI', description: 'Classification model', icon: 'sparkles' },
  ];
}
