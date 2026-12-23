import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from './api.config';

export interface MailboxCategoryCount {
  categoryId: string;
  name: string;
  count: number;
}

export interface MailboxCategoryDashboard {
  mailboxId: string;
  totalEmails: number;
  categories: MailboxCategoryCount[];
}

@Injectable({ providedIn: 'root' })
export class DashboardApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);

  getMailboxCategories(mailboxId: string): Observable<MailboxCategoryDashboard> {
    return this.http.get<MailboxCategoryDashboard>(
      `${this.apiBaseUrl}/dashboard/mailboxes/${mailboxId}/categories`,
    );
  }
}
