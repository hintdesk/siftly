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
}

export interface MailboxRequest {
  name: string;
  host: string;
  port: number;
  username: string;
  password: string;
  categoryGroupIds: string[];
}

export interface MailboxCreated {
  mailbox: Mailbox;
  initialJobId: string;
}

export interface MailboxSyncResponse {
  jobId: string;
}

@Injectable({ providedIn: 'root' })
export class MailboxApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);

  listMailboxes(): Observable<Mailbox[]> {
    return this.http.get<Mailbox[]>(`${this.apiBaseUrl}/mailboxes`);
  }

  createMailbox(request: MailboxRequest): Observable<MailboxCreated> {
    return this.http.post<MailboxCreated>(`${this.apiBaseUrl}/mailboxes`, request);
  }

  sync(mailboxId: string): Observable<MailboxSyncResponse> {
    return this.http.post<MailboxSyncResponse>(
      `${this.apiBaseUrl}/mailboxes/${mailboxId}/sync`,
      null,
    );
  }

  resyncAll(mailboxId: string): Observable<MailboxSyncResponse> {
    return this.http.post<MailboxSyncResponse>(
      `${this.apiBaseUrl}/mailboxes/${mailboxId}/resync-all`,
      null,
    );
  }
}
