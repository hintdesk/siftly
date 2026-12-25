import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { FoundryApiService, FoundrySettings as Settings } from '../../core/api/foundry-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';

@Component({
  imports: [FormsModule],
  selector: 'app-foundry-settings',
  template: `
    <section class="mx-auto max-w-3xl px-5 py-10 sm:px-8">
      <p class="text-sm font-semibold text-teal-700">Your workspace</p>
      <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Foundry settings</h1>
      <p class="mt-3 text-sm text-slate-600">
        Configure your Microsoft Foundry Decision deployment for classifying your mailbox.
        Classification sends email content to your configured Azure resource.
      </p>

      <div class="mt-8 rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
        @if (loading()) {
          <p role="status" class="text-sm text-slate-600">Loading settings…</p>
        } @else if (loadError()) {
          <p role="alert" class="rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700">{{ loadError() }}</p>
        } @else {
          <form class="space-y-5" (ngSubmit)="save(settingsForm)" #settingsForm="ngForm">
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="foundry-endpoint">Resource endpoint</label>
              <input id="foundry-endpoint" name="endpoint" type="url" required maxlength="2048"
                placeholder="https://your-resource.services.ai.azure.com"
                [(ngModel)]="endpoint"
                class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10" />
              <p class="mt-1.5 text-xs text-slate-500">
                Use the resource root or full project endpoint, for example
                https://your-resource.services.ai.azure.com/api/projects/your-project.
              </p>
            </div>
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="foundry-deployment">Deployment name</label>
              <input id="foundry-deployment" name="deploymentName" type="text" required maxlength="128"
                [(ngModel)]="deploymentName"
                class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10" />
            </div>
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="foundry-key">API key</label>
              <input id="foundry-key" name="apiKey" type="password" maxlength="4096"
                autocomplete="new-password" [required]="!hasApiKey()"
                [(ngModel)]="apiKey"
                class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10" />
              <p class="mt-1.5 text-xs text-slate-500">
                @if (hasApiKey()) {
                  A key is saved. Leave blank to keep it; changing the endpoint requires a new key.
                } @else {
                  Your key is encrypted on the server and will not be shown again.
                }
              </p>
            </div>
            @if (errorMessage()) {
              <p role="alert" class="rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700">{{ errorMessage() }}</p>
            }
            @if (successMessage()) {
              <p role="status" class="rounded-xl bg-emerald-50 px-4 py-3 text-sm text-emerald-800">{{ successMessage() }}</p>
            }
            <div class="flex flex-wrap gap-3">
              <button id="foundry-test-connection" type="button" (click)="testConnection()"
                [disabled]="settingsForm.invalid || saving() || testing()"
                class="rounded-lg border border-slate-300 bg-white px-5 py-2.5 font-semibold text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-60">
                {{ testing() ? 'Testing…' : 'Test connection' }}
              </button>
              <button type="submit" [disabled]="settingsForm.invalid || saving() || testing()"
                class="rounded-lg bg-teal-700 px-5 py-2.5 font-semibold text-white hover:bg-teal-800 disabled:cursor-not-allowed disabled:opacity-60">
                {{ saving() ? 'Saving…' : 'Save settings' }}
              </button>
            </div>
          </form>
        }
      </div>
    </section>
  `,
})
export class FoundrySettings implements OnInit {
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
