import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from './api.config';

export interface FoundrySettings {
  endpoint: string | null;
  deploymentName: string | null;
  hasApiKey: boolean;
}

export interface FoundryConnectionTestResult {
  model: string;
}

@Injectable({ providedIn: 'root' })
export class FoundryApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${inject(API_BASE_URL)}/foundry-settings`;

  getSettings(): Observable<FoundrySettings> {
    return this.http.get<FoundrySettings>(this.url);
  }

  updateSettings(endpoint: string, deploymentName: string, apiKey: string | null): Observable<FoundrySettings> {
    return this.http.put<FoundrySettings>(this.url, { endpoint, deploymentName, apiKey });
  }

  testConnection(
    endpoint: string,
    deploymentName: string,
    apiKey: string | null,
  ): Observable<FoundryConnectionTestResult> {
    return this.http.post<FoundryConnectionTestResult>(
      `${this.url}/test`,
      { endpoint, deploymentName, apiKey },
    );
  }
}
