import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from './api.config';

export interface AdminUser {
  id: string;
  username: string;
  displayName: string;
}

@Injectable({ providedIn: 'root' })
export class AdminApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);

  listUsers(): Observable<AdminUser[]> {
    return this.http.get<AdminUser[]>(`${this.apiBaseUrl}/admin/users`);
  }

  createUser(username: string, displayName: string, password: string): Observable<AdminUser> {
    return this.http.post<AdminUser>(`${this.apiBaseUrl}/admin/users`, {
      username,
      displayName,
      password,
    });
  }
}
