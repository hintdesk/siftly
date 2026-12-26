import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from './api.config';

export interface Mailbox {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  categoryGroupIds: string[];
  syncFromDate: string;
}

export interface MailboxRequest {
  name: string;
  host: string;
  port: number;
  username: string;
  password: string;
  categoryGroupIds: string[];
  syncFromDate: string;
}

export interface MailboxCreated {
  mailbox: Mailbox;
  token: string;
  initialJobId: string;
}

export interface PublicMailbox {
  id: string;
  name: string;
}

export interface MailboxSyncResponse {
  jobId: string;
}

@Injectable({ providedIn: 'root' })
export class MailboxApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);

  listMailboxes(): Observable<PublicMailbox[]> {
    return this.http.get<PublicMailbox[]>(`${this.apiBaseUrl}/mailboxes/public`);
  }

  getMailbox(mailboxId: string): Observable<Mailbox> {
    return this.http.get<Mailbox>(`${this.apiBaseUrl}/mailboxes/${encodeURIComponent(mailboxId)}`);
  }

  createMailbox(request: MailboxRequest): Observable<MailboxCreated> {
    return this.http.post<MailboxCreated>(`${this.apiBaseUrl}/mailboxes`, request);
  }

  updateMailbox(mailboxId: string, request: MailboxRequest): Observable<void> {
    return this.http.put<void>(`${this.apiBaseUrl}/mailboxes/${encodeURIComponent(mailboxId)}`, request);
  }

  deleteMailbox(mailboxId: string): Observable<void> {
    return this.http.delete<void>(`${this.apiBaseUrl}/mailboxes/${encodeURIComponent(mailboxId)}`);
  }

  sync(mailboxId: string, password: string): Observable<MailboxSyncResponse> {
    return this.http.post<MailboxSyncResponse>(
      `${this.apiBaseUrl}/mailboxes/${encodeURIComponent(mailboxId)}/sync`,
      { password },
    );
  }

  resyncAll(mailboxId: string, password: string): Observable<MailboxSyncResponse> {
    return this.http.post<MailboxSyncResponse>(
      `${this.apiBaseUrl}/mailboxes/${encodeURIComponent(mailboxId)}/resync-all`,
      { password },
    );
  }
}
