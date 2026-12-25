import { Component, effect, inject } from '@angular/core';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { MailboxSessionService } from './core/auth/mailbox-session.service';

@Component({
  imports: [RouterLink, RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(MailboxSessionService);
  private readonly router = inject(Router);

  constructor() {
    effect(() => {
      if (this.session.expired()) void this.router.navigateByUrl('/');
    });
  }

  protected signOut(): void {
    this.session.lock();
    void this.router.navigateByUrl('/');
  }
}
