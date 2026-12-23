import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from './api.config';

export interface Category {
  id: string;
  name: string;
  description: string | null;
}

export interface CategoryGroup {
  id: string;
  name: string;
  createdAt: string;
  categories: Category[];
  mailboxIds: string[];
}

@Injectable({ providedIn: 'root' })
export class CategoryApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);
  private readonly groupsUrl = `${this.apiBaseUrl}/category-groups`;

  listGroups(): Observable<CategoryGroup[]> {
    return this.http.get<CategoryGroup[]>(this.groupsUrl);
  }

  createGroup(name: string): Observable<CategoryGroup> {
    return this.http.post<CategoryGroup>(this.groupsUrl, { name });
  }

  updateGroup(groupId: string, name: string): Observable<void> {
    return this.http.put<void>(`${this.groupsUrl}/${groupId}`, { name });
  }

  deleteGroup(groupId: string): Observable<void> {
    return this.http.delete<void>(`${this.groupsUrl}/${groupId}`);
  }

  createCategory(
    groupId: string,
    name: string,
    description: string,
  ): Observable<Category> {
    return this.http.post<Category>(`${this.groupsUrl}/${groupId}/categories`, {
      name,
      description,
    });
  }

  updateCategory(
    groupId: string,
    categoryId: string,
    name: string,
    description: string,
  ): Observable<void> {
    return this.http.put<void>(
      `${this.groupsUrl}/${groupId}/categories/${categoryId}`,
      { name, description },
    );
  }

  deleteCategory(groupId: string, categoryId: string): Observable<void> {
    return this.http.delete<void>(`${this.groupsUrl}/${groupId}/categories/${categoryId}`);
  }

  assignGroupToMailbox(groupId: string, mailboxId: string): Observable<void> {
    return this.http.post<void>(
      `${this.groupsUrl}/${groupId}/mailboxes/${mailboxId}`,
      null,
    );
  }

  removeGroupFromMailbox(groupId: string, mailboxId: string): Observable<void> {
    return this.http.delete<void>(
      `${this.groupsUrl}/${groupId}/mailboxes/${mailboxId}`,
    );
  }
}
