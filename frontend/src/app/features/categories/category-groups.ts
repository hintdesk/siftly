import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Category, CategoryApiService, CategoryGroup } from '../../core/api/category-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { Icon } from '../../shared/icon';

@Component({
  imports: [FormsModule, Icon],
  selector: 'app-category-groups',
  template: `
    <div class="space-y-6">
      <div class="card px-6 py-5">
        <div class="flex flex-wrap items-start justify-between gap-4">
          <div class="max-w-xl">
            <h2 class="font-semibold text-slate-900">Category groups</h2>
            <p class="mt-1 text-sm text-slate-500">
              Each email gets exactly one category per active group: the one with the highest probability.
              Write clear descriptions, they guide the classifier.
            </p>
          </div>
        </div>
        <form class="mt-5 flex flex-col gap-3 sm:flex-row" (ngSubmit)="createGroup()" #groupForm="ngForm">
          <label class="sr-only" for="new-group-name">Group name</label>
          <input class="field-input sm:max-w-sm" id="new-group-name" name="groupName" required maxlength="120"
            [(ngModel)]="groupName" placeholder="New group, e.g. School" />
          <button class="btn-primary" type="submit" [disabled]="groupForm.invalid || saving()">
            <app-icon name="plus" /> Create group
          </button>
        </form>
      </div>

      @if (errorMessage()) {
        <p class="alert-error" role="alert"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
      }
      @if (successMessage()) {
        <p class="alert-success" role="status"><app-icon name="check-circle" class="mt-0.5" /> {{ successMessage() }}</p>
      }

      @if (loading()) {
        <div class="card h-48 animate-pulse bg-slate-100/60" role="status" aria-label="Loading category groups"></div>
      } @else if (groups().length === 0) {
        <div class="flex flex-col items-center rounded-2xl border-2 border-dashed border-slate-200 px-6 py-12 text-center">
          <span class="flex size-11 items-center justify-center rounded-2xl bg-indigo-50 text-indigo-500"><app-icon name="tag" [size]="20" /></span>
          <p class="mt-3 text-sm text-slate-500">Create a category group to get started.</p>
        </div>
      } @else {
        @for (group of groups(); track group.id) {
          <article class="card overflow-hidden">
            <div class="flex flex-wrap items-center justify-between gap-3 border-b border-slate-100 px-6 py-4">
              <div class="min-w-0 flex-1">
                <label class="sr-only" [for]="'group-name-' + group.id">Group name</label>
                <input class="-ml-2 w-full max-w-sm rounded-lg border border-transparent bg-transparent px-2 py-1 text-base font-semibold text-slate-900 transition hover:border-slate-200 focus:border-indigo-500 focus:bg-white focus:outline-none focus:ring-4 focus:ring-indigo-500/10"
                  [id]="'group-name-' + group.id" [name]="'group-name-' + group.id"
                  maxlength="120" required [(ngModel)]="groupNameEdits[group.id]" />
                <p class="text-xs text-slate-500">{{ group.categories.length }} {{ group.categories.length === 1 ? 'category' : 'categories' }}</p>
              </div>
              <div class="flex items-center gap-2">
                <button type="button" role="switch" [attr.aria-checked]="isActive(group)"
                  [attr.aria-label]="'Use group ' + group.name + ' for classification'"
                  [disabled]="saving()" (click)="toggleActive(group)"
                  class="mr-2 inline-flex items-center gap-2 text-xs font-medium text-slate-600 disabled:opacity-50">
                  <span class="relative inline-flex h-5 w-9 items-center rounded-full transition"
                    [class.bg-indigo-600]="isActive(group)" [class.bg-slate-200]="!isActive(group)">
                    <span class="inline-block size-4 rounded-full bg-white shadow transition"
                      [class.translate-x-4.5]="isActive(group)" [class.translate-x-0.5]="!isActive(group)"></span>
                  </span>
                  {{ isActive(group) ? 'Active' : 'Inactive' }}
                </button>
                <button class="btn-secondary px-3 py-1.5" type="button" [disabled]="saving()" (click)="updateGroup(group.id)">Save group</button>
                <button class="btn-icon hover:bg-rose-50 hover:text-rose-600" type="button" [attr.aria-label]="'Delete group ' + group.id"
                  [disabled]="saving()" (click)="deleteGroup(group.id)"><app-icon name="trash" /></button>
              </div>
            </div>

            @if (group.categories.length) {
              <div class="hidden grid-cols-[minmax(10rem,0.7fr)_minmax(12rem,1.3fr)_5rem] gap-3 bg-slate-50/70 px-6 py-2 text-xs font-medium uppercase tracking-wide text-slate-500 sm:grid">
                <span>Category</span><span>Description</span><span></span>
              </div>
            }
            <div class="divide-y divide-slate-100">
              @for (category of group.categories; track category.id) {
                <div class="grid gap-3 px-6 py-3 sm:grid-cols-[minmax(10rem,0.7fr)_minmax(12rem,1.3fr)_5rem] sm:items-center">
                  <div>
                    <label class="sr-only" [for]="'category-name-' + category.id">Category</label>
                    <input class="field-input" [id]="'category-name-' + category.id" [name]="'category-name-' + category.id"
                      [(ngModel)]="categoryEdits[category.id].name" />
                  </div>
                  <div>
                    <label class="sr-only" [for]="'category-description-' + category.id">Description</label>
                    <input class="field-input" [id]="'category-description-' + category.id" [name]="'category-description-' + category.id"
                      placeholder="What belongs here?" [(ngModel)]="categoryEdits[category.id].description" />
                  </div>
                  <div class="flex justify-end gap-1">
                    <button class="btn-icon hover:bg-indigo-50 hover:text-indigo-600" type="button" [attr.aria-label]="'Save category ' + category.id"
                      title="Save" [disabled]="saving()" (click)="updateCategory(group.id, category.id)"><app-icon name="check" /></button>
                    <button class="btn-icon hover:bg-rose-50 hover:text-rose-600" type="button" [attr.aria-label]="'Delete category ' + category.id"
                      title="Delete" [disabled]="saving()" (click)="deleteCategory(group.id, category.id)"><app-icon name="trash" /></button>
                  </div>
                </div>
              }
            </div>

            <form class="grid gap-3 border-t border-dashed border-slate-200 bg-slate-50/40 px-6 py-4 sm:grid-cols-[minmax(10rem,0.7fr)_minmax(12rem,1.3fr)_5rem] sm:items-center"
              (ngSubmit)="createCategory(group.id)" #categoryForm="ngForm">
              <div>
                <label class="sr-only" [for]="'new-category-name-' + group.id">New category</label>
                <input class="field-input" [id]="'new-category-name-' + group.id" [name]="'new-category-name-' + group.id"
                  placeholder="New category" required maxlength="120" [(ngModel)]="categoryNameByGroup[group.id]" />
              </div>
              <div>
                <label class="sr-only" [for]="'new-category-description-' + group.id">Description</label>
                <input class="field-input" [id]="'new-category-description-' + group.id" [name]="'new-category-description-' + group.id"
                  placeholder="Description" maxlength="500" [(ngModel)]="categoryDescriptionByGroup[group.id]" />
              </div>
              <button class="btn-secondary px-3" type="submit" [disabled]="categoryForm.invalid || saving()">
                <app-icon name="plus" /> Add
              </button>
            </form>
          </article>
        }
      }
    </div>
  `,
})export class CategoryGroups implements OnInit {
  private readonly categoryApi = inject(CategoryApiService);
  private readonly session = inject(MailboxSessionService);

  groups = signal<CategoryGroup[]>([]);
  loading = signal(true);
  saving = signal(false);
  errorMessage = signal('');
  successMessage = signal('');
  groupName = '';
  categoryNameByGroup: Record<string, string> = {};
  categoryDescriptionByGroup: Record<string, string> = {};
  categoryEdits: Record<string, { name: string; description: string }> = {};

  ngOnInit(): void {
    this.categoryApi.listGroups().subscribe({
      next: (groups) => {
        this.groups.set(groups);
        this.initializeEdits(groups);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to load category groups.'));
      },
    });
  }

  createGroup(): void {
    const name = this.groupName.trim();
    if (!name || this.saving()) {
      return;
    }

    this.beginSave();
    this.categoryApi.createGroup(name).subscribe({
      next: (group) => {
        this.groups.update((groups) => [...groups, group].sort((a, b) => a.name.localeCompare(b.name)));
        this.initializeEdits(this.groups());
        this.groupName = '';
        this.finishSave(`Created group ${group.name}.`);
      },
      error: (error: unknown) => this.failSave(error, 'Unable to create the group.'),
    });
  }

  updateGroup(groupId: string): void {
    const group = this.groups().find((item) => item.id === groupId);
    if (!group || this.saving()) {
      return;
    }

    const name = this.groupNameEdits[groupId]?.trim() ?? '';
    if (!name) {
      this.errorMessage.set('Group name is required.');
      return;
    }

    this.beginSave();
    this.categoryApi.updateGroup(groupId, name).subscribe({
      next: () => {
        this.groups.update((groups) => groups.map((item) =>
          item.id === groupId ? { ...item, name } : item,
        ));
        this.finishSave(`Updated group ${name}.`);
      },
      error: (error: unknown) => this.failSave(error, 'Unable to update the group.'),
    });
  }

  deleteGroup(groupId: string): void {
    if (this.saving()) {
      return;
    }

    this.beginSave();
    this.categoryApi.deleteGroup(groupId).subscribe({
      next: () => {
        this.groups.update((groups) => groups.filter((group) => group.id !== groupId));
        this.finishSave('Group deleted.');
      },
      error: (error: unknown) => this.failSave(error, 'Unable to delete the group.'),
    });
  }

  createCategory(groupId: string): void {
    const name = this.categoryNameByGroup[groupId]?.trim() ?? '';
    const description = this.categoryDescriptionByGroup[groupId]?.trim() ?? '';
    if (!name || this.saving()) {
      return;
    }

    this.beginSave();
    this.categoryApi.createCategory(groupId, name, description).subscribe({
      next: (category) => {
        this.groups.update((groups) => groups.map((group) =>
          group.id === groupId
            ? { ...group, categories: [...group.categories, category] }
            : group,
        ));
        this.categoryEdits[category.id] = {
          name: category.name,
          description: category.description ?? '',
        };
        this.categoryNameByGroup[groupId] = '';
        this.categoryDescriptionByGroup[groupId] = '';
        this.finishSave(`Created category ${category.name}.`);
      },
      error: (error: unknown) => this.failSave(error, 'Unable to create the category.'),
    });
  }

  updateCategory(groupId: string, categoryId: string): void {
    const edit = this.categoryEdits[categoryId];
    if (!edit || this.saving()) {
      return;
    }

    const name = edit.name.trim();
    const description = edit.description.trim();
    if (!name) {
      this.errorMessage.set('Category name is required.');
      return;
    }

    this.beginSave();
    this.categoryApi.updateCategory(groupId, categoryId, name, description).subscribe({
      next: () => {
        this.groups.update((groups) => groups.map((group) =>
          group.id === groupId
            ? {
                ...group,
                categories: group.categories.map((category) =>
                  category.id === categoryId
                    ? { ...category, name, description: description || null }
                    : category,
                ),
              }
            : group,
        ));
        this.finishSave(`Updated category ${name}.`);
      },
      error: (error: unknown) => this.failSave(error, 'Unable to update the category.'),
    });
  }

  deleteCategory(groupId: string, categoryId: string): void {
    if (this.saving()) {
      return;
    }

    this.beginSave();
    this.categoryApi.deleteCategory(groupId, categoryId).subscribe({
      next: () => {
        this.groups.update((groups) => groups.map((group) =>
          group.id === groupId
            ? { ...group, categories: group.categories.filter((category) => category.id !== categoryId) }
            : group,
        ));
        delete this.categoryEdits[categoryId];
        this.finishSave('Category deleted.');
      },
      error: (error: unknown) => this.failSave(error, 'Unable to delete the category.'),
    });
  }

  groupNameEdits: Record<string, string> = {};

  isActive(group: CategoryGroup): boolean {
    const mailboxId = this.session.mailboxId();
    return !!mailboxId && group.mailboxIds.includes(mailboxId);
  }

  toggleActive(group: CategoryGroup): void {
    const mailboxId = this.session.mailboxId();
    if (!mailboxId || this.saving()) {
      return;
    }

    const activate = !this.isActive(group);
    this.beginSave();
    (activate
      ? this.categoryApi.assignGroupToMailbox(group.id, mailboxId)
      : this.categoryApi.removeGroupFromMailbox(group.id, mailboxId)
    ).subscribe({
      next: () => {
        this.groups.update((groups) => groups.map((item) => item.id !== group.id ? item : {
          ...item,
          mailboxIds: activate
            ? [...new Set([...item.mailboxIds, mailboxId])]
            : item.mailboxIds.filter((id) => id !== mailboxId),
        }));
        this.finishSave(activate
          ? `${group.name} is used for classification. Run Resync all to apply it to existing emails.`
          : `${group.name} is no longer used for classification.`);
      },
      error: (error: unknown) => this.failSave(error, 'Unable to update the group.'),
    });
  }

  private initializeEdits(groups: CategoryGroup[]): void {
    this.groupNameEdits = Object.fromEntries(groups.map((group) => [group.id, group.name]));
    this.categoryEdits = Object.fromEntries(
      groups.flatMap((group) => group.categories.map((category: Category) => [
        category.id,
        { name: category.name, description: category.description ?? '' },
      ])),
    );
  }

  private beginSave(): void {
    this.errorMessage.set('');
    this.successMessage.set('');
    this.saving.set(true);
  }

  private finishSave(message: string): void {
    this.saving.set(false);
    this.successMessage.set(message);
  }

  private failSave(error: unknown, fallback: string): void {
    this.saving.set(false);
    this.errorMessage.set(getApiErrorMessage(error, fallback));
  }
}

