import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService, AdminUser } from '../../core/api/admin-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';

@Component({
  imports: [FormsModule],
  selector: 'app-admin-users',
  template: `
    <section class="mx-auto max-w-6xl px-5 py-10 sm:px-8">
      <div>
        <p class="text-sm font-semibold text-teal-700">Administration</p>
        <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Manage users</h1>
        <p class="mt-3 text-slate-600">Create accounts for people who need access to Siftly.</p>
      </div>

      <div class="mt-8 grid gap-8 lg:grid-cols-[minmax(0,1.3fr)_minmax(20rem,0.7fr)]">
        <section class="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
          <h2 class="text-lg font-semibold text-slate-950">User accounts</h2>
          @if (loadError()) {
            <p class="mt-4 rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
              {{ loadError() }}
            </p>
          } @else if (loading()) {
            <p class="mt-4 text-sm text-slate-600" role="status">Loading accounts…</p>
          } @else if (users().length === 0) {
            <p class="mt-4 text-sm text-slate-600">No user accounts have been created yet.</p>
          } @else {
            <ul class="mt-4 divide-y divide-slate-100">
              @for (user of users(); track user.id) {
                <li class="flex flex-col gap-1 py-4 sm:flex-row sm:items-center sm:justify-between">
                  <span class="font-medium text-slate-900">{{ user.displayName }}</span>
                  <span class="text-sm text-slate-600">{{ user.username }}</span>
                </li>
              }
            </ul>
          }
        </section>

        <section class="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
          <h2 class="text-lg font-semibold text-slate-950">Create a user</h2>
          <form class="mt-5 space-y-4" (ngSubmit)="createUser()" #userForm="ngForm">
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="user-username">Username</label>
              <input
                class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
                id="user-username"
                name="username"
                type="text"
                autocomplete="off"
                maxlength="256"
                required
                [(ngModel)]="username"
              />
            </div>
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="display-name">Display name</label>
              <input
                class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
                id="display-name"
                name="displayName"
                type="text"
                maxlength="120"
                required
                [(ngModel)]="displayName"
              />
            </div>
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="temporary-password">Temporary password</label>
              <input
                class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
                id="temporary-password"
                name="password"
                type="password"
                autocomplete="new-password"
                minlength="12"
                required
                [(ngModel)]="password"
              />
              <p class="mt-1.5 text-xs text-slate-500">Use at least 12 characters, including uppercase, lowercase, a number, and a symbol.</p>
            </div>

            @if (errorMessage()) {
              <p class="rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
                {{ errorMessage() }}
              </p>
            }
            @if (successMessage()) {
              <p class="rounded-xl bg-emerald-50 px-4 py-3 text-sm text-emerald-800" role="status">
                {{ successMessage() }}
              </p>
            }

            <button
              class="w-full rounded-lg bg-teal-700 px-4 py-2.5 font-semibold text-white transition hover:bg-teal-800 disabled:cursor-not-allowed disabled:opacity-60"
              type="submit"
              [disabled]="userForm.invalid || submitting()"
            >
              {{ submitting() ? 'Creating…' : 'Create user' }}
            </button>
          </form>
        </section>
      </div>
    </section>
  `,
})
export class AdminUsers implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  users = signal<AdminUser[]>([]);
  loading = signal(true);
  submitting = signal(false);
  loadError = signal('');
  errorMessage = signal('');
  successMessage = signal('');
  username = '';
  displayName = '';
  password = '';

  ngOnInit(): void {
    this.adminApi.listUsers().subscribe({
      next: (users) => {
        this.users.set(users);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.loadError.set(getApiErrorMessage(error, 'Unable to load user accounts.'));
      },
    });
  }

  createUser(): void {
    const username = this.username.trim();
    const displayName = this.displayName.trim();
    if (this.submitting() || !username || !displayName || this.password.length < 12) {
      return;
    }

    this.errorMessage.set('');
    this.successMessage.set('');
    this.submitting.set(true);
    this.adminApi.createUser(username, displayName, this.password).subscribe({
      next: (user) => {
        this.users.update((users) =>
          [...users, user].sort((left, right) => left.username.localeCompare(right.username)),
        );
        this.username = '';
        this.displayName = '';
        this.password = '';
        this.submitting.set(false);
        this.successMessage.set(`Created an account for ${user.username}.`);
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to create the account.'));
      },
    });
  }
}
