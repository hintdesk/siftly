import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth/auth.service';

@Component({
  imports: [RouterLink, RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App {
  protected readonly auth = inject(AuthService);
  protected logoutError = '';
  private readonly router = inject(Router);

  protected signOut(): void {
    this.logoutError = '';
    this.auth.logout().subscribe({
      next: () => void this.router.navigateByUrl('/login'),
      error: () => {
        this.logoutError = 'Unable to sign out. Please try again.';
      },
    });
  }
}

@Component({
  selector: 'app-workspace-home',
  template: `
    <section class="mx-auto max-w-5xl px-5 py-12 sm:px-8">
      <p class="text-sm font-semibold text-teal-700">Your workspace</p>
      <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Mailbox overview</h1>
      <p class="mt-3 max-w-xl text-slate-600">
        Connect a mailbox and organize messages with categories that work for you.
      </p>
    </section>
  `,
})
export class WorkspaceHome {
}
