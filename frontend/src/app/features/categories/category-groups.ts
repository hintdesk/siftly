import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Category, CategoryApiService, CategoryGroup } from '../../core/api/category-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';

@Component({
  imports: [FormsModule],
  selector: 'app-category-groups',
  template: `
    <section class="mx-auto max-w-6xl px-5 py-10 sm:px-8">
      <div>
        <p class="text-sm font-semibold text-teal-700">Your taxonomy</p>
        <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Category groups</h1>
        <p class="mt-3 text-slate-600">Organize categories into groups and assign them to your mailboxes.</p>
      </div>

      @if (errorMessage()) {
        <p class="mt-6 rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
          {{ errorMessage() }}
        </p>
      }
      @if (successMessage()) {
        <p class="mt-6 rounded-xl bg-emerald-50 px-4 py-3 text-sm text-emerald-800" role="status">
          {{ successMessage() }}
        </p>
      }

      <section class="mt-8 rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
        <h2 class="text-lg font-semibold text-slate-950">Create a group</h2>
        <form class="mt-4 flex flex-col gap-3 sm:flex-row" (ngSubmit)="createGroup()" #groupForm="ngForm">
          <label class="sr-only" for="new-group-name">Group name</label>
          <input
            class="min-w-0 flex-1 rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
            id="new-group-name"
            name="groupName"
            required
            maxlength="120"
            [(ngModel)]="groupName"
            placeholder="e.g. Operations"
          />
          <button class="rounded-lg bg-teal-700 px-4 py-2.5 font-semibold text-white hover:bg-teal-800 disabled:opacity-60"
            type="submit" [disabled]="groupForm.invalid || saving()">
            Create group
          </button>
        </form>
      </section>

      @if (loading()) {
        <p class="mt-8 text-sm text-slate-600" role="status">Loading category groups…</p>
      } @else if (groups().length === 0) {
        <p class="mt-8 rounded-2xl border border-dashed border-slate-300 p-8 text-center text-slate-600">
          Create a category group to get started.
        </p>
      } @else {
        <div class="mt-8 space-y-6">
          @for (group of groups(); track group.id) {
            <article class="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
              <div class="flex flex-wrap items-center justify-between gap-3">
                <div>
                  <label class="sr-only" [for]="'group-name-' + group.id">Group name</label>
                  <input class="rounded-lg border border-slate-300 px-3 py-2 text-lg font-semibold text-slate-950"
                    [id]="'group-name-' + group.id" [name]="'group-name-' + group.id"
                    maxlength="120" required [(ngModel)]="groupNameEdits[group.id]" />
                  <p class="mt-1 text-sm text-slate-500">{{ group.categories.length }} categories</p>
                </div>
                <div class="flex gap-2">
                  <button class="rounded-lg border border-slate-300 px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
                    type="button" (click)="updateGroup(group.id)">Save group</button>
                  <button class="rounded-lg border border-rose-200 px-3 py-2 text-sm font-medium text-rose-700 hover:bg-rose-50"
                    type="button" [attr.aria-label]="'Delete group ' + group.id"
                    (click)="deleteGroup(group.id)">Delete group</button>
                </div>
              </div>

              <div class="mt-5 divide-y divide-slate-100">
                @for (category of group.categories; track category.id) {
                  <div class="grid gap-3 py-4 sm:grid-cols-[minmax(10rem,0.8fr)_minmax(12rem,1.2fr)_auto_auto] sm:items-end">
                    <div>
                      <label class="mb-1 block text-xs font-medium text-slate-600" [for]="'category-name-' + category.id">Category</label>
                      <input class="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-950"
                        [id]="'category-name-' + category.id" [name]="'category-name-' + category.id"
                        [(ngModel)]="categoryEdits[category.id].name" />
                    </div>
                    <div>
                      <label class="mb-1 block text-xs font-medium text-slate-600" [for]="'category-description-' + category.id">Description</label>
                      <input class="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-950"
                        [id]="'category-description-' + category.id" [name]="'category-description-' + category.id"
                        [(ngModel)]="categoryEdits[category.id].description" />
                    </div>
                    <button class="rounded-lg border border-slate-300 px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
                      type="button" [attr.aria-label]="'Save category ' + category.id"
                      (click)="updateCategory(group.id, category.id)">Save</button>
                    <button class="rounded-lg border border-rose-200 px-3 py-2 text-sm font-medium text-rose-700 hover:bg-rose-50"
                      type="button" [attr.aria-label]="'Delete category ' + category.id"
                      (click)="deleteCategory(group.id, category.id)">Delete</button>
                  </div>
                }
              </div>

              <form class="mt-4 grid gap-3 border-t border-slate-100 pt-5 sm:grid-cols-[minmax(10rem,0.8fr)_minmax(12rem,1.2fr)_auto]"
                (ngSubmit)="createCategory(group.id)" #categoryForm="ngForm">
                <div>
                  <label class="mb-1 block text-xs font-medium text-slate-600" [for]="'new-category-name-' + group.id">New category</label>
                  <input class="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-950"
                    [id]="'new-category-name-' + group.id" [name]="'new-category-name-' + group.id"
                    required maxlength="120" [(ngModel)]="categoryNameByGroup[group.id]" />
                </div>
                <div>
                  <label class="mb-1 block text-xs font-medium text-slate-600" [for]="'new-category-description-' + group.id">Description</label>
                  <input class="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-950"
                    [id]="'new-category-description-' + group.id" [name]="'new-category-description-' + group.id"
                    maxlength="500" [(ngModel)]="categoryDescriptionByGroup[group.id]" />
                </div>
                <button class="rounded-lg bg-slate-900 px-3 py-2 text-sm font-semibold text-white hover:bg-slate-700 disabled:opacity-60"
                  type="submit" [disabled]="categoryForm.invalid || saving()">Add category</button>
              </form>
            </article>
          }
        </div>
      }
    </section>
  `,
})
export class CategoryGroups implements OnInit {
  private readonly categoryApi = inject(CategoryApiService);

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
