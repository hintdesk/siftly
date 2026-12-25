import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, map } from 'rxjs';
import { API_BASE_URL } from '../api/api-base-url';

interface MailboxCredentials {
  token: string;
  password: string;
}

const inactivityTimeout = 8 * 60 * 60 * 1000;

@Injectable({ providedIn: 'root' })
export class MailboxSessionService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);
  private readonly currentMailboxId = signal<string | null>(null);
  private credentials: MailboxCredentials | null = null;
  private generation = 0;
  private expiryDeadline: number | null = null;
  private expiryTimer: ReturnType<typeof setTimeout> | null = null;
  readonly expired = signal(false);
  readonly jobId = signal<string | null>(null);
  readonly mailboxName = signal<string | null>(null);
  readonly mailboxId = this.currentMailboxId.asReadonly();

  unlock(mailboxId: string, password: string): Observable<void> {
    this.lock();
    const generation = this.generation;
    return this.http
      .post<{ token: string }>(`${this.apiBaseUrl}/mailboxes/${encodeURIComponent(mailboxId)}/unlock`, { password })
      .pipe(map((response) => {
        if (generation !== this.generation) {
          throw new Error('The mailbox unlock request is no longer active.');
        }
        if (!response.token) {
          throw new Error('The API did not return a mailbox session.');
        }
        this.establish(mailboxId, password, response.token);
      }));
  }

  establish(mailboxId: string, password: string, token: string, expectedGeneration?: number): void {
    if (expectedGeneration !== undefined && expectedGeneration !== this.generation) {
      throw new Error('The mailbox request is no longer active.');
    }
    if (!token) throw new Error('The API did not return a mailbox session.');
    this.generation++;
    this.credentials = { token, password };
    this.expired.set(false);
    this.currentMailboxId.set(mailboxId);
    this.scheduleExpiry();
  }

  get version(): number {
    return this.generation;
  }

  recordActivity(expectedToken: string, version: number, refreshedToken: string | null): void {
    this.expireIfDue();
    if (version !== this.generation || !this.credentials) return;
    if (refreshedToken && this.credentials.token === expectedToken) {
      this.credentials = { ...this.credentials, token: refreshedToken };
    }
    this.scheduleExpiry();
  }

  expire(expectedToken: string, version: number): boolean {
    if (version !== this.generation || this.credentials?.token !== expectedToken) return false;
    this.lock();
    this.expired.set(true);
    return true;
  }

  credentialsFor(mailboxId: string): MailboxCredentials | null {
    this.expireIfDue();
    return this.currentMailboxId() === mailboxId && this.credentials
      ? { ...this.credentials }
      : null;
  }

  lock(): number {
    this.generation++;
    if (this.expiryTimer !== null) clearTimeout(this.expiryTimer);
    this.expiryTimer = null;
    this.expiryDeadline = null;
    this.credentials = null;
    this.currentMailboxId.set(null);
    this.jobId.set(null);
    this.mailboxName.set(null);
    return this.generation;
  }

  private scheduleExpiry(): void {
    if (this.expiryTimer !== null) clearTimeout(this.expiryTimer);
    this.expiryDeadline = Date.now() + inactivityTimeout;
    const generation = this.generation;
    const deadline = this.expiryDeadline;
    const check = () => {
      if (generation !== this.generation || deadline !== this.expiryDeadline) return;
      const remaining = deadline - Date.now();
      if (remaining > 0) {
        this.expiryTimer = setTimeout(check, remaining);
      } else {
        this.expireIfDue();
      }
    };
    this.expiryTimer = setTimeout(check, inactivityTimeout);
  }

  private expireIfDue(): void {
    if (this.credentials && this.expiryDeadline !== null && Date.now() >= this.expiryDeadline) {
      this.lock();
      this.expired.set(true);
    }
  }
}
