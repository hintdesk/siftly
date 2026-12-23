import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  imports: [FormsModule, RouterLink],
  selector: 'app-login',
  template: `
    <main class="flex min-h-screen items-center justify-center bg-slate-950 px-5 py-12 text-slate-100">
      <section class="grid w-full max-w-5xl overflow-hidden rounded-3xl border border-white/10 bg-white shadow-2xl shadow-black/30 lg:grid-cols-[1fr_0.9fr]">
        <div class="p-8 sm:p-12 lg:p-14">
          <a class="text-xl font-semibold tracking-tight text-slate-950" routerLink="/">siftly</a>
          <p class="mt-14 text-xs font-semibold uppercase tracking-[0.24em] text-teal-700">Mailbox intelligence</p>
          <h1 class="mt-3 text-3xl font-semibold tracking-tight text-slate-950">Sign in</h1>
          <p class="mt-3 max-w-sm text-sm leading-6 text-slate-600">
            Connect your inboxes, organize your categories, and see what matters.
          </p>

          <form class="mt-9 space-y-5" (ngSubmit)="submit()" #loginForm="ngForm">
            <div>
              <label class="mb-2 block text-sm font-medium text-slate-800" for="username">Username</label>
              <input
                class="w-full rounded-xl border border-slate-300 px-4 py-3 text-slate-950 outline-none transition placeholder:text-slate-400 focus:border-teal-600 focus:ring-4 focus:ring-teal-600/10"
                id="username"
                name="username"
                type="text"
                autocomplete="username"
                required
                [(ngModel)]="username"
                placeholder="Enter your username"
              />
            </div>
            <div>
              <label class="mb-2 block text-sm font-medium text-slate-800" for="password">Password</label>
              <input
                class="w-full rounded-xl border border-slate-300 px-4 py-3 text-slate-950 outline-none transition placeholder:text-slate-400 focus:border-teal-600 focus:ring-4 focus:ring-teal-600/10"
                id="password"
                name="password"
                type="password"
                autocomplete="current-password"
                required
                [(ngModel)]="password"
                placeholder="Enter your password"
              />
            </div>

            @if (errorMessage) {
              <p class="rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
                {{ errorMessage }}
              </p>
            }

            <button
              class="w-full rounded-xl bg-teal-700 px-4 py-3 font-semibold text-white transition hover:bg-teal-800 focus:outline-none focus:ring-4 focus:ring-teal-600/25 disabled:cursor-not-allowed disabled:opacity-60"
              type="submit"
              [disabled]="loginForm.invalid || submitting"
            >
              {{ submitting ? 'Signing in…' : 'Sign in' }}
            </button>
          </form>
        </div>

        <aside class="relative hidden min-h-[34rem] flex-col justify-between overflow-hidden bg-teal-800 p-10 lg:flex">
          <div class="absolute -right-20 -top-20 h-72 w-72 rounded-full border border-white/10"></div>
          <div class="absolute -right-8 -top-8 h-48 w-48 rounded-full border border-white/10"></div>
          <div class="relative">
            <span class="inline-flex items-center gap-2 rounded-full border border-white/20 px-3 py-1.5 text-xs font-medium text-teal-50">
              <span class="h-1.5 w-1.5 rounded-full bg-emerald-300"></span>
              Your inbox, in focus
            </span>
          </div>
          <div class="relative rounded-2xl border border-white/15 bg-white/10 p-6 backdrop-blur">
            <p class="text-sm text-teal-100">Category overview</p>
            <p class="mt-2 text-3xl font-semibold text-white">A clearer view of your mail.</p>
            <div class="mt-8 space-y-4" aria-hidden="true">
              <div>
                <div class="mb-2 flex justify-between text-xs text-teal-50"><span>Operations</span><span>68%</span></div>
                <div class="h-2 rounded-full bg-white/15"><div class="h-2 w-[68%] rounded-full bg-emerald-300"></div></div>
              </div>
              <div>
                <div class="mb-2 flex justify-between text-xs text-teal-50"><span>Finance</span><span>44%</span></div>
                <div class="h-2 rounded-full bg-white/15"><div class="h-2 w-[44%] rounded-full bg-cyan-200"></div></div>
              </div>
              <div>
                <div class="mb-2 flex justify-between text-xs text-teal-50"><span>Follow up</span><span>29%</span></div>
                <div class="h-2 rounded-full bg-white/15"><div class="h-2 w-[29%] rounded-full bg-amber-200"></div></div>
              </div>
            </div>
          </div>
          <p class="relative text-xs text-teal-100">Private by design. Only your mailboxes and categories.</p>
        </aside>
      </section>
    </main>
  `,
})
export class Login {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  username = '';
  password = '';
  errorMessage = '';
  submitting = false;

  submit(): void {
    if (this.submitting || !this.username.trim() || !this.password) {
      return;
    }

    this.errorMessage = '';
    this.submitting = true;
    this.auth.login(this.username.trim(), this.password).subscribe({
      next: () => {
        this.submitting = false;
        void this.router.navigateByUrl('/');
      },
      error: () => {
        this.submitting = false;
        this.errorMessage = 'Unable to sign in. Check your username and password.';
      },
    });
  }
}
