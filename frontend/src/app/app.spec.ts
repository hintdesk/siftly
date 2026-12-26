import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiInterceptor } from './core/api/api.config';
import { MailboxSessionService } from './core/auth/mailbox-session.service';
import { authGuard } from './core/auth/auth.guard';
import { App } from './app';
import { routes } from './app.routes';

describe('mailbox routes', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [
      provideRouter(routes), provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting(),
    ] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('redirects a locked workspace to the public mailbox list', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/dashboard');
    http.expectOne('/api/mailboxes/public').flush([]);
    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('allows the workspace only while a mailbox is unlocked', async () => {
    TestBed.inject(MailboxSessionService).establish('m1', 'secret', 'token');
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/categories');
    const request = http.expectOne('/api/category-groups');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    request.flush([]);
    expect(TestBed.inject(Router).url).toBe('/settings/categories');
  });

  it('offers resync, settings and lock in the account menu but not sync', async () => {
    const session = TestBed.inject(MailboxSessionService);
    session.establish('m1', 'secret', 'token');
    session.mailboxName.set('Work');
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const open = () => {
      root.querySelector<HTMLButtonElement>('#account-menu-button')!.click();
      fixture.detectChanges();
    };
    expect(root.querySelector('#account-menu')).toBeNull();
    open();
    expect(root.querySelector('#account-menu')?.textContent).toContain('Work');
    expect(root.querySelector('#menu-sync')).toBeNull();

    root.querySelector<HTMLButtonElement>('#menu-resync-all')!.click();
    fixture.detectChanges();
    expect(root.querySelector('#account-menu')).toBeNull();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const resync = http.expectOne('/api/mailboxes/m1/resync-all');
    expect(resync.request.body).toEqual({ password: 'secret' });
    resync.flush({ jobId: 'job1' });
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve, 0));
    http.expectOne('/api/sync-jobs/job1').flush({ id: 'job1', mailboxId: 'm1', type: 1, status: 1,
      completedItems: 1, totalItems: 4, createdAt: '', startedAt: null, completedAt: null, errorSummary: null });
    fixture.detectChanges();
    expect(root.querySelector('aside[aria-label="Mailbox job"]')?.textContent).toContain('1 of 4 emails');
    open();
    expect(root.querySelector<HTMLButtonElement>('#menu-resync-all')!.disabled).toBe(true);

    root.querySelector<HTMLButtonElement>('#menu-settings')!.click();
    expect(navigate).toHaveBeenCalledWith('/settings');
    open();
    root.querySelector<HTMLButtonElement>('#menu-lock')!.click();
    expect(session.mailboxId()).toBeNull();
    expect(navigate).toHaveBeenCalledWith('/');
    fixture.destroy();
  });

  it('redirects an idle workspace to the mailbox list when the session expires', () => {
    vi.useFakeTimers();
    try {
      const session = TestBed.inject(MailboxSessionService);
      const router = TestBed.inject(Router);
      const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
      session.establish('m1', 'secret', 'token');
      const fixture = TestBed.createComponent(App);
      fixture.detectChanges();
      vi.advanceTimersByTime(8 * 60 * 60 * 1000);
      fixture.detectChanges();
      expect(navigate).toHaveBeenCalledWith('/');
      expect(session.expired()).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });

  it('rejects a timed-out session in the guard even if the timer was delayed', () => {
    vi.useFakeTimers();
    try {
      TestBed.inject(MailboxSessionService).establish('m1', 'secret', 'token');
      vi.setSystemTime(Date.now() + 8 * 60 * 60 * 1000);
      const result = TestBed.runInInjectionContext(() => authGuard({} as never, {} as never));
      expect(TestBed.inject(Router).serializeUrl(result as never)).toBe('/');
      expect(TestBed.inject(MailboxSessionService).expired()).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });
});
