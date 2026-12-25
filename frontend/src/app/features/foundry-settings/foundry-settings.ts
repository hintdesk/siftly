import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { FoundryApiService, FoundrySettings as Settings } from '../../core/api/foundry-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';
import { Icon } from '../../shared/icon';

@Component({
  imports: [FormsModule, Icon],
  selector: 'app-foundry-settings',
  template: `
    <div class="card">
      <div class="flex items-start gap-4 border-b border-slate-100 px-6 py-5">
        <span class="flex size-10 shrink-0 items-center justify-center rounded-xl bg-gradient-to-br from-indigo-500 to-violet-600 text-white shadow-sm">
          <app-icon name="sparkles" [size]="18" />
        </span>
        <div>
          <h2 class="font-semibold text-slate-900">Microsoft Foundry</h2>
          <p class="mt-1 text-sm text-slate-500">
            The Decision deployment that classifies this mailbox. Email content is sent to your configured Azure resource.
          </p>
        </div>
      </div>
      @if (loading()) {
        <div class="space-y-4 p-6" role="status" aria-label="Loading settings">
          @for (placeholder of [1, 2, 3]; track placeholder) { <div class="h-10 animate-pulse rounded-lg bg-slate-100"></div> }
        </div>
      } @else if (loadError()) {
        <p role="alert" class="alert-error m-6"><app-icon name="alert" class="mt-0.5" /> {{ loadError() }}</p>
      } @else {
        <form (ngSubmit)="save(settingsForm)" #settingsForm="ngForm">
          <div class="space-y-5 px-6 py-6">
            <div>
              <label class="field-label" for="foundry-endpoint">Resource endpoint</label>
              <input id="foundry-endpoint" name="endpoint" type="url" required maxlength="2048"
                placeholder="https://your-resource.services.ai.azure.com" [(ngModel)]="endpoint" class="field-input" />
              <p class="field-hint">
                Resource root or full project endpoint, e.g. https://your-resource.services.ai.azure.com/api/projects/your-project.
              </p>
            </div>
            <div>
              <label class="field-label" for="foundry-deployment">Deployment name</label>
              <input id="foundry-deployment" name="deploymentName" type="text" required maxlength="128"
                [(ngModel)]="deploymentName" class="field-input" />
            </div>
            <div>
              <label class="field-label" for="foundry-key">API key</label>
              <input id="foundry-key" name="apiKey" type="password" maxlength="4096" autocomplete="new-password"
                [required]="!hasApiKey()" [placeholder]="hasApiKey() ? '••••••••••••' : ''" [(ngModel)]="apiKey" class="field-input" />
              <p class="field-hint">
                @if (hasApiKey()) {
                  A key is saved. Leave blank to keep it; changing the endpoint requires a new key.
                } @else {
                  Your key is encrypted on the server and will not be shown again.
                }
              </p>
            </div>
            @if (errorMessage()) {
              <p role="alert" class="alert-error"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
            }
            @if (successMessage()) {
              <p role="status" class="alert-success"><app-icon name="check-circle" class="mt-0.5" /> {{ successMessage() }}</p>
            }
          </div>
          <div class="flex flex-wrap justify-end gap-3 rounded-b-2xl border-t border-slate-100 bg-slate-50/60 px-6 py-4">
            <button id="foundry-test-connection" type="button" (click)="testConnection()"
              [disabled]="settingsForm.invalid || saving() || testing()" class="btn-secondary">
              {{ testing() ? 'Testing…' : 'Test connection' }}
            </button>
            <button type="submit" [disabled]="settingsForm.invalid || saving() || testing()" class="btn-primary">
              {{ saving() ? 'Saving…' : 'Save settings' }}
            </button>
          </div>
        </form>
      }
    </div>
  `,
})export class FoundrySettings implements OnInit {
  private readonly foundry = inject(FoundryApiService);

  endpoint = '';
  deploymentName = '';
  apiKey = '';
  readonly loading = signal(true);
  readonly saving = signal(false);
  readonly testing = signal(false);
  readonly hasApiKey = signal(false);
  readonly loadError = signal('');
  readonly errorMessage = signal('');
  readonly successMessage = signal('');

  ngOnInit(): void {
    this.foundry.getSettings().subscribe({
      next: (settings) => {
        this.applySettings(settings);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(getApiErrorMessage(error, 'Unable to load Foundry settings.'));
        this.loading.set(false);
      },
    });
  }

  save(form: NgForm): void {
    if (this.saving() || this.testing() || !this.endpoint.trim() || !this.deploymentName.trim() ||
        (!this.hasApiKey() && !this.apiKey)) {
      return;
    }

    this.errorMessage.set('');
    this.successMessage.set('');
    this.saving.set(true);
    this.foundry.updateSettings(this.endpoint.trim(), this.deploymentName.trim(), this.apiKey || null)
      .subscribe({
        next: (settings) => {
          this.applySettings(settings);
          this.apiKey = '';
          form.resetForm({
            endpoint: this.endpoint,
            deploymentName: this.deploymentName,
            apiKey: '',
          });
          this.saving.set(false);
          this.successMessage.set('Foundry settings saved.');
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.errorMessage.set(getApiErrorMessage(error, 'Unable to save Foundry settings.'));
        },
      });
  }

  testConnection(): void {
    if (this.testing() || this.saving() || !this.endpoint.trim() || !this.deploymentName.trim() ||
        (!this.hasApiKey() && !this.apiKey)) {
      return;
    }

    this.errorMessage.set('');
    this.successMessage.set('');
    this.testing.set(true);
    this.foundry.testConnection(
      this.endpoint.trim(),
      this.deploymentName.trim(),
      this.apiKey || null,
    ).subscribe({
      next: (result) => {
        this.testing.set(false);
        this.successMessage.set(`Connection successful. Model: ${result.model}.`);
      },
      error: (error: unknown) => {
        this.testing.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to connect to Azure Foundry.'));
      },
    });
  }

  private applySettings(settings: Settings): void {
    this.endpoint = settings.endpoint ?? '';
    this.deploymentName = settings.deploymentName ?? '';
    this.hasApiKey.set(settings.hasApiKey);
  }
}

