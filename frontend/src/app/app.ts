import { Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { MailboxSessionService } from './core/auth/mailbox-session.service';
import { MailboxJobKind, MailboxJobsService } from './core/jobs/mailbox-jobs.service';
import { JobStatus } from './features/jobs/job-status';
import { Icon } from './shared/icon';
import { avatarGradient, initialOf } from './shared/palette';

@Component({
  imports: [RouterLink, RouterOutlet, Icon, JobStatus],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
  host: {
    '(document:click)': 'closeOnOutsideClick($event)',
    '(document:keydown.escape)': 'menuOpen.set(false)',
  },
})
export class App {
  protected readonly session = inject(MailboxSessionService);
  protected readonly jobs = inject(MailboxJobsService);
  private readonly router = inject(Router);
  private readonly accountMenu = viewChild<ElementRef<HTMLElement>>('accountMenu');
  protected readonly menuOpen = signal(false);
  protected readonly mailboxName = computed(() => this.session.mailboxName() || 'Mailbox');
  protected readonly initial = computed(() => initialOf(this.mailboxName()));
  protected readonly avatarGradient = computed(() => avatarGradient(this.session.mailboxId() ?? ''));

  constructor() {
    effect(() => {
      if (this.session.expired()) void this.router.navigateByUrl('/');
    });
    effect(() => {
      if (!this.session.mailboxId()) this.menuOpen.set(false);
    });
  }

  protected toggleMenu(): void {
    this.menuOpen.update((open) => !open);
  }

  protected closeOnOutsideClick(event: MouseEvent): void {
    const menu = this.accountMenu()?.nativeElement;
    if (this.menuOpen() && menu && event.target instanceof Node && !menu.contains(event.target)) {
      this.menuOpen.set(false);
    }
  }

  protected go(url: string): void {
    this.menuOpen.set(false);
    void this.router.navigateByUrl(url);
  }

  protected startJob(kind: MailboxJobKind): void {
    this.menuOpen.set(false);
    this.jobs.start(kind);
  }

  protected signOut(): void {
    this.menuOpen.set(false);
    this.session.lock();
    void this.router.navigateByUrl('/');
  }
}
