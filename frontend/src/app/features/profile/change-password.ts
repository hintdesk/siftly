import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../../core/auth/auth.service';
import { getApiErrorMessage } from '../../core/api/api-error';

@Component({
  imports: [FormsModule],
  selector: 'app-change-password',
  template: `
    <section class="mx-auto max-w-3xl px-5 py-10 sm:px-8">
      <p class="text-sm font-semibold text-teal-700">Your account</p>
      <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Change password</h1>
      <p class="mt-3 text-slate-600">Choose a new password to keep your account secure.</p>

      <form class="mt-8 max-w-xl space-y-5 rounded-2xl border border-slate-200 bg-white p-6 shadow-sm"
        (ngSubmit)="submit()" #passwordForm="ngForm">
        <div>
          <label class="mb-1.5 block text-sm font-medium text-slate-800" for="current-password">Current password</label>
          <input
            class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
            id="current-password"
            name="currentPassword"
            type="password"
            autocomplete="current-password"
            required
            [(ngModel)]="currentPassword"
          />
        </div>
        <div>
          <label class="mb-1.5 block text-sm font-medium text-slate-800" for="new-password">New password</label>
          <input
            class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
            id="new-password"
            name="newPassword"
            type="password"
            autocomplete="new-password"
            minlength="12"
            required
            [(ngModel)]="newPassword"
          />
          <p class="mt-1.5 text-xs text-slate-500">Use at least 12 characters.</p>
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
          class="rounded-lg bg-teal-700 px-4 py-2.5 font-semibold text-white transition hover:bg-teal-800 disabled:cursor-not-allowed disabled:opacity-60"
          type="submit"
          [disabled]="passwordForm.invalid || submitting()"
        >
          {{ submitting() ? 'Updating…' : 'Update password' }}
        </button>
      </form>
    </section>
  `,
})
export class ChangePassword {
  private readonly auth = inject(AuthService);

  currentPassword = '';
  newPassword = '';
  submitting = signal(false);
  errorMessage = signal('');
  successMessage = signal('');

  submit(): void {
    if (
      this.submitting() ||
      !this.currentPassword ||
      this.newPassword.length < 12
    ) {
      return;
    }

    this.errorMessage.set('');
    this.successMessage.set('');
    this.submitting.set(true);
    this.auth.changePassword(this.currentPassword, this.newPassword).subscribe({
      next: () => {
        this.currentPassword = '';
        this.newPassword = '';
        this.submitting.set(false);
        this.successMessage.set('Password updated.');
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to change the password.'));
      },
    });
  }
}
